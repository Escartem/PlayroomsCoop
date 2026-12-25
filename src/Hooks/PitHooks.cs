using HarmonyLib;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// A ball thrown into a pit by hand. Full pits go through ShareBonusFlight.
[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchDepositFlight))]
internal static class ShareThrownBall
{
    private static void Prefix(BallPit __instance, out int __state) => __state = __instance._reservedSlots;

    private static void Postfix(BallPit __instance, float __0, int __state)
    {
        if (__instance._reservedSlots > __state) WorldSync.Shared?.Pits.OnThrown(__instance, __state, __0);
    }
}

[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchRolledInFlight))]
internal static class ShareRolledBall
{
    private static void Prefix(BallPit __instance, out int __state) => __state = __instance._reservedSlots;

    private static void Postfix(BallPit __instance, Vector3 __0, int __state)
    {
        if (__instance._reservedSlots > __state) WorldSync.Shared?.Pits.OnRolled(__instance, __state, __0);
    }
}

// From a machine
[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchDeliveryDrop))]
internal static class ShareDeliveredBall
{
    private static void Postfix(BallPit __instance, int __0) => WorldSync.Shared?.Pits.OnDropped(__instance, __0);
}

[HarmonyPatch(typeof(BallPit), nameof(BallPit.OnBallRolledIn))]
internal static class CountRolledBallOnce
{
    private static bool Prefix(BallPit __instance, Ball __0) => WorldSync.Shared?.Pits.MayRollIn(__instance, __0) ?? true;
}
