using System;
using System.Linq;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Everyday poses: feet stay on the floor, cloth stays out of the body
internal static class SceneTest
{
    private const float ViewYaw = 30f;
    private const float NearFloor = 0.02f, DeepestToe = 0.03f; // from where the toe is when standing

    private static float ToeRest => Model.Heads[Array.IndexOf(Model.Bones, "Toe_L")].Y; // lower in flat shoes than in heels

    // Heading is in degrees away from the view
    private sealed record Scene(string Name, float Speed, int[] Frames, float Heading = 0f, bool Crouch = false,
        GripKind Held = GripKind.None, bool InUse = false, float Pitch = 0f);

    private static readonly Scene[] Scenes =
    {
        new("idle", 0f, new[] { 120 }),
        new("walk", 1.5f, new[] { 180, 195, 210, 225 }),
        new("mid", 3.2f, new[] { 180, 192, 204, 216 }),
        new("run", 6f, new[] { 180, 188, 196, 204 }),
        new("strafe", 3f, new[] { 180, 195 }, Heading: 90f),
        new("back", 2f, new[] { 180 }, Heading: 180f),
        new("crouch", 0f, new[] { 120 }, Crouch: true),
        new("crouchwalk", 1.5f, new[] { 180, 200 }, Crouch: true),
        new("broom", 0f, new[] { 120 }, Held: GripKind.Broom, Pitch: 20f),
        new("sweep", 1.5f, new[] { 170, 190, 208 }, Held: GripKind.Broom, InUse: true, Pitch: 20f),
        new("vac", 0f, new[] { 120 }, Held: GripKind.HandVacuum, InUse: true),
        new("vacdown", 1.5f, new[] { 190 }, Held: GripKind.HandVacuum, InUse: true, Pitch: 45f),
        new("sweepcrouch", 1.5f, new[] { 190 }, Crouch: true, Held: GripKind.Broom, InUse: true, Pitch: 20f),
        new("vaccrouch", 0f, new[] { 120 }, Crouch: true, Held: GripKind.HandVacuum, InUse: true, Pitch: 20f),
        new("carry", 1.5f, new[] { 190 }, Held: GripKind.BothHands),
    };

    public static void Run()
    {
        foreach (var scene in Scenes) Play(scene);
    }

    private static void Play(Scene scene)
    {
        var rig = NewRig();
        var heading = Rig.Yaw(ViewYaw + scene.Heading);
        var position = new Vector3(3, 1, 5);
        var before = new Quaternion[rig.Local.Length];
        var toeBefore = Vector3.Zero;
        float overlap = 0f, lowest = float.MaxValue, slide = 0f, fastest = 0f;
        var slideFrames = 0;
        var fastestBone = "";
        var isFinite = true;
        for (var frame = 0; frame <= 240; frame++)
        {
            position += Vector3.Transform(Vector3.UnitZ, heading) * scene.Speed * Frame * Math.Min(1, frame / 20f);
            var grip = Grip.For(scene.Held, scene.Pitch, scene.InUse, frame * Frame, new Vector3(0.17f, 0.05f, 0.17f), MathF.Min(0, rig.HipOffset.Y));
            rig.Update(Frame, new RigInput
            {
                Position = position,
                LookYaw = ViewYaw,
                LookPitch = scene.Pitch,
                Crouching = scene.Crouch,
                RightHand = grip.Right,
                LeftHand = grip.Left,
            });
            isFinite &= IsFinite(rig);
            if (frame > 60)
            {
                overlap = MathF.Max(overlap, rig.DeepestClothOverlap);
                var (turn, bone) = FastestTurn(rig, before);
                if (turn > fastest) (fastest, fastestBone) = (turn, bone);
                var toe = rig.Point("Toe_L");
                lowest = MathF.Min(lowest, MathF.Min(toe.Y, rig.Point("Toe_R").Y));
                var toeNow = position + Vector3.Transform(toe, Rig.Yaw(rig.BodyYaw));
                if (toe.Y < ToeRest + NearFloor && toeBefore != Vector3.Zero)
                {
                    slide += Vector3.Dot(toeNow - toeBefore, Vector3.Transform(Vector3.UnitZ, heading)) / Frame;
                    slideFrames++;
                }

                toeBefore = toeNow;
            }

            Array.Copy(rig.Local, before, before.Length);
            if (scene.Frames.Contains(frame)) Save($"{scene.Name}_{frame}", rig, scene.Held, grip);
        }

        var averageSlide = slideFrames > 0 ? slide / slideFrames : 0f;
        Check($"{scene.Name,-11} {rig.Speed:F2} m/s, lowest toe {lowest:F3} m, feet slide {averageSlide:F2} m/s, cloth {overlap * 1000:F0} mm in the body, " +
              $"fastest turn {fastest:F0} deg/frame ({fastestBone})",
            isFinite && overlap < 0.02f && lowest > ToeRest - DeepestToe && fastest < 40f && MathF.Abs(rig.Speed - scene.Speed) < 0.1f);
    }
}
