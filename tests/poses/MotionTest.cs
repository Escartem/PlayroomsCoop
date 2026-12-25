using System;
using System.Diagnostics;
using System.Linq;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Jumping, nonsense input, performance and sliding feet
internal static class MotionTest
{
    public static void Run()
    {
        Rest();
        Jump();
        Nonsense();
        Cost();
        foreach (var speed in new[] { 1f, 1.5f, 2f, 2.5f, 3f, 3.5f, 4f, 4.5f, 5f, 6f }) Stride(speed);
    }

    private static void Rest()
    {
        var rig = NewRig();
        float widest = 0f, narrowest = 180f, straightest = 180f;
        for (var frame = 0; frame < 900; frame++)
        {
            rig.Update(Frame, new RigInput());
            if (frame < 60) continue;
            foreach (var side in new[] { "_L", "_R" })
            {
                var upper = rig.Point("Elbow" + side) - rig.Point("Arm" + side);
                var lower = rig.Point("Wrist" + side) - rig.Point("Elbow" + side);
                var away = MathF.Atan2(MathF.Abs(upper.X), -upper.Y) * 180f / MathF.PI;
                (widest, narrowest) = (MathF.Max(widest, away), MathF.Min(narrowest, away));
                straightest = MathF.Min(straightest, MathF.Acos(Vector3.Dot(Vector3.Normalize(upper), Vector3.Normalize(lower))) * 180f / MathF.PI);
            }
        }

        Check($"standing still, the arms hang loosely ({narrowest:F0} to {widest:F0} degrees away from the body, elbows bent by {straightest:F0} or more)",
            narrowest > 12f && widest < 30f && widest - narrowest > 1f && straightest > 10f);
    }

    private static void Jump()
    {
        const int takeOff = 100;
        var saved = new[] { 104, 110, 118, 128, 145, 154, 160 };
        var rig = NewRig();
        var position = Vector3.Zero;
        float rising = 0f, lowestHip = float.MaxValue;
        var isFinite = true;
        for (var frame = 0; frame <= 200; frame++)
        {
            if (frame == takeOff) rising = 4.2f;
            var isInAir = frame >= takeOff && (rising > 0 || position.Y > 0);
            position.Z += 3 * Frame;
            if (isInAir)
            {
                position.Y += rising * Frame;
                rising -= 9.81f * Frame;
                if (position.Y <= 0) (position.Y, rising, isInAir) = (0, 0, false);
            }

            rig.Update(Frame, new RigInput { Position = position, Airborne = isInAir });
            isFinite &= IsFinite(rig);
            if (frame > 150) lowestHip = MathF.Min(lowestHip, rig.HipOffset.Y);
            if (saved.Contains(frame)) Save($"jump_{frame}", rig);
        }

        Check($"landing bends the knees, the hips go down to {lowestHip:F2} m", isFinite && lowestHip < -0.03f);
    }

    private static void Nonsense()
    {
        var random = new Random(1);
        Vector3 Anywhere(float size) => new Vector3(random.NextSingle() - 0.5f, random.NextSingle() - 0.5f, random.NextSingle() - 0.5f) * size;
        var rig = NewRig();
        var input = new RigInput();
        rig.Update(Frame, input);
        var isFinite = true;
        for (var frame = 0; frame < 2000; frame++)
        {
            input.Position += Anywhere(frame % 100 == 0 ? 50f : 0.3f);
            input.LookYaw = random.NextSingle() * 720 - 360;
            input.LookPitch = random.NextSingle() * 400 - 200;
            input.Crouching = random.Next(2) == 0;
            input.Airborne = random.Next(2) == 0;
            input.RightHand = random.Next(2) == 0 ? Anywhere(3f) + 1.5f * Vector3.UnitY : null;
            rig.Update(random.NextSingle() * 0.2f, input);
            isFinite &= IsFinite(rig);
        }

        Check("random teleports, turns and frame times never give NaN", isFinite);
    }

    private static void Cost()
    {
        const int warmUp = 200, frames = 2000;
        var rig = NewRig();
        var input = new RigInput { RightHand = new Vector3(0.2f, 1.1f, 0.3f) };
        for (var i = 0; i < warmUp; i++) rig.Update(Frame, input);
        var watch = Stopwatch.StartNew();
        for (var i = 0; i < frames; i++)
        {
            input.Position.Z += 0.05f;
            rig.Update(Frame, input);
        }

        Console.WriteLine($"     one avatar costs {watch.Elapsed.TotalMilliseconds / frames:F3} ms per frame");
    }

    // The foot on the floor shouldn't slide
    private static void Stride(float speed)
    {
        var rig = NewRig();
        var position = Vector3.Zero;
        var before = new Vector3[2];
        var sum = 0f;
        var frames = 0;
        for (var frame = 0; frame < 600; frame++)
        {
            position.Z += speed * Frame;
            rig.Update(Frame, new RigInput { Position = position });
            var toes = new[] { rig.Point("Toe_L"), rig.Point("Toe_R") };
            var lower = toes[0].Y < toes[1].Y ? 0 : 1;
            if (frame > 120 && toes[lower].Y < 0.06f)
            {
                sum -= (toes[lower].Z - before[lower].Z) / Frame;
                frames++;
            }

            before = toes;
        }

        Console.WriteLine($"     at {speed:F1} m/s, the foot on the floor moves at {sum / Math.Max(1, frames):F2} m/s");
    }
}
