using System.Linq;
using UnityEngine;

namespace PlayroomsCoop;

// A player model in the scene, posed by its own Rig
internal sealed class ModelBody
{
    private readonly GameObject _root;
    private readonly Transform[] _bones;
    private readonly Vector3 _hipRest;
    private readonly int _hip;

    public Rig Rig { get; }

    // From the head bone to the highest vertex
    public float HeadHeight { get; }

    public ModelBody(PlayerModel model, Transform parent)
    {
        _root = new GameObject("Model");
        var root = _root.transform;
        root.SetParent(parent, false);
        var data = model.Data;
        Rig = new Rig(data, model.Clips, model.AnimatedBones);
        _bones = new Transform[data.Bones.Length];
        for (var i = 0; i < _bones.Length; i++)
        {
            var from = data.Parents[i];
            var bone = new GameObject(data.Bones[i]).transform;
            bone.SetParent(from < 0 ? root : _bones[from], false);
            bone.localPosition = (from < 0 ? data.Heads[i] : data.Heads[i] - data.Heads[from]).ToUnity();
            _bones[i] = bone;
        }

        _hip = Rig.Bone("Hip");
        _hipRest = _bones[_hip].localPosition;
        HeadHeight = data.Positions.Max(x => x.Y) - data.Heads[Rig.Bone("Head")].Y;

        var skin = new GameObject("Skin");
        skin.transform.SetParent(root, false);
        var renderer = skin.AddComponent<SkinnedMeshRenderer>();
        renderer.sharedMesh = model.Mesh;
        renderer.bones = _bones;
        renderer.rootBone = root;
        renderer.sharedMaterials = model.Materials;
        renderer.localBounds = new Bounds(new Vector3(0f, 0.9f, 0f), new Vector3(3f, 3f, 3f));
    }

    public void Update(float dt, in RigInput input)
    {
        Rig.Update(dt, input);
        for (var i = 0; i < _bones.Length; i++) _bones[i].localRotation = Rig.Local[i].ToUnity();
        _bones[_hip].localPosition = _hipRest + Rig.HipOffset.ToUnity();
    }

    public void Destroy() => Object.Destroy(_root);
}
