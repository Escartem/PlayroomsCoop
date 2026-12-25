using System;
using System.Numerics;

namespace PlayroomsCoop;

// How much a flashlight blinds someone. No Unity here, the tests use it.
internal static class Glare
{
    private const int Spots = 5; // checked between eye and face

    // Others aim at the model's face, not at the camera. Hitting either, or in between, blinds.
    public static float Amount(Vector3 light, Vector3 beam, float angle, float range, Vector3 eye, Vector3 face, Vector3 view)
    {
        var most = 0f;
        for (var i = 0; i < Spots; i++) most = MathF.Max(most, Amount(light, beam, angle, range, Vector3.Lerp(eye, face, i / (Spots - 1f)), view));
        return most;
    }

    // From 0 to 1. The angle is the whole cone, in degrees.
    public static float Amount(Vector3 light, Vector3 beam, float angle, float range, Vector3 eye, Vector3 view)
    {
        var way = eye - light;
        var distance = way.Length();
        if (!(distance > 0.05f) || !(range > 0f) || distance >= range) return 0f;
        way /= distance;
        var inBeam = Fade(Degrees(beam, way), 0.35f * angle / 2f, 0.9f * angle / 2f);
        var inView = Fade(Degrees(view, -way), 30f, 75f);
        return inBeam * inView * Fade(distance, 0.35f * range, range);
    }

    private static float Degrees(Vector3 a, Vector3 b) =>
        MathF.Acos(Math.Clamp(Vector3.Dot(Vector3.Normalize(a), Vector3.Normalize(b)), -1f, 1f)) * 180f / MathF.PI;

    // 1 below full, 0 above none
    private static float Fade(float value, float full, float none)
    {
        var left = Math.Clamp((none - value) / (none - full), 0f, 1f);
        return left * left * (3f - 2f * left);
    }
}
