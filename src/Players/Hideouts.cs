using System;
using System.Collections.Generic;
using TwoPixels.BackroomCleaner;
using UnityEngine;

namespace PlayroomsCoop;

// Where the others hide. A hideout only fits one player.
internal static class Hideouts
{
    private const float Reach = 3f, OpenFor = 0.7f;

    private static readonly Dictionary<int, (SeasonalHideout Hideout, string Name)> Taken = new();
    private static readonly List<(SeasonalHideout Hideout, float At)> Closing = new();

    public static void Enter(int player, string name, Vector3 feet)
    {
        var hideout = Nearest(feet);
        if (hideout == null) return;
        Taken[player] = (hideout, name);
        MoveLid(hideout);
    }

    public static void Leave(int player)
    {
        if (Taken.Remove(player, out var taken) && taken.Hideout != null) MoveLid(taken.Hideout);
    }

    // Who else is in there, or null
    public static string NameIn(SeasonalHideout hideout)
    {
        foreach (var (taken, name) in Taken.Values)
            if (taken != null && hideout != null && taken.Pointer == hideout.Pointer) return name;
        return null;
    }

    public static void Tick()
    {
        for (var i = Closing.Count - 1; i >= 0; i--)
        {
            var (hideout, at) = Closing[i];
            if (Time.time < at) continue;
            Closing.RemoveAt(i);
            if (IsFree(hideout)) hideout.StartCoroutine(hideout.CloseRoutine());
        }
    }

    private static void MoveLid(SeasonalHideout hideout)
    {
        if (!IsFree(hideout)) return;
        try
        {
            hideout.PlayLid(true);
            hideout.StartCoroutine(hideout.TiltLid(hideout.lidOpenAngle, 0f, hideout.lidOpenSeconds, false));
            Closing.Add((hideout, Time.time + hideout.lidOpenSeconds + OpenFor));
        }
        catch (Exception e)
        {
            if (LogLimit.Allows("lid")) Plugin.Logger.LogWarning($"[hideout] can't move the lid: {e}");
        }
    }

    // Not used by this player
    private static bool IsFree(SeasonalHideout hideout) =>
        hideout != null && hideout.isActiveAndEnabled && hideout.lid != null && !hideout.IsOccupied && !hideout.IsBusy;

    private static SeasonalHideout Nearest(Vector3 feet)
    {
        SeasonalHideout nearest = null;
        var best = Reach;
        foreach (var hideout in UnityEngine.Object.FindObjectsByType<SeasonalHideout>(FindObjectsInactive.Exclude))
        {
            var inside = hideout.inside != null ? hideout.inside : hideout.transform;
            var distance = Vector3.Distance(inside.position, feet);
            if (distance < best) (nearest, best) = (hideout, distance);
        }

        return nearest;
    }
}
