using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// One death ends the day for everyone. The others wait during the scare, then all get the game-over screen
// and the day starts over once everyone has pressed a key.
internal sealed class Deaths : WorldPart
{
    private const float LongestScare = 15f;
    private const float LongestWait = 90f; // for players who are away
    private const float AnswerTime = 10f;

    private readonly HashSet<int> _ready = new(); // on the host
    private Il2CppSystem.Action<Il2CppSystem.Action> _waitForScare;
    private Il2CppSystem.Action _showGameOver; // set during another player's scare
    private float _showBy, _waitingSince = -1f;
    private GameOverCanvas _screen; // set once this player has pressed a key
    private bool _isShown, _mayGo;
    private bool _mustGo; // the world was reloaded while waiting

    public Deaths(WorldSync world) : base(world) { }

    public override void Open() => Forget();

    public override void Close()
    {
        // The host plays on alone, unless they're leaving too
        if (World.IsHost && !RunSwitch.IsActive)
        {
            if (_screen != null) Go();
            else ShowGameOver();
        }

        Forget();
    }

    public override void Restoring()
    {
        var wasWaiting = _screen != null && !_mayGo;
        Forget();
        _isShown = _mustGo = wasWaiting; // the screen is still open and ignores keys
    }

    public void OnDied(string killer)
    {
        if (!World.IsOpen || World.IsApplying) return;
        StatsBook.Victim = null;
        var w = World.Begin(WorldMessage.Died);
        w.Put(Plugin.Settings.PlayerName);
        w.Put(killer ?? "");
        World.SendToOthers();
    }

    // This player's scare is over
    public void OnGameOver()
    {
        if (!World.IsOpen) return;
        _isShown = true;
        if (World.IsApplying) return;
        World.Begin(WorldMessage.GameOver);
        World.SendToOthers();
    }

    // Returns false while the others aren't ready
    public bool MayGo(GameOverCanvas screen)
    {
        if (_mayGo || !World.HasCompany) return true;
        _screen = screen;
        if (_waitingSince < 0f) _waitingSince = Time.unscaledTime;
        if (!World.IsHost) SendReady();
        ShowWaiting();
        return false;
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Died:
                DieToo(from, r.GetString(), r.GetString());
                return true;
            case WorldMessage.GameOver:
                ShowGameOver();
                return true;
            case WorldMessage.Ready:
                if (r.GetInt() != World.Era) return true; // too late, the day already started over
                if (!World.Enemies.IsDeathFlowActive)
                {
                    World.Begin(WorldMessage.AllReady).Put(World.Era); // nothing to wait for
                    World.SendTo(from);
                    return true;
                }

                _ready.Add(from);
                if (_waitingSince < 0f) _waitingSince = Time.unscaledTime;
                if (_screen != null) ShowWaiting();
                return true;
            case WorldMessage.AllReady:
                if (r.GetInt() != World.Era) return true;
                if (World.Enemies.IsDeathFlowActive) Go();
                else World.AskAgain(); // couldn't die too, so the days don't match
                return true;
            default:
                return false;
        }
    }

    public override void Tick(float now)
    {
        if (_showGameOver != null && now > _showBy) ShowGameOver();
        if (_mustGo) Go();
        if (_mayGo || _waitingSince < 0f) return;
        var isLate = now - _waitingSince > LongestWait;
        if (!World.IsHost)
        {
            if (now - _waitingSince > LongestWait + AnswerTime) Go();
            return;
        }

        if (!isLate && (_screen == null || World.Others.Any(x => !_ready.Contains(x.Id)))) return;
        World.Begin(WorldMessage.AllReady).Put(World.Era);
        World.SendToOthers();
        Go();
    }

    private void DieToo(int player, string name, string killer)
    {
        CoopNet.Instance.Say($"{name} was caught, the day starts over");
        if (World.Enemies.IsDeathFlowActive) return; // caught at the same time
        if (World.IsHost) World.Stats.OnCaught(player);
        _waitForScare ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Il2CppSystem.Action>>(
            new Action<Il2CppSystem.Action>(showGameOver => _showGameOver = showGameOver));
        _showBy = Time.unscaledTime + LongestScare;
        World.Apply(() => World.Enemies.TriggerDeathFlow(_waitForScare, killer));
        if (World.Enemies.IsDeathFlowActive) return;
        if (World.IsHost) World.SendWorldAgain(); // the host can't die right now, so resend the world
        else SendReady();
    }

    private void ShowGameOver()
    {
        var show = _showGameOver;
        _showGameOver = null;
        if (show != null) World.Apply(show.Invoke);
    }

    // Starts the day over, even without a key press
    private void Go()
    {
        _mustGo = false;
        _mayGo = true;
        ShowGameOver();
        var screen = World.Enemies._gameOverCanvas;
        if (_isShown && screen != null) screen.Dismiss();
        _isShown = false;
    }

    private void SendReady()
    {
        World.Begin(WorldMessage.Ready).Put(World.Era);
        World.SendToOthers();
    }

    private void ShowWaiting()
    {
        var missing = World.Others.Where(x => !_ready.Contains(x.Id)).Select(x => World.NameOf(x.Id)).ToArray();
        var text = _screen.pressAnyKeyText;
        if (text != null) text.text = $"Waiting for {(missing.Length > 0 ? string.Join(" and ", missing) : "the others")}...";
    }

    private void Forget()
    {
        _ready.Clear();
        _showGameOver = null;
        _screen = null;
        _waitingSince = -1f;
        _isShown = _mayGo = _mustGo = false;
    }
}
