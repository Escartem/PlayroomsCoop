using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LiteNetLib.Utils;
using TwoPixels.Ball;
using TwoPixels.Room;
using UnityEngine;

namespace PlayroomsCoop;

// Balls that are pushed around. Each game only wakes those near its own player.
// See BallMotion for who decides where one is.
internal sealed class RollingBalls : WorldPart
{
    private const int About = 300; // for SendLatest, plus the packet and PerPlayer for each player
    private const int PerPlayer = 8;
    private const int MaxPackets = 6;
    private const int PacketSize = 850; // bytes, has to fit into one packet
    private const int MessageSize = 2000;
    private const int RoomBallSize = 9, LooseBallSize = 16;
    private const float ViewDistance = 25f; // further away only the final place matters
    private const int MaxFollowing = 400;
    private const float Exact = 0.02f;
    private const float Units = 400f; // per metre

    private readonly Dictionary<IntPtr, Rolling> _balls = new(); // by spot, or by ball for loose ones
    private readonly List<Rolling> _following = new();
    private readonly List<Rolling> _moved = new();
    private readonly List<(BallKey Key, Vector3 At)> _rested = new();
    private readonly DisputedBalls _disputed = new(); // on the host
    private readonly Dictionary<int, Place> _rooms = new();
    private readonly Dictionary<IntPtr, Place> _roomsByPointer = new();
    private Il2CppReferenceArray<Ball> _awake;
    private int _look;

    private sealed class Rolling
    {
        public BallKey Key;
        public BallSpot Spot; // null for loose balls
        public Ball Ball;
        public Transform At;
        public Rigidbody Body; // only while it's awake
        public BallMotion Motion;
        public int SeenIn;

        public bool IsGone => Spot != null ? Spot.IsCollected : Ball == null || Ball.IsPooled;

        public void Use(Ball ball)
        {
            Ball = ball;
            At = ball == null ? null : ball.transform;
            Body = ball == null ? null : ball.Body;
        }
    }

    // Positions are relative to the room, the hotel's rooms can be elsewhere in each game
    private sealed class Place
    {
        public int Id;
        public RoomObject Room;
        private Vector3 _position;
        private Quaternion _turn, _back;
        private int _frame = -1;

        public Vector3 ToRoom(Vector3 at)
        {
            Refresh();
            return _back * (at - _position);
        }

        public Vector3 ToWorld(Vector3 at)
        {
            Refresh();
            return _position + _turn * at;
        }

        private void Refresh()
        {
            if (_frame == Time.frameCount) return;
            _frame = Time.frameCount;
            var transform = Room.transform;
            (_position, _turn) = (transform.position, transform.rotation);
            _back = Quaternion.Inverse(_turn);
        }
    }

    public RollingBalls(WorldSync world) : base(world) { }

    public override void Open()
    {
        Forget();
        FindRooms();
    }

    public override void Close() => Forget();

    public override void Restoring() => Forget();

    public override void Restored() => Forget();

    // In this game

    public override void Send(float now)
    {
        if (!World.HasCompany)
        {
            if (_balls.Count > 0) Forget();
            return;
        }

        LookAtAwake(now);
        if (World.IsHost) SettleDisputes(now);
        SendMoved();
        SendRested();
    }

    private void LookAtAwake(float now)
    {
        _look++;
        var awake = World.BallService._activePhysicsBalls;
        var count = awake.Count;
        if (_awake == null || _awake.Length < count) _awake = new Il2CppReferenceArray<Ball>(count + 100);
        awake.CopyTo(_awake);
        for (var i = 0; i < count; i++)
        {
            var ball = _awake[i];
            if (ball == null) continue;
            var spot = ball.Owner;
            var pointer = spot?.Pointer ?? ball.Pointer;
            if (!_balls.TryGetValue(pointer, out var rolling))
            {
                rolling = spot != null ? Know(spot) : KnowLoose(ball);
                if (rolling == null) continue;
            }

            rolling.SeenIn = _look;
            if (rolling.Body == null || rolling.Ball.Pointer != ball.Pointer) rolling.Use(ball);
            if (rolling.Motion.Follows || (spot == null && World.Loose.IsTurning(rolling.Key.Index))) continue;
            Tell(rolling, rolling.Motion.Look(rolling.At.position.ToNumerics(), now), now);
        }

        foreach (var (pointer, rolling) in _balls.Where(x => x.Value.SeenIn != _look && !x.Value.Motion.Follows).ToArray())
        {
            _balls.Remove(pointer);
            if (rolling.IsGone) continue;
            var at = rolling.Spot?.Position ?? rolling.At.position;
            Tell(rolling, rolling.Motion.Sleep(at.ToNumerics(), now), now);
        }
    }

    private void Tell(Rolling ball, BallMotion.News news, float now)
    {
        if (news == BallMotion.News.None) return;
        if (World.IsHost) _disputed.Note(ball.Key, 0, now);
        if (news == BallMotion.News.Moved) _moved.Add(ball);
        else _rested.Add((ball.Key, ball.Motion.Shared.ToUnity()));
    }

