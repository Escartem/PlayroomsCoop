using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PlayroomsCoop;

// What a player did, by day. Days start at 0 like in the game's list.
internal sealed class PlayerCounts
{
    public string Name = "";
    public readonly SortedDictionary<int, DayCounts> Days = new();
    public int Deaths;
    public int BallsLost, CashLost, TimeLost; // lost by dying, time in 1/100 seconds
    public readonly Dictionary<string, int> Killers = new();
    public readonly Dictionary<int, int> DeathDays = new();

    public bool IsEmpty => Deaths == 0 && BallsLost == 0 && CashLost == 0 && TimeLost == 0 && Days.Values.All(x => x.IsEmpty);

    public DayCounts Day(int day)
    {
        if (!Days.TryGetValue(day, out var counts)) Days[day] = counts = new DayCounts();
        return counts;
    }

    public int Sum(Stat stat) => Days.Values.Sum(x => x[stat]);

    public Dictionary<string, int> SumRooms()
    {
        var rooms = new Dictionary<string, int>();
        foreach (var day in Days.Values) DayCounts.Add(rooms, day.Rooms);
        return rooms;
    }

    public void Add(PlayerCounts other, int times = 1)
    {
        foreach (var (day, counts) in other.Days) Day(day).Add(counts, times);
        Deaths += times * other.Deaths;
        AddLost(other, times);
        DayCounts.Add(Killers, other.Killers, times);
        DayCounts.Add(DeathDays, other.DeathDays, times);
    }

    public void AddLost(PlayerCounts other, int times = 1)
    {
        BallsLost += times * other.BallsLost;
        CashLost += times * other.CashLost;
        TimeLost += times * other.TimeLost;
    }

    public void AddDeath(string killer, int day)
    {
        Deaths++;
        Killers[killer] = Killers.GetValueOrDefault(killer) + 1;
        DeathDays[day] = DeathDays.GetValueOrDefault(day) + 1;
    }

    // Adds what was lost since the last save
    public void Lose(PlayerCounts before)
    {
        BallsLost += Math.Max(0, before.Sum(Stat.Collected) - Sum(Stat.Collected));
        CashLost += Math.Max(0, before.Sum(Stat.Earned) - Sum(Stat.Earned));
        TimeLost += Math.Max(0, before.Sum(Stat.Played) - Sum(Stat.Played));
    }

    public void RemoveNegative()
    {
        foreach (var day in Days.Values) day.RemoveNegative();
        (Deaths, BallsLost, CashLost, TimeLost) = (Math.Max(0, Deaths), Math.Max(0, BallsLost), Math.Max(0, CashLost), Math.Max(0, TimeLost));
        DayCounts.RemoveNegative(Killers);
        DayCounts.RemoveNegative(DeathDays);
    }

    public void Write(BinaryWriter w)
    {
        w.Write(Name);
        w.Write7BitEncodedInt(Days.Count);
        foreach (var (day, counts) in Days)
        {
            w.Write7BitEncodedInt(day);
            counts.Write(w);
        }

        foreach (var number in new[] { Deaths, BallsLost, CashLost, TimeLost }) w.Write7BitEncodedInt(number);
        DayCounts.Write(w, Killers);
        w.Write7BitEncodedInt(DeathDays.Count);
        foreach (var (day, deaths) in DeathDays)
        {
            w.Write7BitEncodedInt(day);
            w.Write7BitEncodedInt(deaths);
        }
    }

    public static PlayerCounts Read(BinaryReader r)
    {
        var player = new PlayerCounts { Name = r.ReadString() };
        for (var left = r.Read7BitEncodedInt(); left > 0; left--) player.Days[r.Read7BitEncodedInt()] = DayCounts.Read(r);
        (player.Deaths, player.BallsLost) = (r.Read7BitEncodedInt(), r.Read7BitEncodedInt());
        (player.CashLost, player.TimeLost) = (r.Read7BitEncodedInt(), r.Read7BitEncodedInt());
        DayCounts.Read(r, player.Killers);
        for (var left = r.Read7BitEncodedInt(); left > 0; left--) player.DeathDays[r.Read7BitEncodedInt()] = r.Read7BitEncodedInt();
        return player;
    }
}
