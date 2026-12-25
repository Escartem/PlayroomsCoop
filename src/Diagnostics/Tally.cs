using System.Collections.Generic;
using System.Linq;

namespace PlayroomsCoop.Diagnostics;

// Logs the first events of each kind, then only counts them
internal static class Tally
{
    private const int MaxStatisticsPerFlush = 40;

    private static readonly Dictionary<string, int> Events = new();
    private static readonly Dictionary<string, int> Values = new();
    private static readonly Dictionary<string, (int? From, int To, int Count)> Changes = new();

    public static void Event(string kind, string what, string detail, int detailed = 5)
    {
        Events[what] = Events.GetValueOrDefault(what) + 1;
        if (LogLimit.Allows($"{kind} {what}", detailed)) Plugin.Logger.LogInfo($"[{kind}] {what}: {detail}");
    }

    public static void Statistic(string scope, string key, int value)
    {
        var id = $"{scope}:{key}";
        int? from = Changes.TryGetValue(id, out var change) ? change.From
            : Values.TryGetValue(id, out var old) ? old : null;
        Changes[id] = (from, value, change.Count + 1);
        Values[id] = value;
    }

    public static void Flush()
    {
        if (Events.Count > 0) Plugin.Logger.LogInfo($"[tally] {string.Join(", ", Events.Select(x => $"{x.Key} x{x.Value}"))}");
        Events.Clear();
        if (Changes.Count == 0) return;
        var list = string.Join("; ", Changes.Take(MaxStatisticsPerFlush).Select(x => $"{x.Key} {x.Value.From?.ToString() ?? "?"}->{x.Value.To} (x{x.Value.Count})"));
        var more = Changes.Count > MaxStatisticsPerFlush ? $" and {Changes.Count - MaxStatisticsPerFlush} more" : "";
        Plugin.Logger.LogInfo($"[stat] {list}{more}");
        Changes.Clear();
    }
}
