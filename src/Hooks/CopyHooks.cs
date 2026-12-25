using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Services.Steam;
using TwoPixels.UserInterfaces;
using TwoPixels.Utilities;

namespace PlayroomsCoop;

// A guest's copy of the world saves nothing and doesn't report to Steam

[HarmonyPatch(typeof(MainMenuCanvas), nameof(MainMenuCanvas.BeginRun))]
internal static class OpenCopy
{
    private static bool Prefix(MainMenuCanvas __instance, int __0) => !WorldCopy.Start(__instance, __0);
}

// The game is leaving this world and loads another save next. Those numbers mustn't be shared.
[HarmonyPatch(typeof(RunSwitch), nameof(RunSwitch.Begin))]
internal static class LeaveWorldInTime
{
    private static void Postfix()
    {
        WorldCopy.OnSwitching();
        WorldSync.Current?.OnSwitching();
    }
}

[HarmonyPatch(typeof(GameManager), nameof(GameManager.ReturnToMainMenu))]
internal static class CloseRoomWithHost
{
    private static void Prefix() => WorldSync.Current?.OnReturningToMenu();
}

// The event door would open a world of their own for a guest
[HarmonyPatch(typeof(SeasonalEventDoor), nameof(SeasonalEventDoor.AskPlain))]
internal static class ChangeWorldsWithHost
{
    private static bool Prefix()
    {
        if (!WorldCopy.IsCopy) return true;
        CoopNet.Instance.Say("Only the host can go through here, and everyone follows");
        return false;
    }
}

// The clean room also shows what was collected in the normal save, which only the host has
[HarmonyPatch(typeof(GameManager), nameof(GameManager.GetSlotStatistics))]
internal static class ReadHostsNormalSave
{
    private static void Postfix(int __0, ref Il2CppSystem.Collections.Generic.Dictionary<string, int> __result) =>
        __result = WorldCopy.HomeOf(__0) ?? __result;
}

[HarmonyPatch(typeof(TwoPixelsEasyAutoSaveHelper), nameof(TwoPixelsEasyAutoSaveHelper.Save))]
internal static class SaveOnlyOnHost
{
    private static bool Prefix() => !WorldCopy.IsCopy;

    private static void Postfix(bool __runOriginal)
    {
        if (__runOriginal) WorldSync.Current?.OnSaved();
    }
}

// Skipped for guests, because it also books the day's earnings
[HarmonyPatch(typeof(TwoPixelsEasyAutoSaveHelper), nameof(TwoPixelsEasyAutoSaveHelper.SaveGame))]
internal static class CheckpointOnlyOnHost
{
    private static bool Prefix() => !WorldCopy.IsCopy;
}

[HarmonyPatch(typeof(SteamService), nameof(SteamService.TriggerAchievement))]
internal static class NoAchievementFromCopy
{
    private static bool Prefix() => !WorldCopy.IsCopy;
}

[HarmonyPatch(typeof(SteamService), nameof(SteamService.SetProgress))]
internal static class NoProgressFromCopy
{
    private static bool Prefix() => !WorldCopy.IsCopy;
}

[HarmonyPatch(typeof(SteamService), nameof(SteamService.AddEventStat))]
internal static class NoEventStatFromCopy
{
    private static bool Prefix(ref bool __result)
    {
        if (!WorldCopy.IsCopy) return true;
        return __result = false;
    }
}

[HarmonyPatch(typeof(SteamService), nameof(SteamService.CreditCommunityBalls))]
internal static class NoCommunityBallsFromCopy
{
    private static bool Prefix() => !WorldCopy.IsCopy;
}
