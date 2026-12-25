using System;
using System.Collections.Generic;
using TwoPixels.Services.Stats;

namespace PlayroomsCoop;

// The open world's TeamStats. They're inside the game's save, so they always match it.
internal static class StatsBook
{
    private const string Key = "PlayroomsCoop_Stats";

    public static TeamStats Team { get; private set; } = new();

    // The guest who was caught, until the last save is loaded
    public static string Victim { get; set; }

    // True while a robot or vacuum runs
    public static bool InMachine { get; set; }

    // A death that the game is about to count
    public struct Death
    {
        public TeamStats Before; // null when there's nothing to add
        public string Killer;
        public int Day;
    }

    // Empty if the save never had a guest
    public static List<PlayerCounts> Split() =>
        Ledger.Game is { } game ? Team.Split(Ledger.Read(game), Plugin.Settings.PlayerName) : new List<PlayerCounts>();

    // What the game's list can't tell: a guest's own actions, or on the host those of others
    public static DayCounts Page(StatsLedger ledger)
    {
        var world = WorldSync.Current;
        if (WorldSync.IsGuest) return world.IsApplying || InMachine || WorldSync.Shared == null ? null : world.Stats.Mine;
        if (!Team.IsTracking) return null;
        var day = ledger.CurrentDay - 1;
        if (InMachine) return Team.Machines.Day(day);
        return world is { IsApplying: true } or { IsWriting: true } ? Team.Echo.Day(day) : null;
    }

    public static void Load(ES3Settings save)
    {
        Team = new TeamStats();
        if (WorldCopy.IsCopy) return;
        try
        {
            if (ES3.KeyExists(Key, save)) Team = TeamStats.Unpack(Convert.FromBase64String(ES3.LoadString(Key, "", save)));
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[stats] can't read the players' statistics in this save, starting new ones: {e}");
        }
    }

    public static void Save(ES3Settings save)
    {
        if (!Team.IsTracking || WorldCopy.IsCopy) return;
        try
        {
            Il2CppSystem.Object text = (Il2CppSystem.String)Convert.ToBase64String(Team.Pack());
            ES3.Save(Key, text, save);
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[stats] can't save the players' statistics: {e}");
        }
    }

    public static Death BeforeRestoring(StatsLedger ledger) =>
        ledger._deathPending && Team.IsTracking ? new Death { Before = Team, Killer = ledger._deathKiller ?? "creature", Day = ledger._deathDay } : default;

    // Saves the death right away like the game does, or quitting would undo it
    public static void AfterRestoring(Death death, ES3Settings save)
    {
        var victim = Victim;
        Victim = null;
        if (death.Before == null) return;
        Team.GoOnAfter(death.Before, victim, death.Killer, death.Day);
        Save(save);
    }
}
