using System;
using Il2CppInterop.Runtime;
using TwoPixels.Services.Statistic;
using UnityEngine;

namespace PlayroomsCoop.Diagnostics;

// Logs what the game does. This and the hooks in this folder need LogGameEvents in the settings.
public class GameProbe : MonoBehaviour
{
    private const float PollInterval = 2f;

    private StatisticService _statistics;
    private float _nextPoll;
    private bool _failed;

    public GameProbe(IntPtr pointer) : base(pointer) { }

    private void Update()
    {
        if (_failed || Time.unscaledTime < _nextPoll) return;
        _nextPoll = Time.unscaledTime + PollInterval;
        try
        {
            FindStatistics();
            WorldWatch.Poll();
            Tally.Flush();
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError($"[probe] stopped: {e}");
        }
    }

    private void FindStatistics()
    {
        if (_statistics != null) return;
        _statistics = FindAnyObjectByType<StatisticService>();
        if (_statistics == null) return;
        _statistics.OnStatisticUpdated = Subscribe(_statistics.OnStatisticUpdated, "save");
        _statistics.OnSessionLocalStatisticUpdated = Subscribe(_statistics.OnSessionLocalStatisticUpdated, "local");
        _statistics.OnSessionSharedStatisticUpdated = Subscribe(_statistics.OnSessionSharedStatisticUpdated, "shared");
    }

    private static Il2CppSystem.Action<string, int> Subscribe(Il2CppSystem.Action<string, int> current, string scope)
    {
        var handler = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string, int>>(new Action<string, int>((key, value) => Tally.Statistic(scope, key, value)));
        return current == null ? handler : Il2CppSystem.Delegate.Combine(current, handler).Cast<Il2CppSystem.Action<string, int>>();
    }
}
