using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Splits the game's counts between players, over saves and deaths
internal static class StatsTest
{
    private static readonly string[] Rooms = { "hub", "hotel" };

    public static void Run()
    {
        Shares();
        Death();
        Alone();
        Check("stats of an unknown version are refused", Throws(() => TeamStats.Unpack(new byte[] { 99, 1, 2 })) && Throws(() => TeamStats.Unpack(Array.Empty<byte>())));
    }

    // Random actions, counted like the hooks do
    private static void Shares()
    {
        var random = new Random(5);
        var (game, team) = (new PlayerCounts(), new TeamStats { IsTracking = true });
        var truth = new Dictionary<string, PlayerCounts> { ["host"] = new(), ["a"] = new(), ["b"] = new(), ["machines"] = new() };
        for (var i = 0; i < 20000; i++)
        {
            var who = truth.Keys.ElementAt(random.Next(4));
            var day = i / 4000;
            var (did, room) = (new DayCounts(), Rooms[random.Next(2)]);
            var isBall = random.Next(3) > 0;
            if (isBall)
            {
                did[Stat.Collected] = did.Rooms[room] = 1;
            }
            else
            {
                (did[Stat.Deposited], did[Stat.Earned], did[Stat.Played]) = (7, 21, who == "machines" ? 0 : 150);
                did.Counters["gifts"] = 1;
            }

            truth[who].Day(day).Add(did);
            var isGuest = who.Length == 1;
            if (isGuest) team.Guest(who, "Name of " + who).Day(day).Add(did);
            if (!isGuest || isBall) game.Day(day).Add(did); // the host's game repeats only the guests' balls
            if (isGuest && isBall) team.Echo.Day(day).Add(did);
            if (who == "machines") team.Machines.Day(day).Add(did);
            if (i % 5000 == 0) team = TeamStats.Unpack(team.Pack());
        }

        var lists = TeamStats.UnpackLists(TeamStats.PackLists(team.Split(game, "Me")));
        Check($"one list for each ({string.Join(", ", lists.Select(x => x.Name))})",
            lists.Select(x => x.Name).SequenceEqual(new[] { TeamStats.Everyone, "Me", "Name of a", "Name of b", TeamStats.MachinesName }));
        Check("everyone gets what they did, day by day", Same(lists[1], truth["host"]) && Same(lists[2], truth["a"]) && Same(lists[3], truth["b"]) && Same(lists[4], truth["machines"]));
        Check("and together it's all of it", lists[0].Sum(Stat.Collected) == truth.Values.Sum(x => x.Sum(Stat.Collected))
            && lists[0].Sum(Stat.Earned) == truth.Values.Sum(x => x.Sum(Stat.Earned)) && lists[0].SumRooms()["hub"] == truth.Values.Sum(x => x.SumRooms()["hub"]));
        Check("but the time isn't counted twice", lists[0].Sum(Stat.Played) == game.Sum(Stat.Played));
        Check($"it stays small ({TeamStats.PackLists(lists).Length} bytes)", TeamStats.PackLists(lists).Length < 4096);
    }

    private static void Death()
    {
        var before = new TeamStats { IsTracking = true };
        before.Guest("a", "Ann").Day(0)[Stat.Collected] = 100;
        before.Echo.Day(0)[Stat.Collected] = 100;
        var save = before.Pack();
        before.Guest("a", "Ann").Day(0)[Stat.Collected] += 30;
        before.Echo.Day(0)[Stat.Collected] += 30;
        before.Guest("b", "Bob").Day(0)[Stat.Earned] = 5; // after the save

        var after = TeamStats.Unpack(save);
        after.GoOnAfter(before, "a", "creature", 1);
        var game = new PlayerCounts { BallsLost = 40 }; // 10 of them were the host's
        game.Day(0)[Stat.Collected] = 150;
        game.AddDeath("creature", 1);
        var lists = after.Split(game, "Me");
        var (all, me, ann, bob) = (lists[0], lists[1], lists[2], lists[3]);
        Check("a death takes everyone back to the save", ann.Sum(Stat.Collected) == 100 && me.Sum(Stat.Collected) == 50 && bob.Sum(Stat.Earned) == 0);
        Check("each loses their own", ann.BallsLost == 30 && me.BallsLost == 10 && bob.CashLost == 5 && all.BallsLost == 40);
        Check("and it counts for the one who was caught", ann.Deaths == 1 && ann.Killers["creature"] == 1 && ann.DeathDays[1] == 1 && me.Deaths == 0 && bob.Deaths == 0 && all.Deaths == 1);

        after.GoOnAfter(TeamStats.Unpack(after.Pack()), null, "creature", 2);
        game.AddDeath("creature", 2);
        lists = after.Split(game, "Me");
        Check("also when it was the host", lists[1].Deaths == 1 && lists[1].DeathDays.ContainsKey(2) && lists[2].Deaths == 1 && lists[0].Deaths == 2);
    }

    private static void Alone()
    {
        var team = new TeamStats();
        var game = new PlayerCounts();
        game.Day(3)[Stat.Collected] = 5;
        Check("alone there is nothing to choose from", team.Split(game, "Me").Count == 0 && !TeamStats.Unpack(team.Pack()).IsTracking);
    }

    private static bool Same(PlayerCounts a, PlayerCounts b) => Write(a) == Write(b);

    private static string Write(PlayerCounts player) => string.Join("\n", player.Days.Select(x =>
        $"{x.Key}: {string.Join(" ", Enum.GetValues<Stat>().Select(s => x.Value[s]))} {Write(x.Value.Rooms)} {Write(x.Value.Counters)}"));

    private static string Write(Dictionary<string, int> counts) => string.Join(" ", counts.OrderBy(x => x.Key).Select(x => $"{x.Key}={x.Value}"));

    private static bool Throws(Action action)
    {
        try
        {
            action();
            return false;
        }
        catch (InvalidDataException)
        {
            return true;
        }
    }
}
