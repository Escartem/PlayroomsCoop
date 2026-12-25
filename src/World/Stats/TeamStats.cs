using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Linq;

namespace PlayroomsCoop;

// Who did what in one save. The game's list stays as it is, this only has what's needed to split it.
// Doesn't use the game, so the tests can.
internal sealed class TeamStats
{
    public const string Everyone = "Everyone", MachinesName = "Robots and vacuums";
    private const byte Version = 1;

    private readonly Dictionary<string, PlayerCounts> _guests = new(); // by Id from their settings

    // Guests' actions that the game counted for the host
    public PlayerCounts Echo { get; private set; } = new();

    // What the machines did, also in the game's list
    public PlayerCounts Machines { get; private set; } = new();

    // Only true once there was a guest
    public bool IsTracking { get; set; }

    public bool HasGuests => _guests.Values.Any(x => !x.IsEmpty);

    public PlayerCounts Guest(string id, string name)
    {
        if (!_guests.TryGetValue(id, out var guest)) _guests[id] = guest = new PlayerCounts();
        if (name.Length > 0) guest.Name = name; // may have changed
        return guest;
    }

    // Called on the last save after a death, what isn't in it is lost.
    // victim is null for the host, days start at 1.
    public void GoOnAfter(TeamStats before, string victim, string killer, int day)
    {
        IsTracking |= before.IsTracking;
        foreach (var (id, guest) in before._guests) Guest(id, guest.Name).Lose(guest);
        Echo.Lose(before.Echo);
        Machines.Lose(before.Machines);
        if (victim == null || !_guests.TryGetValue(victim, out var caught)) return;
        caught.AddDeath(killer, day);
        Echo.AddDeath(killer, day); // the game counts it for the host
    }

    // Everyone together, the host, each guest and the machines. Empty without guests.
    public List<PlayerCounts> Split(PlayerCounts game, string host)
    {
        var lists = new List<PlayerCounts>();
        if (!HasGuests) return lists;
        var own = new PlayerCounts { Name = host };
        own.Add(game);
        own.Add(Echo, -1);
        own.Add(Machines, -1);
        own.RemoveNegative();

        var all = new PlayerCounts { Name = Everyone };
        foreach (var part in _guests.Values.Append(own).Append(Machines)) all.Add(part);
        foreach (var (day, counts) in all.Days)
        {
            // Everyone has the same days and nights
            var clock = game.Days.GetValueOrDefault(day);
            (counts[Stat.Played], counts[Stat.Night]) = (clock?[Stat.Played] ?? 0, clock?[Stat.Night] ?? 0);
        }

        all.TimeLost = game.TimeLost;
        lists.Add(all);
        lists.Add(own);
        lists.AddRange(_guests.Values.Where(x => !x.IsEmpty).OrderBy(x => x.Name, StringComparer.OrdinalIgnoreCase));
        if (!Machines.IsEmpty)
        {
            Machines.Name = MachinesName;
            lists.Add(Machines);
        }

        return lists;
    }

    public byte[] Pack() => Pack(w =>
    {
        w.Write(IsTracking);
        Echo.Write(w);
        Machines.Write(w);
        w.Write7BitEncodedInt(_guests.Count);
        foreach (var (id, guest) in _guests)
        {
            w.Write(id);
            guest.Write(w);
        }
    });

    public static TeamStats Unpack(byte[] packed)
    {
        using var r = Open(packed);
        var team = new TeamStats { IsTracking = r.ReadBoolean(), Echo = PlayerCounts.Read(r), Machines = PlayerCounts.Read(r) };
        for (var left = r.Read7BitEncodedInt(); left > 0; left--) team._guests[r.ReadString()] = PlayerCounts.Read(r);
        return team;
    }

    // For guests who open stats.exe
    public static byte[] PackLists(List<PlayerCounts> lists) => Pack(w =>
    {
        w.Write7BitEncodedInt(lists.Count);
        foreach (var list in lists) list.Write(w);
    });

    public static List<PlayerCounts> UnpackLists(byte[] packed)
    {
        using var r = Open(packed);
        var lists = new List<PlayerCounts>();
        for (var left = r.Read7BitEncodedInt(); left > 0; left--) lists.Add(PlayerCounts.Read(r));
        return lists;
    }

    private static byte[] Pack(Action<BinaryWriter> write)
    {
        var packed = new MemoryStream();
        packed.WriteByte(Version);
        using (var w = new BinaryWriter(new DeflateStream(packed, CompressionLevel.Optimal))) write(w);
        return packed.ToArray();
    }

    private static BinaryReader Open(byte[] packed)
    {
        if (packed.Length == 0 || packed[0] != Version) throw new InvalidDataException("stats of another version");
        return new BinaryReader(new DeflateStream(new MemoryStream(packed, 1, packed.Length - 1), CompressionMode.Decompress));
    }
}
