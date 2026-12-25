using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// The guest's side: opens the host's world and follows its numbers and clock
internal sealed partial class WorldSync
{
    private const float LoadLimit = 30f;
    private const float AnswerTime = 10f; // unconfirmed changes are undone after this
    private const float LostTime = 20f; // reload if day and night differ for this long
    private const float NightSlack = 3f; // how long this night may go on after the host's
    private const float ClockSlack = 0.75f;

    private readonly GuestNumbers _guest = new();
    private readonly List<(NumberKey, int)> _numberParts = new();
    private readonly ParcelInbox _inbox = new();
    private readonly List<byte[]> _later = new(); // received while loading, or for a later era
    private WorldParcel _world, _lastSave;
    private float _hostTimer, _hostTimerAt, _apartSince = -1f;
    private int _hostPhase = -1;
    private bool _asked, _loading, _reloading, _sentHome;

    private void OpenGuest()
    {
        _apartSince = -1f;
        _loading = _sentHome = _restoring = false;
        WriteNumbers(_guest.Loaded(_world.Era, _world.Numbers));
        TakeLater();
        if (_lastSave != null) WorldCopy.WriteSave(_lastSave);
        _lastSave = null;
        if (_guest.HostEra > _guest.Era) WorldCopy.ReloadSave(); // someone died while loading
        CoopNet.Instance.Say($"You're in {_session.NameOf(0)}'s world");
    }

    private void TickGuest()
    {
        var there = _session.Transport.AnyoneThere;
        if (!_asked && there && (WorldCopy.InMenu || _open))
        {
            _asked = true;
            Begin(WorldMessage.Ask);
            _session.Transport.SendSure(_writer);
        }

        if (_loading && WorldCopy.InMenu && !WorldCopy.Entering) CoopNet.Instance.LeaveSoon("The host's world didn't open, please join again");
        Status = _open || !there ? ""
            : _loading ? "Opening the host's world..."
            : _inbox.Progress > 0f ? $"Getting the host's world: {_inbox.Progress:P0}"
            : _asked ? "Waiting for the host to be in their Christmas run"
            : "Go back to the main menu to enter the host's world";
        if (!_open) return;

        var now = Time.unscaledTime;
        FollowClock(now);
        if (now < _nextSend) return;
        _nextSend = now + SendInterval;
        Balls.Flush();
        EachPart(x => x.Send(now));
        NoteMoney();
        CheckNumbers(now);
    }

