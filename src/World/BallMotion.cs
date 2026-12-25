using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;

namespace PlayroomsCoop;

// A room and a spot in it, or room 0 and a loose ball's number
internal readonly record struct BallKey(int Room, int Index);

// A ball that can be pushed. The game where it's pushed leads and the others follow.
// If two push it at once, the closer player wins.
internal sealed class BallMotion
{
    public enum News { None, Moved, Rested }

    private const float Nudge = 0.03f; // balls move this much by themselves
    private const float Disturbed = 0.1f; // after a correction, or both games keep correcting each other
    private const float DisturbedFor = 2f;
    private const float Rolling = 0.01f;
    private const float RestAfter = 0.4f;
    private const float Lead = 0.15f; // guess ahead when messages are late
    private const float Pull = 10f;
    private const float MaxSpeed = 15f;
    private const float Tie = 0.3f; // the players' positions are a moment old

    private float _movedAt = float.NegativeInfinity, _heardAt = float.NegativeInfinity;
    private Vector3 _speed;

    public BallMotion(Vector3 at) => Shared = at;

    // Where the ball is for everyone
    public Vector3 Shared { get; private set; }

    // This game moves it
    public bool Leads { get; private set; }

    // Another game moves it
    public bool Follows { get; private set; }

    public static bool IsCloser(float mine, float theirs, bool winsTie) => MathF.Abs(mine - theirs) > Tie ? mine < theirs : winsTie;

    // Returns what to tell the others
    public News Look(Vector3 at, float now)
    {
        if (Follows) return News.None;
        if (Vector3.Distance(at, Shared) > (Leads ? Rolling : now - _heardAt < DisturbedFor ? Disturbed : Nudge))
        {
            (Shared, _movedAt, Leads) = (at, now, true);
            return News.Moved;
        }

        if (!Leads || now - _movedAt < RestAfter) return News.None;
        (Shared, Leads) = (at, false);
        return News.Rested;
    }

    // Same for a ball that fell asleep
    public News Sleep(Vector3 at, float now)
    {
        if (Look(at, now) == News.None && !Leads) return News.None;
        (Shared, Leads) = (at, false);
        return News.Rested;
    }

    // It moved in another game. Returns false if this game's position wins.
    public bool Hear(Vector3 at, float now, bool isCloser)
    {
        if (Leads && isCloser) return false;
        var passed = now - _heardAt;
        _speed = Follows && passed is > 0.02f and < 0.4f ? Limit((at - Shared) / passed) : Vector3.Zero;
        (Shared, _heardAt, Follows, Leads) = (at, now, true, false);
        return true;
    }

    // It stopped in another game. Returns false if this game's position wins.
    public bool Rest(Vector3 at, float now, bool isCloser)
    {
        if (Leads && isCloser) return false;
        (Shared, _heardAt, Follows, Leads) = (at, now, false, false);
        return true;
    }

    // The other game stopped sending
    public bool IsLost(float now) => Follows && now - _heardAt > RestAfter;

    // The speed that gets a following ball back to its place
    public Vector3 Steer(Vector3 at, float now) => Limit(_speed + (Shared + _speed * MathF.Min(now - _heardAt, Lead) - at) * Pull);

    private static Vector3 Limit(Vector3 speed)
    {
        var length = speed.Length();
        return length <= MaxSpeed ? speed : float.IsFinite(length) ? speed * (MaxSpeed / length) : Vector3.Zero;
    }
}

// Balls that several games pushed at once. The host tells everyone where they ended up.
internal sealed class DisputedBalls
{
    private const float Window = 3f;
    private const float Wait = 1f;

    private readonly Dictionary<BallKey, (int By, float At)> _last = new();
    private readonly Dictionary<BallKey, float> _due = new();
    private float _nextCleaning;

    public void Note(BallKey ball, int by, float now)
    {
        if (_last.TryGetValue(ball, out var last) && last.By != by && now - last.At < Window || _due.ContainsKey(ball)) _due[ball] = now + Wait;
        _last[ball] = (by, now);
    }

    // Those nobody moved for a moment
    public List<BallKey> Take(float now)
    {
        var due = _due.Where(x => now >= x.Value).Select(x => x.Key).ToList();
        foreach (var ball in due)
        {
            _due.Remove(ball);
            _last.Remove(ball);
        }

        if (now < _nextCleaning) return due;
        _nextCleaning = now + Window;
        foreach (var ball in _last.Where(x => now - x.Value.At > Window).Select(x => x.Key).ToList()) _last.Remove(ball);
        return due;
    }

    public void Clear()
    {
        _last.Clear();
        _due.Clear();
    }
}
