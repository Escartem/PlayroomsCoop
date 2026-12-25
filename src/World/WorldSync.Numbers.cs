using System.Collections.Generic;
using System.Linq;
using TwoPixels.Collectables;
using UnityEngine;

namespace PlayroomsCoop;

// Notices number changes in this game and writes what the host decided
internal sealed partial class WorldSync
{
    private const float GuessTime = 3f; // how long a number may differ, the host's change may be on its way
    private const int MaxLoggedCorrections = 8;

    private readonly Dictionary<NumberKey, float> _guesses = new();
    private readonly Dictionary<string, TvSwitch> _tvs = new();

    public void OnSkill(string id)
    {
        if (_open && !_applying) Changed(new NumberKey(NumberKind.Skill, id), GameNumbers.SkillLevel(id), false);
    }

    private void OnStatistic(string name, int value, bool counted)
    {
        if (_open) Changed(new NumberKey(NumberKind.Statistic, name), value, counted);
    }

    // add sends the difference instead of the value
    private void Changed(NumberKey key, int value, bool add)
    {
        if (_restoring) return;
        if (IsHost)
        {
            _host.Changed(key, value);
            return;
        }

        if (_applying)
        {
            if (_guest.Value(key) != value) _guesses[key] = Time.unscaledTime + GuessTime;
            return;
        }

        _guesses.Remove(key);
        if (_guest.Changed(key, value, add, Time.unscaledTime) is not { } change) return;
        Begin(WorldMessage.Change);
        _writer.Put(change.Sequence);
        _writer.Put(change.Era);
        _writer.Put((byte)key.Kind);
        _writer.Put(key.Name);
        _writer.Put(change.Add);
        _writer.Put(change.Amount);
        _session.Transport.SendSure(_writer);
    }

    // Money and decorations don't say what changed, so they're compared. Has to run before writing numbers
    // from others, or it undoes what was just spent.
    private void NoteMoney()
    {
        foreach (var (key, value) in GameNumbers.ReadMoney()) Changed(key, value, true);
        if (!ProfileNumbers.IsStale) return;
        foreach (var (key, value) in new Dictionary<NumberKey, int>(ProfileNumbers.Read())) Changed(key, value, key.Kind == NumberKind.Candy);
    }

    // Corrects a guest's numbers
    private void CheckNumbers(float now)
    {
        Correct("the host didn't take", _guest.GiveUp(now, AnswerTime));
        if (now >= _nextCheck)
        {
            _nextCheck = now + CheckInterval;
            Correct("out of step with the host", _guest.Differences(GameNumbers.ReadAll()));
        }

        foreach (var (key, until) in _guesses.ToArray())
        {
            if (now < until) continue;
            _guesses.Remove(key);
            WriteNumbers(new() { (key, _guest.Value(key)) }, guess: false);
        }
    }

    private void Correct(string why, List<(NumberKey Key, int Value)> numbers)
    {
        var wrong = numbers.Where(x => !_guesses.ContainsKey(x.Key) && GameNumbers.Read(x.Key) != x.Value).ToList();
        if (wrong.Count == 0) return;
        if (LogLimit.Allows("numbers corrected", 40))
        {
            var list = string.Join(", ", wrong.Take(MaxLoggedCorrections).Select(x => $"{x.Key.Name} {GameNumbers.Read(x.Key)} -> {x.Value}"));
            var more = wrong.Count > MaxLoggedCorrections ? $" and {wrong.Count - MaxLoggedCorrections} more" : "";
            Plugin.Logger.LogWarning($"[world] {why}: {list}{more}");
        }

        WriteNumbers(wrong, guess: false);
    }

    // guess is false if the values are final, so no difference is allowed
    private void WriteNumbers(List<(NumberKey Key, int Value)> numbers, bool guess = true)
    {
        void Write()
        {
            foreach (var (key, value) in numbers)
            {
                _guesses.Remove(key);
                GameNumbers.Write(key, value);
                if (_tvs.TryGetValue(key.Name, out var tv) && tv != null) tv.UpdatePrompt();
            }
        }

        // Side effects, like finishing a pit, only count on the host
        _writing = true;
        if (IsHost) Write();
        else Apply(Write);
        _writing = false;
        if (!guess) foreach (var (key, _) in numbers) _guesses.Remove(key);
    }

    private void FindTvs()
    {
        _tvs.Clear();
        foreach (var tv in Object.FindObjectsByType<TvSwitch>(FindObjectsInactive.Include))
            if (tv.tv != null) _tvs[tv.tv.ChannelStatistic] = tv;
    }
}
