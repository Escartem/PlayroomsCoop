using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.DayTime;
using TwoPixels.Enemy;
using TwoPixels.Utilities;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(SeasonalEventNight), nameof(SeasonalEventNight.EndNight))]
internal static class ShareNightOver
{
    private static void Postfix(SeasonalEventNight __instance)
    {
        if (__instance.IsEnding) WorldSync.Current?.OnNightOver();
    }
}

[HarmonyPatch(typeof(EnemyService), nameof(EnemyService.TriggerDeathFlow))]
internal static class ShareDeath
{
    private static void Postfix(string __1, bool __result)
    {
        if (__result) WorldSync.Current?.OnDied(__1);
    }
}

[HarmonyPatch(typeof(TwoPixelsEasyAutoSaveHelper), nameof(TwoPixelsEasyAutoSaveHelper.RestoreLastSave))]
internal static class NoteRestored
{
    private static void Prefix() => WorldSync.Current?.OnRestoring();
    private static void Postfix() => WorldSync.Current?.OnRestored();
}

[HarmonyPatch(typeof(SeasonalEventProgress), nameof(SeasonalEventProgress.TryReset))]
internal static class NoteReset
{
    private static void Postfix(bool __result)
    {
        if (__result) WorldSync.Current?.OnReset();
    }
}

// Waking up counts the night as survived, only the host does that
[HarmonyPatch(typeof(DayTimeService), nameof(DayTimeService.WakeUp))]
internal static class CountNightOnHost
{
    private static void Prefix(out bool __state) => __state = WorldSync.IsGuest && WorldSync.Current.SetApplying(true);

    private static void Postfix(bool __state)
    {
        if (WorldSync.IsGuest) WorldSync.Current.SetApplying(__state);
    }
}

[HarmonyPatch(typeof(SeasonalResetSequence), nameof(SeasonalResetSequence.Play))]
internal static class ResetOnlyOnHost
{
    private static bool Prefix(ref bool __result)
    {
        if (!WorldSync.IsGuest) return true;
        CoopNet.Instance.Say("Only the host can start the reset");
        return __result = false;
    }
}
