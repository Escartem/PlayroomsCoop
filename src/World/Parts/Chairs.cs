using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.Props;
using UnityEngine;

namespace PlayroomsCoop;

// Chairs that can be pushed. The closest player's game moves them and the others follow.
internal sealed class Chairs : WorldPart
{
    private const int About = 110; // for SendLatest, plus the player
    private const int PerPacket = 30;
    private const float SearchInterval = 10f;
    private const float KeepSending = 0.6f; // after it stopped, in case a packet is lost
    private const float FollowFor = 0.5f; // after the last update
    private const float Moved = 0.01f, Turned = 1f, Astray = 0.05f;

    private readonly Dictionary<int, Chair> _chairs = new();
    private float _nextSearch;

    private sealed class Chair
    {
        public Rigidbody Body;
        public Vector3 Position; // the shared one
        public Quaternion Turn;
        public float MovedAt = float.NegativeInfinity, HeardAt = float.NegativeInfinity, StrayedAt = float.NegativeInfinity;
        public bool Follows, WasKinematic;

        public bool IsAt(float distance, float angle) =>
            (Body.transform.position - Position).sqrMagnitude < distance * distance && Quaternion.Angle(Body.transform.rotation, Turn) < angle;
    }

    public Chairs(WorldSync world) : base(world) { }

    public override void Open()
    {
        _chairs.Clear();
        _nextSearch = Time.unscaledTime + SearchInterval;
        Search();
    }

    public override void Close()
    {
        foreach (var chair in _chairs.Values) if (chair.Body != null) StopFollowing(chair);
        _chairs.Clear();
    }

    public override void Restored() => Open();

    public override void Tick(float now)
    {
        var step = 1f - Mathf.Exp(-14f * Time.unscaledDeltaTime);
        foreach (var chair in _chairs.Values)
        {
            if (!chair.Follows || chair.Body == null) continue;
            var at = chair.Body.transform;
            if (now - chair.HeardAt > FollowFor)
            {
                at.SetPositionAndRotation(chair.Position, chair.Turn);
                StopFollowing(chair);
            }
            else at.SetPositionAndRotation(Vector3.Lerp(at.position, chair.Position, step), Quaternion.Slerp(at.rotation, chair.Turn, step));
        }
    }

    public override void Send(float now)
    {
        if (now >= _nextSearch)
        {
            _nextSearch = now + SearchInterval;
            Search();
        }

        var moving = new List<(int, Chair)>();
        foreach (var (key, chair) in _chairs)
        {
            if (chair.Body == null || chair.Follows) continue;
            if (!chair.IsAt(Moved, Turned))
            {
                if (!World.IsNearest(chair.Body.position))
                {
                    BringBack(chair, now);
                    continue;
                }

                (chair.Position, chair.Turn, chair.MovedAt) = (chair.Body.transform.position, chair.Body.transform.rotation, now);
            }

            chair.StrayedAt = now;
            if (now - chair.MovedAt < KeepSending && moving.Count < PerPacket) moving.Add((key, chair));
        }

        if (moving.Count == 0) return;
        Write(moving);
        World.SendLatest(About);
    }

    public override void Welcome(int guest)
    {
        var all = new List<(int, Chair)>();
        foreach (var (key, chair) in _chairs) if (chair.Body != null) all.Add((key, chair));
        for (var from = 0; from < all.Count; from += PerPacket)
        {
            Write(all.GetRange(from, System.Math.Min(PerPacket, all.Count - from)));
            World.SendTo(guest);
        }
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Chairs) return false;
        if (World.IsHost) World.PassOnLatest(from, r, About + from);
        var now = Time.unscaledTime;
        for (var left = r.GetByte(); left > 0; left--)
        {
            var (key, position, turn) = (r.GetInt(), r.GetVector(), r.GetTurn());
            if (!position.IsFinite() || !_chairs.TryGetValue(key, out var chair) || chair.Body == null) continue;
            (chair.Position, chair.Turn, chair.HeardAt, chair.MovedAt) = (position, turn, now, float.NegativeInfinity);
            if (chair.Follows) continue;
            chair.Follows = true;
            chair.WasKinematic = chair.Body.isKinematic;
            chair.Body.isKinematic = true;
        }

        return true;
    }

    // When it moved here but another player is closer
    private static void BringBack(Chair chair, float now)
    {
        if (now - chair.StrayedAt < 1f || chair.IsAt(Astray, 5f)) return;
        chair.StrayedAt = now;
        chair.Body.transform.SetPositionAndRotation(chair.Position, chair.Turn);
        Stop(chair.Body);
    }

    private static void StopFollowing(Chair chair)
    {
        if (!chair.Follows) return;
        chair.Follows = false;
        chair.Body.isKinematic = chair.WasKinematic;
        Stop(chair.Body);
    }

    private static void Stop(Rigidbody body)
    {
        if (body.isKinematic) return;
        body.linearVelocity = Vector3.zero;
        body.angularVelocity = Vector3.zero;
    }

    private void Write(List<(int Key, Chair Chair)> chairs)
    {
        var w = World.Begin(WorldMessage.Chairs);
        w.Put((byte)chairs.Count);
        foreach (var (key, chair) in chairs)
        {
            w.Put(key);
            w.Put(chair.Position);
            w.Put(chair.Turn);
        }
    }

    private void Search()
    {
        foreach (var chair in Object.FindObjectsByType<SpinningChair>(FindObjectsInactive.Include))
        {
            var body = chair.body;
            if (body == null) continue;
            var key = SceneName.ByPath(chair.transform);
            if (_chairs.TryGetValue(key, out var known) && known.Body != null) continue;
            _chairs[key] = new Chair { Body = body, Position = body.transform.position, Turn = body.transform.rotation };
        }
    }
}
