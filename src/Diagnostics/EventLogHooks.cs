using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Coffee;
using TwoPixels.EasterEgg;
using TwoPixels.Enemy;
using TwoPixels.Services.Status;

namespace PlayroomsCoop.Diagnostics;

[HarmonyPatch(typeof(SeasonalGiftBox), nameof(SeasonalGiftBox.Open))]
internal static class LogGiftOpen
{
    private static void Postfix(SeasonalGiftBox __instance, bool __result) =>
        Tally.Event("event", "GiftBox.Open", $"{__instance.name} opened={__result}");
}

[HarmonyPatch(typeof(SeasonalGiftBox), nameof(SeasonalGiftBox.Burst))]
internal static class LogGiftBurst
{
    private static void Prefix(SeasonalGiftBox __instance, int __0, int __1, int __2) =>
        Tally.Event("event", "GiftBox.Burst", $"{__instance.name} candies={__0} balls={__1} gold={__2}");
}

[HarmonyPatch(typeof(SeasonalNightGiftBox), nameof(SeasonalNightGiftBox.Open))]
internal static class LogNightGiftOpen
{
    private static void Postfix(bool __result) => Tally.Event("event", "NightGiftBox.Open", $"opened={__result}");
}

[HarmonyPatch(typeof(SeasonalBallRain), nameof(SeasonalBallRain.RainNow))]
internal static class LogRainNow
{
    private static void Postfix(int __0, bool __result) =>
        Tally.Event("event", "BallRain.RainNow", $"stage={__0} started={__result}");
}

[HarmonyPatch(typeof(SeasonalBallRain), nameof(SeasonalBallRain.RainBalls))]
internal static class LogRainBalls
{
    private static void Postfix(int __0, float __1, int __result) =>
        Tally.Event("event", "BallRain.RainBalls", $"count={__0} seconds={__1} result={__result}");
}

[HarmonyPatch(typeof(SeasonalBallRain), nameof(SeasonalBallRain.GoldShowerNow))]
internal static class LogGoldShower
{
    private static void Postfix(bool __result) => Tally.Event("event", "BallRain.GoldShowerNow", $"started={__result}");
}

[HarmonyPatch(typeof(CoffeeStation), nameof(CoffeeStation.TryDrink))]
internal static class LogCoffee
{
    private static void Postfix(bool __result) => Tally.Event("event", "Coffee.TryDrink", $"drank={__result}");
}

[HarmonyPatch(typeof(StatusService), nameof(StatusService.ApplyStatusEffect))]
internal static class LogStatusEffect
{
    private static void Prefix(string __0) => Tally.Event("event", "ApplyStatusEffect", __0);
}

[HarmonyPatch(typeof(FruitBasketStation), nameof(FruitBasketStation.TryEat))]
internal static class LogFruit
{
    private static void Postfix(int __0, bool __result) => Tally.Event("event", "Fruit.TryEat", $"index={__0} ate={__result}");
}

[HarmonyPatch(typeof(HorrorCue), nameof(HorrorCue.Fire))]
internal static class LogHorrorCueFire
{
    private static void Prefix(HorrorCue __instance, bool __0) =>
        Tally.Event("event", "HorrorCue.Fire", $"{__instance.name} sting={__0} at {__instance.transform.position.ToString()}", 30);
}

[HarmonyPatch(typeof(HorrorApparitionCue), nameof(HorrorApparitionCue.Payoff))]
internal static class LogApparitionPayoff
{
    private static void Prefix(HorrorApparitionCue __instance) =>
        Tally.Event("event", "Apparition.Payoff", __instance.name, 30);
}

[HarmonyPatch(typeof(EnemyJumpscare), nameof(EnemyJumpscare.Play))]
internal static class LogJumpscare
{
    private static void Prefix(EnemyJumpscare __instance) => Tally.Event("event", "Jumpscare.Play", __instance.name, 30);
}

[HarmonyPatch(typeof(SeasonalElf), nameof(SeasonalElf.Catch))]
internal static class LogElfCatch
{
    private static void Prefix(SeasonalElf __instance) => Tally.Event("event", "Elf.Catch", __instance.name, 30);
}
