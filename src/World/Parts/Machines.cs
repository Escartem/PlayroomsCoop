using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// Only the host's machines work, or they would earn twice. Guests' machines copy them.
// A guest carries their own copy, and the host's game moves the real one along.
internal sealed class Machines : WorldPart
{
    private const int About = 100; // for SendLatest
    private const int PerPacket = 34; // about 1 KB, has to fit into one UDP packet
    private const byte Nobody = 255;
    private const float SearchInterval = 1f;
    private const float SettleTime = 1.2f; // until the host has it there too

    [Flags]
    private enum RobotFlags : byte { None = 0, Paused = 1 }

    private readonly Dictionary<(MachineKind, int), Machine> _machines = new();
    private readonly Dictionary<(MachineKind, int), Shown> _shown = new(); // guest: the host's machines
    private readonly Dictionary<(MachineKind, int), int> _holders = new(); // host: which guest has it
    private readonly Dictionary<(MachineKind, int), (int Player, float Until)> _putDown = new(); // host: who just had it
    private readonly Dictionary<(MachineKind, int), float> _mine = new(); // guest: carried, or put down until then
    private readonly Dictionary<(MachineKind, int), Hidden> _hidden = new();
    private readonly Dictionary<int, Transform> _hands = new(); // host: one per guest
    private readonly PlaybackClock _clock = new();
    private float _nextSearch;

    private sealed class Shown
    {
        public readonly Track<(Vector3 Position, Quaternion Turn)> Track = new((a, b, t) =>
            (a.Position - b.Position).sqrMagnitude > 9f ? b : (Vector3.Lerp(a.Position, b.Position, t), Quaternion.Slerp(a.Turn, b.Turn, t)));
        public byte Holder = Nobody;
        public RobotVacuum.RobotState State;
        public RobotFlags Flags;
        public int Stored;
        public bool IsNew;
    }

    public Machines(WorldSync world) : base(world) { }

    public override void Open()
    {
        Close();
        _nextSearch = 0f;
    }

    public override void Close()
    {
        foreach (var hidden in _hidden.Values) hidden.Show();
        foreach (var hand in _hands.Values) if (hand != null) UnityEngine.Object.Destroy(hand.gameObject);
        _hidden.Clear();
        _hands.Clear();
        _machines.Clear();
        _shown.Clear();
        _holders.Clear();
        _putDown.Clear();
        _mine.Clear();
    }

    public override void Tick(float now)
    {
        if (now >= _nextSearch)
        {
            _nextSearch = now + SearchInterval;
            Search();
        }

        if (World.IsHost)
        {
            MoveHands();
            return;
        }

        foreach (var key in _mine.Where(x => float.IsPositiveInfinity(x.Value)).Select(x => x.Key).ToArray())
            if (Find(key) is { IsCarried: false, IsPlacing: false } machine) OnDropped(machine.At, machine.Body == null ? Vector3.zero : machine.Body.linearVelocity); // the game took it from them
        Show(now);
    }

    public override void Send(float now)
    {
        if (!World.IsHost || World.Others.Count == 0) return;
        var owned = new List<Machine>();
        foreach (var machine in _machines.Values) if (machine.IsThere && machine.IsOwned) owned.Add(machine);
        for (var from = 0; from < owned.Count; from += PerPacket)
        {
            var w = World.Begin(WorldMessage.Machines);
            var count = Math.Min(PerPacket, owned.Count - from);
            w.Put(now);
            w.Put((byte)count);
            for (var i = from; i < from + count; i++) Write(w, owned[i]);
            World.SendLatest(About + from / PerPacket);
        }
    }

