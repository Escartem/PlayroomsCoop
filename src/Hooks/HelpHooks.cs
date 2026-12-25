using HarmonyLib;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using TwoPixels.Room;

namespace PlayroomsCoop;

// The pause menu's help page

[HarmonyPatch(typeof(BallService), nameof(BallService.ResetRoomBalls))]
internal static class ShareBallReset
{
    private static void Postfix(RoomObject __0) => WorldSync.Shared?.HelpPage.OnBallsReset(__0);
}

[HarmonyPatch(typeof(DeviceHomecoming), nameof(DeviceHomecoming.ReturnAllHome))]
internal static class CallMachinesOnHost
{
    private static void Prefix(bool __0, out bool __state)
    {
        if (__0) WorldSync.Shared?.HelpPage.OnMachinesCalled();
        __state = WorldSync.IsGuest && WorldSync.Current.SetApplying(true);
    }

    private static void Postfix(bool __state)
    {
        if (WorldSync.IsGuest) WorldSync.Current.SetApplying(__state);
    }
}

[HarmonyPatch(typeof(GameManager), nameof(GameManager.RestartDay))]
internal static class RestartDayTogether
{
    private static bool Prefix()
    {
        if (!WorldSync.IsGuest || WorldSync.Current.IsApplying) return true;
        CoopNet.Instance.Say("Only the host can start the day over");
        return false;
    }

    private static void Postfix() => WorldSync.Shared?.HelpPage.OnDayRestarted();
}
