using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Collectables;
using UnityEngine;

namespace PlayroomsCoop;

// Birds and gingerbreads living in the clean room. The host's game moves them.
internal sealed class RoomFigures : WorldPart
{
    private const int About = 190; // for SendLatest, plus the packet
    private const int MaxPackets = 8;
    private const int PacketSize = 850; // bytes, has to fit into one packet
    private const int FigureSize = 26;
    private const float FindInterval = 5f;
    private const float Near = 25f;
    private const float Teleport = 3f;

    private readonly Dictionary<int, Figure> _figures = new();
    private readonly PlaybackClock _clock = new();
    private float _nextFind;

    private sealed class Figure
    {
        public Transform At;
        public Animator Animator;
        public AnimatorCopy Copy;
        public Renderer Looks;
        public SparrowBrain Bird; // or a gingerbread
        public SeasonalGingerbread Gingerbread;
        public AnimatorPose Pose; // from the host
        public bool IsNew, IsVisible, IsLed;
        public readonly Track<(Vector3 At, Quaternion Turn)> Track = new((a, b, t) =>
            (a.At - b.At).sqrMagnitude > Teleport * Teleport ? b : (Vector3.Lerp(a.At, b.At, t), Quaternion.Slerp(a.Turn, b.Turn, t)));

        // Null until the animator can be read
        public AnimatorCopy Ready => Copy ??= Animator != null && Animator.isActiveAndEnabled && Animator.isInitialized ? new AnimatorCopy(Animator) : null;
    }

    public RoomFigures(WorldSync world) : base(world) { }

    public override void Open() => Forget();

    public override void Close() => Forget();

    public override void Restored() => Forget();

    public override void Send(float now)
    {
        if (now >= _nextFind) Find(now);
        if (!World.IsHost || !World.HasCompany) return;
        var part = new List<(int, Figure)>();
        var (size, packet) = (0, 0);
        foreach (var (id, figure) in _figures)
        {
            if (figure.At == null || !figure.At.gameObject.activeInHierarchy || figure.Ready == null || !IsSeen(figure.At.position)) continue;
            size += FigureSize + figure.Copy.Size;
            if (size > PacketSize)
            {
                SendPart(now, part, packet++);
                if (packet == MaxPackets) return;
                size = FigureSize + figure.Copy.Size;
            }

            part.Add((id, figure));
        }

        if (part.Count > 0) SendPart(now, part, packet);
    }

    private bool IsSeen(Vector3 at)
    {
        foreach (var (_, other) in World.Others) if (Vector3.Distance(other, at) < Near) return true;
        return false;
    }

    private void SendPart(float now, List<(int Id, Figure Figure)> part, int packet)
    {
        var w = World.Begin(WorldMessage.RoomFigures);
        w.Put(now);
        w.Put((byte)part.Count);
        foreach (var (id, figure) in part)
        {
            w.Put(id);
            w.Put(figure.Looks == null || (figure.Looks.enabled && !figure.Looks.forceRenderingOff));
            w.Put(figure.At.position);
            w.Put(figure.At.rotation);
            figure.Copy.Write(w);
        }

        World.SendLatest(About + packet);
        part.Clear();
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.RoomFigures) return false;
        if (World.IsHost) return true;
        var sent = r.GetFloat();
        if (!float.IsFinite(sent)) return true;
        if (_clock.Hear(sent, Time.unscaledTime)) foreach (var old in _figures.Values) old.Track.Clear();
        for (var left = r.GetByte(); left > 0; left--)
        {
            var (id, isVisible, at, turn, pose) = (r.GetInt(), r.GetBool(), r.GetVector(), r.GetTurn(), AnimatorCopy.Read(r));
            if (!at.IsFinite()) continue;
            if (!_figures.TryGetValue(id, out var figure))
            {
                if (LogLimit.Allows($"no figure {id}")) Plugin.Logger.LogWarning($"[room] the host's {id} isn't here");
                continue;
            }

            figure.Track.Add(sent, (at, turn));
            (figure.Pose, figure.IsVisible, figure.IsNew) = (pose, isVisible, true);
        }

        return true;
    }

    public override void Tick(float now)
    {
        if (World.IsHost || _figures.Count == 0) return;
        var time = _clock.Show(now);
        foreach (var figure in _figures.Values)
        {
            if (figure.Pose == null || figure.Track.IsEmpty || figure.At == null || !figure.At.gameObject.activeInHierarchy) continue;
            if (!figure.IsLed) Lead(figure);
            if (figure.Gingerbread != null && !figure.Gingerbread.IsAtHome) continue; // this player called it
            var (at, turn) = figure.Track.At(time);
            figure.At.SetPositionAndRotation(at, turn);
            if (!figure.IsNew || figure.Ready == null) continue;
            figure.IsNew = false;
            figure.Copy.Show(figure.Pose);
            if (figure.Gingerbread != null && figure.Looks != null && figure.Looks.forceRenderingOff == figure.IsVisible) figure.Gingerbread.SetHidden(!figure.IsVisible);
        }
    }

    // Stops its own behavior
    private static void Lead(Figure figure)
    {
        figure.IsLed = true;
        if (figure.Bird != null)
        {
            var bird = figure.Bird;
            bird.enabled = false;
            if (bird._flight != null)
            {
                bird._flight.Cancel();
                bird._flight.enabled = false;
            }

            if (bird._animator != null) bird._animator.enabled = false;
            return;
        }

        var mood = SeasonalGingerbreadMood._instance; // shared by all of them
        if (mood != null && mood.enabled)
        {
            mood.enabled = false;
            mood.StopAllCoroutines();
        }

        var walker = figure.Gingerbread.Walker;
        if (walker == null) return;
        walker.enabled = false;
        (walker._moving, walker._flying) = (false, false);
    }

    private void Find(float now)
    {
        _nextFind = now + FindInterval;
        var (birds, gingerbreads) = (0, 0);
        foreach (var bird in Object.FindObjectsByType<SparrowBrain>(FindObjectsInactive.Include))
        {
            if (bird.GetComponent<CollectablePickup>() != null) continue; // not found yet
            birds++;
            Add(SceneName.ByPath(bird.transform), bird.transform, bird.GetComponentInChildren<Animator>(true)).Bird = bird;
        }

        foreach (var gingerbread in Object.FindObjectsByType<SeasonalGingerbread>(FindObjectsInactive.Include))
        {
            if (gingerbread.Role != SeasonalGingerbreadRole.Display) continue;
            gingerbreads++;
            Add(gingerbread.Number, gingerbread.transform, gingerbread.animator).Gingerbread = gingerbread;
        }

        foreach (var id in _figures.Where(x => x.Value.At == null).Select(x => x.Key).ToArray()) _figures.Remove(id);
        if (LogLimit.Allows($"room figures {birds} {gingerbreads}")) Plugin.Logger.LogInfo($"[room] {birds} birds and {gingerbreads} gingerbreads can live in the clean room");

        Figure Add(int id, Transform at, Animator animator)
        {
            if (_figures.TryGetValue(id, out var known) && known.At != null) return known;
            return _figures[id] = new Figure { At = at, Animator = animator, Looks = at.GetComponentInChildren<Renderer>(true) };
        }
    }

    private void Forget()
    {
        _figures.Clear();
        _nextFind = 0f;
    }
}
