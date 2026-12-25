using System;
using System.Collections.Generic;
using System.Linq;
using TMPro;
using TwoPixels.BackroomCleaner;
using TwoPixels.Services.Skill;
using TwoPixels.Services.Stats;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;
using Object = UnityEngine.Object;

namespace PlayroomsCoop;

internal enum StatsPage { Overview, Rooms, Event }

// The button in stats.exe that goes through the players, only in worlds that had guests.
// The window reads everything from a list, so it gets another one. Pages with world progress are drawn here.
internal sealed class StatsSwitch
{
    private const float Interval = 2f;
    private const int HistoryTab = 1;
    private const float Gap = 6f, Widest = 140f;
    private const int CollectedLabel = 0, DepositedLabel = 1, PitsLabel = 5; // in the game's list of names

    private static StatsSwitch _current;

    private readonly Windows95StatisticsWindow _window;
    private readonly StatsLedger _game, _shown;
    private readonly Button _button;
    private readonly TextMeshProUGUI _label;
    private List<PlayerCounts> _lists = new();
    private int _index;
    private float _nextLook;

    private PlayerCounts All => _lists[0];
    private PlayerCounts Player => _lists[_index];

    private StatsSwitch(Windows95StatisticsWindow window)
    {
        (_window, _game) = (window, window._ledger);
        if (_game == null) throw new InvalidOperationException("the window has no list");

        var button = Object.Instantiate(window.zoomDaysButton.gameObject, window.tabs[0].transform.parent, false);
        button.name = "Button_Player";
        button.SetActive(false);
        GameUi.StopTranslating(button);
        button.GetComponent<Image>().sprite = window.raisedSprite;
        var place = button.GetComponent<RectTransform>();
        var (left, width) = FreeSpace(window);
        (place.anchoredPosition, place.sizeDelta) = (new Vector2(left, -5f), new Vector2(width, 18f));
        _button = button.GetComponent<Button>();
        GameUi.TakeButton(_button, () => Try(Next));
        _label = button.GetComponentInChildren<TextMeshProUGUI>(true);
        (_label.color, _label.overflowMode, _label.enableWordWrapping) = (Win95Palette.WindowText, TextOverflowModes.Ellipsis, false);

        var holder = new GameObject("CoopStats");
        holder.SetActive(false); // so the game doesn't start or find it
        holder.transform.SetParent(window.transform, false);
        _shown = holder.AddComponent<StatsLedger>();
        (_shown._dayTimeService, _shown._skillService) = (_game._dayTimeService, _game._skillService);
    }

    // Space right of the last tab. The window comes in two sizes.
    private static (float Left, float Width) FreeSpace(Windows95StatisticsWindow window)
    {
        var tab = window.tabs[^1].GetComponent<RectTransform>();
        var page = window.tablePage.transform.parent.GetComponent<RectTransform>();
        var (start, end) = (tab.anchoredPosition.x + tab.sizeDelta.x + Gap, page.anchoredPosition.x + page.sizeDelta.x);
        var width = Mathf.Min(Widest, end - start);
        return (end - width, width);
    }

    public static void Add(Windows95StatisticsWindow window)
    {
        _current = null;
        Try(() => _current = new StatsSwitch(window));
    }

    public static void Tick()
    {
        if (_current is not { } current || current._window == null || Time.unscaledTime < current._nextLook) return;
        if (!current._window._window.IsOpen) return;
        current._nextLook = Time.unscaledTime + Interval;
        Try(current.Look);
    }

    // Returns true if the game doesn't have to draw the page
    public static bool Draws(Windows95StatisticsWindow window, StatsPage page)
    {
        if (!IsOn(window) || _current._index == 0) return false;
        var isDrawn = false;
        Try(() =>
        {
            _current.Draw(page);
            isDrawn = true;
        });
        return isDrawn;
    }

    // For arrow keys and controllers
    public static void Link(Windows95StatisticsWindow window, Win95FocusGroup group)
    {
        if (IsOn(window) && _current._button.gameObject.activeSelf) Try(() => _current.Link(group));
    }

