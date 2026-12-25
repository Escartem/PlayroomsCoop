using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using TwoPixels.Services.Skill;
using TwoPixels.Services.Statistic;

namespace PlayroomsCoop;

// The game's statistics, money, upgrades and decorations
internal static class GameNumbers
{
    // Not shared: tips seen, wallpaper, the helper's outfit and areas entered
    private static readonly string[] PrivatePrefixes = { "win95_", "room_title_" };

    private static StatisticService _statistics;
    private static SkillService _skills;
    private static Il2CppSystem.Action<string, int> _handler;

    // The statistic that is being counted right now, see NumberHooks
    public static string Counting;

    // Name, new value, and whether it was counted or set
    public static event Action<string, int, bool> StatisticChanged;

    public static bool Find()
    {
        if (_skills == null) _skills = UnityEngine.Object.FindAnyObjectByType<SkillService>();
        if (_statistics != null) return _skills != null;
        _statistics = UnityEngine.Object.FindAnyObjectByType<StatisticService>();
        if (_statistics == null) return false;

        _handler ??= DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string, int>>(new Action<string, int>(OnStatistic));
        var current = _statistics.OnStatisticUpdated;
        _statistics.OnStatisticUpdated = current == null
            ? _handler
            : Il2CppSystem.Delegate.Combine(current, _handler).Cast<Il2CppSystem.Action<string, int>>();
        return _skills != null;
    }

    public static Dictionary<NumberKey, int> ReadAll()
    {
        var all = new Dictionary<NumberKey, int>();
        Read(NumberKind.Statistic, _statistics.Statistics, all);
        Read(NumberKind.Currency, _skills.SaveData.Currencies, all);
        Read(NumberKind.Skill, _skills.SaveData.SkillLevels, all);
        foreach (var (key, value) in ProfileNumbers.Read()) all[key] = value;
        return all;
    }

    public static int Read(NumberKey key) => key.Kind switch
    {
        NumberKind.Statistic => Get(_statistics.Statistics, key.Name),
        NumberKind.Currency => Get(_skills.SaveData.Currencies, key.Name),
        NumberKind.Skill => SkillLevel(key.Name),
        _ => ProfileNumbers.Read().GetValueOrDefault(key),
    };

    public static Dictionary<NumberKey, int> ReadMoney()
    {
        var money = new Dictionary<NumberKey, int>();
        Read(NumberKind.Currency, _skills.SaveData.Currencies, money);
        return money;
    }

    // Whether the game has loaded the save these numbers came with
    public static bool Match(IReadOnlyDictionary<NumberKey, int> expected)
    {
        foreach (var (key, value) in expected)
        {
            if (key.Kind == NumberKind.Currency && Get(_skills.SaveData.Currencies, key.Name) != value) return false;
            if (key.Kind == NumberKind.Skill && SkillLevel(key.Name) != value) return false;
        }

        return true;
    }

    public static int SkillLevel(string id) => Get(_skills.SaveData.SkillLevels, id);

    public static void Write(NumberKey key, int value)
    {
        switch (key.Kind)
        {
            case NumberKind.Statistic when Get(_statistics.Statistics, key.Name) != value:
                _statistics.SetStatistic(key.Name, value);
                break;
            case NumberKind.Currency when Get(_skills.SaveData.Currencies, key.Name) != value:
                _skills.SaveData.Currencies[key.Name] = value;
                _skills.OnCurrencyChanged?.Invoke(key.Name, value);
                break;
            case NumberKind.Skill when SkillLevel(key.Name) != value:
                WriteSkill(key.Name, value);
                break;
            case NumberKind.Owned or NumberKind.Pick or NumberKind.Candy:
                ProfileNumbers.Write(key, value);
                break;
        }
    }

    // What the game's UnlockSkill does after paying
    private static void WriteSkill(string id, int level)
    {
        _skills.SaveData.SkillLevels[id] = level;
        if (!_skills.Skills.ContainsKey(id)) return;
        var skill = _skills.Skills[id];
        _skills.RemoveSkillTemplates(skill);
        if (level > 0)
        {
            _skills.ApplyLevelTemplates(skill, level - 1); // this one counts from 0
            _skills.OnSkillUnlocked?.Invoke(skill, level);
        }
        else _skills.OnSkillReSpecced?.Invoke(skill, level);

        _skills.NotifyIfSkillListChanged(skill);
    }

    private static bool IsPrivate(string name)
    {
        foreach (var prefix in PrivatePrefixes)
            if (name.StartsWith(prefix, StringComparison.Ordinal)) return true;
        return false;
    }

    private static void OnStatistic(string name, int value)
    {
        if (!IsPrivate(name)) StatisticChanged?.Invoke(name, value, name == Counting);
    }

    private static void Read(NumberKind kind, Il2CppSystem.Collections.Generic.Dictionary<string, int> from, Dictionary<NumberKey, int> to)
    {
        foreach (var pair in from)
            if (kind != NumberKind.Statistic || !IsPrivate(pair.Key))
                to[new NumberKey(kind, pair.Key)] = pair.Value;
    }

    private static int Get(Il2CppSystem.Collections.Generic.Dictionary<string, int> from, string key) => from.ContainsKey(key) ? from[key] : 0;
}
