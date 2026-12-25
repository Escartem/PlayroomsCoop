using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using TwoPixels.DayTime;
using TwoPixels.Enemy;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

// Keeps everyone in the host's world. Guests open a copy of it, all changes go through the host,
// and only the host saves.
internal sealed partial class WorldSync : IDisposable
{
    private const float SendInterval = 0.1f, ClockInterval = 0.5f;
    private const float SettleTime = 2f; // after loading
    private const float CheckInterval = 5f; // for number changes without an event
    private const int MaxFailures = 3;

    private readonly Session _session;
    private readonly NetDataWriter _writer = new();
    private readonly List<(int Id, Vector3 At)> _others = new();
    private readonly List<WorldPart> _parts;
    private readonly Dictionary<WorldPart, int> _failures = new();
    private Il2CppSystem.Action<Il2CppSystem.Action> _noJumpscare;
    private DayTimeService _clock;
    private EnemyService _enemies;
    private float _nextSend, _nextCheck, _openSince, _awaySince;
    private bool _open, _applying, _writing, _restoring, _disposed;

    public readonly RoomBalls Balls;
    public readonly LooseBalls Loose;
    public readonly Gifts Gifts;
    public readonly Vents Vents;
    public readonly Machines Machines;
    public readonly Cookies Cookies;
    public readonly Scares Scares;
    public readonly Payouts Payouts;
    public readonly Boosts Boosts;

    // Null when not connected. The hooks use this.
    public static WorldSync Current { get; private set; }

    // Like Current, but also null outside of the world and while reloading
    public static WorldSync Shared => Current is { _open: true, _restoring: false } world ? world : null;

    // True while playing in someone else's world
    public static bool IsGuest => WorldCopy.IsCopy && Current is { IsHost: false };

    public bool IsHost => _session.Transport.IsHost;
    public bool IsOpen => _open;

    // True while repeating another player's action, so hooks don't send it again
    public bool IsApplying => _applying;

    // True while writing others' numbers into the game
    public bool IsWriting => _writing;

    // How often the last save was loaded
    public int Era => IsHost ? _host.Era : _guest.Era;

    public bool HasCompany => _open && (IsHost ? _guests.Count > 0 : _session.Transport.AnyoneThere);

    // One line for the panel
    public string Status { get; private set; } = "";

    public BallService BallService { get; private set; }

    public IReadOnlyList<(int Id, Vector3 At)> Others => _others;

    // This player's camera, or null
    public Transform Viewer
    {
        get
        {
            var player = PersistentPlayer.Instance;
            var eyes = player == null ? null : player.CameraInteractTransform;
            return eyes == null ? null : eyes; // destroyed objects become a real null
        }
    }

    public WorldSync(Session session)
    {
        _session = session;
        _parts = new()
        {
            (Balls = new RoomBalls(this)), (Gifts = new Gifts(this)), (Vents = new Vents(this)),
            (Machines = new Machines(this)), (Loose = new LooseBalls(this)), (Cookies = new Cookies(this)), (Scares = new Scares(this)),
            (Payouts = new Payouts(this)), (Boosts = new Boosts(this)), new Doors(this), new Chairs(this),
        };
        session.World += OnMessage;
        session.Transport.Joined += OnJoined;
        session.Transport.Left += OnLeft;
        GameNumbers.StatisticChanged += OnStatistic;
        Current = this;
    }

    public void Dispose()
    {
        if (_disposed) return;
        _disposed = true;
        GameNumbers.StatisticChanged -= OnStatistic;
        if (Current == this) Current = null;
        if (_open) EachPart(x => x.Close());
        if (!IsHost) WorldCopy.Exit();
    }

    public void Tick()
    {
        _applying = _writing = false; // in case the last frame threw
        var inWorld = WorldCopy.InWorld && WorldCopy.IsCopy != IsHost;
        if (!inWorld) _awaySince = Time.unscaledTime;
        if (inWorld && !_open && FindServices() && (IsHost || HasLoaded())) Open();
        else if (!inWorld && _open) Close();

        _others.Clear();
        foreach (var (id, position) in _session.Others)
            if (!IsHost || _guests.ContainsKey(id)) _others.Add((id, position));
        if (_open)
        {
            var now = Time.unscaledTime;
            EachPart(x => x.Tick(now));
        }

        if (IsHost) TickHost();
        else TickGuest();
    }

    // No other player is closer
    public bool IsNearest(Vector3 at)
    {
        var viewer = Viewer;
        if (viewer == null) return _others.Count == 0;
        var mine = Vector3.Distance(viewer.position, at);
        foreach (var (_, other) in _others) if (Vector3.Distance(other + Vector3.up, at) < mine) return false;
        return true;
    }

    public string NameOf(int player) => _session.NameOf(player);

    // Called by hooks

    public void OnNightOver()
    {
        if (!_open || _applying) return;
        Begin(WorldMessage.NightOver);
        SendToOthers();
    }

    public void OnDied(string killer)
    {
        if (!_open || _applying) return;
        Begin(WorldMessage.Died);
        _writer.Put(Plugin.Settings.PlayerName);
        _writer.Put(killer ?? "");
        SendToOthers();
    }

    // Before the last save loads. Numbers that change by that aren't sent.
    public void OnRestoring()
    {
        _restoring = true;
        if (_open) EachPart(x => x.Restoring());
    }

    // The last save is loaded after a death
    public void OnRestored()
    {
        _restoring = false;
        if (!_open || _reloading) return;
        Balls.DropUnsent();
        _guesses.Clear();
        if (IsHost)
        {
            WriteNumbers(_host.Restored(GameNumbers.ReadAll()));
            _sentAll = false;
        }
        else WriteNumbers(_guest.Restored(GameNumbers.ReadAll()));

        EachPart(x => x.Restored());
        TakeLater();
    }

