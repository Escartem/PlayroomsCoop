using System;
using System.Numerics;

namespace PlayroomsCoop;

internal enum GripKind { None, Broom, HandVacuum, BothHands, RightHand, LeftHand }

// Where a held item is and which hands hold it, relative to the body
internal struct Grip
{
    // Measured on the game's first-person models, from the root along the camera's axes
    private static readonly Vector3 BroomEnd = new(0.39f, 0.233f, -1.297f);
    private static readonly Vector3 BroomTip = new(-0.016f, -0.013f, 0.066f);
    // How the game turns those roots, copies don't have that
    private static readonly Quaternion BroomTurn = Quaternion.Normalize(new Quaternion(-0.637f, -0.092f, -0.11f, 0.758f));
    private static readonly Quaternion VacuumTurn = Quaternion.Normalize(new Quaternion(-0.043f, -0.125f, -0.076f, 0.988f));
    private static readonly Vector3 VacuumHandle = new(-0.03f, 0.03f, 0.04f);

    public Vector3 Position;
    public Quaternion Rotation;
    public Vector3? Right;
    public Vector3? Left;

    // size is half the item's size, lower is how far the hips are below standing height (negative)
    public static Grip For(GripKind kind, float pitch, bool inUse, float time, Vector3 size, float lower)
    {
        var g = new Grip { Rotation = Quaternion.Identity };
        var down = new Vector3(0f, lower, 0f);
        switch (kind)
        {
            case GripKind.Broom:
            {
                var sweep = inUse ? MathF.Sin(time * 5f) : 0f;
                var axis = BroomTip - BroomEnd;
                var end = new Vector3(0.15f - 0.05f * sweep, 1.24f, 0.14f) + down;
                var across = -0.2f + 0.4f * sweep;
                var drop = 0.03f - end.Y; // bristles on the floor
                var way = new Vector3(across, drop, MathF.Sqrt(axis.LengthSquared() - across * across - drop * drop));
                g.Rotation = Frame(way, Vector3.UnitY) * Quaternion.Inverse(Frame(axis, Vector3.UnitY));
                g.Position = end - Vector3.Transform(BroomEnd, g.Rotation);
                g.Rotation *= BroomTurn;
                g.Right = end + way * 0.09f;
                g.Left = end + way * 0.2f;
                break;
            }
            case GripKind.HandVacuum:
            {
                var shake = inUse ? 0.004f * MathF.Sin(time * 60f) : 0f;
                g.Rotation = Rig.Pitch(Math.Clamp(pitch, -60f, 60f));
                g.Right = down + new Vector3(0.12f, 1.24f, 0f) + Vector3.Transform(new Vector3(0.05f, -0.1f + shake, 0.33f), g.Rotation);
                g.Position = g.Right.Value - Vector3.Transform(VacuumHandle, g.Rotation);
                g.Rotation *= VacuumTurn;
                break;
            }
            case GripKind.BothHands:
                g.Position = down + new Vector3(0f, 1f, 0.17f + size.Z);
                var width = Math.Clamp(size.X, 0.06f, 0.24f);
                g.Right = g.Position + new Vector3(width, -0.03f, -0.4f * size.Z);
                g.Left = g.Position + new Vector3(-width, -0.03f, -0.4f * size.Z);
                break;
            case GripKind.RightHand:
            case GripKind.LeftHand:
                var side = kind == GripKind.RightHand ? 1f : -1f;
                g.Position = down + new Vector3(side * (0.14f + 0.5f * size.X), 1.02f, 0.2f + 0.6f * size.Z);
                var hand = down + new Vector3(side * 0.18f, 1.02f - Math.Min(size.Y, 0.1f), 0.26f);
                if (side > 0f) g.Right = hand;
                else g.Left = hand;
                break;
        }

        return g;
    }

    // Where the left hand holds the flashlight
    public static Vector3 Flashlight(float pitch, float lower) =>
        new Vector3(-0.12f, 1.24f + lower, 0f) + Vector3.Transform(new Vector3(-0.05f, -0.08f, 0.34f), Rig.Pitch(Math.Clamp(pitch, -60f, 60f)));

    // Like Unity's LookRotation
    private static Quaternion Frame(Vector3 forward, Vector3 up)
    {
        var z = Vector3.Normalize(forward);
        var x = Vector3.Normalize(Vector3.Cross(up, z));
        var y = Vector3.Cross(z, x);
        return Quaternion.CreateFromRotationMatrix(new Matrix4x4(x.X, x.Y, x.Z, 0, y.X, y.Y, y.Z, 0, z.X, z.Y, z.Z, 0, 0, 0, 0, 1));
    }
}
