using System;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Moves 20 seconds each way and looks for jumping cloth
internal static class ClothTest
{
    private const float Fast = 25f, TooFast = 40f; // degrees per frame
    private const int Allowed = 5; // frames

    public static void Run()
    {
        Play("walk", 1.5f, 0f, false);
        Play("run", 6f, 0f, false);
        Play("strafe", 3f, 90f, false);
        Play("back", 2f, 180f, false);
        Play("backrun", 4f, 180f, false);
        Play("crouchwalk", 1.5f, 0f, true);
        Play("crouchfast", 3f, 0f, true);
        Play("crouchback", 1.5f, 180f, true);
        Play("crouchside", 1.5f, 90f, true);
    }

    private static void Play(string name, float speed, float heading, bool crouch)
    {
        const float viewYaw = 30f;
        var rig = NewRig();
        var position = Vector3.Zero;
        var before = new Quaternion[rig.Local.Length];
        int fast = 0, tooFast = 0;
        float fastest = 0f, overlap = 0f;
        var fastestBone = "";
        for (var frame = 0; frame < 1200; frame++)
        {
            position += Vector3.Transform(Vector3.UnitZ, Rig.Yaw(viewYaw + heading)) * speed * Frame * Math.Min(1, frame / 20f);
            rig.Update(Frame, new RigInput { Position = position, LookYaw = viewYaw, Crouching = crouch });
            if (frame > 60)
            {
                overlap = MathF.Max(overlap, rig.DeepestClothOverlap);
                var (turn, bone) = FastestTurn(rig, before, "Sp_");
                if (turn > Fast) fast++;
                if (turn > TooFast) tooFast++;
                if (turn > fastest) (fastest, fastestBone) = (turn, bone);
            }

            Array.Copy(rig.Local, before, before.Length);
        }

        Check($"cloth, {name,-10} fastest turn {fastest,3:F0} deg/frame ({fastestBone}), {fast} frames over {Fast}, {tooFast} over {TooFast}, " +
              $"{overlap * 1000:F0} mm in the body", tooFast <= Allowed);
    }
}
