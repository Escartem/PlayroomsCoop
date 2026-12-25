using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TMPro;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// Everyone has their own elves, the others see copies without scripts, collision or sound.
// Same for the gingerbreads a player calls.
internal sealed class Monsters
{
    // Other numbers are scare figures, by SceneName
    private const int ElfFromVent = 0;
    private const int FirstGingerbread = 2, LastGingerbread = 33;

    private const int MaxShown = 22; // about 850 bytes, has to fit into one UDP packet
    private const float ForgetAfter = 1f, KeepSending = 1f, RetryCopy = 5f;

    private readonly Dictionary<(int Player, int Id), Copy> _copies = new();
    private readonly Dictionary<int, SeasonalElfApparitionAction> _figures = new();
    private readonly List<(int Player, int Id)> _gone = new();
    private readonly Dictionary<int, PlaybackClock> _clocks = new();
    private readonly Dictionary<IntPtr, int> _kinds = new(); // of this player's gingerbreads
    private readonly List<Vector3> _othersGingerbreads = new();
    private SeasonalGingerbreadSwarm _swarm;
    private IntPtr _mall;
    private float _lastSeen = float.NegativeInfinity;
    private bool _failed;

    private struct Pose
    {
        public int Id, Source, State;
        public Vector3 Position;
        public Quaternion Turn;
        public float Progress, Walk, Pace, Scale;

        public static Pose Between(Pose a, Pose b, float t)
        {
            const float jump = 4f;
            if ((a.Position - b.Position).sqrMagnitude > jump * jump) return b;
            a.Position = Vector3.Lerp(a.Position, b.Position, t);
            a.Turn = Quaternion.Slerp(a.Turn, b.Turn, t);
            a.Scale = Mathf.Lerp(a.Scale, b.Scale, t);
            a.Walk = Mathf.Lerp(a.Walk, b.Walk, t);
            return a;
        }
    }

    private sealed class Copy
    {
        public int Source;
        public GameObject Root;
        public Animator Animator;
        public TextMeshPro Label;
        public readonly Track<Pose> Track = new(Pose.Between);
        public float HeardAt, RetryAt;
        public bool IsGingerbread => Source is >= FirstGingerbread and <= LastGingerbread;
    }

    // A gingerbread came out of this player's pocket
    public void OnGingerbread(SeasonalGingerbreadSwarm swarm, GameObject visual)
    {
        _swarm = swarm;
        var (agents, visuals) = (swarm._agents, SeasonalEvent.Active?.GingerbreadVisuals);
        if (agents == null || agents.Count == 0 || visuals == null || visual == null) return;
        if (agents.Count == 1) _kinds.Clear();
        for (var i = 0; i < visuals.Length; i++)
            if (visuals[i] != null && visuals[i].Pointer == visual.Pointer) _kinds[agents[agents.Count - 1].Pointer] = i;
    }

    // Whether another player's gingerbread is closer. If both took the ball, it would pay twice.
    public bool IsForOthers(Vector3 ball, Vector3 mine)
    {
        if (_othersGingerbreads.Count == 0) return false;
        var distance = (ball - mine).sqrMagnitude;
        foreach (var other in _othersGingerbreads) if ((ball - other).sqrMagnitude < distance) return true;
        return false;
    }

    // Returns false if there's nothing to send
    public bool Write(NetDataWriter w, Vector3 offset)
    {
        var written = false;
        Guarded(() => written = WriteAll(w, offset));
        return written;
    }

    private bool WriteAll(NetDataWriter w, Vector3 offset)
    {
        var night = FindMall();
        if (night == null) return false;

        var poses = new List<Pose>();
        foreach (var elf in night._elves)
            if (elf != null && elf.gameObject.activeInHierarchy) Add(poses, elf.transform, elf.animator, ElfFromVent, elf.Pointer, SeasonalElf.SpeedParameter);
        foreach (var (source, action) in _figures)
            if (action != null && action.OnStage && IsVisible(action.figure))
                Add(poses, action.figure.transform, action._animator, source, action.Pointer, SeasonalElfApparitionAction.SpeedParameter);

        var agents = _swarm == null ? null : _swarm._agents;
        for (var i = 0; agents != null && i < agents.Count; i++)
        {
            var agent = agents[i];
            if (agent?.Root == null || !agent.Root.gameObject.activeInHierarchy) continue;
            var kind = Math.Min(_kinds.GetValueOrDefault(agent.Pointer), LastGingerbread - FirstGingerbread);
            var scale = agent.Scale.x > 0f ? agent.Root.localScale.x / agent.Scale.x : 1f;
            Add(poses, agent.Root, agent.Animator, FirstGingerbread + kind, agent.Pointer, GingerbreadAnim.SpeedParameter, scale);
        }

        // An empty list is sent for a moment, so the last one disappears right away
        if (poses.Count > 0) _lastSeen = Time.unscaledTime;
        else if (Time.unscaledTime - _lastSeen > KeepSending) return false;

        var count = Math.Min(poses.Count, MaxShown);
        w.Put(Time.unscaledTime);
        w.Put((byte)count);
        for (var i = 0; i < count; i++)
        {
            var p = poses[i];
            w.Put(p.Id);
            w.Put(p.Source);
            w.Put(p.Position + offset);
            w.Put(p.Turn);
            w.Put(p.State);
            w.PutHalf(p.Progress);
            w.PutHalf(p.Walk);
            w.PutHalf(p.Pace);
            w.PutHalf(p.Scale);
        }

        return true;
    }

