using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using TwoPixels.Room;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(BallSpot), nameof(BallSpot.Collect))]
internal static class ShareCollectedBall
{
    private static void Postfix(BallSpot __instance) => WorldSync.Current?.Balls.OnCollected(__instance);
}

[HarmonyPatch(typeof(RoomObject), nameof(RoomObject.RestoreCollectedBall))]
internal static class ShareReturnedBall
{
    private static void Postfix(RoomObject __instance, int __0, Vector3 __1, Vector3 __2, bool __result)
    {
        if (__result) WorldSync.Current?.Balls.OnReturned(__instance, __0, __1, __2);
    }
}

// The rain is random, so guests get its balls one by one from the host
[HarmonyPatch(typeof(SeasonalBallRain), nameof(SeasonalBallRain.Update))]
internal static class RainOnlyOnHost
{
    private static bool Prefix() => !WorldSync.IsGuest;
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnGoldenBall))]
internal static class ShareGold
{
    // True for the gold behind calendar doors, which every game spawns itself
    public static bool Ignore;

    private static void Prefix() => ShareSpilledBall.IsGold = true;

    private static void Postfix(Vector3 __0, Vector3 __1, Ball __result)
    {
        ShareSpilledBall.IsGold = false;
        if (!Ignore) WorldSync.Shared?.Loose.OnGold(__result, __0, __1);
    }
}

[HarmonyPatch(typeof(SeasonalAdventMiniHub), nameof(SeasonalAdventMiniHub.SpawnGold))]
internal static class IgnoreHubGold
{
    private static void Prefix() => ShareGold.Ignore = true;
    private static void Postfix() => ShareGold.Ignore = false;
}

[HarmonyPatch(typeof(SeasonalPayoutFeedback), nameof(SeasonalPayoutFeedback.PlayGoldenRise))]
internal static class ShareGoldRise
{
    private static void Postfix(Vector3 __0) => WorldSync.Shared?.Loose.OnRise(__0);
}

[HarmonyPatch(typeof(SeasonalPayoutFeedback), nameof(SeasonalPayoutFeedback.PlayGoldenTurn))]
internal static class ShareGoldTurn
{
    private static void Postfix(Vector3 __0) => WorldSync.Shared?.Loose.OnTurned(__0);
}

[HarmonyPatch(typeof(SeasonalPayoutFeedback), nameof(SeasonalPayoutFeedback.OnCriticalBalls))]
internal static class ShareLuckyHits
{
    private static void Postfix(int __0, int __1, bool __2) => WorldSync.Shared?.Payouts.OnLuckyHits(__0, __1, __2);
}

[HarmonyPatch(typeof(SeasonalPayoutFeedback), nameof(SeasonalPayoutFeedback.OnGoldenBallPaid))]
internal static class ShareGoldenPay
{
    private static void Postfix(int __0) => WorldSync.Shared?.Payouts.OnGolden(__0);
}
