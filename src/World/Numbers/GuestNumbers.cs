using System.Collections.Generic;
using System.Linq;

namespace PlayroomsCoop;

// The host's numbers, plus the guest's own changes that the host hasn't confirmed yet
internal sealed class GuestNumbers
{
    private readonly Dictionary<NumberKey, int> _host = new();
    private readonly List<NumberChange> _pending = new();
    private readonly Dictionary<int, float> _sentAt = new(); // by sequence
    private int _sequence;

    public int Era { get; private set; }
    public int HostEra { get; private set; }

    public int Value(NumberKey key) =>
        _pending.Where(x => x.Key == key).Aggregate(_host.GetValueOrDefault(key), (value, change) => change.On(value));

    // Returns what to tell the host, if anything
    public NumberChange? Changed(NumberKey key, int value, bool add, float now = 0f)
    {
        var known = Value(key);
        if (known == value) return null;
        var change = new NumberChange(++_sequence, Era, key, add, add ? value - known : value);
        _pending.Add(change);
        _sentAt[change.Sequence] = now;
        return change;
    }

    // Drops changes the host never answered. Returns what to write into this game.
    public List<(NumberKey Key, int Value)> GiveUp(float now, float after)
    {
        foreach (var done in _sentAt.Keys.Where(x => _pending.All(p => p.Sequence != x)).ToArray()) _sentAt.Remove(done);
        var lost = _pending.Where(x => now - _sentAt[x.Sequence] > after).ToArray();
        foreach (var change in lost) _pending.Remove(change);
        return lost.Select(x => x.Key).Distinct().Select(key => (key, Value(key))).ToList();
    }

    // Returns the numbers that are wrong, with the right values
    public List<(NumberKey Key, int Value)> Differences(IReadOnlyDictionary<NumberKey, int> values)
    {
        var wrong = new List<(NumberKey, int)>();
        if (HostEra != Era) return wrong; // one side still has to load the last save
        foreach (var key in values.Keys.Union(_host.Keys))
            if (values.GetValueOrDefault(key) != Value(key)) wrong.Add((key, Value(key)));
        return wrong;
    }

    // Returns what to write into this game
    public List<(NumberKey Key, int Value)> FromHost(int era, int done, IReadOnlyList<(NumberKey Key, int Value)> values, bool all)
    {
        if (era < Era) return new(); // from before the host loaded the save
        if (all) _host.Clear();
        HostEra = era;
        var touched = values.Select(x => x.Key).ToHashSet();
        foreach (var (key, value) in values) _host[key] = value;
        if (era != Era) return new(); // this game hasn't loaded it yet

        foreach (var change in _pending.Where(x => x.Sequence <= done)) touched.Add(change.Key);
        _pending.RemoveAll(x => x.Sequence <= done);
        return touched.Select(key => (key, Value(key))).ToList();
    }

    // The host's world from that era was loaded
    public List<(NumberKey Key, int Value)> Loaded(int era, IReadOnlyDictionary<NumberKey, int> values)
    {
        // Anything sent since then is newer than the file
        var newer = HostEra == era ? new Dictionary<NumberKey, int>(_host) : new();
        (Era, HostEra) = (era, System.Math.Max(era, HostEra));
        _pending.Clear();
        if (HostEra != era) return new();
        _host.Clear();
        foreach (var (key, value) in values) _host[key] = value;
        foreach (var (key, value) in newer) _host[key] = value;
        return newer.Select(x => (x.Key, x.Value)).ToList();
    }

    // A new world arrived, everything before is outdated
    public void Expect(int era)
    {
        _host.Clear();
        _pending.Clear();
        HostEra = era;
    }

    // Back at the last save. Returns what to write into this game.
    public List<(NumberKey Key, int Value)> Restored(IReadOnlyDictionary<NumberKey, int> values)
    {
        _pending.Clear();
        if (HostEra > Era) // the host was first, so these are already the new values
        {
            Era = HostEra;
            return _host.Select(x => (x.Key, x.Value)).ToList();
        }

        Era++;
        _host.Clear();
        foreach (var (key, value) in values) _host[key] = value;
        return new();
    }
}