    private static bool IsOn(Windows95StatisticsWindow window) => _current?._window != null && _current._window.Pointer == window.Pointer;

    // After an error, the window shows the game's own numbers again
    private static void Try(Action action)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[stats] can't show the players' statistics: {e}");
            var broken = _current;
            _current = null;
            if (broken?._window != null) broken._window._ledger = broken._game;
            if (broken?._button != null) broken._button.gameObject.SetActive(false);
        }
    }

    private void Look()
    {
        var name = _index < _lists.Count ? Player.Name : TeamStats.Everyone;
        if (WorldSync.IsGuest)
        {
            WorldSync.Current.Stats.Ask();
            _lists = WorldSync.Current.Stats.Lists;
        }
        else _lists = StatsBook.Split();

        if (_index >= _lists.Count || Player.Name != name) _index = Math.Max(0, _lists.FindIndex(x => x.Name == name));
        var hasChoice = _lists.Count > 0;
        if (hasChoice != _button.gameObject.activeSelf)
        {
            _button.gameObject.SetActive(hasChoice);
            _window.OnFocusTargetsChanged?.Invoke();
        }

        Show();
    }

    private void Next()
    {
        if (_lists.Count == 0) return;
        _index = (_index + 1) % _lists.Count;
        Show();
    }

    private void Show()
    {
        if (_lists.Count == 0)
        {
            if (_window._ledger.Pointer == _game.Pointer) return;
            _window._ledger = _game;
        }
        else
        {
            Ledger.Fill(_shown, _game, Player);
            _window._ledger = _shown;
            GameUi.Write(_label, Player.Name);
        }

        _window.Refresh();
    }

    private void Link(Win95FocusGroup group)
    {
        if (_window._tab == HistoryTab)
        {
            var metrics = _window._focusTargets.Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<Selectable>>();
            group.Set(metrics, Win95FocusGroup.Axis.Vertical, _window.metricContent.GetComponentInParent<ScrollRect>(), _button, null);
            if (_window._metric < _window._metricRows.Count) group.Remember(_window._metricRows[_window._metric]);
            return;
        }

        var members = new Il2CppSystem.Collections.Generic.List<Selectable>();
        members.Add(_button);
        group.Set(members.Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<Selectable>>(), Win95FocusGroup.Axis.Vertical, null, null, null);
    }

    private void Draw(StatsPage page)
    {
        _window.BeginTable();
        if (page == StatsPage.Overview) DrawOverview();
        else if (page == StatsPage.Rooms) DrawRooms();
        else DrawEvent();
        _window.EndTable();
    }

    private void DrawOverview()
    {
        _window.AddSection("win95_stats_section_balls");
        AddShare(Windows95StatisticsWindow.MetricLabel(CollectedLabel), x => x.Sum(Stat.Collected), Windows95StatisticsWindow.Count);
        AddShare(Windows95StatisticsWindow.MetricLabel(DepositedLabel), x => x.Sum(Stat.Deposited), Windows95StatisticsWindow.Count);
        _window.AddSection("win95_stats_section_money");
        AddShare(Windows95StatisticsWindow.Text("win95_stats_earned_total"), x => x.Sum(Stat.Earned), CurrencyFormat.FormatCents);
        AddShare(Windows95StatisticsWindow.Text("win95_stats_spent_total"),
            x => x.Sum(Stat.SpentOnOther) + x.Sum(Stat.SpentOnSkills) + x.Sum(Stat.SpentInShop) + x.Sum(Stat.SpentOnFurniture), CurrencyFormat.FormatCents);
        var isMachine = Player.Sum(Stat.Played) == 0;
        if (!isMachine)
        {
            _window.AddSection("win95_stats_section_time");
            _window.AddValue("win95_stats_playtime", Windows95StatisticsWindow.Duration(Player.Sum(Stat.Played) / 100f));
            _window.AddValue("win95_stats_nighttime", Windows95StatisticsWindow.Duration(Player.Sum(Stat.Night) / 100f));
            _window.AddValue("win95_stats_distance", Windows95StatisticsWindow.Distance(Player.Sum(Stat.Walked) / 100f));
            _window.AddValue("win95_stats_sprinted", Windows95StatisticsWindow.Duration(Player.Sum(Stat.Sprinted) / 100f));
            _window.AddValue("win95_stats_flashlight", Windows95StatisticsWindow.Duration(Player.Sum(Stat.Flashlight) / 100f));
        }

        _window.AddSection("win95_stats_section_progress");
        _window.AddValueText(Windows95StatisticsWindow.MetricLabel(PitsLabel), Windows95StatisticsWindow.Count(Player.Sum(Stat.Pits)));
        if (isMachine) return;
        _window.AddValue("win95_stats_objects", Windows95StatisticsWindow.Count(Player.Sum(Stat.Finds)));
        _window.AddValue("win95_stats_sparrows", Windows95StatisticsWindow.Count(Player.Sum(Stat.Sparrows)));
        _window.AddValue("win95_stats_skill_levels", Windows95StatisticsWindow.Count(Player.Sum(Stat.Skills)));
        _window.AddValue("win95_stats_purchases", Windows95StatisticsWindow.Count(Player.Sum(Stat.Purchases)));
        _window.AddValue("win95_stats_deaths", Windows95StatisticsWindow.Count(Player.Deaths));
    }

    private void DrawRooms()
    {
        var (all, mine) = (All.SumRooms(), Player.SumRooms());
        var today = Player.Days.TryGetValue(_game.CurrentDay - 1, out var day) ? day.Rooms : new Dictionary<string, int>();
        var rooms = _window._roomService.Rooms.Where(x => x != null && all.GetValueOrDefault(x.RoomId) > 0)
            .Select(x => (Id: x.RoomId, Name: Windows95StatisticsWindow.Name(x.RoomNameLocaTable, x.RoomNameLocaKey, x.RoomId))).ToList();
        _window.AddSection("win95_stats_section_rooms");
        foreach (var (id, name) in rooms) AddShare(name, mine.GetValueOrDefault(id), all[id], Windows95StatisticsWindow.Count);
        _window.AddSection("win95_stats_section_rooms_today");
        foreach (var (id, name) in rooms)
            if (today.TryGetValue(id, out var balls)) _window.AddValueText(name, Windows95StatisticsWindow.Count(balls));
        if (today.Count == 0) _window.AddValue("win95_stats_nothing_yet", "");
    }

    private void DrawEvent()
    {
        _window.AddSectionText(EventText.Get("app_stats_section_finds"));
        AddCounter("app_stats_metric_gifts", "xmas_gifts");
        AddCounter("app_stats_gingerbread", "xmas_gingerbread");
        _window.AddMoneyCounterRow(EventText.Get("app_stats_metric_gold"), "xmas_gold", "xmas_gold_cents");
        _window.AddMoneyCounterRow(EventText.Get("app_stats_lucky"), "xmas_crit_hits", "xmas_crit_cents");
        _window.AddSectionText(EventText.Get("currency_candy"));
        AddCounter("app_stats_from_gifts", "xmas_candy_gifts");
        AddCounter("app_stats_from_gingerbread", "xmas_candy_gingerbread");
        _window.AddSectionText(EventText.Get("app_stats_section_elves"));
        AddCounter("app_stats_chased", "xmas_chases");
        AddCounter("app_stats_escaped", "xmas_escaped");
        AddCounter("app_stats_hidden", "xmas_hidden");
        AddCounter("app_stats_cookies", "xmas_cookies");
    }

    private void AddCounter(string label, string counter) => _window.AddCounterRow(EventText.Get(label), counter, true);

    private void AddShare(string label, Func<PlayerCounts, int> count, Func<int, string> format) => AddShare(label, count(Player), count(All), format);

    private void AddShare(string label, int mine, int all, Func<int, string> format)
    {
        var share = all > 0 ? Mathf.Clamp01((float)mine / all) : 0f;
        _window.AddMeterText(label, share, $"{format(mine)} ({Windows95StatisticsWindow.Percent(share)})");
    }
}
