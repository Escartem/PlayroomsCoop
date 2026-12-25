using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.EasterEgg;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(SeasonalMallCue), nameof(SeasonalMallCue.BeginScene))]
internal static class ShareScare
{
    private static void Prefix(SeasonalMallCue __instance) => WorldSync.Shared?.Scares.OnStarting(__instance);
    private static void Postfix(SeasonalMallCue __instance) => WorldSync.Shared?.Scares.OnStarted(__instance);
}

[HarmonyPatch(typeof(SeasonalMallCue), nameof(SeasonalMallCue.EndScene))]
internal static class ShareScareEnd
{
    private static void Postfix(SeasonalMallCue __instance) => WorldSync.Shared?.Scares.OnEnded(__instance);
}

[HarmonyPatch(typeof(SeasonalBallWakeAction), nameof(SeasonalBallWakeAction.Splash))]
internal static class ShareSplash
{
    private static void Postfix(SeasonalBallWakeAction __instance, Vector3 __0) => WorldSync.Shared?.Scares.OnSplash(__instance, __0);
}

[HarmonyPatch(typeof(HorrorGlitchEffect), nameof(HorrorGlitchEffect.Play))]
internal static class ShareGlitch
{
    private static void Postfix(float __0, float __1, AudioClip __2, float __3) => WorldSync.Shared?.Scares.OnGlitch(__0, __1, __2, __3);
}

[HarmonyPatch(typeof(SeasonalElfVent), nameof(SeasonalElfVent.Rattle), typeof(float))]
internal static class ShareRattle
{
    private static void Postfix(SeasonalElfVent __instance, float __0) => WorldSync.Current?.Vents.OnGrate(__instance, GrateMove.Rattle, __0);
}

[HarmonyPatch(typeof(SeasonalElfVent), nameof(SeasonalElfVent.Rattle), typeof(float), typeof(float))]
internal static class ShareStrongRattle
{
    private static void Postfix(SeasonalElfVent __instance, float __0, float __1) => WorldSync.Current?.Vents.OnGrate(__instance, GrateMove.Rattle, __0, __1);
}

[HarmonyPatch(typeof(SeasonalElfVent), nameof(SeasonalElfVent.Open))]
internal static class ShareGrateOpen
{
    private static void Postfix(SeasonalElfVent __instance) => WorldSync.Current?.Vents.OnGrate(__instance, GrateMove.Open);
}

[HarmonyPatch(typeof(SeasonalElfVent), nameof(SeasonalElfVent.Close))]
internal static class ShareGrateClose
{
    private static void Postfix(SeasonalElfVent __instance) => WorldSync.Current?.Vents.OnGrate(__instance, GrateMove.Close);
}

[HarmonyPatch(typeof(SeasonalHideoutPart), nameof(SeasonalHideoutPart.Interact))]
internal static class OnePerHideout
{
    private static bool Prefix(SeasonalHideoutPart __instance, ref bool __result)
    {
        var hideout = __instance.hideout;
        var name = hideout == null || hideout.IsOccupied ? null : Hideouts.NameIn(hideout);
        if (name == null) return true;
        CoopNet.Instance.Say($"{name} is already hiding in there");
        return __result = false;
    }
}

[HarmonyPatch(typeof(HorrorApparitionCue), nameof(HorrorApparitionCue.Scream))]
internal static class ShareScream
{
    private static void Prefix(HorrorApparitionCue __instance, out bool __state) => __state = !__instance._screaming;

    private static void Postfix(HorrorApparitionCue __instance, bool __state)
    {
        if (__state) WorldSync.Shared?.Scares.OnScream(__instance);
    }
}
