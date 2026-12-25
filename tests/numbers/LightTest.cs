using System;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Who a flashlight blinds, and rotations packed into four bytes
internal static class LightTest
{
    public static void Run()
    {
        var ahead = Vector3.UnitZ;
        float Seen(Vector3 eye, Vector3 view, float range = 20f) => Glare.Amount(Vector3.Zero, ahead, 60f, range, eye, view);
        Check("a flashlight in the face blinds", Seen(new(0f, 0f, 3f), -ahead) > 0.95f);
        Check("but not from behind, or when looking away", Seen(new(0f, 0f, 3f), ahead) == 0f && Seen(new(0f, 0f, 3f), Vector3.UnitX) == 0f);
        Check("nor beside the beam, behind the lamp or out of reach", Seen(new(3f, 0f, 3f), Vector3.Normalize(new(-1f, 0f, -1f))) == 0f && Seen(new(0f, 0f, -3f), ahead) == 0f && Seen(new(0f, 0f, 21f), -ahead) == 0f);
        var (near, far) = (Seen(new(0f, 0f, 9f), -ahead), Seen(new(0f, 0f, 15f), -ahead));
        Check($"less from further away ({near:0.00}, {far:0.00})", near > far && far > 0f);
        Check("never more than 1 and never NaN", Glare.Amount(Vector3.Zero, ahead, 0f, 0f, Vector3.Zero, ahead) == 0f && Seen(new(0f, 0f, 0.1f), -ahead) <= 1f);

        var random = new Random(3);
        var worst = 0f;
        for (var i = 0; i < 100000; i++)
        {
            float Part() => random.NextSingle() * 2f - 1f;
            var turn = Quaternion.Normalize(new Quaternion(Part(), Part(), Part(), Part()));
            var back = SmallTurn.Unpack(SmallTurn.Pack(turn));
            worst = MathF.Max(worst, 2f * MathF.Acos(MathF.Min(1f, MathF.Abs(Quaternion.Dot(turn, back)))) * 180f / MathF.PI);
        }

        Check($"a rotation in four bytes is right to {worst:0.00} degrees", worst < 0.3f);
        Check("a broken one becomes no rotation", MathF.Abs(SmallTurn.Unpack(SmallTurn.Pack(new Quaternion(float.NaN, 0f, 0f, 0f))).W) > 0.999f);
    }
}
