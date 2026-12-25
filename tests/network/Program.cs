using System;
using System.Collections.Generic;
using System.Linq;
using System.Threading;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// Usage: "udp", "clock", or "relay" and the relay's address with the key
internal static class Program
{
    private static int _failed;

    private static int Main(string[] args)
    {
        switch (args.FirstOrDefault())
        {
            case "udp":
                UdpTest.Run();
                break;
            case "clock":
                ClockTest.Run();
                break;
            case "relay" when args.Length == 2:
                RelayTest.Run(args[1]);
                break;
            default:
                Console.WriteLine("Usage: udp | clock | relay <address>");
                return 2;
        }

        Console.WriteLine(_failed == 0 ? "ALL PASSED" : $"{_failed} FAILED");
        return _failed;
    }

    public static void Check(string what, bool passed)
    {
        Console.WriteLine((passed ? "PASS " : "FAIL ") + what);
        if (!passed) _failed++;
    }

    // A player who stands at x and carries a robot
    public static Session.StateSource Player(string name, float x) =>
        (out PlayerState state) =>
        {
            state = new PlayerState
            {
                Name = name,
                Model = "arlecchino",
                Feet = new Vector3(x, 1, 2),
                Yaw = 90,
                Pitch = -5,
                Eyes = 1.6f,
                Flags = PlayerFlags.Crouching | PlayerFlags.UsingTool,
                Time = Time.unscaledTime,
                Tool = "hand_vacuum",
                RightItem = "robot:3",
                LeftItem = null,
            };
            return true;
        };

    // Whether everything about Bob, who stands at 2, arrived
    public static bool BobIsIntact()
    {
        var bob = RemoteAvatar.Alive.First(x => x.State.Name == "Bob").State;
        return bob.Feet.x == 2 && bob.Yaw == 90 && bob.Pitch == -5 && bob.Eyes == 1.6f && bob.Time > 0
            && bob.Tool == "hand_vacuum" && bob.Model == "arlecchino" && bob.RightItem == "robot:3" && bob.LeftItem == ""
            && bob.Flags == (PlayerFlags.Crouching | PlayerFlags.UsingTool);
    }

    // All avatars in all games, so with three players each name is there twice
    public static string Names() => string.Join(",", RemoteAvatar.Alive.Select(x => x.State.Name).OrderBy(x => x));

    public static void Wait(float seconds, params Session[] sessions) => Until(seconds, () => false, sessions);

    public static bool Until(float seconds, Func<bool> done, params Session[] sessions)
    {
        var end = Time.unscaledTime + seconds;
        while (Time.unscaledTime < end)
        {
            foreach (var session in sessions) session.Tick(null);
            if (done()) return true;
            Thread.Sleep(5);
        }

        return done();
    }

    // Random packets, then a player at NaN
    public static IEnumerable<byte[]> Garbage()
    {
        var random = new Random(1);
        for (var i = 0; i < 500; i++)
        {
            var packet = new byte[random.Next(1, 60)];
            random.NextBytes(packet);
            if (i % 2 == 0) packet[0] = 1;
            yield return packet;
        }

        var writer = new NetDataWriter();
        writer.Put((byte)1);
        writer.Put(5);
        new PlayerState { Name = "NaN", Feet = new Vector3(float.NaN, 0, 0) }.Write(writer);
        yield return writer.CopyData();
    }
}