    private void SettleDisputes(float now)
    {
        foreach (var key in _disputed.Take(now))
        {
            if (Find(key) is not { } ball) continue;
            if (ball.Motion.Leads || ball.Motion.Follows) _disputed.Note(key, -1, now); // still moving
            else _rested.Add((key, ball.Ball != null && ball.Ball.IsActive ? ball.At.position : ball.Spot?.Position ?? ball.At.position));
        }
    }

    private void SendMoved()
    {
        var part = 0;
        foreach (var balls in Split(_moved.Select(x => (x.Key, x.Motion.Shared.ToUnity())), PacketSize))
        {
            if (part == MaxPackets) break; // the rest is sent when it stops
            var w = World.Begin(WorldMessage.BallsRolling);
            w.Put((byte)part);
            w.Put(World.Era);
            Write(w, balls);
            World.SendLatest(About + part++);
        }

        _moved.Clear();
    }

    private void SendRested()
    {
        foreach (var balls in Split(_rested, MessageSize))
        {
            var w = World.Begin(WorldMessage.BallsRested);
            w.Put(World.Era);
            Write(w, balls);
            World.SendToOthers();
        }

        _rested.Clear();
    }

    private static IEnumerable<List<(BallKey Key, Vector3 At)>> Split(IEnumerable<(BallKey Key, Vector3 At)> balls, int size)
    {
        var part = new List<(BallKey, Vector3)>();
        var (used, room) = (0, 0);
        foreach (var ball in balls.OrderBy(x => x.Key.Room))
        {
            if (part.Count > 0 && used >= size)
            {
                yield return part;
                part = new();
                used = 0;
            }

            if (part.Count == 0 || ball.Key.Room != room) used += 5;
            room = ball.Key.Room;
            used += room == 0 ? LooseBallSize : RoomBallSize;
            part.Add(ball);
        }

        if (part.Count > 0) yield return part;
    }

    private void Write(NetDataWriter w, List<(BallKey Key, Vector3 At)> balls)
    {
        foreach (var group in balls.GroupBy(x => x.Key.Room))
        {
            w.Put(group.Key);
            w.Put((byte)group.Count());
            foreach (var (key, at) in group)
            {
                if (group.Key == 0)
                {
                    w.Put(key.Index);
                    w.Put(at);
                    continue;
                }

                w.Put((byte)(key.Index >> 16));
                w.Put((ushort)key.Index);
                var inRoom = _rooms[key.Room].ToRoom(at);
                w.Put(Pack(inRoom.x));
                w.Put(Pack(inRoom.y));
                w.Put(Pack(inRoom.z));
            }
        }
    }

    private static short Pack(float metres) => (short)Mathf.Clamp(Mathf.RoundToInt(metres * Units), short.MinValue, short.MaxValue);

