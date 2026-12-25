using HarmonyLib;
using TwoPixels.Ball;
using TwoPixels.Collectables;
using TwoPixels.Room;
using TwoPixels.Services.Skill;
using TwoPixels.Services.Stats;
using TwoPixels.Windows95;

namespace PlayroomsCoop;

// What the game counts for stats.exe. PlayerStats reads distances and times itself

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnBallCollected))]
internal static class CountCollected
{
    private static void Postfix(StatsLedger __instance, RoomObject __0)
    {
        if (StatsBook.Page(__instance) is not { } page) return;
        page[Stat.Collected]++;
        if (__0 == null) return;
        var room = __0.RoomId;
        page.Rooms[room] = page.Rooms.TryGetValue(room, out var balls) ? balls + 1 : 1;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnBallsBooked))]
internal static class CountDeposited
{
    private static void Prefix(StatsLedger __instance, out int __state) => __state = __instance._data?.PitCompletedOnDay?.Count ?? 0;

    private static void Postfix(StatsLedger __instance, int __1, BallDepositChannel __2, int __state)
    {
        if (__1 <= 0 || StatsBook.Page(__instance) is not { } page) return;
        page[Stat.Deposited] += __1;
        page[Stat.ByHand + (int)__2] += __1;
        page[Stat.Pits] += (__instance._data?.PitCompletedOnDay?.Count ?? 0) - __state;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnCurrencyGranted))]
internal static class CountEarned
{
    private static void Postfix(StatsLedger __instance, int __1, CurrencySource __2)
    {
        if (StatsBook.Page(__instance) is { } page) page[__2 == CurrencySource.Refund ? Stat.Refunded : Stat.Earned] += __1;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnCurrencySpent))]
internal static class CountSpent
{
    private static void Postfix(StatsLedger __instance, int __1, CurrencySink __2)
    {
        if (StatsBook.Page(__instance) is not { } page) return;
        page[Stat.SpentOnOther + (int)__2] += __1;
        if (__2 is CurrencySink.Shop or CurrencySink.Furniture) page[Stat.Purchases]++;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnSkillUnlocked))]
internal static class CountSkills
{
    private static void Postfix(StatsLedger __instance)
    {
        if (StatsBook.Page(__instance) is { } page) page[Stat.Skills]++;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnCollectableCollected))]
internal static class CountFinds
{
    private static void Postfix(StatsLedger __instance, CollectablePickup __0)
    {
        if (__0 != null && StatsBook.Page(__instance) is { } page) page[__0.IsSparrow ? Stat.Sparrows : Stat.Finds]++;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.AddCounter))]
internal static class CountForEvent
{
    private static void Postfix(StatsLedger __instance, string __0, int __1)
    {
        if (string.IsNullOrEmpty(__0) || __1 == 0 || StatsBook.Page(__instance) is not { } page) return;
        page.Counters[__0] = page.Counters.TryGetValue(__0, out var before) ? before + __1 : __1;
    }
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.Load))]
internal static class LoadPlayerStats
{
    private static void Postfix(ES3Settings __0) => StatsBook.Load(__0);
}

[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnAutoSave))]
internal static class SavePlayerStats
{
    private static void Postfix(ES3Settings __0) => StatsBook.Save(__0);
}

// Going back to the last save after a death. The game calls Load in between.
[HarmonyPatch(typeof(StatsLedger), nameof(StatsLedger.OnLoadGame))]
internal static class CountDeath
{
    private static void Prefix(StatsLedger __instance, out StatsBook.Death __state) => __state = StatsBook.BeforeRestoring(__instance);
    private static void Postfix(ES3Settings __0, StatsBook.Death __state) => StatsBook.AfterRestoring(__state, __0);
}

// The window

[HarmonyPatch(typeof(Windows95StatisticsWindow), nameof(Windows95StatisticsWindow.Setup))]
internal static class AddStatsSwitch
{
    private static void Postfix(Windows95StatisticsWindow __instance) => StatsSwitch.Add(__instance);
}

[HarmonyPatch(typeof(Windows95StatisticsWindow), nameof(Windows95StatisticsWindow.DrawOverview))]
internal static class DrawPlayerOverview
{
    private static bool Prefix(Windows95StatisticsWindow __instance) => !StatsSwitch.Draws(__instance, StatsPage.Overview);
}

[HarmonyPatch(typeof(Windows95StatisticsWindow), nameof(Windows95StatisticsWindow.DrawRooms))]
internal static class DrawPlayerRooms
{
    private static bool Prefix(Windows95StatisticsWindow __instance) => !StatsSwitch.Draws(__instance, StatsPage.Rooms);
}

[HarmonyPatch(typeof(Windows95StatisticsWindow), nameof(Windows95StatisticsWindow.DrawEvent))]
internal static class DrawPlayerEvent
{
    private static bool Prefix(Windows95StatisticsWindow __instance) => !StatsSwitch.Draws(__instance, StatsPage.Event);
}

[HarmonyPatch(typeof(Windows95StatisticsWindow), nameof(Windows95StatisticsWindow.FillFocusGroup))]
internal static class LinkStatsSwitch
{
    private static void Postfix(Windows95StatisticsWindow __instance, Win95FocusGroup __0) => StatsSwitch.Link(__instance, __0);
}