    private void OnHostMessage(WorldMessage message, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Parcel:
                if (_inbox.Add(r.GetInt(), r.GetInt(), r.GetBytesWithLength()) is { } packed) OnParcel(WorldParcel.Unpack(packed));
                break;
            case WorldMessage.Closed:
                _asked = _loading = false;
                _sentHome = true;
                _hostPhase = -1;
                CoopNet.Instance.Say("The host left the run");
                WorldCopy.Exit();
                break;
            case WorldMessage.Numbers:
                OnNumbers(r);
                break;
            case WorldMessage.Clock:
                (_hostPhase, _hostTimer, _hostTimerAt) = (r.GetByte(), r.GetFloat(), Time.unscaledTime);
                break;
            case WorldMessage.Balls or WorldMessage.BallBack or WorldMessage.Loose or WorldMessage.LooseGone
                or WorldMessage.Chairs or WorldMessage.Door or WorldMessage.Doors or WorldMessage.Cookie or WorldMessage.CookieGone
                or WorldMessage.Boost when _loading:
                KeepForLater(r);
                break;
            default:
                if (_open) OnSharedMessage(0, message, r);
                break;
        }
    }

    private void OnNumbers(NetDataReader r)
    {
        var (era, done, all, last, count) = (r.GetInt(), r.GetInt(), r.GetBool(), r.GetBool(), r.GetUShort());
        for (var i = 0; i < count; i++) _numberParts.Add((new NumberKey((NumberKind)r.GetByte(), r.GetString()), r.GetInt()));
        if (all && !last) return; // missing numbers would count as zero
        var numbers = _numberParts.ToArray();
        _numberParts.Clear();
        if (_open) NoteMoney();
        var write = _guest.FromHost(era, done, numbers, all);
        if (_open) WriteNumbers(write);
    }

    private void OnParcel(WorldParcel parcel)
    {
        Plugin.Logger.LogInfo($"[world] got {(parcel.Now ? "the world" : "the last save")}: {parcel.Save.Length / 1024} KB, era {parcel.Era}");
        if (!parcel.Now)
        {
            if (_open) WorldCopy.WriteSave(parcel);
            else _lastSave = parcel; // the game is still reading the other one
            return;
        }

        _numberParts.Clear();
        _guest.Expect(parcel.Era);
        _world = parcel;
        _lastSave = null;
        _later.Clear();
        if (_open) Reload(parcel);
        else if (WorldCopy.InMenu)
        {
            _loading = true;
            WorldCopy.Enter(parcel);
        }
        else _asked = false; // the player left the menu meanwhile
    }

    // Reloads the world like the game does after a death
    private void Reload(WorldParcel parcel)
    {
        WorldCopy.WriteSave(parcel);
        _reloading = true;
        try
        {
            WorldCopy.ReloadSave();
        }
        finally
        {
            _reloading = false;
        }

        Balls.DropUnsent();
        _guesses.Clear();
        _apartSince = -1f;
        WriteNumbers(_guest.Loaded(parcel.Era, parcel.Numbers));
    }

    // Whether the host's numbers are loaded. Before that, the difference would look earned.
    private bool HasLoaded()
    {
        var waited = Time.unscaledTime - _awaySince;
        if (_world == null || waited < SettleTime) return false;
        if (GameNumbers.Match(_world.Numbers)) return true;
        if (waited > LoadLimit) CoopNet.Instance.LeaveSoon("The host's world didn't load properly, please join again");
        return false;
    }

    // Keeps day and night in step with the host
    private void FollowClock(float now)
    {
        if (_hostPhase < 0) return;
        const int day = 0, toNight = 1, night = 2, toDay = 3;
        var phase = (int)_clock._phase;
        if (phase == day && _hostPhase == day)
        {
            var timer = _hostTimer + Mathf.Min(now - _hostTimerAt, ClockInterval);
            if (Mathf.Abs(_clock._timer - timer) > ClockSlack) _clock._timer = timer;
            _clock._timer = Mathf.Min(_clock._timer, Mathf.Max(0f, _clock._currentDayDuration - ClockSlack));
        }
        else if (phase == day && _hostPhase is toNight or night) _clock._timer = Mathf.Max(_clock._timer, _clock._currentDayDuration);
        else if (phase == _hostPhase && phase is toNight or toDay) _clock._timer = Mathf.Max(_clock._timer, _hostTimer);
        else if ((phase == toNight && _hostPhase == night) || (phase == toDay && _hostPhase == day)) _clock._timer = Mathf.Max(_clock._timer, _clock._currentTransitionDuration);
        else if (phase == night && _hostPhase is toDay or day && _apartSince >= 0f && now - _apartSince > NightSlack) EndNight();

        var together = phase == _hostPhase || _enemies.IsDeathFlowActive;
        if (together) _apartSince = -1f;
        else if (_apartSince < 0f) _apartSince = now;
        else if (now - _apartSince > LostTime)
        {
            _apartSince = -1f;
            _asked = false; // asks for the world again
            Plugin.Logger.LogWarning($"[world] the day is out of step (here {phase}, host {_hostPhase}), asking for the world again");
        }
    }

    private void KeepForLater(NetDataReader r) => _later.Add(r.RawData.AsSpan(r.Position - 1, r.AvailableBytes + 1).ToArray());

    private void TakeLater()
    {
        var messages = _later.ToArray();
        _later.Clear();
        foreach (var message in messages)
        {
            var reader = new NetDataReader(message);
            OnSharedMessage(0, (WorldMessage)reader.GetByte(), reader);
        }
    }
}
