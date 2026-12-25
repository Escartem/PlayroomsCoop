using System;

namespace PlayroomsCoop;

// Usage: nothing, or a save file and its profile to test packing them. They're only read.
internal static class Program
{
    public static readonly NumberKey Cash = new(NumberKind.Currency, "balls");
    public static readonly NumberKey Skill = new(NumberKind.Skill, "speed");

    private static int _failed;

    private static int Main(string[] args)
    {
        RandomGames.Run();
        RulesTest.Run();
        BoardTest.Run();
        ContactTest.Run();
        BallMotionTest.Run();
        LightTest.Run();
        StatsTest.Run();
        if (args.Length == 2) SaveTest.Run(args[0], args[1]);
        else Console.WriteLine("SKIPPED packing a save file, none was given");
        Console.WriteLine(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
        return _failed;
    }

    public static void Check(string what, bool passed)
    {
        Console.WriteLine((passed ? "PASS " : "FAIL ") + what);
        if (!passed) _failed++;
    }
}
