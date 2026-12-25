using System;

namespace PlayroomsCoop;

// Picks how far in the past to show another player. The delay grows when updates are late.
internal sealed class PlaybackClock
{
    private const float MinDelay = 0.12f; // a bit more than two updates
    private const float MaxDelay = 0.6f;
    private const float Margin = 0.07f;
    private const float ChangeRate = 0.1f; // per second, too little to notice
    private const float Forget = 0.03f;
    private const float UsualGap = 0.05f, LongestGap = 1f; // longer means nothing was sent

    private float _offset; // the sender's clock minus this one
    private float _late; // compared to the fastest update
    private float _shift; // from this clock to the moment shown
    private float _heard = float.NaN, _sent;
    private float _shown = float.NaN;

    // Returns true if the sender's clock jumped, which makes older updates useless
    public bool Hear(float sent, float now)
    {
        var offset = sent - now;
        var restarted = float.IsNaN(_heard) || Math.Abs(offset - _offset) > 5f;
        if (restarted) (_offset, _late, _shift) = (offset, 0f, offset - MinDelay);
        else
        {
            var passed = Math.Max(0f, now - _heard);
            _offset = Math.Max(offset, _offset - 0.02f * passed); // the fastest delivery is the most accurate
            var gap = sent - _sent;
            var wait = gap is > UsualGap and < LongestGap ? gap - UsualGap : 0f;
            _late = Math.Min(MaxDelay, Math.Max(_offset - offset + wait, _late - Forget * passed));
        }

        (_heard, _sent) = (now, sent);
        return restarted;
    }

    // On the sender's clock
    public float Show(float now)
    {
        var passed = float.IsNaN(_shown) ? 0f : Math.Max(0f, now - _shown);
        _shown = now;
        var wanted = _offset - Math.Clamp(_late + Margin, MinDelay, MaxDelay);
        _shift += Math.Clamp(wanted - _shift, -ChangeRate * passed, ChangeRate * passed);
        return now + _shift;
    }
}
