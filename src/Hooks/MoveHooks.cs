using HarmonyLib;
using TwoPixels.Player;

namespace PlayroomsCoop;

// Changes the speed, because colliders would block balls, monsters and the crosshair
[HarmonyPatch(typeof(MoveBehaviour), nameof(MoveBehaviour.Move))]
internal static class BumpIntoPlayers
{
    private static void Postfix(MoveBehaviour __instance)
    {
        if (CoopNet.Instance is { Active: true } net && __instance.IsBehaviourActive) net.Bump(__instance._playerBehaviourController);
    }
}
