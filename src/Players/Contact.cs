using System;
using System.Numerics;

namespace PlayroomsCoop;

// Players bump into each other. Each game only moves its own player.
// They get slower towards others, and are pushed away when someone walks into them.
internal static class Contact
{
    private const float Reach = 0.9f; // distance where two players touch
    private const float Softness = 0.5f; // how much closer they can get
    private const float PushSpeed = 4f;
    private const float Friction = 0.8f; // or pushed players slip away sideways
    private const float Height = 1.5f;
    private const float Walking = 0.5f;

    private static readonly Random Random = new();

    // The speed this player can keep next to the other one
    public static Vector3 Limit(Vector3 speed, Vector3 mine, Ahead other)
    {
        var at = other.Position;
        var away = new Vector2(mine.X - at.X, mine.Z - at.Z);
        var distance = away.Length();
        if (!(distance < Reach) || MathF.Abs(mine.Y - at.Y) > Height) return speed;
        if (distance > 0.01f) away /= distance;
        else (away.X, away.Y) = MathF.SinCos(Random.NextSingle() * MathF.Tau); // everyone starts at the same spot

        var closeness = MathF.Min((Reach - distance) / Softness, 1f);
        var flat = new Vector2(speed.X, speed.Z);
        var leaving = Vector2.Dot(flat, away);
        if (leaving < 0f)
        {
            var sideways = flat - away * leaving;
            flat = sideways * (1f - closeness * Friction) + away * leaving * (1f - closeness);
        }
        else
        {
            var push = new Vector2(other.Speed.X, other.Speed.Z);
            if (push.Length() > Walking && Vector2.Dot(push, away) > 0f)
            {
                away = Vector2.Normalize(away + 2f * Vector2.Normalize(push)); // mostly the way they walk
                leaving = Vector2.Dot(flat, away);
            }

            flat += away * MathF.Max(0f, closeness * PushSpeed - leaving);
        }

        return new Vector3(flat.X, speed.Y, flat.Y);
    }
}

// Guesses where a player is now, because what's shown is a moment old
internal sealed class Ahead
{
    private const float Lag = 0.15f;
    private const float Smoothing = 0.05f;
    private const float Teleport = 1f;

    private Vector3 _shown = new(float.PositiveInfinity);

    public Vector3 Speed { get; private set; }
    public Vector3 Position => _shown + Speed * Lag;

    public void Show(Vector3 at, float seconds)
    {
        if (seconds <= 0f) return;
        var moved = at - _shown;
        _shown = at;
        Speed = moved.Length() < Teleport ? Vector3.Lerp(Speed, moved / seconds, MathF.Min(seconds / Smoothing, 1f)) : Vector3.Zero;
    }
}
