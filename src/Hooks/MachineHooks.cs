using HarmonyLib;
using TwoPixels.Ball;
using TwoPixels.Player;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(BallVent), nameof(BallVent.FixedUpdate))]
internal static class RunVentOnce
{
    private static bool Prefix(BallVent __instance)
    {
        if (WorldSync.Current == null || WorldSync.Current.Vents.RunsHere(__instance)) return true;
        __instance.RefreshPower(); // keeps its lights and sound
        return false;
    }
}

[HarmonyPatch(typeof(RobotVacuum), nameof(RobotVacuum.Interact))]
internal static class PressRobotOnHost
{
    private static bool Prefix(RobotVacuum __instance, ref bool __result)
    {
        if (!WorldSync.IsGuest || __instance.IsGuest) return true;
        WorldSync.Current.Machines.OnPressed(__instance);
        __result = true;
        return false;
    }
}

// Guests' machines only copy the host's, see Machines
[HarmonyPatch(typeof(RobotVacuum), nameof(RobotVacuum.FixedUpdate))]
internal static class RunRobotOnHost
{
    private static bool Prefix(RobotVacuum __instance)
    {
        StatsBook.InMachine = true;
        return WorldSync.Shared is not { IsHost: false } || __instance.IsGuest;
    }

    private static void Postfix() => StatsBook.InMachine = false;
}

[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.FixedUpdate))]
internal static class RunVacuumOnHost
{
    private static bool Prefix(VacuumDevice __instance)
    {
        StatsBook.InMachine = true;
        if (WorldSync.Shared is not { IsHost: false }) return true;
        __instance.RefreshPower(); // keeps its lights and sound
        return false;
    }

    private static void Postfix() => StatsBook.InMachine = false;
}

// Interact doesn't call DepositIntoTank, so both are hooked
[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.Interact))]
internal static class ShareFilledVacuum
{
    private static void Prefix(VacuumDevice __instance, out int __state) => __state = __instance.StoredBalls;
    private static void Postfix(VacuumDevice __instance, int __state) => WorldSync.Shared?.Machines.OnFilled(__instance, __instance.StoredBalls - __state);
}

[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.DepositIntoTank))]
internal static class ShareFilledTank
{
    private static void Prefix(VacuumDevice __instance, out int __state) => __state = __instance.StoredBalls;
    private static void Postfix(VacuumDevice __instance, int __state) => WorldSync.Shared?.Machines.OnFilled(__instance, __instance.StoredBalls - __state);
}

[HarmonyPatch(typeof(CarryPlacement), nameof(CarryPlacement.FlyTo))]
internal static class SharePlaced
{
    private static void Prefix(CarryPlacement __instance, Pose __0) => WorldSync.Shared?.Machines.OnPlaced(__instance, __0);
}

[HarmonyPatch(typeof(CarryPlacement), nameof(CarryPlacement.SnapTo))]
internal static class SharePlacedAtOnce
{
    private static void Prefix(CarryPlacement __instance, Pose __0) => WorldSync.Shared?.Machines.OnPlaced(__instance, __0);
}

[HarmonyPatch(typeof(RobotVacuum), nameof(RobotVacuum.IsCarryable), MethodType.Getter)]
internal static class CarryFreeRobot
{
    private static bool Prefix(RobotVacuum __instance, ref bool __result)
    {
        if (WorldSync.Shared?.Machines.IsTaken(__instance) != true) return true;
        return __result = false;
    }
}

[HarmonyPatch(typeof(RobotVacuum), nameof(RobotVacuum.StartCarry))]
internal static class ShareTakenRobot
{
    private static void Postfix(RobotVacuum __instance) => WorldSync.Shared?.Machines.OnTook(__instance);
}

[HarmonyPatch(typeof(RobotVacuum), nameof(RobotVacuum.Drop))]
internal static class ShareDroppedRobot
{
    private static void Postfix(RobotVacuum __instance, Vector3 __0) => WorldSync.Shared?.Machines.OnDropped(__instance, __0);
}

[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.IsCarryable), MethodType.Getter)]
internal static class CarryFreeVacuum
{
    private static bool Prefix(VacuumDevice __instance, ref bool __result)
    {
        if (WorldSync.Shared?.Machines.IsTaken(__instance) != true) return true;
        return __result = false;
    }
}

[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.StartCarry))]
internal static class ShareTakenVacuum
{
    private static void Postfix(VacuumDevice __instance) => WorldSync.Shared?.Machines.OnTook(__instance);
}

[HarmonyPatch(typeof(VacuumDevice), nameof(VacuumDevice.Drop))]
internal static class ShareDroppedVacuum
{
    private static void Postfix(VacuumDevice __instance, Vector3 __0) => WorldSync.Shared?.Machines.OnDropped(__instance, __0);
}

[HarmonyPatch(typeof(RobotStation), nameof(RobotStation.IsCarryable), MethodType.Getter)]
internal static class CarryFreeStation
{
    private static bool Prefix(RobotStation __instance, ref bool __result)
    {
        if (WorldSync.Shared?.Machines.IsTaken(__instance) != true) return true;
        return __result = false;
    }
}

[HarmonyPatch(typeof(RobotStation), nameof(RobotStation.StartCarry))]
internal static class ShareTakenStation
{
    private static void Postfix(RobotStation __instance) => WorldSync.Shared?.Machines.OnTook(__instance);
}