    private bool FindServices()
    {
        if (_clock == null) _clock = UnityEngine.Object.FindAnyObjectByType<DayTimeService>();
        if (_enemies == null) _enemies = UnityEngine.Object.FindAnyObjectByType<EnemyService>();
        if (BallService == null) BallService = UnityEngine.Object.FindAnyObjectByType<BallService>();
        return GameNumbers.Find() && _clock != null && _enemies != null && BallService != null;
    }

    private void Open()
    {
        _open = true;
        _openSince = Time.unscaledTime;
        _nextCheck = _openSince + CheckInterval;
        _guesses.Clear();
        _failures.Clear();
        FindTvs();
        EachPart(x => x.Open());
        if (IsHost) OpenHost();
        else OpenGuest();
    }

    private void Close()
    {
        EachPart(x => x.Close());
        _open = false;
        if (IsHost) CloseHost();
        else if (!_sentHome) CoopNet.Instance.LeaveSoon("You left the host's world");
    }

    private void OnJoined(int id)
    {
        if (!IsHost) _asked = false;
    }

    private void OnLeft(int id)
    {
        _waiting.Remove(id);
        _guests.Remove(id);
        _host.Forget(id);
        if (!IsHost) _hostPhase = -1;
        else if (_open) EachPart(x => x.PlayerLeft(id));
    }

    private void OnMessage(int from, NetDataReader r)
    {
        if (!r.TryGetByte(out var type)) return;
        var message = (WorldMessage)type;
        if (IsHost) OnGuestMessage(from, message, r);
        else OnHostMessage(message, r);
    }

    private void OnSharedMessage(int from, WorldMessage message, NetDataReader r)
    {
        // Not everyone is back at the last save at the same moment
        if (message is WorldMessage.Balls or WorldMessage.BallBack or WorldMessage.Loose or WorldMessage.LooseGone
            or WorldMessage.GoldRise or WorldMessage.GoldMove or WorldMessage.GoldTurned)
        {
            var era = r.PeekInt();
            if (era > Era) KeepForLater(r);
            if (era != Era) return;
            r.GetInt();
        }

        switch (message)
        {
            case WorldMessage.NightOver:
                EndNight();
                break;
            case WorldMessage.Died:
                Die(r.GetString(), r.GetString());
                break;
            default:
                foreach (var part in _parts)
                {
                    var taken = false;
                    Guarded(part, () => taken = part.Read(message, from, r));
                    if (taken) break;
                }

                break;
        }
    }

    private void EndNight()
    {
        var night = SeasonalEventNight.Instance;
        if (night != null && night.IsNight && !night.IsEnding) Apply(night.EndNight);
    }

    private void Die(string name, string killer)
    {
        CoopNet.Instance.Say($"{name} was caught, the day starts over");
        _noJumpscare ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Il2CppSystem.Action>>(new Action<Il2CppSystem.Action>(next => next.Invoke()));
        Apply(() => _enemies.TriggerDeathFlow(_noJumpscare, killer));
        if (IsHost && !_enemies.IsDeathFlowActive) OnReset(); // the host can't die right now, so resend the world
    }

    // Repeats another player's action without sending it again
    public void Apply(Action action)
    {
        var before = SetApplying(true);
        try
        {
            action();
        }
        finally
        {
            SetApplying(before);
        }
    }

    // For hooks that can't use Apply. Returns the old value, which has to be put back.
    // On a guest, money that changed in between is reset, the host earns it too.
    public bool SetApplying(bool on)
    {
        var before = _applying;
        var isGuest = _open && !IsHost && !_writing && !_restoring && on != before;
        if (isGuest && on) NoteMoney(); // changes until now are this player's
        _applying = on;
        if (isGuest && !on)
            foreach (var (key, value) in GameNumbers.ReadMoney())
                if (_guest.Value(key) is var right && right != value) GameNumbers.Write(key, right);
        return before;
    }

    private void EachPart(Action<WorldPart> action)
    {
        foreach (var part in _parts) Guarded(part, () => action(part));
    }

    // Turns off parts that keep failing. The room balls always stay on.
    private void Guarded(WorldPart part, Action action)
    {
        var failures = _failures.GetValueOrDefault(part);
        if (failures >= MaxFailures && part != Balls) return;
        try
        {
            action();
        }
        catch (Exception e)
        {
            _failures[part] = ++failures;
            if (failures > MaxFailures) return;
            var isOff = failures == MaxFailures && part != Balls;
            Plugin.Logger.LogError($"[world] {part.GetType().Name} failed{(isOff ? " again, so they aren't shared any more" : "")}: {e}");
        }
    }

    private static void Guarded(string what, Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[world] can't {what}: {e}");
            CoopNet.Instance.Say($"Couldn't {what}, see BepInEx\\LogOutput.log");
        }
    }

    // The writer is shared, so send it before starting another
    public NetDataWriter Begin(WorldMessage message)
    {
        Session.StartWorldPacket(_writer);
        _writer.Put((byte)message);
        return _writer;
    }

    // For data that is sent all the time and may get lost
    public void SendLatest(int about) => _session.Transport.SendLatest(_writer, about);

    public void SendTo(int player) => _session.Transport.SendSure(_writer, only: player);

    // Guests send to the host, who passes it on
    public void SendToOthers() => SendToOthers(ITransport.Everyone);

    private void SendToOthers(int except)
    {
        if (!IsHost) _session.Transport.SendSure(_writer);
        else foreach (var guest in _guests.Keys) if (guest != except) _session.Transport.SendSure(_writer, only: guest);
    }
}
