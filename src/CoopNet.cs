using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Il2CppInterop.Runtime.Attributes;
using TwoPixels.BackroomCleaner;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

public enum NetMode { Off, Host, Join, Loopback }

// Runs the current session. CoopMenu starts it, or Mode in the config file.
public class CoopNet : MonoBehaviour
{
    private const float EchoDelay = 3f;
    private const float NoticeTime = 6f;
    private const float GoodbyeTime = 0.5f; // max delay when closing the game
    private static readonly Vector3 EchoOffset = new(1.5f, 0f, 0f);

    private readonly Queue<(float Time, PlayerState State)> _echo = new();
    private readonly Monsters _monsters = new();
    private readonly Dazzle _dazzle = new();
    private Session _session;
    private Session _echoSession; // fake second player for testing alone
    private WorldSync _world;
    private bool _leaving;
    private string _leaveBecause;
    private bool _alone;
    private bool _ranInBackground;
    private string _notice;
    private float _noticeUntil;

    public CoopNet(IntPtr pointer) : base(pointer) { }

    internal static CoopNet Instance { get; private set; }

    // The address in relay.txt, or null
    internal static string Relay { get; private set; }

    internal bool Active { [HideFromIl2Cpp] get => _session != null; }
    internal Monsters Monsters { [HideFromIl2Cpp] get => _monsters; }
    internal string Status { [HideFromIl2Cpp] get => _session?.Transport.Status; }
    internal string RoomCode { [HideFromIl2Cpp] get => _session?.Transport is RelayTransport { Open: true } r ? r.Code : null; }
    internal string World { [HideFromIl2Cpp] get => _world?.Status ?? ""; }
    internal string Players { [HideFromIl2Cpp] get => _session == null ? "" : string.Join(", ", _session.Players); }
    internal string Notice { [HideFromIl2Cpp] get => Time.unscaledTime < _noticeUntil ? _notice : null; }

    [HideFromIl2Cpp]
    internal void HostRoom() => Begin(RelayTransport.Host(Relay, Session.Version));

    [HideFromIl2Cpp]
    internal void JoinRoom(string code) => Begin(RelayTransport.Join(Relay, code, Session.Version));

    // Uses the relay if there is one, so this also tests the connection
    [HideFromIl2Cpp]
    internal void TryAlone()
    {
        ITransport net = Relay != null
            ? RelayTransport.Host(Relay, Session.Version)
            : UdpTransport.Host(Plugin.Settings.Port, UdpKey, localOnly: true);
        Begin(net, alone: true);
    }

    [HideFromIl2Cpp]
    internal void Leave() => Leave(TimeSpan.Zero);

    [HideFromIl2Cpp]
    private void Leave(TimeSpan wait)
    {
        try
        {
            _world?.Dispose();
        }
        catch (Exception e) // the scene may be half gone
        {
            Plugin.Logger.LogWarning($"[world] leaving: {e.Message}");
        }

        _session?.End(wait);
        _echoSession?.Dispose();
        if (_session != null) RunInBackground(_ranInBackground);
        (_session, _echoSession, _world, _alone, _leaving, _leaveBecause) = (null, null, null, false, false, null);
        _monsters.Reset();
        _dazzle.Clear();
        _echo.Clear();
    }

    // Leaves at the end of the frame, for calls from inside the session
    [HideFromIl2Cpp]
    internal void LeaveSoon(string because) => (_leaving, _leaveBecause) = (true, because);

    [HideFromIl2Cpp]
    internal void Say(string text, bool mustSee = false)
    {
        Plugin.Logger.LogInfo($"[net] {text}");
        (_notice, _noticeUntil) = (text, Time.unscaledTime + NoticeTime);
        CoopMenu.Instance?.Show(text, mustSee);
    }

    [HideFromIl2Cpp]
    private static string ReadRelay()
    {
        var file = Path.Combine(Path.GetDirectoryName(typeof(CoopNet).Assembly.Location)!, "relay.txt");
        var address = File.Exists(file) ? File.ReadAllText(file).Trim() : "";
        return address.Length > 0 ? address : null;
    }

    private static string UdpKey => $"{Session.Version}:{Plugin.Settings.Password}";

    private void Start()
    {
        Instance = this;
        Relay = ReadRelay();
        var cfg = Plugin.Settings;
        Plugin.Logger.LogInfo($"[net] mode {cfg.Mode}, relay {(Relay == null ? "not set" : "set")}, game version {Application.version}");
        switch (cfg.Mode)
        {
            case NetMode.Host:
                Begin(UdpTransport.Host(cfg.Port, UdpKey, localOnly: false));
                break;
            case NetMode.Join:
                Begin(UdpTransport.Join(cfg.Address, cfg.Port, UdpKey));
                break;
            case NetMode.Loopback:
                TryAlone();
                break;
        }
    }

