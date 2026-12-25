using System;
using System.Collections.Generic;

namespace PlayroomsCoop;

// Recent updates about something that moves, blended between two of them. See PlaybackClock.
internal sealed class Track<T>
{
    private const int Longest = 40;

    private readonly Func<T, T, float, T> _between;
    private readonly List<(float Time, T Value)> _heard = new();

    public Track(Func<T, T, float, T> between) => _between = between;

    public bool IsEmpty => _heard.Count == 0;
    public T Newest => _heard[^1].Value;

    public void Add(float time, T value)
    {
        if (_heard.Count > 0 && time <= _heard[^1].Time) return; // arrived out of order
        _heard.Add((time, value));
        if (_heard.Count > Longest) _heard.RemoveAt(0);
    }

    public void Clear() => _heard.Clear();

    public T At(float time)
    {
        while (_heard.Count > 1 && _heard[1].Time <= time) _heard.RemoveAt(0);
        var (from, value) = _heard[0];
        if (_heard.Count == 1 || time <= from) return value;
        var (to, next) = _heard[1];
        return _between(value, next, (time - from) / (to - from));
    }
}
