using HarmonyLib;
using TwoPixels.Interactables;
using TwoPixels.UserInterfaces;
using TwoPixels.Windows95;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(MainMenuCanvas), nameof(MainMenuCanvas.Bind))]
internal static class AddToMainMenu
{
    private static void Postfix(Windows95MainMenu __0) => CoopMenu.Instance?.AddToMainMenu(__0);
}

[HarmonyPatch(typeof(Windows95MainMenu), nameof(Windows95MainMenu.BuildNavigation))]
internal static class LinkMainMenuButton
{
    private static void Postfix() => CoopMenu.Instance?.LinkMainMenu();
}

// The normal game locks the computer by day, but rooms are made there
[HarmonyPatch(typeof(BedInteractable), nameof(BedInteractable.RefreshInteractable))]
internal static class UseComputerByDay
{
    private static void Postfix(BedInteractable __instance)
    {
        if (__instance.windows95Terminal != null) __instance._IsInteractable_k__BackingField = true;
    }
}

// Runs after the game's last program, just before the icons are placed
[HarmonyPatch(typeof(Windows95Desktop), nameof(Windows95Desktop.SetupDecorProgram))]
internal static class AddToDesktop
{
    private static void Postfix(Windows95Desktop __instance) => CoopMenu.Instance?.AddToDesktop(__instance);
}

[HarmonyPatch(typeof(Windows95Desktop), nameof(Windows95Desktop.DesktopIcons))]
internal static class ListDesktopIcon
{
    private static void Postfix(Windows95Desktop __instance, ref Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> __result) =>
        __result = CoopMenu.Instance?.WithIcon(__instance, __result) ?? __result;
}

[HarmonyPatch(typeof(Windows95Desktop), nameof(Windows95Desktop.FillWindowGroup))]
internal static class LinkProgramButtons
{
    private static void Postfix(Windows95Desktop __instance, Windows95Window __0) => CoopMenu.Instance?.LinkProgram(__instance, __0);
}
