using System;
using System.Collections.Generic;
using System.Numerics;

namespace PlayroomsCoop;

// The player this frame. Hands are relative to the body.
internal struct RigInput
{
    public Vector3 Position; // of the feet
    public float LookYaw; // degrees
    public float LookPitch; // degrees, positive is down
    public bool Crouching;
    public bool Airborne;
    public Vector3? RightHand;
    public Vector3? LeftHand;
}

// Poses a player model: animations, feet, hands and cloth. No Unity here, the tests use it.
internal sealed class Rig
{
    private const float PalmLength = 0.06f; // from the wrist
    private const float FingerCurl = 38f; // degrees per joint
    public const float CrouchDepth = 0.34f;
    private const float RestingArm = 15f, RestingElbow = 24f, RestingWrist = 12f, RestingFingers = 20f; // degrees
    private const float Loose = 0.25f; // how much of the animation's arm movement stays
    private const float Sway = 1.6f, SwaySpeed = 1.3f; // degrees, and radians per second

    public readonly Quaternion[] Local;
    public Vector3 HipOffset;
    public float BodyYaw { get; private set; }
    public float Speed { get; private set; }

    private readonly ModelData _model;
    private readonly Vector3[] _offsets; // from the parent bone
    private readonly Quaternion[] _global;
    private readonly Vector3[] _points;
    private readonly Dictionary<string, int> _index = new();
    private readonly Dictionary<string, Clip> _clips;
    private readonly int[] _animated;
    private readonly Quaternion[] _pose, _other;
    private readonly List<(int Bone, float Side)> _fingers = new(); // without thumbs, can be empty
    private readonly float _handLength; // elbow to palm
    private readonly int _hipTwist; // between hip and waist, or -1
    private readonly Cloth _cloth;

    private bool _started;
    private Vector3 _lastPosition, _velocity;
    private float _phase, _time, _crouch, _air, _airTime, _land, _rightHold, _leftHold, _legYaw, _moving;
    private bool _jumped;
    private Vector3 _rightHand, _leftHand;

    public Rig(ModelData model, Dictionary<string, Clip> clips, string[] animatedBones)
    {
        _model = model;
        _clips = clips;
        var n = model.Bones.Length;
        _offsets = new Vector3[n];
        _global = new Quaternion[n];
        _points = new Vector3[n];
        Local = new Quaternion[n];
        for (var i = 0; i < n; i++)
        {
            _index[model.Bones[i]] = i;
            _offsets[i] = model.Parents[i] < 0 ? model.Heads[i] : model.Heads[i] - model.Heads[model.Parents[i]];
            Local[i] = Quaternion.Identity;
            var name = model.Bones[i];
            if (name.StartsWith("Finger", StringComparison.Ordinal) && name[6] != '0') _fingers.Add((i, name.EndsWith("_L", StringComparison.Ordinal) ? 1f : -1f));
        }

        _animated = Array.ConvertAll(animatedBones, Bone);
        _pose = new Quaternion[_animated.Length];
        _other = new Quaternion[_animated.Length];
        _hipTwist = _index.GetValueOrDefault("HipTwist", -1);
        _handLength = _offsets[Bone("Wrist_R")].Length() + PalmLength;
        _cloth = new Cloth(model, _offsets, Bone);
    }

    public int Bone(string name) =>
        _index.TryGetValue(name, out var i) ? i : throw new InvalidOperationException($"model has no bone {name}");

    // Relative to the body, after Update
    public Vector3 Point(string bone) => _points[Bone(bone)];

    public Quaternion Turn(int bone) => _global[bone];
    public Vector3 Point(int bone) => _points[bone];
    public float DeepestClothOverlap => _cloth.DeepestOverlap;

    public void Update(float dt, in RigInput input)
    {
        dt = Math.Clamp(dt, 0.0001f, 0.1f);
        Move(dt, input);
        Animate(dt, input);
        PlaceFeet();
        Reach(dt, input);
        Solve();
        _cloth.Update(dt, Yaw(BodyYaw), _velocity, _global, _points, Local);
    }

