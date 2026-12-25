using System.Collections.Generic;
using TwoPixels.Ball;
using TwoPixels.Services.InputService;
using UnityEngine;

namespace PlayroomsCoop;

// Names carried objects, so other games can find theirs
internal static class Carryables
{
    private const char More = '+'; // between stacked robots

    public static string KeyOf(ICarryable item)
    {
        var transform = item?.CarryableTransform;
        if (transform == null) return "";
        var robot = transform.GetComponent<RobotVacuum>();
        if (robot != null)
        {
            var key = $"robot:{robot.FleetIndex}";
            var stack = robot._stack;
            for (var i = 0; stack != null && i < stack.Count; i++) if (stack[i] != null) key += $"{More}{stack[i].FleetIndex}";
            return key;
        }

        var vacuum = transform.GetComponent<VacuumDevice>();
        if (vacuum != null) return $"vacuum:{vacuum.DeviceIndex}";
        var station = transform.GetComponent<RobotStation>();
        return station != null ? $"station:{station.FleetIndex}" : $"object:{transform.name}";
    }

    public static Transform Find(string key)
    {
        Split(key, out var kind, out var id);
        switch (kind)
        {
            case "robot":
                return FindRobot(id.Split(More)[0])?.transform;
            case "vacuum":
                foreach (var v in Object.FindObjectsByType<VacuumDevice>(FindObjectsInactive.Exclude))
                    if (v.DeviceIndex.ToString() == id) return v.transform;
                return null;
            case "station":
                foreach (var s in Object.FindObjectsByType<RobotStation>(FindObjectsInactive.Exclude))
                    if (s.FleetIndex.ToString() == id) return s.transform;
                return null;
            default:
                var found = id.Length > 0 ? GameObject.Find(id) : null;
                return found == null ? null : found.transform;
        }
    }

    // What's stacked on it, and how high
    public static List<(Transform What, float Height)> OnTop(string key)
    {
        var found = new List<(Transform, float)>();
        Split(key, out var kind, out var id);
        var ids = id.Split(More);
        if (kind != "robot" || ids.Length < 2 || FindRobot(ids[0]) is not { } lowest) return found;
        for (var i = 1; i < ids.Length; i++) if (FindRobot(ids[i]) is { } robot) found.Add((robot.transform, i * lowest.stackSpacing));
        return found;
    }

    private static RobotVacuum FindRobot(string id)
    {
        foreach (var robot in Object.FindObjectsByType<RobotVacuum>(FindObjectsInactive.Exclude))
            if (robot.FleetIndex.ToString() == id) return robot;
        return null;
    }

    public static string Describe(string key)
    {
        Split(key, out var kind, out var id);
        return kind switch
        {
            "robot" => id.Contains(More) ? $"{id.Split(More).Length} robot vacuums" : "robot vacuum",
            "vacuum" => "vacuum",
            "station" => "charging station",
            _ => id.Replace("(Clone)", "").Trim(),
        };
    }

    private static void Split(string key, out string kind, out string id)
    {
        var colon = key.IndexOf(':');
        kind = colon < 0 ? "" : key[..colon];
        id = colon < 0 ? key : key[(colon + 1)..];
    }
}