    public void Read(int player, NetDataReader r)
    {
        var now = Time.unscaledTime;
        var sent = r.GetFloat();
        if (!float.IsFinite(sent)) return;
        if (!_clocks.TryGetValue(player, out var clock)) _clocks[player] = clock = new PlaybackClock();
        if (clock.Hear(sent, now))
            foreach (var (key, old) in _copies) if (key.Player == player) old.Track.Clear();
        for (var left = Math.Min((int)r.GetByte(), MaxShown); left > 0; left--)
        {
            var pose = new Pose
            {
                Id = r.GetInt(), Source = r.GetInt(), Position = r.GetVector(), Turn = r.GetTurn(),
                State = r.GetInt(), Progress = r.GetHalf(), Walk = r.GetHalf(), Pace = r.GetHalf(), Scale = r.GetHalf(),
            };
            if (!pose.Position.IsFinite() || !float.IsFinite(pose.Progress + pose.Walk + pose.Pace + pose.Scale)) continue;

            var key = (player, pose.Id);
            if (!_copies.TryGetValue(key, out var copy)) _copies[key] = copy = new Copy { Source = pose.Source };
            copy.Track.Add(sent, pose);
            copy.HeardAt = now;
        }

        foreach (var (key, copy) in _copies)
            if (key.Player == player && copy.HeardAt < now) copy.HeardAt = float.NegativeInfinity; // it wasn't in the list
    }

    public void Tick(Transform viewer, Func<int, string> nameOf)
    {
        _othersGingerbreads.Clear();
        if (_copies.Count > 0) Guarded(() => Show(viewer, nameOf));
    }

    // An error only stops the monsters, not the session
    private void Guarded(Action action)
    {
        if (_failed) return;
        try
        {
            action();
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError($"[monster] stopped showing them: {e}");
            Clear();
        }
    }

    private void Show(Transform viewer, Func<int, string> nameOf)
    {
        var now = Time.unscaledTime;
        var night = FindMall();
        foreach (var (key, copy) in _copies)
        {
            if (night == null || now - copy.HeardAt > ForgetAfter)
            {
                _gone.Add(key);
                continue;
            }

            if (copy.Root == null && now >= copy.RetryAt && !copy.Track.IsEmpty)
            {
                copy.RetryAt = now + RetryCopy;
                try
                {
                    Build(copy, night, nameOf(key.Player));
                }
                catch (Exception e)
                {
                    copy.RetryAt = float.PositiveInfinity;
                    Plugin.Logger.LogWarning($"[monster] can't show {copy.Source}: {e}");
                }
            }

            if (copy.Root == null || copy.Track.IsEmpty) continue;
            Follow(copy, copy.Track.At(_clocks[key.Player].Show(now)), viewer);
            if (copy.IsGingerbread) _othersGingerbreads.Add(copy.Root.transform.position);
        }

        foreach (var key in _gone)
        {
            if (_copies.Remove(key, out var copy) && copy.Root != null) UnityEngine.Object.Destroy(copy.Root);
        }

        _gone.Clear();
    }

    public void Reset()
    {
        _failed = false;
        Clear();
    }

    private void Clear()
    {
        _gone.Clear();
        foreach (var copy in _copies.Values)
            if (copy.Root != null) UnityEngine.Object.Destroy(copy.Root);
        _copies.Clear();
        _clocks.Clear();
        _othersGingerbreads.Clear();
    }

    private SeasonalEventNight FindMall()
    {
        var night = SeasonalEventNight.Instance;
        if (night == null) return null;
        if (night.Pointer == _mall) return night;
        _mall = night.Pointer;
        _figures.Clear();
        foreach (var action in UnityEngine.Object.FindObjectsByType<SeasonalElfApparitionAction>(FindObjectsInactive.Include))
            if (action.figure != null) _figures[SceneName.ByPath(action.transform)] = action;
        Plugin.Logger.LogInfo($"[monster] {_figures.Count} scares with a figure in this world");
        return night;
    }

    private static bool IsVisible(GameObject figure)
    {
        if (figure == null || !figure.activeInHierarchy) return false;
        var renderer = figure.GetComponentInChildren<Renderer>(false);
        return renderer != null && renderer.enabled;
    }