    private void Move(float dt, in RigInput input)
    {
        var step = input.Position - _lastPosition;
        if (!_started || step.Length() > 2f) // first frame or teleport
        {
            _started = true;
            step = Vector3.Zero;
            _velocity = Vector3.Zero;
            BodyYaw = input.LookYaw;
            _cloth.Reset();
        }

        _lastPosition = input.Position;
        _velocity = Vector3.Lerp(_velocity, step / dt, Ease(12f, dt));
        Speed = new Vector2(_velocity.X, _velocity.Z).Length();
        _time += dt;

        // The body turns a bit later than the view, and into sidesteps
        var side = Speed > 0.3f ? Angle(MathF.Atan2(_velocity.X, _velocity.Z) * 180f / MathF.PI - input.LookYaw) : 0f;
        if (MathF.Abs(side) > 100f) side = Angle(side + 180f);
        BodyYaw += Angle(input.LookYaw + 0.4f * side - BodyYaw) * Ease(Speed > 0.3f ? 10f : 5f, dt);
        BodyYaw = input.LookYaw - Math.Clamp(Angle(input.LookYaw - BodyYaw), -60f, 60f);

        if (input.Airborne)
        {
            if (_airTime == 0f) _jumped = _velocity.Y > 0.5f;
            _airTime += dt;
        }
        else
        {
            if (_airTime > 0.15f) _land = Math.Clamp(-_velocity.Y * 0.05f, 0.05f, 0.26f);
            _airTime = 0f;
        }

        _land *= 1f - Ease(7f, dt);
        _air += ((_airTime > 0.06f ? 1f : 0f) - _air) * Ease(_airTime > 0f ? 16f : 25f, dt);
        _crouch += ((input.Crouching ? 1f : 0f) - _crouch) * Ease(10f, dt);
    }

    private void Animate(float dt, in RigInput input)
    {
        Clip idle = _clips["idle"], walk = _clips["walk"], run = _clips["run"];
        float walkSpeed = walk.Stride / walk.Length, runSpeed = run.Stride / run.Length;
        var running = Math.Clamp((Speed - walkSpeed) / (runSpeed - walkSpeed), 0f, 1f);
        var moving = _moving = Math.Clamp(Speed / (0.6f * walkSpeed), 0f, 1f);

        // Legs face the movement, walking backwards plays in reverse
        var heading = Speed > 0.2f ? Angle(MathF.Atan2(_velocity.X, _velocity.Z) * 180f / MathF.PI - BodyYaw) : 0f;
        var backwards = MathF.Abs(heading) > 100f;
        if (backwards) heading = Angle(heading + 180f);
        _legYaw += (Math.Clamp(heading, -70f, 70f) * moving - _legYaw) * Ease(10f, dt);
        var stride = walk.Stride + (run.Stride - walk.Stride) * running;
        stride *= 0.88f + 0.08f * running * running * running * running; // measured, or the feet slide
        _phase += (backwards ? -1f : 1f) * Speed * dt / stride;
        _phase -= MathF.Floor(_phase);

        idle.Sample(_time, _pose, out var hip);
        Mix(walk, _phase * walk.Length, moving, ref hip);
        Mix(run, _phase * run.Length, running, ref hip);
        if (_air > 0.001f)
        {
            // Skips the push-off, the player is already in the air
            var fall = _jumped ? Math.Clamp((_airTime - 0.35f) / 0.25f, 0f, 1f) : 1f;
            if (_jumped) Mix(_clips["jump"], 0.12f + _airTime * 0.8f, _air, ref hip);
            Mix(_clips["fall"], _time, _air * fall, ref hip);
        }

        for (var i = 0; i < _animated.Length; i++) Local[_animated[i]] = _pose[i];
        HipOffset = hip;

        var legs = Yaw(_legYaw * (1f - _air));
        int hips = Bone("Hip"), waist = Bone("Waist"), chest = Bone("Chest"), neck = Bone("Neck"), head = Bone("Head");
        var upper = Local[hips] * Local[waist];
        Local[hips] = legs * Local[hips];
        Local[waist] = Quaternion.Inverse(Local[hips]) * upper;
        if (_hipTwist >= 0) Local[_hipTwist] = Quaternion.Slerp(Quaternion.Identity, Local[waist], 0.6f);
        Local[chest] *= Pitch(18f * _crouch);

        var yaw = Math.Clamp(Angle(input.LookYaw - BodyYaw), -60f, 60f);
        var pitch = Math.Clamp(Angle(input.LookPitch), -70f, 70f);
        Solve();
        // The head looks where the player looks
        var look = Quaternion.CreateFromYawPitchRoll(yaw * MathF.PI / 180f, 0.7f * pitch * MathF.PI / 180f, 0f);
        var steady = Quaternion.Slerp(_global[head], look, 0.85f);
        var neckTurn = Quaternion.Slerp(_global[neck], steady, 0.4f);
        Local[neck] = Quaternion.Inverse(_global[_model.Parents[neck]]) * neckTurn;
        Local[head] = Quaternion.Inverse(neckTurn) * steady;
    }

