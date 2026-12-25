using HarmonyLib;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(BallService), nameof(BallService.CollectSingle))]
internal static class ShareCollectFlight
{
    private static void Prefix(Ball __0)
    {
        if (__0 != null) WorldSync.Shared?.Flights.OnCollected(__0.transform.position, __0.ColorIndex, false);
    }
}

[HarmonyPatch(typeof(BallService), nameof(BallService.CollectIntoTank))]
internal static class ShareSuckedInFlight
{
    private static void Prefix(Ball __0, out (Vector3 At, int Color) __state) =>
        __state = __0 == null ? default : (__0.transform.position, __0.ColorIndex); // the ball is gone afterwards

    private static void Postfix(bool __result, (Vector3 At, int Color) __state)
    {
        if (__result) WorldSync.Shared?.Flights.OnCollected(__state.At, __state.Color, true);
    }
}

[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallIntoVacuum), typeof(Vector3), typeof(Vector3), typeof(Color), typeof(Vector3))]
internal static class ShareVacuumFlight
{
    private static void Prefix(Vector3 __0, Vector3 __1, Color __2) => WorldSync.Shared?.Flights.OnVacuumed(__0, __1, __2);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallIntoVacuum),
    typeof(Vector3), typeof(Vector3), typeof(Color), typeof(Vector3), typeof(float), typeof(float), typeof(float))]
internal static class ShareRobotFlight
{
    private static void Prefix(Vector3 __0, Vector3 __1, Color __2, float __4, float __5, float __6) =>
        WorldSync.Shared?.Flights.OnRobot(__0, __1, __2, __4, __5, __6);
}

// Emptying the bag into a vacuum
[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallIntoDevice))]
internal static class ShareDeviceFlight
{
    private static void Prefix(Vector3 __0, int __1, float __2) => WorldSync.Shared?.Flights.OnGiven(__0, __1, 1f, __2);
}

// Feeding the hub behind a calendar door
[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallShrinkingFromView))]
internal static class ShareHubFlight
{
    private static void Prefix(Vector3 __0, int __1, float __2, float __3) => WorldSync.Shared?.Flights.OnGiven(__0, __1, __2, __3);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallShrinkingFrom))]
internal static class ShareHubFlightFrom
{
    private static void Prefix(Vector3 __0, Vector3 __1, int __2, float __3) => WorldSync.Shared?.Flights.OnMoved(__0, __1, __2, __3);
}

// Balls thrown into the fountain or a full pit
[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchBonusFlight))]
internal static class ShareBonusFlight
{
    // The pit that is launching right now
    public static BallPit Pit;

    private static void Prefix(BallPit __instance) => Pit = __instance;
    private static void Postfix() => Pit = null;
}

[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallIntoShaft),
    typeof(Vector3), typeof(Color), typeof(Vector3), typeof(float), typeof(float), typeof(float), typeof(bool), typeof(float))]
internal static class ShareShaftFlight
{
    private static void Prefix(Vector3 __0, Color __1, float __3)
    {
        if (ShareBonusFlight.Pit != null) WorldSync.Shared?.Flights.OnThrownIntoShaft(ShareBonusFlight.Pit, __0, __1, __3);
    }
}

[HarmonyPatch(typeof(BallService), nameof(BallService.LaunchBallToPit))]
internal static class ShareHeapFlight
{
    private static void Prefix(Vector3 __0, Color __1, float __3)
    {
        if (ShareBonusFlight.Pit != null) WorldSync.Shared?.Flights.OnThrownOntoPit(__0, __1, __3);
    }
}

// Balls from machines that fall into the fountain
[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchShaftDelivery))]
internal static class ShareFallingBall
{
    private static void Prefix(BallPit __instance, int __0) => WorldSync.Shared?.Flights.OnFalling(__instance, __0);
}

[HarmonyPatch(typeof(BallPit), nameof(BallPit.LaunchRolledIntoShaft))]
internal static class ShareRollingBall
{
    private static void Prefix(BallPit __instance, Vector3 __0, Vector3 __1, int __3) => WorldSync.Shared?.Flights.OnRolling(__instance, __0, __1, __3);
}
