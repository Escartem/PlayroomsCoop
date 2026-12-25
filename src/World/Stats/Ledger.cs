using System;
using System.Collections.Generic;
using TwoPixels.Services.Stats;
using UnityEngine;
using Days = Il2CppSystem.Collections.Generic.List<TwoPixels.Services.Stats.StatsDay>;
using Counts = Il2CppSystem.Collections.Generic.Dictionary<string, int>;

namespace PlayroomsCoop;

// Reads the game's list for stats.exe, and fills others to show there
internal static class Ledger
{
    private static StatsLedger _game;

    // The game's own, or null
    public static StatsLedger Game
    {
        get
        {
            if (_game == null) _game = UnityEngine.Object.FindAnyObjectByType<StatsLedger>();
            return _game == null ? null : _game;
        }
    }

    public static PlayerCounts Read(StatsLedger ledger)
    {
        var player = new PlayerCounts();
        var days = ledger._data.Days;
        for (var i = 0; i < days.Count; i++)
        {
            var (from, to) = (days[i], player.Day(i));
            (to[Stat.Collected], to[Stat.Deposited]) = (from.BallsCollected, from.BallsDeposited);
            for (var c = 0; c < from.DepositedByChannel.Length; c++) to[Stat.ByHand + c] = from.DepositedByChannel[c];
            (to[Stat.Earned], to[Stat.Refunded]) = (from.CashEarned, from.CashRefunded);
            for (var s = 0; s < from.SpentBySink.Length; s++) to[Stat.SpentOnOther + s] = from.SpentBySink[s];
            (to[Stat.Skills], to[Stat.Purchases], to[Stat.Pits]) = (from.SkillLevelsBought, from.PurchasesMade, from.PitsCompleted);
            (to[Stat.Finds], to[Stat.Sparrows]) = (from.CollectablesFound, from.SparrowsFound);
            var times = Times(from);
            for (var t = 0; t < times.Length; t++) to[Stat.Walked + t] = Small(times[t]);
            foreach (var pair in from.BallsByRoom) to.Rooms[pair.Key] = pair.Value;
            foreach (var pair in from.Counters) to.Counters[pair.Key] = pair.Value;
        }

        var mishaps = ledger._mishaps;
        (player.Deaths, player.BallsLost, player.CashLost, player.TimeLost) = (mishaps.Deaths, mishaps.BallsLost, mishaps.CashLost, Small(mishaps.SecondsLost));
        foreach (var pair in mishaps.DeathsByKiller) player.Killers[pair.Key] = pair.Value;
        foreach (var pair in mishaps.DeathsByDay) player.DeathDays[pair.Key] = pair.Value;
        return player;
    }

    // Everything from Walked on, over all days. The game adds to it every frame.
    public static int[] ReadTimes(StatsLedger ledger)
    {
        var sums = new float[5];
        var days = ledger._data.Days;
        for (var i = 0; i < days.Count; i++)
        {
            var times = Times(days[i]);
            for (var t = 0; t < times.Length; t++) sums[t] += times[t];
        }

        return Array.ConvertAll(sums, Small);
    }

    // game is for shared things like the balance and full pits
    public static void Fill(StatsLedger ledger, StatsLedger game, PlayerCounts player)
    {
        var days = new Days();
        var gameDays = game._data.Days;
        for (var i = 0; i < gameDays.Count; i++)
        {
            var (from, to) = (player.Days.GetValueOrDefault(i) ?? new DayCounts(), new StatsDay());
            to.EnsureShape();
            (to.BallsCollected, to.BallsDeposited, to.Balance) = (from[Stat.Collected], from[Stat.Deposited], gameDays[i].Balance);
            for (var c = 0; c < to.DepositedByChannel.Length; c++) to.DepositedByChannel[c] = from[Stat.ByHand + c];
            (to.CashEarned, to.CashRefunded) = (from[Stat.Earned], from[Stat.Refunded]);
            for (var s = 0; s < to.SpentBySink.Length; s++) to.SpentBySink[s] = from[Stat.SpentOnOther + s];
            (to.SkillLevelsBought, to.PurchasesMade, to.PitsCompleted) = (from[Stat.Skills], from[Stat.Purchases], from[Stat.Pits]);
            (to.CollectablesFound, to.SparrowsFound) = (from[Stat.Finds], from[Stat.Sparrows]);
            (to.MetersWalked, to.SecondsSprinted, to.SecondsFlashlight) = (from[Stat.Walked] / 100f, from[Stat.Sprinted] / 100f, from[Stat.Flashlight] / 100f);
            (to.SecondsPlayed, to.SecondsNight) = (from[Stat.Played] / 100f, from[Stat.Night] / 100f);
            Copy(from.Rooms, to.BallsByRoom);
            Copy(from.Counters, to.Counters);
            days.Add(to);
        }

        var mishaps = new StatsMishaps { Deaths = player.Deaths, BallsLost = player.BallsLost, CashLost = player.CashLost, SecondsLost = player.TimeLost / 100f };
        Copy(player.Killers, mishaps.DeathsByKiller);
        foreach (var (day, deaths) in player.DeathDays) mishaps.DeathsByDay[day] = deaths;
        ledger._data = new StatsLedgerData { Days = days, PitCompletedOnDay = game._data.PitCompletedOnDay };
        ledger._mishaps = mishaps;
        ledger._Revision_k__BackingField++;
    }

    private static float[] Times(StatsDay day) => new[] { day.MetersWalked, day.SecondsSprinted, day.SecondsFlashlight, day.SecondsPlayed, day.SecondsNight };

    private static int Small(float value) => (int)Mathf.Min(value * 100f, 2e9f);

    private static void Copy(Dictionary<string, int> from, Counts to)
    {
        foreach (var (key, value) in from) to[key] = value;
    }
}
