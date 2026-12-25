using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// Gifts are random, so only the host drops them. Guests place them from the host's numbers.
[HarmonyPatch(typeof(SeasonalGiftDrops), nameof(SeasonalGiftDrops.Update))]
internal static class ShowGiftsOnGuest
{
    private static void Prefix(out bool __state) => __state = WorldSync.IsGuest && WorldSync.Current.SetApplying(true);

    private static void Postfix(bool __state)
    {
        if (WorldSync.IsGuest) WorldSync.Current.SetApplying(__state);
    }
}

[HarmonyPatch(typeof(SeasonalGiftDrops), nameof(SeasonalGiftDrops.TryDrop))]
internal static class DropGiftsOnHost
{
    private static bool Prefix(ref bool __result) => !WorldSync.IsGuest || (__result = false);
}

// The golden gift at night. A guest's waits for the host's.
[HarmonyPatch(typeof(SeasonalNightGift), nameof(SeasonalNightGift.TryAppear))]
internal static class ShareNightGift
{
    private static bool Prefix(int __0, ref bool __result) =>
        !WorldSync.IsGuest || WorldSync.Current.NightGift.IsThere(__0) || (__result = false);

    private static void Postfix(SeasonalNightGift __instance, int __0, bool __result)
    {
        if (__result) WorldSync.Current?.NightGift.OnAppeared(__instance, __0);
    }
}

[HarmonyPatch(typeof(SeasonalGiftBox), nameof(SeasonalGiftBox.Drop))]
internal static class ShareGiftDrop
{
    private static void Postfix(SeasonalGiftBox __instance, Vector3 __0, Vector3 __1, float __2) =>
        WorldSync.Current?.Gifts.OnDropped(__instance, __0, __1, __2);
}

[HarmonyPatch(typeof(SeasonalGiftBox), nameof(SeasonalGiftBox.Open))]
internal static class NoteGiftOpening
{
    public static bool Opening;

    private static void Prefix() => Opening = true;
    private static void Postfix() => Opening = false;
}

[HarmonyPatch(typeof(SeasonalGiftBox), nameof(SeasonalGiftBox.Burst))]
internal static class SpillGiftOnce
{
    private static bool Prefix() => WorldSync.Current == null || WorldSync.Current.Gifts.MaySpill(NoteGiftOpening.Opening);
}

[HarmonyPatch(typeof(SeasonalGiftBox._BurstRoutine_d__125), nameof(SeasonalGiftBox._BurstRoutine_d__125.MoveNext))]
internal static class NoteGiftSpilling
{
    public static SeasonalGiftBox Gift;

    private static void Prefix(SeasonalGiftBox._BurstRoutine_d__125 __instance) => Gift = __instance.__4__this;
    private static void Postfix() => Gift = null;
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnLooseBall))]
internal static class ShareSpilledBall
{
    // True during SpawnGoldenBall, which also calls SpawnLooseBall
    public static bool IsGold;

    private static void Postfix(Vector3 __0, Vector3 __1, GameObject __3, Ball __result)
    {
        if (NoteGiftSpilling.Gift is { } gift && !IsGold) WorldSync.Shared?.Loose.OnSpilled(gift, __result, __3 != null, __0, __1);
    }
}
