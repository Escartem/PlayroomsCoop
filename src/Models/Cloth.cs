using System;
using System.Collections.Generic;
using System.Numerics;

namespace PlayroomsCoop;

// Hair and coats. The end of each bone is a weight on a spring, kept out of the body.
internal sealed class Cloth
{
    private const float LongestStep = 1f / 90f;
    private const float Inertia = 0.5f; // share of the player's acceleration
    private const float FullLength = 0.15f; // shorter bones feel less
    private const int Legs = 5; // capsules

    private readonly struct Feel
    {
        public readonly float Spring, Damping, Air, Gravity, MaxAngle, Fastest;

        // Without a limit (degrees per second), long chains jump across a leg
        public Feel(float spring, float damping, float air, float gravity, float maxAngle, float fastest = float.PositiveInfinity) =>
            (Spring, Damping, Air, Gravity, MaxAngle, Fastest) = (spring, damping, air, gravity, maxAngle * MathF.PI / 180f, fastest * MathF.PI / 180f);
    }

    private enum Against { Nothing, Legs, Back }

    private sealed class Joint
    {
        public int Bone;
        public Vector3 Tail; // at rest, from the bone's start
        public Feel Feel;
        public Against Against;
        public bool Behind;
        public Vector3 Now, Speed; // of the end, relative to the bone's start
        public Vector3 Rest, Start, StartSpeed; // last step
    }

    private struct Capsule
    {
        public Vector3 A, B;
        public float Radius;
    }

    private static readonly (string Prefix, Feel Feel, Against Against)[] Kinds =
    {
        ("Sp_Hi_CSkirt", new Feel(80f, 12f, 2f, 2.5f, 65f), Against.Legs),
        ("Sp_Hi_CoatTop", new Feel(260f, 22f, 2f, 2.5f, 50f, 1000f), Against.Legs),
        ("Sp_Hi_CoatFront", new Feel(80f, 12f, 2f, 2.5f, 65f, 1800f), Against.Legs),
        ("Sp_Hi_Coat", new Feel(80f, 12f, 2f, 2.5f, 65f, 1000f), Against.Legs),
        ("Sp_Hi_Tail", new Feel(60f, 10f, 2f, 2f, 45f), Against.Legs),
        ("Sp_He_Long", new Feel(90f, 12f, 2f, 5f, 40f), Against.Back),
        ("Sp_El_Sleeve", new Feel(170f, 17f, 2f, 5f, 35f), Against.Nothing),
        ("Sp_He_Hair", new Feel(260f, 17f, 4f, 2f, 28f), Against.Nothing),
        ("Sp_He_Ear", new Feel(700f, 30f, 4f, 0f, 20f), Against.Nothing),
        ("Sp_He_Acc", new Feel(200f, 14f, 2f, 3f, 35f), Against.Nothing),
        ("Sp_Ch_Tie", new Feel(220f, 16f, 2f, 3f, 30f), Against.Nothing),
        ("Sp_Ch_Collor", new Feel(400f, 24f, 2f, 0f, 15f), Against.Nothing),
        ("Sp_Th_Acc", new Feel(200f, 16f, 1f, 3f, 30f), Against.Nothing),
    };

    private readonly ModelData _model;
    private readonly Vector3[] _offsets;
    private readonly List<Joint> _joints = new();
    private readonly (int A, int B, float Radius)[] _body;
    private readonly Capsule[] _capsules; // legs first, then the back
    private readonly Quaternion[] _turns;
    private readonly Vector3[] _starts;
    private readonly Quaternion[] _oldTurns, _newTurns; // of the body, spread over the steps
    private readonly Vector3[] _oldStarts, _newStarts;
    private readonly HashSet<int> _isLoose = new();
    private readonly List<int> _anchors = new();
    private readonly List<int> _loose = new(); // parents first
    private readonly Dictionary<int, Joint> _byBone = new();
    private bool _fresh = true;
    private Vector3 _velocity, _back;

    public float DeepestOverlap { get; private set; }

