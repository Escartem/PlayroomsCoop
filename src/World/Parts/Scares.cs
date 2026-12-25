using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.EasterEgg;
using TwoPixels.LightSystem;
using UnityEngine;

namespace PlayroomsCoop;

// The harmless scares, like lamps going out. They play for everyone.
// If there's a figure, Monsters shows it and only the scream comes from here.
internal sealed class Scares : WorldPart
{
    private const float GlitchReach = 20f;
    private const float SplashSoundInterval = 0.25f;

    private readonly Dictionary<int, SeasonalMallCue> _cues = new();
    private readonly Dictionary<int, LightGroupLight> _lamps = new();
    private readonly Dictionary<int, SeasonalEscalator> _escalators = new();
    private readonly Dictionary<string, AudioClip> _clips = new();
    private readonly Dictionary<int, HorrorApparitionCue> _apparitions = new(); // normal game
    private readonly HashSet<int> _playing = new(); // started by another player
    private bool _found;
    private float _nextSplashSound;

    // True for rattles that are sent as a scare, so Vents skips them
    public bool IsStarting { get; private set; }

    public Scares(WorldSync world) : base(world) { }

    public override void Open() => Close();

    public override void Close()
    {
        _found = false;
        _cues.Clear();
        _lamps.Clear();
        _escalators.Clear();
        _apparitions.Clear();
        _playing.Clear();
    }

    public override void Restored() => _playing.Clear();

    public override void Tick(float now) => IsStarting = false; // in case the scare failed to start

    public void OnStarting(SeasonalMallCue cue) => IsStarting = cue.scare != null && cue.scare.TryCast<SeasonalVentRattleAction>() != null;

    public void OnStarted(SeasonalMallCue cue)
    {
        IsStarting = false;
        var scare = cue.scare;
        if (World.IsApplying || !cue._playing || scare == null) return;
        var w = World.Begin(WorldMessage.Cue);
        w.Put(SceneName.ByPath(cue.transform));
        if (Write(w, scare)) World.SendToOthers();
    }

    public void OnEnded(SeasonalMallCue cue)
    {
        if (World.IsApplying) return;
        World.Begin(WorldMessage.CueEnd).Put(SceneName.ByPath(cue.transform));
        World.SendToOthers();
    }

    public void OnSplash(SeasonalBallWakeAction wake, Vector3 at)
    {
        if (World.IsApplying) return;
        var w = World.Begin(WorldMessage.Splash);
        w.Put(SceneName.ByPath(wake.transform));
        w.Put(at);
        World.SendToOthers();
    }

    public void OnGlitch(float duration, float impulse, AudioClip clip, float volume)
    {
        if (World.IsApplying || World.Viewer is not { } viewer) return;
        var w = World.Begin(WorldMessage.Glitch);
        w.Put(viewer.position);
        w.Put(duration);
        w.Put(impulse);
        w.Put(clip == null ? "" : clip.name);
        w.Put(volume);
        World.SendToOthers();
    }

    // Monsters shows the figure
    public void OnScream(HorrorApparitionCue cue)
    {
        var (source, screams, which) = (cue.screamSource, cue.screams, cue._lastScreamIndex);
        if (World.IsApplying || source == null || screams == null || which < 0 || which >= screams.Length || screams[which] == null) return;
        var w = World.Begin(WorldMessage.Scream);
        w.Put(SceneName.ByPath(cue.transform));
        w.Put((byte)which);
        w.Put(source.transform.position);
        World.SendToOthers();
    }

