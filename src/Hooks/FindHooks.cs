using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Coffee;
using TwoPixels.Collectables;
using TwoPixels.UserInterfaces.HUD;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(SeasonalGingerbreadWalker), nameof(SeasonalGingerbreadWalker.Begin))]
internal static class ShareGingerbreadWalk
{
    private static bool Prefix(SeasonalGingerbreadWalker __instance, out bool __state) =>
        __state = WorldSync.Shared?.Gingerbreads.MayWalk(__instance) != false;

    private static void Postfix(SeasonalGingerbreadWalker __instance, int __0, float __1, bool __state)
    {
        if (__state) WorldSync.Shared?.Gingerbreads.OnWalking(__instance, __0, __1);
    }
}

// Only called for the player who picks it up
[HarmonyPatch(typeof(SeasonalGingerbread), nameof(SeasonalGingerbread.ShowSwarmFeedback))]
internal static class ShareGingerbreadFound
{
    private static void Postfix() => WorldSync.Shared?.News.OnFound(News.Kind.Gingerbread);
}

[HarmonyPatch(typeof(ProgressHUD), nameof(ProgressHUD.OnCollectableCollected))]
internal static class ShareCollectableFound
{
    private static void Postfix(CollectablePickup __0)
    {
        if (__0 != null) WorldSync.Shared?.News.OnFound(__0.IsSparrow ? News.Kind.Sparrow : News.Kind.Object);
    }
}

// The clean room's content isn't part of the numbers, so read it again
[HarmonyPatch(typeof(SeasonalDecor), nameof(SeasonalDecor.OnProfileChanged))]
internal static class NoteDecorations
{
    private static void Postfix() => ProfileNumbers.IsStale = true;
}

[HarmonyPatch(typeof(CoffeeStation), nameof(CoffeeStation.OpenGift))]
internal static class ShareCoffeeUnlocked
{
    private static void Postfix(bool __result)
    {
        if (__result) WorldSync.Shared?.News.OnFound(News.Kind.Coffee);
    }
}

// The machine is unwrapped once its letter is closed
[HarmonyPatch(typeof(CoffeeStation), nameof(CoffeeStation.OnNoteClosed))]
internal static class ShareCoffeeUnwrapped
{
    private static void Postfix() => WorldSync.Shared?.News.OnFound(News.Kind.CoffeeUnwrapped);
}

[HarmonyPatch(typeof(FruitBasketStation), nameof(FruitBasketStation.OnNoteClosed))]
internal static class ShareFruitUnwrapped
{
    private static void Postfix() => WorldSync.Shared?.News.OnFound(News.Kind.FruitUnwrapped);
}

[HarmonyPatch(typeof(FruitBasketStation), nameof(FruitBasketStation.OpenGift))]
internal static class ShareFruitUnlocked
{
    private static void Postfix(bool __result)
    {
        if (__result) WorldSync.Shared?.News.OnFound(News.Kind.Fruit);
    }
}