    private void Write(NetDataWriter w, Machine machine)
    {
        w.Put((byte)machine.Kind);
        w.Put((byte)machine.Index);
        w.Put(_holders.TryGetValue(machine.Key, out var guest) ? (byte)guest : machine.IsCarried ? (byte)0 : Nobody);
        w.Put((byte)(machine.Robot == null ? 0 : (int)machine.Robot._state));
        w.Put((byte)(machine.Robot?.IsPaused == true ? RobotFlags.Paused : RobotFlags.None));
        w.Put((ushort)Math.Clamp(machine.Robot?.StoredBalls ?? machine.Vacuum?.StoredBalls ?? 0, 0, ushort.MaxValue));
        w.Put(machine.At.position);
        w.Put(machine.At.rotation);
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Machines when !World.IsHost:
                ReadAll(r);
                return true;
            case WorldMessage.RobotPressed:
                var robot = Find((MachineKind.Robot, r.GetInt()))?.Robot;
                if (robot != null) robot.Interact(null);
                return true;
            case WorldMessage.Took:
                OnGuestTook(from, ReadKey(r));
                return true;
            case WorldMessage.PutDown:
                OnGuestPutDown(from, ReadKey(r), r.GetBool(), new Pose(r.GetVector(), r.GetTurn()), r.GetVector());
                return true;
            case WorldMessage.Deposit:
                OnGuestFilled(r.GetInt(), r.GetInt());
                return true;
            case WorldMessage.LetGo:
                var key = ReadKey(r);
                _mine.Remove(key);
                if (Find(key)?.IsCarried == true) World.Apply(() => LocalPlayer.Carry?.ReleaseAllForced());
                return true;
            default:
                return false;
        }
    }

    // After a reload, guests don't hold anything
    public override void Welcome(int guest) => PlayerLeft(guest);

    public override void PlayerLeft(int player)
    {
        foreach (var key in HeldBy(player))
        {
            LetGo(key);
            if (Find(key) is { } machine) World.Apply(machine.ReturnToOrigin);
        }

        if (_hands.Remove(player, out var hand) && hand != null) UnityEngine.Object.Destroy(hand.gameObject);
    }

    public override void Restoring()
    {
        foreach (var key in new List<(MachineKind, int)>(_holders.Keys))
        {
            LetGo(key);
            if (Find(key) is { } machine) World.Apply(machine.ForceRelease);
        }

        _mine.Clear();
        _putDown.Clear();
    }

    // Carried by another player
    public bool IsTaken(Component part)
    {
        if (Machine.KeyOf(part) is not { } key) return false;
        return World.IsHost ? _holders.ContainsKey(key) : !_mine.ContainsKey(key) && _shown.TryGetValue(key, out var shown) && shown.Holder != Nobody;
    }

    // On a guest: what this player does

    public void OnTook(Component part)
    {
        if (World.IsHost || World.IsApplying || Machine.KeyOf(part) is not { } key) return;
        _mine[key] = float.PositiveInfinity;
        WriteKey(World.Begin(WorldMessage.Took), key);
        World.SendToOthers();
    }

    public void OnPlaced(Component part, Pose pose) => OnPutDown(part, true, pose, Vector3.zero);

    public void OnDropped(Component part, Vector3 velocity)
    {
        var at = part.transform;
        OnPutDown(part, false, new Pose(at.position, at.rotation), velocity);
    }

    private void OnPutDown(Component part, bool placed, Pose pose, Vector3 velocity)
    {
        var now = Time.unscaledTime;
        if (World.IsHost || World.IsApplying || Machine.KeyOf(part) is not { } key || !_mine.TryGetValue(key, out var until) || until < now) return;
        _mine[key] = now + SettleTime;
        var w = World.Begin(WorldMessage.PutDown);
        WriteKey(w, key);
        w.Put(placed);
        w.Put(pose.position);
        w.Put(pose.rotation);
        w.Put(velocity);
        World.SendToOthers();
    }

    public void OnFilled(VacuumDevice vacuum, int balls)
    {
        if (World.IsHost || World.IsApplying || balls <= 0) return;
        var w = World.Begin(WorldMessage.Deposit);
        w.Put(vacuum.DeviceIndex);
        w.Put(balls);
        World.SendToOthers();
    }

    public void OnPressed(RobotVacuum robot)
    {
        World.Begin(WorldMessage.RobotPressed).Put(robot.FleetIndex);
        World.SendToOthers();
    }

    // On the host: what guests do

    private void OnGuestTook(int player, (MachineKind, int) key)
    {
        var machine = Find(key);
        if (machine == null || machine.IsCarried || _holders.ContainsKey(key))
        {
            WriteKey(World.Begin(WorldMessage.LetGo), key); // someone was faster
            World.SendTo(player);
            return;
        }

        World.Apply(() => machine.StartCarry(HandOf(player)));
        _holders[key] = player;
        _hidden[key] = new Hidden(machine.At); // RemoteAvatar draws it in their hands
    }

    private void OnGuestPutDown(int player, (MachineKind, int) key, bool placed, Pose pose, Vector3 velocity)
    {
        var now = Time.unscaledTime;
        var has = _holders.TryGetValue(key, out var holder) && holder == player;
        // Sometimes a second message puts it back, like after dying
        var had = _putDown.TryGetValue(key, out var last) && last.Player == player && now < last.Until;
        if ((!has && !had) || !pose.position.IsFinite() || !velocity.IsFinite()) return;
        LetGo(key);
        _putDown[key] = (player, now + SettleTime);
        if (Find(key) is not { } machine || (!has && machine.IsCarried)) return;
        World.Apply(() =>
        {
            if (placed) machine.Place(pose);
            else machine.Drop(pose, velocity);
        });
    }

    private void OnGuestFilled(int index, int balls)
    {
        var vacuum = Find((MachineKind.Vacuum, index))?.Vacuum;
        if (vacuum == null) return;
        for (var i = 0; i < balls; i++)
            if (!vacuum.StoreCount(World.BallService.GetRandomColorIndex())) break;
        vacuum.RefreshIndicator();
    }

    private void LetGo((MachineKind, int) key)
    {
        _holders.Remove(key);
        if (_hidden.Remove(key, out var hidden)) hidden.Show();
    }

    private List<(MachineKind, int)> HeldBy(int player)
    {
        var held = new List<(MachineKind, int)>();
        foreach (var (key, holder) in _holders) if (holder == player) held.Add(key);
        return held;
    }

    private Transform HandOf(int player)
    {
        if (_hands.TryGetValue(player, out var hand) && hand != null) return hand;
        hand = new GameObject($"CoopHand_{player}").transform;
        _hands[player] = hand;
        MoveHands();
        return hand;
    }

    private void MoveHands()
    {
        if (_hands.Count == 0) return;
        foreach (var (id, position) in World.Others)
            if (_hands.TryGetValue(id, out var hand) && hand != null) hand.position = position + Vector3.up;
    }

    // On a guest: showing the host's machines

    private void ReadAll(NetDataReader r)
    {
        var sent = r.GetFloat();
        if (_clock.Hear(sent, Time.unscaledTime)) foreach (var old in _shown.Values) old.Track.Clear();
        for (var left = r.GetByte(); left > 0; left--)
        {
            var key = ReadKey(r);
            if (!_shown.TryGetValue(key, out var shown)) _shown[key] = shown = new Shown();
            shown.Holder = r.GetByte();
            shown.State = (RobotVacuum.RobotState)r.GetByte();
            shown.Flags = (RobotFlags)r.GetByte();
            shown.Stored = r.GetUShort();
            shown.IsNew = true;
            var (position, turn) = (r.GetVector(), r.GetTurn());
            if (position.IsFinite()) shown.Track.Add(sent, (position, turn));
        }
    }

    private void Show(float now)
    {
        if (_shown.Count == 0) return;
        var time = _clock.Show(now);
        foreach (var (key, shown) in _shown)
        {
            if (Find(key) is not { } machine || shown.Track.IsEmpty) continue;
            if (_mine.TryGetValue(key, out var until))
            {
                if (now < until) continue;
                _mine.Remove(key);
            }

            var body = machine.Body;
            if (body != null && !body.isKinematic) body.isKinematic = true;
            var isAway = shown.Holder != Nobody;
            if (isAway && !_hidden.ContainsKey(key)) _hidden[key] = new Hidden(machine.At);
            else if (!isAway && _hidden.Remove(key, out var hidden)) hidden.Show();
            var (position, turn) = shown.Track.At(time);
            machine.MoveTo(position, turn);
            if (shown.IsNew) ShowState(machine, shown);
        }
    }

    private static void ShowState(Machine machine, Shown shown)
    {
        shown.IsNew = false;
        if (machine.Vacuum is { } vacuum && vacuum.StoredBalls != shown.Stored)
        {
            vacuum.StoredBalls = shown.Stored;
            vacuum.RefreshIndicator();
        }

        if (machine.Robot is not { } robot) return;
        var paused = (shown.Flags & RobotFlags.Paused) != 0;
        if (robot._state == shown.State && robot.IsPaused == paused && robot.StoredBalls == shown.Stored) return;
        robot._state = shown.State;
        robot.IsPaused = paused;
        robot.StoredBalls = shown.Stored;
        robot.RefreshIndicator();
        robot.RefreshPromptKey();
    }

    private void Search()
    {
        _machines.Clear();
        foreach (var robot in RobotVacuum._robots) if (robot != null && !robot.IsGuest) Add(new Machine(robot));
        foreach (var vacuum in VacuumDevice.AllDevices) if (vacuum != null) Add(new Machine(vacuum));
        foreach (var station in UnityEngine.Object.FindObjectsByType<RobotStation>(FindObjectsInactive.Exclude))
            if (!station.IsFixed) Add(new Machine(station));

        void Add(Machine machine) => _machines[machine.Key] = machine;
    }

    private Machine Find((MachineKind, int) key) => _machines.TryGetValue(key, out var machine) && machine.IsThere ? machine : null;

    private static void WriteKey(NetDataWriter w, (MachineKind Kind, int Index) key)
    {
        w.Put((byte)key.Kind);
        w.Put((byte)key.Index);
    }

    private static (MachineKind, int) ReadKey(NetDataReader r) => ((MachineKind)r.GetByte(), r.GetByte());

    // Hides a machine. The renderers stay enabled, because HeldItem only copies visible ones.
    private sealed class Hidden
    {
        private readonly List<Renderer> _renderers = new();
        private readonly List<Collider> _colliders = new();

        public Hidden(Transform what)
        {
            foreach (var renderer in what.GetComponentsInChildren<Renderer>(true))
            {
                if (renderer.forceRenderingOff) continue;
                renderer.forceRenderingOff = true;
                _renderers.Add(renderer);
            }

            foreach (var collider in what.GetComponentsInChildren<Collider>(true))
            {
                if (!collider.enabled) continue;
                collider.enabled = false;
                _colliders.Add(collider);
            }
        }

        public void Show()
        {
            foreach (var renderer in _renderers) if (renderer != null) renderer.forceRenderingOff = false;
            foreach (var collider in _colliders) if (collider != null) collider.enabled = true;
        }
    }
}