    private void Scream(int key, int which, Vector3 at)
    {
        FindAll();
        if (!at.IsFinite() || !_apparitions.TryGetValue(key, out var cue) || cue == null || cue.screamSource == null) return;
        var screams = cue.screams;
        if (screams == null || which >= screams.Length || screams[which] == null) return;

        // With its own source, this player's scare may need the other one
        var own = cue.screamSource;
        var source = new GameObject("CoopScream").AddComponent<AudioSource>();
        source.transform.position = at;
        source.outputAudioMixerGroup = own.outputAudioMixerGroup;
        source.spatialBlend = 1f;
        source.rolloffMode = own.rolloffMode;
        source.minDistance = own.minDistance;
        source.maxDistance = own.maxDistance;
        source.PlayOneShot(screams[which], cue.screamVolume);
        Object.Destroy(source.gameObject, screams[which].length + 0.5f);
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Cue:
                var key = r.GetInt();
                if (FindCue(key) is { _playing: false, scare: not null } cue && Prepare(cue.scare, r))
                {
                    cue.scare._sceneEnd = Time.time + SeasonalMallCue.SceneSeconds;
                    World.Apply(cue.scare.Play);
                    _playing.Add(key);
                }

                return true;
            case WorldMessage.CueEnd:
                var ended = r.GetInt();
                if (_playing.Remove(ended) && FindCue(ended) is { _playing: false, scare: not null } over) World.Apply(over.scare.Stop);
                return true;
            case WorldMessage.Scream:
                Scream(r.GetInt(), r.GetByte(), r.GetVector());
                return true;
            case WorldMessage.Splash:
                var (which, at) = (r.GetInt(), r.GetVector());
                if (!at.IsFinite() || FindWake(which) is not { } wake) return true;
                World.Apply(() =>
                {
                    if (!wake._coloured) wake.Colour();
                    wake.Splash(at);
                    if (Time.unscaledTime < _nextSplashSound) return;
                    _nextSplashSound = Time.unscaledTime + SplashSoundInterval;
                    wake.PlayAt(at);
                });
                return true;
            case WorldMessage.Glitch:
                var (where, duration, impulse, clip, volume) = (r.GetVector(), r.GetFloat(), r.GetFloat(), r.GetString(), r.GetFloat());
                var near = World.Viewer is { } viewer ? 1f - Vector3.Distance(viewer.position, where) / GlitchReach : 0f;
                if (!(near > 0f)) return true;
                World.Apply(() => HorrorGlitchEffect.Play(Mathf.Clamp(duration, 0f, 3f), impulse * near, FindClip(clip), volume * near, 0));
                return true;
            default:
                return false;
        }
    }

    // Writes the scare's random choices. Returns false if it isn't shared.
    private static bool Write(NetDataWriter w, SeasonalMallScareAction scare)
    {
        if (scare.TryCast<SeasonalLampWaveAction>() is { } wave)
        {
            var lamps = wave._lamps;
            w.Put((ushort)lamps.Count);
            for (var i = 0; i < lamps.Count; i++) w.Put(SceneName.ByPosition(lamps[i].transform));
        }
        else if (scare.TryCast<SeasonalVentEyesAction>() is { } eyes)
        {
            if (eyes._vent == null) return false;
            w.Put(eyes._vent.InsidePosition);
            w.Put(eyes._height);
            w.Put(eyes._half);
        }
        else if (scare.TryCast<SeasonalVentRattleAction>() is { } rattle)
        {
            if (rattle._vent == null) return false;
            w.Put(rattle._vent.InsidePosition);
        }
        else if (scare.TryCast<SeasonalEscalatorStallAction>() is { } stall)
        {
            if (stall._escalator == null) return false;
            w.Put(SceneName.ByPosition(stall._escalator.transform));
        }
        else if (scare.TryCast<SeasonalAnchorSoundAction>() is { } sound) w.Put(sound._position);
        else return scare.TryCast<SeasonalFakeClosingAction>() != null;
        return true;
    }

    // Repeats the other game's choices
    private bool Prepare(SeasonalMallScareAction scare, NetDataReader r)
    {
        if (scare.TryCast<SeasonalLampWaveAction>() is { } wave)
        {
            wave._lamps.Clear();
            for (var left = r.GetUShort(); left > 0; left--)
                if (_lamps.TryGetValue(r.GetInt(), out var lamp) && lamp != null) wave._lamps.Add(lamp);
            return wave._lamps.Count > 0;
        }

        if (scare.TryCast<SeasonalVentEyesAction>() is { } eyes)
        {
            (eyes._vent, eyes._height, eyes._half) = (Vents.Find(r.GetVector()), r.GetFloat(), r.GetFloat());
            return eyes._vent != null;
        }

        if (scare.TryCast<SeasonalVentRattleAction>() is { } rattle) return (rattle._vent = Vents.Find(r.GetVector())) != null;
        if (scare.TryCast<SeasonalEscalatorStallAction>() is { } stall)
        {
            stall._escalator = _escalators.GetValueOrDefault(r.GetInt());
            return stall._escalator != null;
        }

        if (scare.TryCast<SeasonalAnchorSoundAction>() is { } sound)
        {
            sound._position = r.GetVector();
            return sound._position.IsFinite();
        }

        if (scare.TryCast<SeasonalFakeClosingAction>() is not { } closing) return false;
        closing._music = SeasonalEventMusic.Current;
        return closing._music != null;
    }

    private SeasonalMallCue FindCue(int key)
    {
        FindAll();
        return _cues.TryGetValue(key, out var found) && found != null && found.isActiveAndEnabled ? found : null;
    }

    private void FindAll()
    {
        if (_found) return;
        _found = true;
        foreach (var cue in Object.FindObjectsByType<SeasonalMallCue>(FindObjectsInactive.Include)) _cues[SceneName.ByPath(cue.transform)] = cue;
        foreach (var lamp in Object.FindObjectsByType<LightGroupLight>(FindObjectsInactive.Include)) _lamps[SceneName.ByPosition(lamp.transform)] = lamp;
        foreach (var escalator in Object.FindObjectsByType<SeasonalEscalator>(FindObjectsInactive.Include)) _escalators[SceneName.ByPosition(escalator.transform)] = escalator;
        foreach (var cue in Object.FindObjectsByType<HorrorApparitionCue>(FindObjectsInactive.Include)) _apparitions[SceneName.ByPath(cue.transform)] = cue;
        Plugin.Logger.LogInfo($"[scare] {_cues.Count + _apparitions.Count} scares, {_lamps.Count} lamps and {_escalators.Count} escalators known");
    }

    private SeasonalBallWakeAction FindWake(int key)
    {
        FindAll();
        foreach (var cue in _cues.Values)
            if (cue != null && cue.scare != null && cue.scare.TryCast<SeasonalBallWakeAction>() is { } wake && SceneName.ByPath(wake.transform) == key) return wake;
        return null;
    }

    private AudioClip FindClip(string name)
    {
        if (name.Length == 0) return null;
        if (_clips.TryGetValue(name, out var clip) && clip != null) return clip;
        foreach (var loaded in Resources.FindObjectsOfTypeAll<AudioClip>())
            if (loaded.name == name) return _clips[name] = loaded;
        return null;
    }
}
