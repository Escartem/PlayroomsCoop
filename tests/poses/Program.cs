using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace PlayroomsCoop;

// Usage: a model folder, and optionally a folder to save poses in for render.py
internal static class Program
{
    public const float Frame = 1 / 60f;

    private static int _failed;
    private static string _output;

    public static ModelData Model { get; private set; }
    private static Dictionary<string, Clip> Clips { get; set; }
    private static string[] Animated { get; set; }

    private static int Main(string[] args)
    {
        if (args.Length is 0 or > 2)
        {
            Console.WriteLine("Usage: <model folder> [<folder for poses>]");
            return 2;
        }

        Model = ModelData.Load(Path.Combine(args[0], "model.bin"));
        Clips = Clip.Load(Path.Combine(args[0], "anims.bin"), out var animated);
        Animated = animated;
        _output = args.ElementAtOrDefault(1);
        if (_output != null) Directory.CreateDirectory(_output);

        var pictures = TexturePack.Load(Path.Combine(args[0], "textures.bin"));
        Check($"a texture for each part ({pictures.Count})", pictures.Count == Model.Submeshes.Count && pictures.All(x => x.Pixels.Length == x.Width * x.Height * 4));
        Check("textures without holes", pictures.All(x => Enumerable.Range(0, x.Width * x.Height).All(i => x.Pixels[i * 4 + 3] == 255)));
        SceneTest.Run();
        MotionTest.Run();
        ClothTest.Run();
        FaceTest.Run();
        Console.WriteLine(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
        return _failed;
    }

    public static void Check(string what, bool passed)
    {
        Console.WriteLine((passed ? "PASS " : "FAIL ") + what);
        if (!passed) _failed++;
    }

    public static Rig NewRig() => new(Model, Clips, Animated);

    public static bool IsFinite(Rig rig) => rig.Local.All(q => float.IsFinite(q.X + q.Y + q.Z + q.W));

    // The fastest turn of a bone since the last frame, in degrees
    public static (float Degrees, string Bone) FastestTurn(Rig rig, Quaternion[] before, string prefix = "")
    {
        var (fastest, bone) = (0f, "");
        for (var i = 0; i < before.Length; i++)
        {
            if (!Model.Bones[i].StartsWith(prefix)) continue;
            var turn = 2 * MathF.Acos(MathF.Min(1, MathF.Abs(Quaternion.Dot(before[i], rig.Local[i])))) * 57.3f;
            if (turn > fastest) (fastest, bone) = (turn, Model.Bones[i]);
        }

        return (fastest, bone);
    }

    // Writes the held item, its place and all vertices
    public static void Save(string name, Rig rig, GripKind held = GripKind.None, Grip grip = default)
    {
        if (_output == null) return;
        using var writer = new BinaryWriter(File.Create(Path.Combine(_output, name + ".pose")));
        writer.Write((int)held);
        Write(grip.Position);
        Write(new Vector3(grip.Rotation.X, grip.Rotation.Y, grip.Rotation.Z));
        writer.Write(grip.Rotation.W);
        for (var i = 0; i < Model.Positions.Length; i++) Write(Skin(rig, i));

        void Write(Vector3 v)
        {
            writer.Write(v.X);
            writer.Write(v.Y);
            writer.Write(v.Z);
        }
    }

    private static Vector3 Skin(Rig rig, int vertex)
    {
        var position = Vector3.Zero;
        for (var i = vertex * 4; i < vertex * 4 + 4; i++)
        {
            var weight = Model.BoneWeights[i];
            if (weight == 0) continue;
            var bone = Model.BoneIndices[i];
            position += weight * (Vector3.Transform(Model.Positions[vertex] - Model.Heads[bone], rig.Turn(bone)) + rig.Point(bone));
        }

        return position;
    }
}