    public Cloth(ModelData model, Vector3[] offsets, Func<string, int> bone)
    {
        _model = model;
        _offsets = offsets;
        _turns = new Quaternion[model.Bones.Length];
        _starts = new Vector3[model.Bones.Length];
        (_oldTurns, _newTurns) = (new Quaternion[_turns.Length], new Quaternion[_turns.Length]);
        (_oldStarts, _newStarts) = (new Vector3[_turns.Length], new Vector3[_turns.Length]);
        for (var i = 0; i < model.Bones.Length; i++)
        {
            foreach (var (prefix, feel, against) in Kinds)
            {
                if (!model.Bones[i].StartsWith(prefix, StringComparison.Ordinal)) continue;
                var joint = new Joint { Bone = i, Tail = TailOf(i), Feel = feel, Against = against, Behind = prefix == "Sp_Hi_Tail" };
                _joints.Add(joint);
                _byBone[i] = joint;
                break;
            }

            if (!_byBone.ContainsKey(i) && (model.Parents[i] < 0 || !_isLoose.Contains(model.Parents[i]))) continue;
            _loose.Add(i);
            _isLoose.Add(i);
        }

        foreach (var i in _loose)
            if (!_isLoose.Contains(model.Parents[i]) && !_anchors.Contains(model.Parents[i])) _anchors.Add(model.Parents[i]);

        _body = new[]
        {
            (bone("Thigh_L"), bone("Knee_L"), 0.085f), (bone("Thigh_R"), bone("Knee_R"), 0.085f),
            (bone("Knee_L"), bone("Ankle_L"), 0.06f), (bone("Knee_R"), bone("Ankle_R"), 0.06f),
            (bone("Thigh_L"), bone("Thigh_R"), 0.09f),
            (bone("Waist"), bone("Chest"), 0.15f), (bone("Chest"), bone("Neck"), 0.13f),
        };
        _capsules = new Capsule[_body.Length];
    }

    public void Reset() => _fresh = true;

    public void Update(float dt, Quaternion body, Vector3 velocity, Quaternion[] global, Vector3[] points, Quaternion[] local)
    {
        for (var i = 0; i < _body.Length; i++)
        {
            var (a, b, radius) = _body[i];
            _capsules[i] = new Capsule { A = Vector3.Transform(points[a], body), B = Vector3.Transform(points[b], body), Radius = radius };
        }

        foreach (var i in _anchors)
        {
            (_oldTurns[i], _oldStarts[i]) = (_newTurns[i], _newStarts[i]);
            _newTurns[i] = body * global[i];
            _newStarts[i] = Vector3.Transform(points[i], body);
        }

        _back = Vector3.Transform(-Vector3.UnitZ, body);
        var push = _fresh ? Vector3.Zero : (velocity - _velocity) / dt * Inertia;
        _velocity = velocity;
        var steps = _fresh ? 1 : (int)MathF.Ceiling(dt / LongestStep);
        if (_fresh) foreach (var i in _anchors) (_oldTurns[i], _oldStarts[i]) = (_newTurns[i], _newStarts[i]);
        for (var s = 1; s <= steps; s++)
        {
            var t = s / (float)steps;
            foreach (var i in _anchors)
            {
                _turns[i] = Quaternion.Slerp(_oldTurns[i], _newTurns[i], t);
                _starts[i] = Vector3.Lerp(_oldStarts[i], _newStarts[i], t);
            }

            Pass(dt / steps, velocity, push, _fresh);
            _fresh = false;
        }

        var back = Quaternion.Inverse(body);
        foreach (var i in _loose)
        {
            local[i] = Quaternion.Normalize(Quaternion.Inverse(_turns[_model.Parents[i]]) * _turns[i]);
            global[i] = back * _turns[i];
            points[i] = Vector3.Transform(_starts[i], back);
        }
    }

    private void Pass(float step, Vector3 velocity, Vector3 push, bool fresh)
    {
        DeepestOverlap = 0f;
        foreach (var i in _loose)
        {
            var parent = _model.Parents[i];
            var start = _starts[parent] + Vector3.Transform(_offsets[i], _turns[parent]);
            _starts[i] = start;
            _turns[i] = _turns[parent];
            if (!_byBone.TryGetValue(i, out var joint)) continue;

            var rest = Vector3.Transform(joint.Tail, _turns[parent]);
            if (fresh) (joint.Now, joint.Speed, joint.Rest, joint.Start, joint.StartSpeed) = (rest, Vector3.Zero, rest, start, Vector3.Zero);
            var restSpeed = (rest - joint.Rest) / step;
            var startSpeed = (start - joint.Start) / step;
            var jolt = push + (startSpeed - joint.StartSpeed) / step * Inertia;
            if (jolt.Length() > 25f) jolt *= 25f / jolt.Length();
            (joint.Rest, joint.Start, joint.StartSpeed) = (rest, start, startSpeed);

            var feel = joint.Feel;
            var length = joint.Tail.Length();
            var outside = (joint.Speed + startSpeed + velocity) * feel.Air + Vector3.UnitY * feel.Gravity + jolt;
            // Walking backwards must not blow the tail into the legs
            if (joint.Behind) outside -= _back * MathF.Max(0f, Vector3.Dot(outside, _back));
            var pull = (rest - joint.Now) * feel.Spring - (joint.Speed - restSpeed) * feel.Damping
                       - outside * MathF.Min(1f, length / FullLength);
            var before = joint.Now;
            joint.Now = Hold(rest, joint.Now + (joint.Speed + pull * step) * step, length, feel.MaxAngle);
            joint.Speed = (joint.Now - before) / step;
            if (joint.Against != Against.Nothing) Collide(joint, start, before, step);
            _turns[i] = Quaternion.Normalize(Rig.Between(rest, joint.Now) * _turns[parent]);
        }
    }