    private void Update()
    {
        try
        {
            WorldCopy.Tick();
            if (_session == null) return;
            if (_alone && _echoSession == null) StartEcho();
            var player = PersistentPlayer.Instance;
            var viewer = player == null ? null : player.CameraInteractTransform;
            _session.ShowsOthers = _world?.IsOpen != false;
            _session.Tick(viewer);
            _echoSession?.Tick(null);
            _monsters.Tick(viewer, _session.NameOf);
            _dazzle.Tick(viewer, _session.WithLight);
            Hideouts.Tick();
            _world?.Tick();
            KeepTimeRunning();

            var reason = _session.HostLeft ? "The host closed the room"
                : _session.Transport is RelayTransport { Stopped: true } relay ? relay.Status : _leaveBecause;
            if (reason == null && !_leaving) return;
            Leave();
            if (reason != null) Say(reason, mustSee: true);
            else Plugin.Logger.LogInfo("[net] left the room by going to the main menu");
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[net] stopped: {e}");
            Leave();
            Say("Co-op stopped because of an error, see BepInEx\\LogOutput.log", mustSee: true);
        }
    }

    // Keeps this player from walking through the others
    [HideFromIl2Cpp]
    internal void Bump(PlayerBehaviourController player)
    {
        if (_world is { HasCompany: false } || player == null || SeasonalHideout.Occupied != null) return;
        var body = player.Rigidbody;
        if (body == null) return;
        var at = player.transform.position.ToNumerics();
        var before = body.linearVelocity.ToNumerics();
        var after = _session.Solid.Aggregate(before, (speed, other) => Contact.Limit(speed, at, other));
        if (after != before) body.linearVelocity = after.ToUnity();
    }

    private void OnDestroy() => Leave();

    private void OnApplicationQuit()
    {
        try
        {
            Leave(TimeSpan.FromSeconds(GoodbyeTime));
        }
        catch (Exception e) // the scene may be half gone
        {
            Plugin.Logger.LogWarning($"[net] leaving: {e.Message}");
        }
    }

    // Pausing would only stop this player's game, so time keeps running
    [HideFromIl2Cpp]
    private void KeepTimeRunning()
    {
        if (_world is { HasCompany: true } && Time.timeScale == 0f && !RunSwitch.IsActive) Time.timeScale = 1f;
    }

    [HideFromIl2Cpp]
    private void Begin(ITransport net, bool alone = false)
    {
        Leave();
        _session = new Session(net, ReadLocal, Application.version);
        _alone = alone;
        if (!alone) _world = new WorldSync(_session);
        _session.OwnMonsters = w => _world?.IsOpen != false && _monsters.Write(w, Vector3.zero);
        _session.OthersMonsters = _monsters.Read;
        _session.Notice += text => Say(text);
        _ranInBackground = Application.runInBackground;
        RunInBackground(true); // keep sending while alt-tabbed
    }

    private static void RunInBackground(bool on)
    {
        try
        {
            Application.runInBackground = on;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"[net] can't change running in the background: {e.Message}");
        }
    }

    [HideFromIl2Cpp]
    private void StartEcho()
    {
        ITransport other = _session.Transport switch
        {
            RelayTransport { Open: true } relay => RelayTransport.Join(Relay, relay.Code, Session.Version),
            UdpTransport => UdpTransport.Join("127.0.0.1", Plugin.Settings.Port, UdpKey),
            _ => null, // the room isn't open yet
        };
        if (other == null) return;
        _echoSession = new Session(other, ReadEcho, Application.version, showAvatars: false);
        _echoSession.OwnMonsters = w => _monsters.Write(w, EchoOffset);
    }

    // False in the main menu and while loading
    [HideFromIl2Cpp]
    private bool ReadLocal(out PlayerState state)
    {
        state = default;
        if (_world?.IsOpen == false) return false;
        var found = LocalPlayer.TryRead(Plugin.Settings.PlayerName, out state);
        state.Model = Plugin.Settings.Model;
        return found;
    }

    // For testing alone: this player, a few seconds ago
    [HideFromIl2Cpp]
    private bool ReadEcho(out PlayerState state)
    {
        if (LocalPlayer.TryRead("Echo", out var current)) _echo.Enqueue((Time.unscaledTime, current));
        state = default;
        var found = false;
        while (_echo.Count > 0 && Time.unscaledTime - _echo.Peek().Time >= EchoDelay)
        {
            state = _echo.Dequeue().State;
            found = true;
        }

        state.Feet += EchoOffset;
        state.Model = Plugin.Settings.Model;
        return found;
    }
}
