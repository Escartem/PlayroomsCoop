using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Popups;
using UnityEngine;

namespace PlayroomsCoop;

// The guest's side: opens the host's world and follows its numbers and clock
internal sealed partial class WorldSync
{
    private const float LoadLimit = 30f;
    private const float AnswerTime = 10f; // unconfirmed changes are undone after this
    private const float LostTime = 20f; // reload if day and night differ for this long
    private const float NightSlack = 0.5f; // how long this night may go on after the host's
    private const float ClockSlack = 0.75f;
    private const float ResetTime = 30f; // max wait for the new world after a reset
    private const int PhaseDay = 0, PhaseToNight = 1, PhaseNight = 2, PhaseToDay = 3; // from DayTimeService

    private readonly GuestNumbers _guest = new();
    private readonly List<(NumberKey, int)> _numberParts = new();
    private readonly ParcelInbox _inbox = new();
    private readonly List<(int From, byte[] Message)> _later = new(); // received while loading, or for a later era
    private WorldParcel _world, _lastSave;
    private float _hostTimer, _hostTimerAt, _apartSince = -1f;
    private int _hostPhase = -1;
    private float _resetUntil = -1f;
    private DayPopup _banner; // of the reset, waiting for the new world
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
        if (!_asked && there && (WorldCopy.InMenu || (_open && !_sentHome)))
        {
            _asked = true;
            Begin(WorldMessage.Ask);
            _session.Transport.SendSure(_writer);
        }

        if (_loading && WorldCopy.InMenu && !WorldCopy.Entering) CoopNet.Instance.LeaveSoon("The host's world didn't open, please join again");
        Status = _open || !there ? ""
            : _loading ? "Opening the host's world..."
            : _inbox.Progress > 0f ? $"Getting the host's world: {_inbox.Progress:P0}"
            : _asked ? "Waiting for the host's world"
            : "Go back to the main menu to enter the host's world";
        if (!_open) return;

        var now = Time.unscaledTime;
        if (_resetUntil >= 0f && now > _resetUntil) EndReset();
        if (_resetUntil < 0f) FollowClock(now);
        if (now < _nextSend) return;
        _nextSend = now + SendInterval;
        Balls.Flush();
        EachPart(x => x.Send(now));
        NoteMoney();
        CheckNumbers(now);
    }

    // from is the original sender if the host passed it on
    private void OnHostMessage(int from, WorldMessage message, NetDataReader r)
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
                CoopNet.Instance.Say("The host is changing worlds, you'll follow in a moment", mustSee: true);
                WorldCopy.Exit();
                break;
            case WorldMessage.Numbers:
                OnNumbers(r);
                break;
            case WorldMessage.Reset:
                if (_open) PlayReset();
                break;
            case WorldMessage.Clock:
                (_hostPhase, _hostTimer, _hostTimerAt) = (r.GetByte(), r.GetFloat(), Time.unscaledTime);
                var day = r.GetInt();
                if (_hostPhase is PhaseToNight or PhaseNight) _nightDay = day;
                break;
            case WorldMessage.Balls or WorldMessage.BallBack or WorldMessage.Loose or WorldMessage.LooseGone
                or WorldMessage.Chairs or WorldMessage.Door or WorldMessage.Doors or WorldMessage.Cookie or WorldMessage.CookieGone
                or WorldMessage.Boost or WorldMessage.NightGift or WorldMessage.Board or WorldMessage.PitBalls or WorldMessage.BallsRested when _loading:
                KeepForLater(from, r);
                break;
            default:
                if (_open) OnSharedMessage(from, message, r);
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
        ForgetNight();
        WriteNumbers(_guest.Loaded(parcel.Era, parcel.Numbers));
        _nextCheck = 0f; // decorations aren't in the save
        EndReset();
    }

    // When this game can't catch up with the host's
    public void AskAgain() => _asked = false;

    // A dry run shows the reset without changing anything
    private void PlayReset()
    {
        _resetUntil = Time.unscaledTime + ResetTime;
        if (!_enemies.IsDeathFlowActive) Apply(() => SeasonalResetSequence.Play(null, true));
    }

    // Keeps the banner open until the new world is there. Returns false if it can close.
    public bool HoldBanner(DayPopup banner)
    {
        if (_resetUntil < 0f) return false;
        _banner = banner;
        return true;
    }

    private void EndReset()
    {
        _resetUntil = -1f;
        if (_banner != null) _banner.SetContinueAvailable(true);
        _banner = null;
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
        var phase = (int)_clock._phase;
        var isDay = phase is PhaseDay or PhaseToDay;
        if (phase == PhaseDay && _hostPhase == PhaseDay)
        {
            var timer = _hostTimer + Mathf.Min(now - _hostTimerAt, ClockInterval);
            if (Mathf.Abs(_clock._timer - timer) > ClockSlack) _clock._timer = timer;
            _clock._timer = Mathf.Min(_clock._timer, Mathf.Max(0f, _clock._currentDayDuration - ClockSlack));
        }
        else if (phase == PhaseDay && (_hostPhase == PhaseToDay || WokeFirst)) _clock._timer = 0f; // someone is still reading the day's banner
        else if (phase == PhaseDay) _clock._timer = Mathf.Max(_clock._timer, _clock._currentDayDuration);
        else if (phase == _hostPhase && phase is PhaseToNight or PhaseToDay) _clock._timer = Mathf.Max(_clock._timer, _hostTimer);
        else if ((phase == PhaseToNight && _hostPhase is PhaseNight or PhaseToDay) || (phase == PhaseToDay && _hostPhase == PhaseDay))
            _clock._timer = Mathf.Max(_clock._timer, _clock._currentTransitionDuration);
        else if (phase == PhaseNight && _hostPhase is PhaseToDay or PhaseDay && _apartSince >= 0f && now - _apartSince > NightSlack) EndNight();

        // Can differ for a moment after a death, but not for long
        var together = (isDay == (_hostPhase is PhaseDay or PhaseToDay) && _guest.HostEra == _guest.Era) || WokeFirst || _enemies.IsDeathFlowActive;
        if (together) _apartSince = -1f;
        else if (_apartSince < 0f) _apartSince = now;
        else if (now - _apartSince > LostTime)
        {
            _apartSince = -1f;
            _asked = false; // asks for the world again
            Plugin.Logger.LogWarning(
                $"[world] out of step (phase {phase}, host {_hostPhase}, era {_guest.Era}, host {_guest.HostEra}), asking for the world again");
        }
    }

    private void KeepForLater(int from, NetDataReader r) => _later.Add((from, r.RawData.AsSpan(r.Position - 1, r.AvailableBytes + 1).ToArray()));

    private void TakeLater()
    {
        var messages = _later.ToArray();
        _later.Clear();
        foreach (var (from, message) in messages)
        {
            var reader = new NetDataReader(message);
            OnSharedMessage(from, (WorldMessage)reader.GetByte(), reader);
        }
    }
}
