using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Coffee;
using TwoPixels.Collectables;
using TwoPixels.Popups;
using TwoPixels.Services.Core;
using TwoPixels.Services.Localization;
using TwoPixels.Services.UserInterface;
using TwoPixels.UserInterfaces.HUD;
using TwoPixels.Windows95;
using UnityEngine;

namespace PlayroomsCoop;

// Tells the others what someone found or unlocked. The thing itself comes with the numbers.
internal sealed class News : WorldPart
{
    public enum Kind : byte { Gingerbread, Sparrow, Object, Coffee, Fruit, CoffeeUnwrapped, FruitUnwrapped }

    private const int GiftWaiting = 2; // station state, the machine is still wrapped
    private const float NumbersTime = 0.5f; // the numbers can arrive later
    private const float WaitForQuiet = 180f; // how long a letter waits for a quiet moment

    private readonly List<(Kind What, float From, float Until)> _waiting = new();

    public News(WorldSync world) : base(world) { }

    public override void Open() => _waiting.Clear();

    public override void Close() => _waiting.Clear();

    public override void Restoring() => _waiting.Clear();

    public void OnFound(Kind what)
    {
        if (!World.HasCompany || World.IsApplying) return;
        World.Begin(WorldMessage.News).Put((byte)what);
        World.SendToOthers();
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.News) return false;
        var now = Time.unscaledTime;
        var what = (Kind)r.GetByte();
        if (what == Kind.CoffeeUnwrapped) World.Apply(() => Unwrap(Coffee()));
        else if (what == Kind.FruitUnwrapped) World.Apply(() => Unwrap(Fruit()));
        else _waiting.Add((what, what is Kind.Coffee or Kind.Fruit ? now : now + NumbersTime, now + WaitForQuiet));
        return true;
    }

    public override void Tick(float now)
    {
        for (var i = 0; i < _waiting.Count; i++)
        {
            var (what, from, until) = _waiting[i];
            if (now < from || (what is Kind.Coffee or Kind.Fruit && now < until && !IsQuiet())) continue;
            _waiting.RemoveAt(i);
            if (now < until) World.Apply(() => Show(what));
            return;
        }
    }

    private static void Show(Kind what)
    {
        var hud = ProgressHUD._main;
        switch (what)
        {
            case Kind.Gingerbread:
                SeasonalEventSkills.OnGingerbreadFound(null); // can unlock new upgrades
                if (hud != null) hud.OnGingerbreadFound(null);
                SeasonalGingerbread.ShowSwarmFeedback();
                break;
            case Kind.Sparrow or Kind.Object:
                foreach (var pickup in Object.FindObjectsByType<CollectablePickup>(FindObjectsInactive.Include))
                {
                    if (hud == null || pickup.IsSparrow != (what == Kind.Sparrow)) continue;
                    hud.OnCollectableCollected(pickup); // only checks the kind
                    break;
                }

                break;
            // Shows the letter and unwraps it, or only the letter if that's done already
            case Kind.Coffee when Coffee() is { } coffee:
                if (!coffee.OpenGift()) ShowLetter(coffee.notePopupName, coffee.noteLocaTable, coffee.noteLocaKey, coffee.noteConfirmLocaKey);
                break;
            case Kind.Fruit when Fruit() is { } fruit:
                if (!fruit.OpenGift()) ShowLetter(fruit.notePopupName, fruit.noteLocaTable, fruit.noteLocaKey, fruit.noteConfirmLocaKey);
                break;
        }
    }

    // For players who can't read the letter now. Without _busy the machine would just appear.
    private static void Unwrap(CoffeeStation station)
    {
        if (station == null || station._busy || (int)station._state != GiftWaiting) return;
        station._busy = true;
        station.OnNoteClosed();
    }

    private static void Unwrap(FruitBasketStation station)
    {
        if (station == null || station._busy || (int)station._state != GiftWaiting) return;
        station._busy = true;
        station.OnNoteClosed();
    }

    private static CoffeeStation Coffee()
    {
        var station = Object.FindAnyObjectByType<CoffeeStation>();
        return station == null ? null : station;
    }

    private static FruitBasketStation Fruit()
    {
        var station = Object.FindAnyObjectByType<FruitBasketStation>();
        return station == null ? null : station;
    }

    private static void ShowLetter(string popup, string table, string text, string button)
    {
        var letter = new ConfirmOrDeclinePopupData(Loca.Get(table, text), true, Loca.Get(table, button));
        Popups()?.OpenPopup(popup, letter.Cast<IUserInterfacePopupData>());
    }

    // Letters block the controls, so not while hunted or busy
    private bool IsQuiet() =>
        World.IsDay && Popups()?.UserInterfacePopups.Count == 0 && !Windows95Terminal.AnyOpen && SeasonalHideout.Occupied == null;

    private static UserInterfaceService Popups() => GameUi.Service;
}