    private void Mix(Clip clip, float time, float weight, ref Vector3 hip)
    {
        if (weight <= 0f) return;
        clip.Sample(time, _other, out var otherHip);
        hip = Vector3.Lerp(hip, otherHip, weight);
        for (var i = 0; i < _pose.Length; i++) _pose[i] = Quaternion.Slerp(_pose[i], _other[i], weight);
    }

    // Lowers the hips for crouching and landing, the feet stay in place
    private void PlaceFeet()
    {
        Solve();
        var lower = (CrouchDepth * _crouch + _land) * (1f - _air);
        if (lower < 0.001f) return;
        var left = _points[Bone("Ankle_L")];
        var right = _points[Bone("Ankle_R")];
        HipOffset.Y -= lower;
        Solve();
        var forward = Vector3.Transform(Vector3.UnitZ, Yaw(_legYaw));
        Bend("Thigh_L", "Knee_L", "Ankle_L", left, forward - 0.25f * Vector3.UnitX, 1f, 0f);
        Bend("Thigh_R", "Knee_R", "Ankle_R", right, forward + 0.25f * Vector3.UnitX, 1f, 0f);
    }

    private void Reach(float dt, in RigInput input)
    {
        if (input.RightHand is { } r) _rightHand = _rightHold < 0.01f ? r : Vector3.Lerp(_rightHand, r, Ease(18f, dt));
        if (input.LeftHand is { } l) _leftHand = _leftHold < 0.01f ? l : Vector3.Lerp(_leftHand, l, Ease(18f, dt));
        _rightHold += ((input.RightHand.HasValue ? 1f : 0f) - _rightHold) * Ease(9f, dt);
        _leftHold += ((input.LeftHand.HasValue ? 1f : 0f) - _leftHold) * Ease(9f, dt);
        Hang("Arm_R", "Elbow_R", 1f - _rightHold);
        Hang("Arm_L", "Elbow_L", 1f - _leftHold);
        if (_rightHold > 0.01f) Bend("Arm_R", "Elbow_R", "Wrist_R", _rightHand, new Vector3(0.6f, -1f, -0.5f), _rightHold, _handLength);
        if (_leftHold > 0.01f) Bend("Arm_L", "Elbow_L", "Wrist_L", _leftHand, new Vector3(-0.6f, -1f, -0.5f), _leftHold, _handLength);
        foreach (var (bone, side) in _fingers) // palms face each other at rest
        {
            var curl = RestingFingers + (FingerCurl - RestingFingers) * (side > 0f ? _leftHold : _rightHold);
            Local[bone] = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side * curl * MathF.PI / 180f);
        }
    }

    // Lowers an arm, the animations hold them too far out. It stays bent and sways a little.
    private void Hang(string upperName, string lowerName, float weight)
    {
        int upper = Bone(upperName), lower = Bone(lowerName);
        var down = _points[lower] - _points[upper];
        var side = _offsets[upper].X < 0f ? -1f : 1f;
        var away = MathF.Atan2(down.X * side, -down.Y) * 180f / MathF.PI;
        weight *= (1f - 0.45f * _moving) * (1f - _air);
        var breath = Sway * MathF.Sin(_time * SwaySpeed + 0.4f * side) * (1f - _moving);
        var rest = RestingArm + breath + Loose * (away - RestingArm);
        if (weight < 0.01f || away < rest || away > 90f) return;
        var inwards = Quaternion.CreateFromAxisAngle(Vector3.UnitZ, side * (rest - away) * weight * MathF.PI / 180f);
        var parent = _global[_model.Parents[upper]];
        var first = inwards * _global[upper];
        var bend = weight * (1f - _moving);
        var second = Yaw(-side * RestingWrist * bend) * Pitch(-(RestingElbow + breath) * bend) * (first * Local[lower]);
        Local[upper] = Quaternion.Inverse(parent) * first;
        Local[lower] = Quaternion.Inverse(first) * second;
    }

    // Two-bone IK, bending towards the pole
    private void Bend(string upperName, string lowerName, string endName, Vector3 target, Vector3 pole, float weight, float length)
    {
        int upper = Bone(upperName), lower = Bone(lowerName), end = Bone(endName);
        var start = _points[upper];
        float a = _offsets[lower].Length(), b = length > 0f ? length : _offsets[end].Length();
        var way = target - start;
        var distance = Math.Clamp(way.Length(), MathF.Abs(a - b) + 0.01f, a + b - 0.002f);
        var direction = Vector3.Normalize(way);
        var side = pole - direction * Vector3.Dot(pole, direction);
        side = side.LengthSquared() > 1e-6f ? Vector3.Normalize(side) : Vector3.UnitZ;
        var cos = Math.Clamp((a * a + distance * distance - b * b) / (2f * a * distance), -1f, 1f);
        var joint = start + a * (direction * cos + side * MathF.Sqrt(1f - cos * cos));
        var tip = start + direction * distance;

        var foot = _global[end];
        var first = Between(Vector3.Transform(_offsets[lower], _global[upper]), joint - start) * _global[upper];
        var second = first * Local[lower];
        second = Between(Vector3.Transform(_offsets[end], second), tip - joint) * second;
        var parent = _global[_model.Parents[upper]];
        Local[upper] = Quaternion.Slerp(Local[upper], Quaternion.Inverse(parent) * first, weight);
        Local[lower] = Quaternion.Slerp(Local[lower], Quaternion.Inverse(first) * second, weight);
        if (length <= 0f) Local[end] = Quaternion.Inverse(second) * foot; // feet stay flat
    }

    // Local rotations to bone positions
    private void Solve()
    {
        var hip = Bone("Hip");
        for (var i = 0; i < Local.Length; i++)
        {
            var p = _model.Parents[i];
            var offset = i == hip ? _offsets[i] + HipOffset : _offsets[i];
            _global[i] = p < 0 ? Local[i] : Quaternion.Normalize(_global[p] * Local[i]);
            _points[i] = p < 0 ? offset : _points[p] + Vector3.Transform(offset, _global[p]);
        }
    }

    public static Quaternion Yaw(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitY, degrees * MathF.PI / 180f);
    public static Quaternion Pitch(float degrees) => Quaternion.CreateFromAxisAngle(Vector3.UnitX, degrees * MathF.PI / 180f);
    public static float Angle(float degrees) => degrees - 360f * MathF.Round(degrees / 360f);
    private static float Ease(float rate, float dt) => 1f - MathF.Exp(-rate * dt);

    // The smallest turn from one direction to another
    public static Quaternion Between(Vector3 from, Vector3 to)
    {
        from = Vector3.Normalize(from);
        to = Vector3.Normalize(to);
        var dot = Vector3.Dot(from, to);
        if (dot < -0.9999f)
        {
            var axis = Vector3.Cross(from, MathF.Abs(from.X) < 0.9f ? Vector3.UnitX : Vector3.UnitY);
            return Quaternion.CreateFromAxisAngle(Vector3.Normalize(axis), MathF.PI);
        }

        var cross = Vector3.Cross(from, to);
        return Quaternion.Normalize(new Quaternion(cross, 1f + dot));
    }
}
