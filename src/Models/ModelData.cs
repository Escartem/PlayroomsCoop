using System.Collections.Generic;
using System.IO;
using System.Numerics;

namespace PlayroomsCoop;

// Contents of model.bin, see tools/convert_model.py. No Unity here, the tests use it.
internal sealed class ModelData
{
    public string[] Bones;
    public int[] Parents;
    public Vector3[] Heads;
    public Vector3[] Positions;
    public Vector3[] Normals;
    public Vector2[] Uvs;
    public int[] BoneIndices; // four per vertex
    public float[] BoneWeights;
    public readonly List<(string Texture, int[] Triangles)> Submeshes = new();

    public static ModelData Load(string path)
    {
        using var r = new BinaryReader(File.OpenRead(path));
        if (new string(r.ReadChars(4)) != "PCM1") throw new InvalidDataException($"{path} is not a model");
        var bones = r.ReadInt32();
        var m = new ModelData { Bones = new string[bones], Parents = new int[bones], Heads = new Vector3[bones] };
        for (var i = 0; i < bones; i++)
        {
            m.Bones[i] = r.ReadString();
            m.Parents[i] = r.ReadInt32();
            m.Heads[i] = ReadVector3(r);
        }

        var count = r.ReadInt32();
        m.Positions = new Vector3[count];
        m.Normals = new Vector3[count];
        m.Uvs = new Vector2[count];
        m.BoneIndices = new int[count * 4];
        m.BoneWeights = new float[count * 4];
        for (var i = 0; i < count; i++)
        {
            m.Positions[i] = ReadVector3(r);
            m.Normals[i] = ReadVector3(r);
            m.Uvs[i] = new Vector2(r.ReadSingle(), r.ReadSingle());
            for (var k = 0; k < 4; k++) m.BoneIndices[i * 4 + k] = r.ReadInt32();
            for (var k = 0; k < 4; k++) m.BoneWeights[i * 4 + k] = r.ReadSingle();
        }

        for (var s = r.ReadInt32(); s > 0; s--)
        {
            var texture = r.ReadString();
            var triangles = new int[r.ReadInt32()];
            for (var i = 0; i < triangles.Length; i++) triangles[i] = r.ReadInt32();
            m.Submeshes.Add((texture, triangles));
        }

        return m;
    }

    internal static Vector3 ReadVector3(BinaryReader r) => new(r.ReadSingle(), r.ReadSingle(), r.ReadSingle());
}
