using TwoPixels.Ball;
using TwoPixels.Services.InputService;
using UnityEngine;

namespace PlayroomsCoop;

// Names carried objects, so other games can find theirs
internal static class Carryables
{
    public static string KeyOf(ICarryable item)
    {
        var transform = item?.CarryableTransform;
        if (transform == null) return "";
        var robot = transform.GetComponent<RobotVacuum>();
        if (robot != null) return $"robot:{robot.FleetIndex}";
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
                foreach (var r in Object.FindObjectsByType<RobotVacuum>(FindObjectsInactive.Exclude))
                    if (r.FleetIndex.ToString() == id) return r.transform;
                return null;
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

    public static string Describe(string key)
    {
        Split(key, out var kind, out var id);
        return kind switch
        {
            "robot" => "robot vacuum",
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