    private void Collide(Joint joint, Vector3 start, Vector3 before, float step)
    {
        const float tailDistance = 0.11f, floor = 0.02f;
        var length = joint.Tail.Length();
        var capsules = joint.Against == Against.Legs ? _capsules.AsSpan(0, Legs) : _capsules.AsSpan(Legs);
        for (var round = 0; round < 2; round++)
        {
            foreach (var capsule in capsules) PushOut(start, joint, capsule);
            var ahead = tailDistance - Vector3.Dot(start + joint.Now, _back);
            if (joint.Behind && ahead > 0f)
            {
                joint.Now += _back * ahead;
                joint.Speed -= _back * MathF.Min(0f, Vector3.Dot(joint.Speed, _back));
            }

            if (start.Y + joint.Now.Y < floor) joint.Now.Y = floor - start.Y;
            joint.Now = Vector3.Normalize(joint.Now) * length;
        }

        var fastest = joint.Feel.Fastest;
        if (fastest < float.PositiveInfinity)
        {
            joint.Now = Hold(before, joint.Now, length, fastest * step);
            var speed = joint.Speed.Length();
            if (speed > fastest * length) joint.Speed *= fastest * length / speed;
        }

        foreach (var capsule in capsules) DeepestOverlap = MathF.Max(DeepestOverlap, Overlap(start, joint.Now, capsule, out _, out _));
    }

    // Keeps the bone's length and limits its angle
    private static Vector3 Hold(Vector3 rest, Vector3 end, float length, float maxAngle)
    {
        if (end.LengthSquared() < 1e-8f) return rest;
        var way = Vector3.Normalize(end);
        var straight = rest / length;
        var angle = MathF.Acos(Math.Clamp(Vector3.Dot(way, straight), -1f, 1f));
        if (angle > maxAngle) way = Vector3.Transform(straight, Quaternion.Slerp(Quaternion.Identity, Rig.Between(straight, way), maxAngle / angle));
        return way * length;
    }

    private void PushOut(Vector3 start, Joint joint, Capsule capsule)
    {
        var depth = Overlap(start, joint.Now, capsule, out var normal, out var along);
        if (depth <= 0f) return;
        if (joint.Behind) normal = Vector3.Normalize(normal + 2f * _back); // keeps the tail from getting between the legs
        joint.Now += normal * (depth / MathF.Max(along, 0.35f) * (joint.Behind ? 0.4f : 1f)); // gently, or the tail flicks
        joint.Speed -= normal * MathF.Min(0f, Vector3.Dot(joint.Speed, normal));
    }

    // How deep a bone is in a capsule. The first fifth is attached to the body, so it's ignored.
    private static float Overlap(Vector3 start, Vector3 bone, Capsule capsule, out Vector3 normal, out float along)
    {
        Vector3 u = bone, v = capsule.B - capsule.A, w = start - capsule.A;
        float a = Vector3.Dot(u, u), b = Vector3.Dot(u, v), c = Vector3.Dot(v, v), d = Vector3.Dot(u, w), e = Vector3.Dot(v, w);
        var det = a * c - b * b;
        along = Math.Clamp(det > 1e-8f ? (b * e - c * d) / det : 1f, 0.2f, 1f);
        var t = Math.Clamp((b * along + e) / c, 0f, 1f);
        along = Math.Clamp((b * t - d) / a, 0.2f, 1f);
        var gap = start + u * along - (capsule.A + v * t);
        var distance = gap.Length();
        normal = distance > 1e-5f ? gap / distance : Vector3.UnitZ;
        return capsule.Radius - distance;
    }

    // Where the next bone starts, or the furthest vertex for the last one
    private Vector3 TailOf(int bone)
    {
        for (var i = bone + 1; i < _model.Bones.Length; i++)
            if (_model.Parents[i] == bone && _model.Bones[i].StartsWith("Sp_", StringComparison.Ordinal) && _offsets[i].Length() > 0.005f)
                return _offsets[i];

        var sum = Vector3.Zero;
        var total = 0f;
        for (var i = 0; i < _model.BoneIndices.Length; i++)
        {
            if (_model.BoneIndices[i] != bone) continue;
            sum += _model.Positions[i / 4] * _model.BoneWeights[i];
            total += _model.BoneWeights[i];
        }

        var way = total > 0f ? sum / total - _model.Heads[bone] : _offsets[bone];
        if (way.Length() < 0.01f) way = _offsets[bone].Length() > 0.01f ? _offsets[bone] : -Vector3.UnitY;
        way = Vector3.Normalize(way);
        var length = 0.06f;
        for (var i = 0; i < _model.BoneIndices.Length; i++)
            if (_model.BoneIndices[i] == bone && _model.BoneWeights[i] > 0.3f)
                length = MathF.Max(length, Vector3.Dot(_model.Positions[i / 4] - _model.Heads[bone], way));
        return way * length;
    }
}
