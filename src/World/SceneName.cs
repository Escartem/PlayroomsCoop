using UnityEngine;

namespace PlayroomsCoop;

// Ids for scene objects, the same on every computer
internal static class SceneName
{
    // For objects that can be moved
    public static int ByPath(Transform place)
    {
        var hash = 2166136261u;
        for (; place != null; place = place.parent) Mix(ref hash, $"{place.name}/{place.GetSiblingIndex()}/");
        return Finish(hash);
    }

    // For fixed objects whose siblings may come and go
    public static int ByPosition(Transform place)
    {
        var hash = 2166136261u;
        var at = place.position;
        Mix(ref hash, $"{Mathf.RoundToInt(at.x * 10f)},{Mathf.RoundToInt(at.y * 10f)},{Mathf.RoundToInt(at.z * 10f)}/");
        for (; place != null; place = place.parent) Mix(ref hash, $"{place.name}/");
        return Finish(hash);
    }

    // For objects the game has its own names for
    public static int ByName(string name)
    {
        var hash = 2166136261u;
        Mix(ref hash, name);
        return Finish(hash);
    }

    private static void Mix(ref uint hash, string text)
    {
        foreach (var c in text) hash = (hash ^ c) * 16777619u;
    }

    private static int Finish(uint hash) => hash == 0 ? 1 : unchecked((int)hash);
}
