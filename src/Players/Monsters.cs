using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TMPro;
using TwoPixels.BackroomCleaner;
using TwoPixels.EasterEgg;
using TwoPixels.Enemy;
using UnityEngine;

namespace PlayroomsCoop;

// Everyone has their own monsters, the others see copies without scripts, collision or sound.
// Same for the gingerbreads a player calls.
internal sealed class Monsters
{
    // Other numbers are figures from the scene, by SceneName
    private const int ElfFromVent = 0, Hunter = 1;
    private const int FirstGingerbread = 2, LastGingerbread = 33;

    private const int MaxShown = 22;
    private const int MaxSize = 980; // has to fit into one UDP packet
    private const int PoseSize = 43;
    private const byte HasFlag = 1, HasRate = 2, HasBones = 4;
    private const float BoneRate = 25f; // per second
    private const float ForgetAfter = 1f, KeepSending = 1f, RetryCopy = 5f;
    private const float FindInterval = 10f; // some puppets only appear later
    private const float AwayFromHome = 0.5f; // closer means it hasn't moved

    private readonly Dictionary<(int Player, int Id), Copy> _copies = new();
    private readonly Dictionary<int, Figure> _figures = new();
    private readonly Dictionary<int, Bones> _bones = new(); // figures bent by scripts
    private readonly List<(int Player, int Id)> _gone = new();
    private readonly Dictionary<int, PlaybackClock> _clocks = new();
    private readonly Dictionary<IntPtr, int> _kinds = new(); // of this player's gingerbreads
    private readonly List<Vector3> _othersGingerbreads = new();
    private SeasonalGingerbreadSwarm _swarm;
    private EnemyService _enemies;
    private float _nextFind;
    private float _lastSeen = float.NegativeInfinity;
    private bool _failed;

    // Animator parameter hashes, 0 if this kind doesn't have one
    private readonly record struct Controls(int Walk, int Rate = 0, int Flag = 0);

    // A monster from the scene, hidden until it's used
    private sealed class Figure
    {
        public GameObject Body;
        public Func<bool> IsOut;
        public Func<Animator> Animator;
        public Controls Controls;
        public bool IsBent; // by scripts, so its bones are sent too
    }

    private struct Pose
    {
        public int Id, Source, State;
        public Vector3 Position;
        public Quaternion Turn;
        public float Progress, Walk, Pace, Scale, Rate;
        public bool Flag;
        public Bones Bones; // when sending
        public BonePose Bent; // when received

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
        public Bones Bones;
        public Controls Controls;
        public TextMeshPro Label;
        public readonly Track<Pose> Track = new(Pose.Between);
        public float HeardAt, RetryAt;
        public bool IsGingerbread => Source is >= FirstGingerbread and <= LastGingerbread;
    }

    private static Controls ElfControls => new(SeasonalElf.SpeedParameter);
    private static Controls FigureControls => new(SeasonalElfApparitionAction.SpeedParameter);
    private static Controls GingerbreadControls => new(GingerbreadAnim.SpeedParameter);
    private static Controls HunterControls => new(EnemyController.SpeedHash, EnemyController.SpeedMultiplierHash, EnemyController.StaringHash);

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
        if (!FindFigures()) return false;

        var poses = new List<Pose>();
        if (_enemies != null && _enemies.IsEnemyOut) Add(poses, _enemies._activeEnemy.transform, _enemies._activeEnemy.animator, Hunter, HunterControls);
        var night = SeasonalEventNight.Instance;
        if (night != null)
            foreach (var elf in night._elves)
                if (elf != null && elf.gameObject.activeInHierarchy) Add(poses, elf.transform, elf.animator, ElfFromVent, ElfControls);
        foreach (var (source, figure) in _figures)
        {
            var isOut = IsVisible(figure.Body) && figure.IsOut();
            if (!isOut && !figure.IsBent) continue;
            var at = figure.Body.transform;
            var bones = figure.IsBent ? BonesOf(source, at) : null;
            if (isOut) Add(poses, at, figure.Animator(), source, figure.Controls, bones?.Scale(at) ?? 1f, bones);
        }


        var agents = _swarm == null ? null : _swarm._agents;
        for (var i = 0; agents != null && i < agents.Count; i++)
        {
            var agent = agents[i];
            if (agent?.Root == null || !agent.Root.gameObject.activeInHierarchy) continue;
            var kind = Math.Min(_kinds.GetValueOrDefault(agent.Pointer), LastGingerbread - FirstGingerbread);
            var scale = agent.Scale.x > 0f ? agent.Root.localScale.x / agent.Scale.x : 1f;
            Add(poses, agent.Root, agent.Animator, FirstGingerbread + kind, GingerbreadControls, scale);
        }

