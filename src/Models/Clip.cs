using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using System.Numerics;

namespace PlayroomsCoop;

// One animation: hip offsets and bone rotations per frame
internal sealed class Clip
{
    public float Rate;
    public bool Loop;
    public float Stride; // metres per loop
    public Vector3[] Hips;
    public Quaternion[][] Turns;

    // Reads anims.bin (tools/convert_anims.py)
    public static Dictionary<string, Clip> Load(string path, out string[] bones)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (new string(r.ReadChars(4)) != "PCA1") throw new InvalidDataException($"{path} has no animations");
        bones = new string[r.ReadInt32()];
        for (var i = 0; i < bones.Length; i++) bones[i] = r.ReadString();
        var clips = new Dictionary<string, Clip>();
        for (var c = r.ReadInt32(); c > 0; c--)
        {
            var name = r.ReadString();
            var clip = new Clip { Rate = r.ReadSingle(), Loop = r.ReadBoolean(), Stride = r.ReadSingle() };
            var frames = r.ReadInt32();
            clip.Hips = new Vector3[frames];
            clip.Turns = new Quaternion[frames][];
            for (var f = 0; f < frames; f++)
            {
                clip.Hips[f] = ModelData.ReadVector3(r);
                clip.Turns[f] = new Quaternion[bones.Length];
                for (var b = 0; b < bones.Length; b++)
                    clip.Turns[f][b] = new Quaternion(r.ReadSingle(), r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
            }

            clips[name] = clip;
        }

        var missing = new[] { "idle", "walk", "run", "jump", "fall" }.Where(n => !clips.ContainsKey(n)).ToArray();
        if (missing.Length > 0) throw new InvalidDataException($"{path} lacks {string.Join(", ", missing)}");
        return clips;
    }

    public float Length => Hips.Length / Rate;

    // Samples at a time in seconds
    public void Sample(float time, Quaternion[] turns, out Vector3 hip)
    {
        var n = Hips.Length;
        var frame = time * Rate;
        frame = Loop ? frame - MathF.Floor(frame / n) * n : Math.Clamp(frame, 0f, n - 1);
        var a = Math.Min((int)frame, n - 1);
        var b = Loop ? (a + 1) % n : Math.Min(a + 1, n - 1);
        var t = frame - a;
        hip = Vector3.Lerp(Hips[a], Hips[b], t);
        for (var i = 0; i < turns.Length; i++) turns[i] = Quaternion.Lerp(Turns[a][i], Turns[b][i], t);
    }
}
