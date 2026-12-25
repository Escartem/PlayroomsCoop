using HarmonyLib;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop.Diagnostics;

internal static class BallLog
{
    public static void Write(string what, Ball ball) => Write(what, Describe(ball));

    public static void Write(string what, string detail) => Tally.Event("ball", what, detail);

    private static string Describe(Ball ball)
    {
        if (ball == null) return "null";
        var origin = ball.Owner == null ? "loose" : $"spot={ball.Owner.SpotIndex}";
        return $"{origin} color={ball.ColorIndex} candy={ball.IsCandy} cents={ball.GoldenValueCents} at={ball.transform.position.ToString()}";
    }
}

[HarmonyPatch(typeof(BallService), nameof(BallService.CollectBall))]
internal static class LogCollectBall
{
    private static void Prefix(Ball __0) => BallLog.Write("CollectBall", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.CollectSingle))]
internal static class LogCollectSingle
{
    private static void Prefix(Ball __0) => BallLog.Write("CollectSingle", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.CollectIntoTank))]
internal static class LogCollectIntoTank
{
    private static void Prefix(Ball __0) => BallLog.Write("CollectIntoTank", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.TryCollectCandy))]
internal static class LogTryCollectCandy
{
    private static void Prefix(Ball __0) => BallLog.Write("TryCollectCandy", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.ConsumeBallIntoPit))]
internal static class LogConsumeBallIntoPit
{
    private static void Prefix(Ball __0) => BallLog.Write("ConsumeBallIntoPit", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnLooseBall))]
internal static class LogSpawnLooseBall
{
    private static void Postfix(Ball __result) => BallLog.Write("SpawnLooseBall", __result);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnGoldenBall))]
internal static class LogSpawnGoldenBall
{
    private static void Postfix(Ball __result) => BallLog.Write("SpawnGoldenBall", __result);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnRainbowBall),
    typeof(Vector3), typeof(Vector3), typeof(Transform), typeof(Material), typeof(int))]
internal static class LogSpawnRainbowBall
{
    private static void Postfix(Ball __result) => BallLog.Write("SpawnRainbowBall", __result);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.DespawnLooseBall))]
internal static class LogDespawnLooseBall
{
    private static void Prefix(Ball __0) => BallLog.Write("DespawnLooseBall", __0);
}

[HarmonyPatch(typeof(BallService), nameof(BallService.PayGolden))]
internal static class LogPayGolden
{
    private static void Prefix(int __0, int __1, bool __2) =>
        BallLog.Write("PayGolden", $"amount={__0} cents={__1} rainbow={__2}");
}

[HarmonyPatch(typeof(BallService), nameof(BallService.BookCandy))]
internal static class LogBookCandy
{
    private static void Prefix(int __0) => BallLog.Write("BookCandy", $"amount={__0}");
}

[HarmonyPatch(typeof(BallService), nameof(BallService.BookBonusBalls))]
internal static class LogBookBonusBalls
{
    private static void Prefix(int __0, bool __1) => BallLog.Write("BookBonusBalls", $"amount={__0} byMachine={__1}");
}

[HarmonyPatch(typeof(BallService), nameof(BallService.DepositCarriedBalls))]
internal static class LogDepositCarriedBalls
{
    private static void Postfix(int __0, int __result) =>
        BallLog.Write("DepositCarriedBalls", $"max={__0} deposited={__result}");
}

[HarmonyPatch(typeof(BallService), nameof(BallService.DeliverCountToPit))]
internal static class LogDeliverCountToPit
{
    private static void Prefix(BallDepositChannel __0, int __1) =>
        BallLog.Write("DeliverCountToPit", $"channel={__0} color={__1}");
}

[HarmonyPatch(typeof(BallService), nameof(BallService.SpawnRainbowBall),
    typeof(Vector3), typeof(Vector3), typeof(Transform))]
internal static class LogSpawnRainbowBallDefault
{
    private static void Postfix(Ball __result) => BallLog.Write("SpawnRainbowBall(default look)", __result);
}
