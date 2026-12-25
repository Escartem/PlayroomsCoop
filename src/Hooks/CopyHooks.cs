using HarmonyLib;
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
