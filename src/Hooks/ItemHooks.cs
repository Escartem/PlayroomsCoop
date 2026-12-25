using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Coffee;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(SeasonalCookieDecoy), nameof(SeasonalCookieDecoy.Drop))]
internal static class ShareThrownCookie
{
    private static void Postfix(SeasonalCookieDecoy __instance, Vector3 __0) => WorldSync.Shared?.Cookies.OnThrown(__instance, __0);
}

[HarmonyPatch(typeof(SeasonalCookieDecoy), nameof(SeasonalCookieDecoy.StartCarry))]
internal static class SharePickedUpCookie
{
    private static void Postfix(SeasonalCookieDecoy __instance) => WorldSync.Shared?.Cookies.OnPickedUp(__instance);
}

[HarmonyPatch(typeof(CoffeeStation), nameof(CoffeeStation.StartBoost))]
internal static class ShareCoffee
{
    private static void Postfix() => WorldSync.Shared?.Boosts.OnStarted(Boosts.Coffee);
}

[HarmonyPatch(typeof(FruitBasketStation), nameof(FruitBasketStation.StartBoost))]
internal static class ShareFruit
{
    private static void Postfix(int __0) => WorldSync.Shared?.Boosts.OnStarted(__0);
}

[HarmonyPatch(typeof(SeasonalGingerbreadSwarm), nameof(SeasonalGingerbreadSwarm.Spawn))]
internal static class NoteGingerbread
{
    private static void Postfix(SeasonalGingerbreadSwarm __instance, GameObject __0) => CoopNet.Instance?.Monsters.OnGingerbread(__instance, __0);
}

[HarmonyPatch(typeof(SeasonalGingerbreadSwarm), nameof(SeasonalGingerbreadSwarm.MeasureSeekPosition))]
internal static class LeaveBallToOthers
{
    private static bool Prefix(SeasonalGingerbreadSwarm __instance, Vector3 __0, ref bool __result)
    {
        if (CoopNet.Instance?.Monsters.IsForOthers(__0, __instance._seekCenter) != true) return true;
        return __result = false; // always false, the method only collects candidates
    }
}
