using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.EasterEgg;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

// The clean room's cat. It lives in the host's game, petting and pulling it happen there too.
internal sealed class Cat : WorldPart
{
    private const int About = 180; // for SendLatest
    private const float FindInterval = 3f;
    private const float Near = 30f;
    private const float PullFor = 0.35f; // after the last message
    private const float Teleport = 3f;
    private const float BoneRate = 18f;

    private readonly Track<(Vector3 At, Quaternion Turn)> _track = new((a, b, t) =>
        (a.At - b.At).sqrMagnitude > Teleport * Teleport ? b : (Vector3.Lerp(a.At, b.At, t), Quaternion.Slerp(a.Turn, b.Turn, t)));
    private readonly PlaybackClock _clock = new();
    private readonly Dictionary<int, LexiKnockable> _knockables = new();
    private LexiCleanRoom _room;
    private LexiCat _cat;
    private Bones _bones;
    private BonePose _pose; // from the host, or null
    private AudioSource _voice; // plays the host's cat
    private (Vector3 Eye, Vector3 Forward, float Strength, float Until) _pull; // on the host
    private float _nextFind;

    public Cat(WorldSync world) : base(world) { }

    public override void Open() => Forget();

    public override void Close() => Forget();

    public override void Restored() => Forget();

    // Returns true if the host's game does it
    public bool OnPetting()
    {
        if (World.IsHost || World.IsApplying || _pose == null) return false;
        World.Begin(WorldMessage.CatPet);
        World.SendToOthers();
        return true;
    }

    public void OnSpeaking(LexiCat cat, AudioClip clip, string text)
    {
        if (!World.IsHost || !World.HasCompany || clip == null) return;
        var w = World.Begin(WorldMessage.CatVoice);
        w.Put(clip.name);
        w.Put(text ?? "");
        World.SendToOthers();
    }

    public void OnKnocked(LexiKnockable what, Vector3 velocity, Vector3 spin)
    {
        if (!World.IsHost || !World.HasCompany) return;
        var w = World.Begin(WorldMessage.CatKnock);
        w.Put(SceneName.ByPath(what.transform));
        w.Put(velocity);
        w.Put(spin);
        World.SendToOthers();
    }

    public override void Send(float now)
    {
        if (now >= _nextFind) Find(now);
        if (_cat == null || !_cat.gameObject.activeInHierarchy) return;
        if (!World.IsHost)
        {
            if (!_cat._bothered || Time.time - _cat._lastBotherCall > PullFor) return;
            var pull = World.Begin(WorldMessage.CatPull);
            pull.Put(_cat._dragEye);
            pull.Put(_cat._dragForward);
            pull.Put(_cat._dragStrength);
            World.SendLatest(About);
            return;
        }

        var at = _cat.transform;
        var isSeen = false;
        foreach (var (_, other) in World.Others) isSeen |= Vector3.Distance(other, at.position) < Near;
        if (!isSeen) return;
        _bones ??= new Bones(at);
        _ = _bones.Size; // notes which ones move
        var w = World.Begin(WorldMessage.CatPose);
        w.Put(now);
        w.Put(at.position);
        w.Put(at.rotation);
        _bones.Write(w);
        World.SendLatest(About);
    }

