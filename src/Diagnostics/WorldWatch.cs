using System.Collections.Generic;
using System.Linq;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using TwoPixels.Enemy;
using UnityEngine;

namespace PlayroomsCoop.Diagnostics;

// Logs state changes of robots, vacuums and enemies
internal static class WorldWatch
{
    private const int DetailedChanges = 40;
    private const float SummaryInterval = 30f;

    private static readonly Dictionary<string, string> Last = new();
    private static float _nextSummary;

    public static void Poll()
    {
        var robots = UnityEngine.Object.FindObjectsByType<RobotVacuum>(FindObjectsInactive.Exclude);
        foreach (var r in robots)
            Changed("robot", r.SaveKey, $"{r._state} paused={r.IsPaused} carried={r.IsCarried} full={r.IsFull}",
                $"{r.DisplayName} stored={r.StoredBalls}/{r.Capacity}", r.transform.position);

        var vacuums = UnityEngine.Object.FindObjectsByType<VacuumDevice>(FindObjectsInactive.Exclude);
        foreach (var v in vacuums)
            Changed("vacuum", v.SaveKey, $"sucking={v.IsSucking} uploading={v.IsUploading} carried={v.IsCarried} powered={v.IsPowered}",
                $"stored={v.StoredBalls}/{v.Capacity}", v.transform.position);

        foreach (var e in UnityEngine.Object.FindObjectsByType<EnemyController>(FindObjectsInactive.Exclude))
            Changed("enemy", e.name, $"{e._state} hunting={e.IsHunting} harmless={e.IsHarmless}", "", e.transform.position);

        foreach (var e in UnityEngine.Object.FindObjectsByType<SeasonalElf>(FindObjectsInactive.Exclude))
            Changed("elf", e.name, $"chasing={e.IsChasing} catching={e.IsCatching}", "", e.transform.position);

        if (Time.unscaledTime < _nextSummary || robots.Length + vacuums.Length == 0) return;
        _nextSummary = Time.unscaledTime + SummaryInterval;
        var states = robots.GroupBy(r => r._state.ToString()).Select(g => $"{g.Key} x{g.Count()}");
        Plugin.Logger.LogInfo($"[world] {robots.Length} robots ({string.Join(", ", states)}), {vacuums.Length} vacuums");
    }

    private static void Changed(string kind, string id, string state, string extra, Vector3 position)
    {
        var key = $"{kind} {id}";
        if (Last.TryGetValue(key, out var old) && old == state) return;
        Last[key] = state;
        if (LogLimit.Allows($"{kind} change", DetailedChanges)) Plugin.Logger.LogInfo($"[world] {key}: {state} {extra} at {position.ToString()}");
    }
}
