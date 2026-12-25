using System;
using System.Numerics;

namespace PlayroomsCoop;

// A rotation in four bytes (smallest three), accurate to about 0.1 degrees
internal static class SmallTurn
{
    private const float Reach = 0.70710678f; // max of the smaller parts
    private const int Steps = 1023;

    public static uint Pack(Quaternion q)
    {
        Span<float> parts = stackalloc float[] { q.X, q.Y, q.Z, q.W };
        var largest = 0;
        for (var i = 1; i < 4; i++) if (MathF.Abs(parts[i]) > MathF.Abs(parts[largest])) largest = i;
        var length = q.Length();
        if (!(length > 0.0001f) || !float.IsFinite(length)) return Pack(Quaternion.Identity);
        var sign = (parts[largest] < 0f ? -1f : 1f) / length;
        var packed = (uint)largest;
        for (var i = 0; i < 4; i++)
        {
            if (i == largest) continue;
            var step = (int)MathF.Round((parts[i] * sign / Reach + 1f) * 0.5f * Steps);
            packed = (packed << 10) | (uint)Math.Clamp(step, 0, Steps);
        }

        return packed;
    }

    public static Quaternion Unpack(uint packed)
    {
        Span<float> parts = stackalloc float[4];
        var largest = (int)(packed >> 30);
        var rest = 1f;
        for (var i = 3; i >= 0; i--)
        {
            if (i == largest) continue;
            parts[i] = ((packed & Steps) / (float)Steps * 2f - 1f) * Reach;
            rest -= parts[i] * parts[i];
            packed >>= 10;
        }

        parts[largest] = MathF.Sqrt(MathF.Max(rest, 0f));
        return Quaternion.Normalize(new Quaternion(parts[0], parts[1], parts[2], parts[3]));
    }
}
