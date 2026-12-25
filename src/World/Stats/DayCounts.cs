using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;

namespace PlayroomsCoop;

// New ones go at the end, the numbers are in saves
internal enum Stat
{
    Collected, Deposited, ByHand, Rolled, ByVent, ByRobot, ByVacuum, ByHandVacuum,
    Earned, Refunded, SpentOnOther, SpentOnSkills, SpentInShop, SpentOnFurniture,
    Skills, Purchases, Pits, Finds, Sparrows,
    Walked, Sprinted, Flashlight, Played, Night, // in 1/100 meters or seconds
}

// What one player did on one day
internal sealed class DayCounts
{
    public static readonly int Count = Enum.GetValues<Stat>().Length;

    private readonly int[] _values = new int[Count];

    public readonly Dictionary<string, int> Rooms = new(); // balls collected
    public readonly Dictionary<string, int> Counters = new(); // what only the events count

    public int this[Stat stat]
    {
        get => _values[(int)stat];
        set => _values[(int)stat] = value;
    }

    public bool IsEmpty => _values.All(x => x == 0) && Rooms.Count == 0 && Counters.Count == 0;

    public void Add(DayCounts other, int times = 1)
    {
        for (var i = 0; i < Count; i++) _values[i] += times * other._values[i];
        Add(Rooms, other.Rooms, times);
        Add(Counters, other.Counters, times);
    }

    public void RemoveNegative()
    {
        for (var i = 0; i < Count; i++) _values[i] = Math.Max(0, _values[i]);
        RemoveNegative(Rooms);
        RemoveNegative(Counters);
    }

    public void Clear()
    {
        Array.Clear(_values, 0, Count);
        Rooms.Clear();
        Counters.Clear();
    }

    public void Write(BinaryWriter w)
    {
        w.Write7BitEncodedInt(_values.Count(x => x != 0));
        for (var i = 0; i < Count; i++)
        {
            if (_values[i] == 0) continue;
            w.Write7BitEncodedInt(i);
            w.Write7BitEncodedInt(_values[i]);
        }

        Write(w, Rooms);
        Write(w, Counters);
    }

    public static DayCounts Read(BinaryReader r)
    {
        var day = new DayCounts();
        for (var left = r.Read7BitEncodedInt(); left > 0; left--)
        {
            var (stat, value) = (r.Read7BitEncodedInt(), r.Read7BitEncodedInt());
            if (stat >= 0 && stat < Count) day._values[stat] = value; // newer versions may have more
        }

        Read(r, day.Rooms);
        Read(r, day.Counters);
        return day;
    }

    public static void Add<T>(Dictionary<T, int> to, Dictionary<T, int> from, int times = 1)
    {
        foreach (var (key, value) in from) to[key] = to.GetValueOrDefault(key) + times * value;
    }

    public static void RemoveNegative<T>(Dictionary<T, int> counts)
    {
        foreach (var key in counts.Where(x => x.Value <= 0).Select(x => x.Key).ToArray()) counts.Remove(key);
    }

    public static void Write(BinaryWriter w, Dictionary<string, int> counts)
    {
        w.Write7BitEncodedInt(counts.Count);
        foreach (var (key, value) in counts)
        {
            w.Write(key);
            w.Write7BitEncodedInt(value);
        }
    }

    public static void Read(BinaryReader r, Dictionary<string, int> counts)
    {
        for (var left = r.Read7BitEncodedInt(); left > 0; left--) counts[r.ReadString()] = r.Read7BitEncodedInt();
    }
}