    public override void Tick(float now)
    {
        if (_cat == null) return;
        if (World.IsHost)
        {
            if (now >= _pull.Until) return;
            var pull = new VacuumPull { Eye = _pull.Eye, Forward = _pull.Forward, Strength = _pull.Strength };
            _cat.Bother(ref pull, _room.petting == null ? null : _room.petting._box);
            return;
        }

        if (_pose == null || _track.IsEmpty || !_cat.gameObject.activeInHierarchy) return;
        if (_room.enabled || _cat.animator.enabled) Lead();
        if (_cat._anchored) _cat.Unanchor(); // or it goes back to its place
        var (position, turn) = _track.At(_clock.Show(now));
        _cat.transform.SetPositionAndRotation(position, turn);
        _bones.Apply(_pose, 1f - Mathf.Exp(-BoneRate * Time.unscaledDeltaTime));
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.CatPose when !World.IsHost:
                var (sent, at, turn) = (r.GetFloat(), r.GetVector(), r.GetTurn());
                if (_cat == null || !float.IsFinite(sent) || !at.IsFinite()) return true;
                if (_clock.Hear(sent, Time.unscaledTime)) _track.Clear();
                _track.Add(sent, (at, turn));
                _pose = Bones.Read(r);
                return true;
            case WorldMessage.CatVoice when !World.IsHost:
                Say(r.GetString(), r.GetString());
                return true;
            case WorldMessage.CatKnock when !World.IsHost:
                var (key, velocity, spin) = (r.GetInt(), r.GetVector(), r.GetVector());
                if (velocity.IsFinite() && spin.IsFinite() && _knockables.TryGetValue(key, out var what) && what != null) World.Apply(() => what.Knock(velocity, spin));
                return true;
            case WorldMessage.CatPet when World.IsHost:
                if (_cat != null && _cat.isActiveAndEnabled) World.Apply(() => _cat.Pet());
                return true;
            case WorldMessage.CatPull when World.IsHost:
                _pull = (r.GetVector(), r.GetVector(), r.GetFloat(), Time.unscaledTime + PullFor);
                if (!_pull.Eye.IsFinite() || !_pull.Forward.IsFinite() || !float.IsFinite(_pull.Strength)) _pull = default;
                return true;
            default:
                return false;
        }
    }

    // Stops the cat's own behavior
    private void Lead()
    {
        if (_room.enabled)
        {
            _room.StopActivity(false);
            _room.StopHunt();
            _room.StopAllCoroutines();
            _room.enabled = false;
            Plugin.Logger.LogInfo("[cat] follows the host's now");
        }

        (_cat.OnPetted, _cat.OnScared, _cat.OnDragStarted) = (null, null, null); // they would start it again
        (_cat._chainActive, _cat._hasLookTarget, _cat._lookWeight) = (false, false, 0f); // already in the host's bones
        _cat.animator.enabled = false;
        if (_voice != null) return;
        var own = _cat.voice;
        if (own == null) return;
        _voice = _cat.gameObject.AddComponent<AudioSource>();
        _voice.playOnAwake = false;
        _voice.outputAudioMixerGroup = own.outputAudioMixerGroup;
        _voice.spatialBlend = own.spatialBlend;
        _voice.rolloffMode = own.rolloffMode;
        _voice.minDistance = own.minDistance;
        _voice.maxDistance = own.maxDistance;
        _voice.volume = own.volume;
        own.mute = true; // or it complains by itself when pulled
    }

    private void Say(string name, string text)
    {
        if (_cat == null || !_cat.isActiveAndEnabled || _pose == null) return;
        var clip = _cat.purrClip != null && _cat.purrClip.name == name ? _cat.purrClip : Named(_cat.meowClips) ?? Named(_cat.hissClips);
        if (clip == null) return;
        if (_voice != null) _voice.PlayOneShot(clip);
        World.Apply(() => _cat.Speak(clip, text));

        AudioClip Named(Il2CppInterop.Runtime.InteropTypes.Arrays.Il2CppReferenceArray<AudioClip> clips)
        {
            if (clips != null) foreach (var one in clips) if (one != null && one.name == name) return one;
            return null;
        }
    }

    private void Find(float now)
    {
        _nextFind = now + FindInterval;
        if (_room != null && _cat != null) return;
        _room = Object.FindAnyObjectByType<LexiCleanRoom>(FindObjectsInactive.Include);
        _cat = _room == null ? null : _room.cat;
        if (_cat == null) return;
        _bones = new Bones(_cat.transform);
        _knockables.Clear();
        foreach (var what in Object.FindObjectsByType<LexiKnockable>(FindObjectsInactive.Include)) _knockables[SceneName.ByPath(what.transform)] = what;
    }

    private void Forget()
    {
        (_room, _cat, _bones, _pose, _pull, _nextFind) = (null, null, null, null, default, 0f);
        _track.Clear();
        _knockables.Clear();
    }
}
