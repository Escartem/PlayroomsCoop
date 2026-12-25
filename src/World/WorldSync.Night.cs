using TwoPixels.BackroomCleaner;
using TwoPixels.DayTime;
using TwoPixels.Interactables;
using UnityEngine;

namespace PlayroomsCoop;

// The end of the night. Everyone wakes up together, whoever ends it.
internal sealed partial class WorldSync
{
    private const float WakeLimit = 6f; // the game needs about a second
    private const float ReminderInterval = 2f;

    private static readonly NumberKey Nights = new(NumberKind.Statistic, "nights_survived");

    private bool _nightOver; // the others know about it
    private float _wakeBy = -1f; // deadline to wake up after another player ended the night
    private float _remindUntil = -1f, _nextReminder; // a guest woke up, but the host hasn't yet
    private int _nightDay = -1; // guest: the host's day in the last night
    private bool _isFirstNight; // guest: the night before day 1, which doesn't count

    // False while the lights change too
    public bool IsDay => (int)_clock._phase == PhaseDay;

    private bool IsNight => _clock.CurrentDayTime == DayTimeType.Night;

    // This guest ended the night and the host hasn't followed yet
    private bool WokeFirst => _remindUntil >= 0f;

    // Before the game counts the night. The host's may have done that already.
    public void OnWaking()
    {
        if (!_open || IsHost || _nightDay <= 0) return;
        GameNumbers.Write(Nights, _nightDay - 1);
        if (_isFirstNight) GameNumbers.Write(new NumberKey(NumberKind.Statistic, SeasonalEvent.IsEventRun ? "event_start_done" : "prologue_done"), 0);
    }

    // Usually the others know by now, unless the day's banner couldn't open
    public void OnWokeUp()
    {
        if (_open && !_applying && !_nightOver) TellNightOver();
    }

    // The banner's day. The host may have counted the night before a guest's banner opens.
    public int NextDay(int mine) =>
        !_open || IsHost || _nightDay <= 0 ? mine
        : _isFirstNight ? _nightDay
        : mine - (_clock.CurrentDay - _nightDay);

    private void ForgetNight()
    {
        _nightOver = _isFirstNight = false;
        _wakeBy = _remindUntil = -1f;
        _nightDay = -1;
    }

    // The night ends at the computer, by itself, or at the event's music switch. The game holds back the new day
    // first, so telling the others then lets everyone wake up together.
    private void WatchNight(float now)
    {
        var isOver = _clock._newDayHeld && IsNight && !SeasonalResetSequence.IsRunning;
        if (IsNight && !isOver && !_nightOver) _isFirstNight = _clock.IsOpeningNight;
        if (isOver && !_nightOver) TellNightOver();
        if (_wakeBy >= 0f && (!IsNight || _enemies.IsDeathFlowActive)) _wakeBy = -1f;
        _nightOver = isOver || _wakeBy >= 0f; // or told by another player
        if (_wakeBy >= 0f && now > _wakeBy)
        {
            _wakeBy = -1f;
            Plugin.Logger.LogWarning("[world] this night didn't end the usual way, waking up without it");
            if (SeasonalEventNight.Instance is { } night && night != null) night._ending = false;
            Apply(_clock.WakeUp);
        }

        if (!WokeFirst) return;
        if (_hostPhase is PhaseDay or PhaseToDay || _enemies.IsDeathFlowActive) _remindUntil = -1f;
        else if (now > _remindUntil)
        {
            _remindUntil = -1f;
            _asked = false; // asks for the world again
            Plugin.Logger.LogWarning("[world] the host's night didn't end, asking for the world again");
        }
        else if (now > _nextReminder)
        {
            _nextReminder = now + ReminderInterval;
            SendNightOver();
        }
    }

    private void TellNightOver()
    {
        Plugin.Logger.LogInfo($"[world] the night of day {(IsHost ? _clock.CurrentDay : _nightDay)} ended here, telling the others");
        SendNightOver();
        if (IsHost) return;
        _remindUntil = Time.unscaledTime + AnswerTime;
        _nextReminder = Time.unscaledTime + ReminderInterval;
    }

    private void SendNightOver()
    {
        Begin(WorldMessage.NightOver).Put(IsHost ? _clock.CurrentDay : _nightDay);
        SendToOthers();
    }

    private void OnNightOver(int day)
    {
        // A late reminder must not end the next night
        if (IsHost && day > 0 && day != _clock.CurrentDay) return;
        Plugin.Logger.LogInfo($"[world] another player ended the night of day {day}");
        EndNight();
    }

    private void EndNight()
    {
        if (!IsNight || _clock._newDayHeld || _enemies.IsDeathFlowActive) return;
        var night = SeasonalEventNight.Instance;
        if (night == null) Apply(SwitchLightsOn);
        else if (!night.IsEnding) Apply(night.EndNight);
        _nightOver = true;
        if (_wakeBy < 0f) _wakeBy = Time.unscaledTime + WakeLimit; // runs every frame while the host is awake
    }

    // What the computer does at the end of a normal night, even if nobody is using it
    private static void SwitchLightsOn()
    {
        foreach (var bed in Object.FindObjectsByType<BedInteractable>(FindObjectsInactive.Exclude))
        {
            var computer = bed.windows95Terminal;
            if (computer == null) continue;
            if (computer.IsOpen && !computer._isClosing) computer.CloseAndEndNight();
            else bed.OnTerminalClosed(true);
            return;
        }
    }
}