    private static void Add(List<Pose> poses, Transform at, Animator animator, int source, IntPtr pointer, int walk, float scale = 1f)
    {
        var pose = new Pose { Id = unchecked((int)(pointer.ToInt64() >> 4)), Source = source, Position = at.position, Turn = at.rotation, Pace = 1f, Scale = scale };
        if (animator != null && animator.isActiveAndEnabled)
        {
            var state = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            (pose.State, pose.Progress) = (state.fullPathHash, state.loop ? state.normalizedTime % 1f : state.normalizedTime);
            (pose.Walk, pose.Pace) = (animator.GetFloat(walk), animator.speed);
        }

        poses.Add(pose);
    }

    private void Build(Copy copy, SeasonalEventNight night, string owner)
    {
        var visuals = copy.IsGingerbread ? SeasonalEvent.Active?.GingerbreadVisuals : null;
        var source = visuals != null && visuals.Length > 0 ? visuals[(copy.Source - FirstGingerbread) % visuals.Length]
            : copy.Source == ElfFromVent ? night.elfPrefab.gameObject
            : _figures.TryGetValue(copy.Source, out var action) && action != null ? action.figure : null;
        if (source == null)
        {
            Plugin.Logger.LogWarning($"[monster] {copy.Source} isn't in this world");
            return;
        }

        // Inactive, so the scripts are gone before they can start
        var root = new GameObject($"CoopMonster_{owner}");
        root.SetActive(false);
        var body = UnityEngine.Object.Instantiate(source, root.transform);
        KeepLooks(body);
        body.SetActive(true);
        body.transform.localPosition = Vector3.zero;
        body.transform.localRotation = Quaternion.identity;
        if (copy.Source != ElfFromVent && !copy.IsGingerbread) // scare figures start invisible
            foreach (var renderer in body.GetComponentsInChildren<Renderer>(true)) renderer.enabled = true;

        copy.Animator = body.GetComponentInChildren<Animator>(true);
        if (copy.Animator != null)
        {
            copy.Animator.applyRootMotion = false;
            copy.Animator.fireEvents = false; // their scripts are gone
        }

        if (Plugin.Settings.MonsterNames && !copy.IsGingerbread)
        {
            copy.Label = Look.Label(root.transform, 1.1f);
            if (copy.Label != null) copy.Label.text = $"after {owner}";
        }

        var pose = copy.Track.Newest;
        root.transform.SetPositionAndRotation(pose.Position, pose.Turn);
        root.SetActive(true);
        if (copy.Animator != null && pose.State != 0) copy.Animator.Play(pose.State, 0, pose.Progress);
        copy.Root = root;
        if (!copy.IsGingerbread) Plugin.Logger.LogInfo($"[monster] showing {source.name}, after {owner}, at {pose.Position.ToString()}");
    }

    private static void KeepLooks(GameObject body)
    {
        for (var pass = 0; pass < 5; pass++) // some can only go after others that need them
        {
            var left = 0;
            foreach (var component in body.GetComponentsInChildren<Component>(true))
            {
                if (component == null || component.TryCast<Transform>() != null || component.TryCast<Renderer>() != null
                    || component.TryCast<MeshFilter>() != null || component.TryCast<Animator>() != null) continue;
                if (pass == 0 && component.TryCast<MonoBehaviour>() == null) // scripts first
                {
                    left++;
                    continue;
                }

                UnityEngine.Object.DestroyImmediate(component);
                if (component != null) left++;
            }

            if (left == 0) return;
        }

        throw new InvalidOperationException("some of its scripts can't be removed");
    }

    private static void Follow(Copy copy, Pose target, Transform viewer)
    {
        const float blend = 0.15f, drift = 0.25f, labelHeight = 1.9f, labelRange = 14f;
        var at = copy.Root.transform;
        at.SetPositionAndRotation(target.Position, target.Turn);
        at.localScale = Vector3.one * Mathf.Max(target.Scale, 0.001f);

        if (copy.Label != null)
        {
            var near = viewer != null && (viewer.position - at.position).sqrMagnitude < labelRange * labelRange;
            if (copy.Label.gameObject.activeSelf != near) copy.Label.gameObject.SetActive(near);
            if (near) copy.Label.transform.SetPositionAndRotation(at.position + Vector3.up * labelHeight, viewer.rotation);
        }

        if (copy.Animator == null || target.State == 0) return;
        copy.Animator.speed = target.Pace;
        copy.Animator.SetFloat(copy.IsGingerbread ? GingerbreadAnim.SpeedParameter
            : copy.Source == ElfFromVent ? SeasonalElf.SpeedParameter : SeasonalElfApparitionAction.SpeedParameter, target.Walk);
        if (copy.Animator.IsInTransition(0)) return;
        var state = copy.Animator.GetCurrentAnimatorStateInfo(0);
        if (state.fullPathHash != target.State) copy.Animator.CrossFadeInFixedTime(target.State, blend, 0);
        else if (!state.loop && Mathf.Abs(state.normalizedTime - target.Progress) > drift) copy.Animator.Play(target.State, 0, target.Progress);
    }
}
