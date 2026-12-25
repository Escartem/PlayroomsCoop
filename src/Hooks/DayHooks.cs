using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.DayTime;
using TwoPixels.Enemy;
using TwoPixels.Popups;
using TwoPixels.Utilities;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(EnemyService), nameof(EnemyService.TriggerDeathFlow))]
internal static class ShareDeath
{
    private static void Postfix(string __1, bool __result)
    {
        if (__result) WorldSync.Current?.Deaths.OnDied(__1);
    }
}

[HarmonyPatch(typeof(EnemyService), nameof(EnemyService.ShowGameOver))]
internal static class ShareGameOver
{
    private static void Postfix() => WorldSync.Current?.Deaths.OnGameOver();
}

// The day starts over once everyone has pressed a key
[HarmonyPatch(typeof(GameOverCanvas), nameof(GameOverCanvas.Dismiss))]
internal static class StartOverTogether
{
    private static bool Prefix(GameOverCanvas __instance) => WorldSync.Shared?.Deaths.MayGo(__instance) != false;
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
    private static void Prefix(DayTimeService __instance, out (bool Applying, bool Night) __state)
    {
        __state = (WorldSync.IsGuest && WorldSync.Current.SetApplying(true), __instance.CurrentDayTime == DayTimeType.Night);
        if (__state.Night) WorldSync.Current?.OnWaking();
    }

    private static void Postfix(DayTimeService __instance, (bool Applying, bool Night) __state)
    {
        if (WorldSync.IsGuest) WorldSync.Current.SetApplying(__state.Applying);
        if (__state.Night && __instance.CurrentDayTime == DayTimeType.Day) WorldSync.Current?.OnWokeUp();
    }
}

// The day's candy is paid out on saving. It's shared, so a guest would add it twice.
[HarmonyPatch(typeof(SeasonalEvent), nameof(SeasonalEvent.CreditCheckpoint))]
internal static class PayCandyOnHost
{
    private static bool Prefix() => !WorldSync.IsGuest;
}

[HarmonyPatch(typeof(DayTimeService), nameof(DayTimeService.NextDay), MethodType.Getter)]
internal static class ShowHostsDay
{
    private static void Postfix(ref int __result) => __result = WorldSync.Current?.NextDay(__result) ?? __result;
}

[HarmonyPatch(typeof(SeasonalResetSequence), nameof(SeasonalResetSequence.Play))]
internal static class ResetOnlyOnHost
{
    private static bool Prefix(ref bool __result)
    {
        if (!WorldSync.IsGuest || WorldSync.Current.IsApplying) return true;
        CoopNet.Instance.Say("Only the host can start the reset");
        return __result = false;
    }

    private static void Postfix(bool __1, bool __result)
    {
        if (__result && !__1) WorldSync.Current?.OnResetStarted();
    }
}

// After a reset, guests can't close the banner until the host's new world is there
[HarmonyPatch(typeof(DayPopup), nameof(DayPopup.SetContinueAvailable))]
internal static class HoldResetBanner
{
    private static bool Prefix(DayPopup __instance, bool __0) => !__0 || WorldSync.Current?.HoldBanner(__instance) != true;
}