    // From the others

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.BallsRolling:
                if (World.IsHost) World.PassOnLatest(from, r, About + from * PerPlayer + Math.Min(r.PeekByte(), (byte)(PerPlayer - 1)));
                r.GetByte();
                if (r.GetInt() == World.Era) ReadBalls(from, r, Follow);
                return true;
            case WorldMessage.BallsRested:
                ReadBalls(from, r, Rest);
                return true;
            default:
                return false;
        }
    }

    private void ReadBalls(int from, NetDataReader r, Action<BallKey, Vector3, float, bool> use)
    {
        var now = Time.unscaledTime;
        Vector3? mine = World.Viewer is { } viewer ? viewer.position : null;
        Vector3? theirs = null;
        foreach (var (id, at) in World.Others) if (id == from) theirs = at + Vector3.up;
        while (!r.EndOfData)
        {
            var id = r.GetInt();
            var room = id == 0 ? null : FindRoom(id);
            for (var left = r.GetByte(); left > 0; left--)
            {
                var index = id == 0 ? r.GetInt() : (r.GetByte() << 16) | r.GetUShort();
                var at = id == 0 ? r.GetVector() : new Vector3(r.GetShort(), r.GetShort(), r.GetShort()) / Units;
                if ((id != 0 && room == null) || !at.IsFinite()) continue;
                if (room != null) at = room.ToWorld(at);
                var key = new BallKey(id, index);
                if (World.IsHost) _disputed.Note(key, from, now);
                var isCloser = mine is { } me && theirs is { } they && BallMotion.IsCloser(Vector3.Distance(me, at), Vector3.Distance(they, at), World.IsHost);
                use(key, at, now, isCloser);
            }
        }
    }

    private void Follow(BallKey key, Vector3 at, float now, bool isCloser)
    {
        if (World.Viewer is not { } viewer || Vector3.Distance(viewer.position, at) > ViewDistance || Find(key) is not { } ball) return;
        var isNew = !ball.Motion.Follows;
        if (isNew && _following.Count >= MaxFollowing) return;
        if (!ball.Motion.Hear(at.ToNumerics(), now, isCloser)) return;
        if (ball.Spot != null && ball.Body == null)
        {
            World.BallService.PromoteSpot(ball.Spot);
            ball.Use(ball.Spot.Instance);
        }

        if (!isNew) return;
        _balls[ball.Spot?.Pointer ?? ball.Ball.Pointer] = ball;
        if (!_following.Contains(ball)) _following.Add(ball);
        if (ball.Body != null) ball.Body.useGravity = false;
    }

    private void Rest(BallKey key, Vector3 at, float now, bool isCloser)
    {
        if (Find(key) is not { } ball || !ball.Motion.Rest(at.ToNumerics(), now, isCloser)) return;
        _following.Remove(ball);
        Put(ball, at);
    }

    public override void Tick(float now)
    {
        for (var i = _following.Count - 1; i >= 0; i--)
        {
            var ball = _following[i];
            if (ball.IsGone || !ball.Motion.Follows)
            {
                _following.RemoveAt(i);
                if (ball.IsGone) _balls.Remove(ball.Spot?.Pointer ?? ball.Ball?.Pointer ?? IntPtr.Zero);
            }
            else if (ball.Motion.IsLost(now))
            {
                _following.RemoveAt(i);
                var at = ball.Motion.Shared;
                ball.Motion.Rest(at, now, false);
                Put(ball, at.ToUnity());
            }
            else if (ball.Body != null) ball.Body.linearVelocity = ball.Motion.Steer(ball.At.position.ToNumerics(), now).ToUnity();
        }
    }

    private void Put(Rolling ball, Vector3 at)
    {
        if (ball.Body != null)
        {
            ball.Body.useGravity = true;
            if (Vector3.Distance(ball.At.position, at) < Exact) return;
            ball.At.position = at;
            ball.Body.position = at;
            ball.Body.linearVelocity = Vector3.zero;
            ball.Body.angularVelocity = Vector3.zero;
            ball.Ball.InvalidateDrawMatrix();
        }
        else if (ball.Spot == null)
        {
            ball.At.position = at;
            ball.Ball.InvalidateDrawMatrix();
        }
        else if (Vector3.Distance(ball.Spot.Position, at) > Exact) World.BallService.RelocateSpot(ball.Spot, at, false);
    }

    // Finding them

    // Null if it's collected or not here
    private Rolling Find(BallKey key)
    {
        if (key.Room == 0)
        {
            var loose = World.Loose.Find(key.Index);
            if (loose == null) return null;
            if (_balls.TryGetValue(loose.Pointer, out var known) && known.Key == key) return known;
            var found = new Rolling { Key = key, Motion = new BallMotion(loose.transform.position.ToNumerics()) };
            found.Use(loose);
            return found;
        }

        if (FindRoom(key.Room)?.Room is not { } room || !room.HasSpot(key.Index) || room.IsSpotCollected(key.Index)) return null;
        var spot = room._ballSpots[room.SpotSlot(key.Index)];
        if (_balls.TryGetValue(spot.Pointer, out var rolling)) return rolling;
        var ball = new Rolling { Key = key, Spot = spot, Motion = new BallMotion(spot.Position.ToNumerics()) };
        ball.Use(spot.Instance);
        return ball;
    }

    private Rolling Know(BallSpot spot)
    {
        var room = spot.Room;
        if (room == null) return null;
        if (!_roomsByPointer.TryGetValue(room.Pointer, out var place))
        {
            FindRooms();
            if (!_roomsByPointer.TryGetValue(room.Pointer, out place)) return null;
        }

        // Its position is still from before it woke up
        return _balls[spot.Pointer] = new Rolling { Key = new(place.Id, spot.SpotIndex), Spot = spot, Motion = new BallMotion(spot.Position.ToNumerics()) };
    }

    private Rolling KnowLoose(Ball ball)
    {
        if (World.Loose.IdOf(ball) is not { } id) return null;
        return _balls[ball.Pointer] = new Rolling { Key = new(0, id), Motion = new BallMotion(ball.transform.position.ToNumerics()) };
    }

    private Place FindRoom(int id)
    {
        if (_rooms.TryGetValue(id, out var place) && place.Room != null) return place;
        FindRooms();
        return _rooms.TryGetValue(id, out place) && place.Room != null ? place : null;
    }

    private void FindRooms()
    {
        _rooms.Clear();
        _roomsByPointer.Clear();
        foreach (var room in UnityEngine.Object.FindObjectsByType<RoomObject>(FindObjectsInactive.Include))
        {
            var place = new Place { Id = SceneName.ByName(room.RoomId), Room = room };
            _rooms[place.Id] = _roomsByPointer[room.Pointer] = place;
        }
    }

    private void Forget()
    {
        foreach (var ball in _following) if (ball.Body != null) ball.Body.useGravity = true;
        _following.Clear();
        _balls.Clear();
        _moved.Clear();
        _rested.Clear();
        _disputed.Clear();
    }
}