        // An empty list is sent for a moment, so the last one disappears right away
        if (poses.Count > 0) _lastSeen = Time.unscaledTime;
        else if (Time.unscaledTime - _lastSeen > KeepSending) return false;

        var (count, size) = (0, w.Length + 5);
        while (count < poses.Count && count < MaxShown)
        {
            var pose = poses[count];
            if (size + PoseSize + (pose.Bones?.Size ?? 0) > MaxSize) pose.Bones = null; // its animation alone may still fit
            size += PoseSize + (pose.Bones?.Size ?? 0);
            if (size > MaxSize) break;
            poses[count++] = pose;
        }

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
            w.Put((byte)((p.Flag ? HasFlag : 0) | (p.Rate != 0f ? HasRate : 0) | (p.Bones != null ? HasBones : 0)));
            if (p.Rate != 0f) w.PutHalf(p.Rate);
            p.Bones?.Write(w);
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
            var more = r.GetByte();
            pose.Flag = (more & HasFlag) != 0;
            if ((more & HasRate) != 0) pose.Rate = r.GetHalf();
            if ((more & HasBones) != 0) pose.Bent = Bones.Read(r);
            if (!pose.Position.IsFinite() || !float.IsFinite(pose.Progress + pose.Walk + pose.Pace + pose.Scale + pose.Rate)) continue;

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
        var isInWorld = FindFigures();
        foreach (var (key, copy) in _copies)
        {
            if (!isInWorld || now - copy.HeardAt > ForgetAfter)
            {
                _gone.Add(key);
                continue;
            }

            if (copy.Root == null && now >= copy.RetryAt && !copy.Track.IsEmpty)
            {
                copy.RetryAt = now + RetryCopy;
                try
                {
                    Build(copy, nameOf(key.Player));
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

    // Returns false outside of a world
    private bool FindFigures()
    {
        if (!WorldCopy.InWorld)
        {
            _nextFind = 0f;
            return false;
        }

        var now = Time.unscaledTime;
        if (now < _nextFind) return true;
        var isNew = _nextFind == 0f;
        var before = _figures.Count;
        if (isNew) _bones.Clear();
        _nextFind = now + FindInterval;
        _figures.Clear();
        _enemies = UnityEngine.Object.FindAnyObjectByType<EnemyService>();
        foreach (var action in All<SeasonalElfApparitionAction>())
            if (action.figure != null) Add(action, action.figure, () => action.OnStage, () => action._animator, FigureControls);
        foreach (var puppet in All<WeepingPuppet>())
            Add(puppet, puppet.gameObject, () => puppet._active && (puppet.transform.position - puppet._spawnPosition).sqrMagnitude > AwayFromHome * AwayFromHome,
                () => puppet.animator, new Controls(0, Flag: WeepingPuppet.IsMovingHash));
        foreach (var monitor in All<SusanneHallMonitor>())
            Add(monitor, monitor.gameObject, () => monitor.IsOut, () => monitor.animator, new Controls(SusanneHallMonitor.RushSpeedHash));
        foreach (var actor in All<HorrorActor>()) // the scares of the normal game share these
            Add(actor, actor.gameObject, () => true, () => actor.animator, default, true);
        foreach (var watcher in All<HorrorPitWatcherCue>())
            if (watcher.prop != null) Add(watcher.prop, watcher.prop.gameObject, () => true, () => null, default, true);
        if (isNew || _figures.Count != before) Plugin.Logger.LogInfo($"[monster] {_figures.Count} figures in this world");
        return true;

        void Add(Component part, GameObject body, Func<bool> isOut, Func<Animator> animator, Controls controls, bool isBent = false) =>
            _figures[SceneName.ByPath(part.transform)] = new Figure { Body = body, IsOut = () => part != null && isOut(), Animator = animator, Controls = controls, IsBent = isBent };
    }

    private Bones BonesOf(int source, Transform body)
    {
        if (!_bones.TryGetValue(source, out var bones)) _bones[source] = bones = new Bones(body); // usually while it's hidden and at rest
        return bones;
    }

    private static T[] All<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include);

    private static bool IsVisible(GameObject figure)
    {
        if (figure == null || !figure.activeInHierarchy) return false;
        var renderer = figure.GetComponentInChildren<Renderer>(false);
        return renderer != null && renderer.enabled;
    }

    private static void Add(List<Pose> poses, Transform at, Animator animator, int source, Controls controls, float scale = 1f, Bones bones = null)
    {
        var pose = new Pose { Id = at.GetHashCode(), Source = source, Position = at.position, Turn = at.rotation, Pace = 1f, Scale = scale, Bones = bones };
        if (animator != null && animator.isActiveAndEnabled)
        {
            var state = animator.IsInTransition(0) ? animator.GetNextAnimatorStateInfo(0) : animator.GetCurrentAnimatorStateInfo(0);
            (pose.State, pose.Progress) = (state.fullPathHash, state.loop ? state.normalizedTime % 1f : state.normalizedTime);
            pose.Pace = animator.speed;
            if (controls.Walk != 0) pose.Walk = animator.GetFloat(controls.Walk);
            if (controls.Rate != 0) pose.Rate = animator.GetFloat(controls.Rate);
            if (controls.Flag != 0) pose.Flag = animator.GetBool(controls.Flag);
        }

        poses.Add(pose);
    }

    private void Build(Copy copy, string owner)
    {
        var (source, controls) = SourceOf(copy.Source);
        copy.Controls = controls;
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
        if (copy.Source is not (ElfFromVent or Hunter) && !copy.IsGingerbread) // scene figures start invisible
            foreach (var renderer in body.GetComponentsInChildren<Renderer>(true)) (renderer.enabled, renderer.forceRenderingOff) = (true, false);

        copy.Animator = body.GetComponentInChildren<Animator>(true);
        if (copy.Animator != null)
        {
            copy.Animator.applyRootMotion = false;
            copy.Animator.fireEvents = false; // their scripts are gone
        }

        if (_figures.TryGetValue(copy.Source, out var figure) && figure.IsBent)
        {
            copy.Bones = new Bones(body.transform);
            if (copy.Animator != null) copy.Animator.enabled = false;
        }

        if (Plugin.Settings.MonsterNames && !copy.IsGingerbread)
        {
            copy.Label = Look.Label(root.transform, 1.1f);
            if (copy.Label != null) copy.Label.text = $"after {owner}";
        }

        var pose = copy.Track.Newest;
        root.transform.SetPositionAndRotation(pose.Position, pose.Turn);
        root.SetActive(true);
        if (copy.Bones != null && pose.Bent != null) copy.Bones.Apply(pose.Bent, 1f);
        else if (copy.Animator != null && pose.State != 0) copy.Animator.Play(pose.State, 0, pose.Progress);
        copy.Root = root;
        if (!copy.IsGingerbread) Plugin.Logger.LogInfo($"[monster] showing {source.name}, after {owner}, at {pose.Position.ToString()}");
    }

    private (GameObject, Controls) SourceOf(int source)
    {
        if (source == Hunter) return (_enemies == null || _enemies.enemyPrefab == null ? null : _enemies.enemyPrefab.gameObject, HunterControls);
        if (source is >= FirstGingerbread and <= LastGingerbread)
        {
            var visuals = SeasonalEvent.Active?.GingerbreadVisuals;
            return (visuals == null || visuals.Length == 0 ? null : visuals[(source - FirstGingerbread) % visuals.Length], GingerbreadControls);
        }

        var night = SeasonalEventNight.Instance;
        if (source == ElfFromVent) return (night == null ? null : night.elfPrefab.gameObject, ElfControls);
        return _figures.TryGetValue(source, out var figure) ? (figure.Body, figure.Controls) : (null, default);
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

        if (copy.Bones != null && copy.Animator != null) copy.Animator.enabled = target.Bent == null; // the bones didn't fit
        if (copy.Bones != null && target.Bent != null)
        {
            copy.Bones.Apply(target.Bent, 1f - Mathf.Exp(-BoneRate * Time.unscaledDeltaTime));
            return;
        }

        if (copy.Animator == null || target.State == 0) return;
        copy.Animator.speed = target.Pace;
        if (copy.Controls.Walk != 0) copy.Animator.SetFloat(copy.Controls.Walk, target.Walk);
        if (copy.Controls.Rate != 0) copy.Animator.SetFloat(copy.Controls.Rate, target.Rate);
        if (copy.Controls.Flag != 0) copy.Animator.SetBool(copy.Controls.Flag, target.Flag);
        if (copy.Animator.IsInTransition(0)) return;
        var state = copy.Animator.GetCurrentAnimatorStateInfo(0);
        if (state.fullPathHash != target.State) copy.Animator.CrossFadeInFixedTime(target.State, blend, 0);
        else if (!state.loop && Mathf.Abs(state.normalizedTime - target.Progress) > drift) copy.Animator.Play(target.State, 0, target.Progress);
    }
}
