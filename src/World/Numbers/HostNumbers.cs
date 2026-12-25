using System.Collections.Generic;
using System.Linq;

namespace PlayroomsCoop;

// The host's money, upgrades and statistics, which always win
internal sealed class HostNumbers
{
    private readonly Dictionary<NumberKey, int> _values = new();
    private readonly HashSet<NumberKey> _changed = new();
    private readonly Dictionary<int, int> _done = new(); // last change included, per guest
    private readonly List<(int Player, NumberChange Change)> _early = new(); // from an era the host hasn't reached

    public int Era { get; private set; }

    public void Changed(NumberKey key, int value)
    {
        if (_values.TryGetValue(key, out var old) && old == value) return;
        _values[key] = value;
        _changed.Add(key);
    }

    // Returns what to write into the host's game, if anything
    public (NumberKey Key, int Value)? FromPlayer(int player, NumberChange change)
    {
        if (change.Era > Era)
        {
            _early.Add((player, change));
            return null;
        }

        _done[player] = change.Sequence;
        if (change.Era < Era) return null;
        var value = change.On(_values.GetValueOrDefault(change.Key));
        Changed(change.Key, value);
        return (change.Key, value);
    }

    // Back at the last save. Returns what to write into the host's game.
    public List<(NumberKey Key, int Value)> Restored(IReadOnlyDictionary<NumberKey, int> values)
    {
        Era++;
        Reset(values);
        var early = _early.ToArray();
        _early.Clear();
        return early.Select(x => FromPlayer(x.Player, x.Change)).Where(x => x.HasValue).Select(x => x.Value).ToList();
    }

    public void Reset(IReadOnlyDictionary<NumberKey, int> values)
    {
        _values.Clear();
        _changed.Clear();
        foreach (var (key, value) in values) _values[key] = value;
    }

    public int DoneFor(int player) => _done.GetValueOrDefault(player);

    public void Forget(int player)
    {
        _done.Remove(player);
        _early.RemoveAll(x => x.Player == player);
    }

    public IReadOnlyDictionary<NumberKey, int> All => _values;

    // For changes that raised no event
    public void Check(IReadOnlyDictionary<NumberKey, int> values)
    {
        foreach (var (key, value) in values) Changed(key, value);
    }

    public List<(NumberKey Key, int Value)> TakeChanged()
    {
        var changed = _changed.Select(key => (key, _values[key])).ToList();
        _changed.Clear();
        return changed;
    }
}
