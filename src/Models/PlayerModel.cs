using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.IO;
using System.Linq;
using System.Runtime.InteropServices;
using UnityEngine;

namespace PlayroomsCoop;

// A model from the models folder, loaded once for all avatars
internal sealed class PlayerModel
{
    public readonly ModelData Data;
    public readonly Dictionary<string, Clip> Clips;
    public readonly string[] AnimatedBones;
    public readonly Mesh Mesh;
    public readonly Material[] Materials;

    private static readonly string Folder = Path.Combine(Path.GetDirectoryName(typeof(PlayerModel).Assembly.Location), "models");
    private static readonly Dictionary<string, PlayerModel> Loaded = new();
    private static readonly Dictionary<string, float> Faces = new();

    public static readonly string[] Names = FindNames();

    public static string After(string name) => Names.Length == 0 ? name : Names[(Array.IndexOf(Names, name) + 1) % Names.Length];

    // Falls back to another model. Null means a capsule.
    public static PlayerModel Get(string name)
    {
        if (string.IsNullOrEmpty(name)) return null;
        if (Loaded.TryGetValue(name, out var model)) return model;
        var known = Find(name);
        if (known == null) Plugin.Logger.LogWarning($"[model] there's no {name} here");
        if (known != name) return Loaded[name] = Get(known ?? Names.FirstOrDefault());
        var watch = Stopwatch.StartNew();
        try
        {
            model = new PlayerModel(Path.Combine(Folder, name));
            Plugin.Logger.LogInfo($"[model] {name}: {model.Data.Bones.Length} bones, {model.Mesh.vertexCount} vertices, {model.Materials.Length} materials, {model.Clips.Count} animations, loaded in {watch.ElapsedMilliseconds} ms");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[model] can't load {name}, using capsules: {e}");
        }

        return Loaded[name] = model;
    }

    // When standing. Doesn't load the whole model.
    public static float FaceHeight(string name)
    {
        if (Faces.TryGetValue(name, out var height)) return height;
        height = 1.6f; // a capsule's
        try
        {
            var known = Find(name) ?? Names.FirstOrDefault();
            if (known != null) height = ModelData.LoadBones(Path.Combine(Folder, known, "model.bin")).FaceHeight;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"[model] can't find the face of {name}: {e.Message}");
        }

        return Faces[name] = height;
    }

    // Names come from other players, so only known ones are used as a path
    private static string Find(string name) => Array.Find(Names, x => x.Equals(name, StringComparison.OrdinalIgnoreCase));

    private static string[] FindNames()
    {
        try
        {
            return Directory.GetDirectories(Folder).Where(x => File.Exists(Path.Combine(x, "model.bin"))).Select(Path.GetFileName).OrderBy(x => x).ToArray();
        }
        catch (IOException)
        {
            return Array.Empty<string>();
        }
    }

    private PlayerModel(string folder)
    {
        Data = ModelData.Load(Path.Combine(folder, "model.bin"));
        Clips = Clip.Load(Path.Combine(folder, "anims.bin"), out AnimatedBones);

        var bindposes = new Matrix4x4[Data.Bones.Length];
        for (var i = 0; i < bindposes.Length; i++)
        {
            var m = Matrix4x4.identity; // bones have no rest rotation
            (m.m03, m.m13, m.m23) = (-Data.Heads[i].X, -Data.Heads[i].Y, -Data.Heads[i].Z);
            bindposes[i] = m;
        }

        var count = Data.Positions.Length;
        var positions = new Vector3[count];
        var normals = new Vector3[count];
        var uvs = new Vector2[count];
        var weights = new BoneWeight[count];
        for (var i = 0; i < count; i++)
        {
            positions[i] = Data.Positions[i].ToUnity();
            normals[i] = Data.Normals[i].ToUnity();
            uvs[i] = new Vector2(Data.Uvs[i].X, Data.Uvs[i].Y);
            var w = new BoneWeight();
            var k = i * 4;
            (w.boneIndex0, w.boneIndex1, w.boneIndex2, w.boneIndex3) = (Data.BoneIndices[k], Data.BoneIndices[k + 1], Data.BoneIndices[k + 2], Data.BoneIndices[k + 3]);
            (w.weight0, w.weight1, w.weight2, w.weight3) = (Data.BoneWeights[k], Data.BoneWeights[k + 1], Data.BoneWeights[k + 2], Data.BoneWeights[k + 3]);
            weights[i] = w;
        }

        Mesh = new Mesh { name = "CoopPlayer", hideFlags = HideFlags.HideAndDontSave };
        Mesh.vertices = positions;
        Mesh.normals = normals;
        Mesh.uv = uvs;
        Mesh.boneWeights = weights;
        Mesh.bindposes = bindposes;
        Mesh.subMeshCount = Data.Submeshes.Count;
        Materials = new Material[Data.Submeshes.Count];
        var pictures = TexturePack.Load(Path.Combine(folder, "textures.bin"));
        if (pictures.Count != Materials.Length) throw new InvalidDataException($"{pictures.Count} textures for {Materials.Length} parts");
        for (var s = 0; s < Materials.Length; s++)
        {
            Mesh.SetTriangles(Data.Submeshes[s].Triangles, s);
            Materials[s] = Look.NewMaterial(Color.white, NewTexture(pictures[s]));
        }

        Mesh.RecalculateBounds();
    }

    private static Texture2D NewTexture(TexturePack.Picture picture)
    {
        var texture = new Texture2D(picture.Width, picture.Height, TextureFormat.RGBA32, true) { hideFlags = HideFlags.HideAndDontSave };
        texture.SetPixels32(MemoryMarshal.Cast<byte, Color32>(picture.Pixels).ToArray());
        texture.Apply(true, true);
        return texture;
    }
}
