using HarmonyLib;
using TwoPixels.EasterEgg;
using UnityEngine;

namespace PlayroomsCoop;

[HarmonyPatch(typeof(LexiCat), nameof(LexiCat.Pet))]
internal static class PetHostsCat
{
    private static bool Prefix(ref bool __result)
    {
        if (WorldSync.Shared?.Cat.OnPetting() != true) return true;
        __result = true;
        return false;
    }
}

[HarmonyPatch(typeof(LexiCat), nameof(LexiCat.Speak))]
internal static class ShareCatVoice
{
    private static void Postfix(LexiCat __instance, AudioClip __0, string __1) => WorldSync.Shared?.Cat.OnSpeaking(__instance, __0, __1);
}

[HarmonyPatch(typeof(LexiKnockable), nameof(LexiKnockable.Knock))]
internal static class ShareKnock
{
    private static void Postfix(LexiKnockable __instance, Vector3 __0, Vector3 __1, bool __result)
    {
        if (__result) WorldSync.Shared?.Cat.OnKnocked(__instance, __0, __1);
    }
}
