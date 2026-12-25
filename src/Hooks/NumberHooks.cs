using HarmonyLib;
using TwoPixels.Services.Skill;
using TwoPixels.Services.Statistic;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(SkillService), nameof(SkillService.UnlockSkill))]
internal static class ShareUnlockedSkill
{
    private static void Postfix(string __0) => WorldSync.Current?.OnSkill(__0);
}

[HarmonyPatch(typeof(SkillService), nameof(SkillService.ReSpecSkill))]
internal static class ShareRefundedSkill
{
    private static void Postfix(string __0) => WorldSync.Current?.OnSkill(__0);
}

// Marks a change as counted instead of set. Counts can be nested, so the outer one is restored.
[HarmonyPatch(typeof(StatisticService), nameof(StatisticService.IncreaseStatistic), typeof(string), typeof(int))]
internal static class NoteCountingUp
{
    private static void Prefix(string __0, out string __state) => (__state, GameNumbers.Counting) = (GameNumbers.Counting, __0);
    private static void Postfix(string __state) => GameNumbers.Counting = __state;
}

[HarmonyPatch(typeof(StatisticService), nameof(StatisticService.DecreaseStatistic), typeof(string), typeof(int))]
internal static class NoteCountingDown
{
    private static void Prefix(string __0, out string __state) => (__state, GameNumbers.Counting) = (GameNumbers.Counting, __0);
    private static void Postfix(string __state) => GameNumbers.Counting = __state;
}
