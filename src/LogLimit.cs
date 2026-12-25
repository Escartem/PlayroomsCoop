using System.Collections.Generic;

namespace PlayroomsCoop;

// Only logs the first few lines of each kind
internal static class LogLimit
{
    private static readonly Dictionary<string, int> Counts = new();

    public static bool Allows(string what, int times = 5) => (Counts[what] = Counts.GetValueOrDefault(what) + 1) <= times;
}
