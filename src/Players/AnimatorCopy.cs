using System.Collections.Generic;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// What AnimatorCopy sent
internal sealed class AnimatorPose
{
    public int State;
    public float Progress;
    public float[] Values;
}

// Copies an animator's state to the same one in another game
internal sealed class AnimatorCopy
{
    private const float Blend = 0.15f, Drift = 0.25f;

    private readonly Animator _animator;
    private readonly List<(int Name, AnimatorControllerParameterType Type)> _parameters = new();

    // The animator has to be running, it has no parameters before that
    public AnimatorCopy(Animator animator)
    {
        _animator = animator;
        for (var i = 0; i < animator.parameterCount; i++)
        {
            var parameter = animator.GetParameter(i);
            _parameters.Add((parameter.nameHash, parameter.type));
        }
    }

    public int Size => 7 + 2 * _parameters.Count;

    public void Write(NetDataWriter w)
    {
        var state = _animator.IsInTransition(0) ? _animator.GetNextAnimatorStateInfo(0) : _animator.GetCurrentAnimatorStateInfo(0);
        w.Put(state.fullPathHash);
        w.PutHalf(state.loop ? state.normalizedTime % 1f : state.normalizedTime);
        w.Put((byte)_parameters.Count);
        foreach (var (name, type) in _parameters)
            w.PutHalf(type switch
            {
                AnimatorControllerParameterType.Float => _animator.GetFloat(name),
                AnimatorControllerParameterType.Int => _animator.GetInteger(name),
                AnimatorControllerParameterType.Bool => _animator.GetBool(name) ? 1f : 0f,
                _ => 0f, // trigger, the state covers it
            });
    }

    public static AnimatorPose Read(NetDataReader r)
    {
        var pose = new AnimatorPose { State = r.GetInt(), Progress = r.GetHalf(), Values = new float[r.GetByte()] };
        for (var i = 0; i < pose.Values.Length; i++) pose.Values[i] = r.GetHalf();
        return pose;
    }

    public void Show(AnimatorPose pose)
    {
        if (pose.Values.Length != _parameters.Count || !float.IsFinite(pose.Progress)) return;
        for (var i = 0; i < _parameters.Count; i++)
        {
            var (name, type) = _parameters[i];
            var value = pose.Values[i];
            if (!float.IsFinite(value)) continue;
            if (type == AnimatorControllerParameterType.Float) _animator.SetFloat(name, value);
            else if (type == AnimatorControllerParameterType.Int) _animator.SetInteger(name, Mathf.RoundToInt(value));
            else if (type == AnimatorControllerParameterType.Bool) _animator.SetBool(name, value > 0.5f);
        }

        if (pose.State == 0 || _animator.IsInTransition(0)) return;
        var state = _animator.GetCurrentAnimatorStateInfo(0);
        if (state.fullPathHash != pose.State) _animator.CrossFadeInFixedTime(pose.State, Blend, 0);
        else if (!state.loop && Mathf.Abs(state.normalizedTime - pose.Progress) > Drift) _animator.Play(pose.State, 0, pose.Progress);
    }
}
