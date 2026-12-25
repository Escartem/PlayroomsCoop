using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// What Bones sent
internal sealed class BonePose
{
    public Quaternion[] Turns;
    public (int Bone, Vector3 At)[] Moved;
}

// Bones of figures that scripts bend, where the animation isn't enough.
// The order is the same in every game.
internal sealed class Bones
{
    private const int Most = 160, MostMoving = 24;
    private const float Tolerance = 0.002f;

    private readonly List<Transform> _bones = new();
    private readonly List<Vector3> _first = new();
    private readonly List<int> _moving = new(); // also change position, usually just the hips
    private readonly float _scale;

    public Bones(Transform body)
    {
        _scale = body.localScale.x;
        var known = new HashSet<IntPtr> { body.Pointer };
        foreach (var skin in body.GetComponentsInChildren<SkinnedMeshRenderer>(true))
            foreach (var bone in skin.bones)
                for (var at = bone; at != null && _bones.Count < Most && at.IsChildOf(body) && known.Add(at.Pointer); at = at.parent)
                {
                    _bones.Add(at);
                    _first.Add(at.localPosition);
                }
    }

    // In bytes
    public int Size
    {
        get
        {
            for (var i = 0; i < _bones.Count && _moving.Count < MostMoving; i++)
                if (!_moving.Contains(i) && _bones[i] != null && (_bones[i].localPosition - _first[i]).sqrMagnitude > Tolerance * Tolerance) _moving.Add(i);
            return 2 + _bones.Count * 4 + _moving.Count * 7;
        }
    }

    // Compared to its first size
    public float Scale(Transform body) => _scale > 0f ? body.localScale.x / _scale : 1f;

    // Takes as many bytes as Size said last
    public void Write(NetDataWriter w)
    {
        w.Put((byte)_bones.Count);
        foreach (var bone in _bones) w.Put(SmallTurn.Pack(bone == null ? System.Numerics.Quaternion.Identity : bone.localRotation.ToNumerics()));
        w.Put((byte)_moving.Count);
        foreach (var i in _moving)
        {
            var at = _bones[i] == null ? _first[i] : _bones[i].localPosition;
            w.Put((byte)i);
            w.PutHalf(at.x);
            w.PutHalf(at.y);
            w.PutHalf(at.z);
        }
    }

    public static BonePose Read(NetDataReader r)
    {
        var pose = new BonePose { Turns = new Quaternion[r.GetByte()] };
        for (var i = 0; i < pose.Turns.Length; i++) pose.Turns[i] = SmallTurn.Unpack(r.GetUInt()).ToUnity();
        pose.Moved = new (int, Vector3)[r.GetByte()];
        for (var i = 0; i < pose.Moved.Length; i++) pose.Moved[i] = (r.GetByte(), new Vector3(r.GetHalf(), r.GetHalf(), r.GetHalf()));
        return pose;
    }

    // step 1 goes all the way
    public void Apply(BonePose pose, float step)
    {
        if (pose.Turns.Length != _bones.Count) return; // another version of the figure
        for (var i = 0; i < _bones.Count; i++)
            if (_bones[i] != null) _bones[i].localRotation = Quaternion.Slerp(_bones[i].localRotation, pose.Turns[i], step);
        foreach (var (bone, at) in pose.Moved)
            if (bone < _bones.Count && _bones[bone] != null && at.IsFinite()) _bones[bone].localPosition = Vector3.Lerp(_bones[bone].localPosition, at, step);
    }
}
