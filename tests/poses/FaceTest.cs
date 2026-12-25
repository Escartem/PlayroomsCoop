using System;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// A flashlight aimed at the model's face has to blind
internal static class FaceTest
{
    // The game's values
    private const float Angle = 55f, Range = 8f, Standing = 1.6f, Crouching = 1f;

    public static void Run()
    {
        foreach (var low in new[] { false, true })
        {
            var rig = NewRig();
            for (var i = 0; i < 120; i++) rig.Update(Frame, new RigInput { Crouching = low });
            var seen = rig.Point("Head").Y + ModelData.NeckToFace;
            var told = Model.FaceHeight - (low ? Rig.CrouchDepth : 0f);
            Check($"the face is at {seen:0.00} m{(low ? " when crouching" : "")}, and {told:0.00} m without the animation", MathF.Abs(seen - told) < 0.06f);

            float worst = 1f, beside = 0f;
            foreach (var aimer in new[] { Standing, Crouching })
                for (var distance = 1f; distance <= 0.35f * Range; distance += 0.2f)
                {
                    var from = new Vector3(0f, aimer, -distance);
                    var eye = new Vector3(0f, low ? Crouching : Standing, 0f);
                    var face = new Vector3(0f, told, 0f);
                    float At(Vector3 spot) => Glare.Amount(from, Vector3.Normalize(spot - from), Angle, Range, eye, face, Vector3.Normalize(from - eye));
                    worst = MathF.Min(worst, At(new Vector3(0f, seen, 0f)));
                    beside = MathF.Max(beside, At(new Vector3(distance, seen, 0f)));
                }

            Check($"aiming at it blinds ({worst:0.00} or more), and aiming beside it doesn't ({beside:0.00})", worst > 0.95f && beside < 0.05f);
        }
    }
}
