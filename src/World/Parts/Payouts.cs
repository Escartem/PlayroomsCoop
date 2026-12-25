using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.UserInterfaces.HUD;

namespace PlayroomsCoop;

// Messages for lucky hits and golden balls. The money comes with the numbers.
internal sealed class Payouts : WorldPart
{
    private const float HudInterval = 2f;

    private int _hits, _cents;
    private bool _byMachine;
    private float _nextHud;

    public Payouts(WorldSync world) : base(world) { }

    public override void Open() => (_hits, _cents) = (0, 0);

    public void OnLuckyHits(int hits, int cents, bool byMachine)
    {
        if (World.IsApplying) return;
        (_hits, _cents, _byMachine) = (_hits + hits, _cents + cents, byMachine);
    }

    public void OnGolden(int cents)
    {
        if (!World.IsApplying) SendBonus(0, cents, false);
    }

    public override void Send(float now)
    {
        if (_hits > 0) SendBonus(_hits, _cents, _byMachine);
        (_hits, _cents) = (0, 0);
        if (now < _nextHud) return;
        _nextHud = now + HudInterval;
        CheckHud();
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Bonus) return false;
        var (hits, cents, byMachine) = (r.GetInt(), r.GetInt(), r.GetBool());
        var feedback = SeasonalPayoutFeedback.Instance;
        if (feedback == null) return true;
        World.Apply(() =>
        {
            if (hits > 0) feedback.OnCriticalBalls(hits, cents, byMachine);
            else feedback.OnGoldenBallPaid(cents);
        });
        return true;
    }

    private void SendBonus(int hits, int cents, bool byMachine)
    {
        var w = World.Begin(WorldMessage.Bonus);
        w.Put(hits);
        w.Put(cents);
        w.Put(byMachine);
        World.SendToOthers();
    }

    // The display adds the money up by itself and can be wrong
    private static void CheckHud()
    {
        var hud = CashHUD.Main;
        if (hud != null && hud.displayCurrency != null) hud.ApplyBalance(GameNumbers.Read(new NumberKey(NumberKind.Currency, hud.displayCurrency.CurrencyId)));
    }
}
