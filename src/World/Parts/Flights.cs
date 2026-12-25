using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using LiteNetLib.Utils;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// Flying balls, only for looks, so some may get lost. Those that land in a ball pit are in Pits.
internal sealed class Flights : WorldPart
{
    private const int About = 120; // for SendLatest, plus the player
    private const int MaxSize = 900; // bytes, has to fit into one packet
    private const float ViewDistance = 40f;
    private const float HearDistance = 12f;
    private const float ShrinkDepth = 0.35f; // same as the game

    private enum Kind : byte { ToHand, ToNozzle, ToVacuum, ToRobot, FromHand, Between, IntoShaft, OntoPit, Falling, Rolling }

    private readonly List<Flight> _new = new();
    private readonly List<(float At, int Player, Flight Flight)> _waiting = new();
    private readonly List<(Color Color, int Index)> _colors = new();

    private struct Flight
    {
        public Kind Kind;
        public sbyte Color; // -1 is any
        public int Pit;
        public Vector3 Start, End; // End is the speed when Rolling
        public float Delay, Size, Duration, Rise, ShrinkStart;
    }

    public Flights(WorldSync world) : base(world) { }

    public override void Open() => Forget();

    public override void Close() => Forget();

    public override void Restoring() => Forget();

    // In this game

    public void OnCollected(Vector3 at, int color, bool byVacuum) => Add(new Flight { Kind = byVacuum ? Kind.ToNozzle : Kind.ToHand, Color = (sbyte)color, Start = at });

    public void OnVacuumed(Vector3 at, Vector3 intake, Color color) => Add(new Flight { Kind = Kind.ToVacuum, Color = IndexOf(color), Start = at, End = intake });

    public void OnRobot(Vector3 at, Vector3 intake, Color color, float duration, float rise, float shrinkStart) =>
        Add(new Flight { Kind = Kind.ToRobot, Color = IndexOf(color), Start = at, End = intake, Duration = duration, Rise = rise, ShrinkStart = shrinkStart });

    // size is the final one, 1 for no change
    public void OnGiven(Vector3 target, int color, float size, float delay) =>
        Add(new Flight { Kind = Kind.FromHand, Color = (sbyte)color, End = target, Size = size, Delay = delay });

    public void OnMoved(Vector3 start, Vector3 target, int color, float size) =>
        Add(new Flight { Kind = Kind.Between, Color = (sbyte)color, Start = start, End = target, Size = size });

    public void OnThrownIntoShaft(BallPit fountain, Vector3 rim, Color color, float delay) =>
        Add(new Flight { Kind = Kind.IntoShaft, Pit = Pits.IdOf(fountain), Color = IndexOf(color), End = rim, Delay = delay });

    public void OnThrownOntoPit(Vector3 target, Color color, float delay) => Add(new Flight { Kind = Kind.OntoPit, Color = IndexOf(color), End = target, Delay = delay });

    public void OnFalling(BallPit fountain, int color) => Add(new Flight { Kind = Kind.Falling, Pit = Pits.IdOf(fountain), Color = (sbyte)color });

    public void OnRolling(BallPit fountain, Vector3 at, Vector3 velocity, int color) =>
        Add(new Flight { Kind = Kind.Rolling, Pit = Pits.IdOf(fountain), Color = (sbyte)color, Start = at, End = velocity });

    private void Add(Flight flight)
    {
        if (!World.IsApplying && World.HasCompany) _new.Add(flight);
    }

    // The game can only show its own exact colors, so find out which one it is
    private sbyte IndexOf(Color color)
    {
        if (_colors.Count == 0)
            for (var i = 0; i < World.BallService.ColorCount; i++) _colors.Add((World.BallService.GetColor(i), i));
        foreach (var (known, index) in _colors) if (IsSame(known, color)) return (sbyte)index;
        for (var i = BallService.GoldenColorIndex; BallService.IsSpecialColor(i); i++)
            if (IsSame(World.BallService.GetColor(i), color)) return (sbyte)i;
        return -1;
    }

    private static bool IsSame(Color a, Color b) => Mathf.Abs(a.r - b.r) + Mathf.Abs(a.g - b.g) + Mathf.Abs(a.b - b.b) < 0.001f;

    public override void Send(float now)
    {
        if (_new.Count == 0) return;
        var w = World.Begin(WorldMessage.Flights);
        foreach (var flight in _new)
        {
            if (w.Length > MaxSize) break;
            Write(w, flight);
        }

        _new.Clear();
        World.SendLatest(About);
    }

    // From the others

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Flights) return false;
        if (World.IsHost) World.PassOnLatest(from, r, About + from);
        World.Apply(() =>
        {
            while (!r.EndOfData)
            {
                var flight = Read(r);
                if (flight.Delay > 0f) _waiting.Add((Time.unscaledTime + Mathf.Min(flight.Delay, 5f), from, flight));
                else Launch(from, flight);
            }
        });

        return true;
    }

    public override void Tick(float now)
    {
        if (!_waiting.Exists(x => now >= x.At)) return;
        World.Apply(() =>
        {
            for (var i = _waiting.Count - 1; i >= 0; i--)
            {
                if (now < _waiting[i].At) continue;
                var (_, player, flight) = _waiting[i];
                _waiting.RemoveAt(i);
                Launch(player, flight);
            }
        });
    }

    private static void Write(NetDataWriter w, in Flight flight)
    {
        w.Put((byte)flight.Kind);
        w.Put(flight.Color);
        if (flight.Kind is Kind.IntoShaft or Kind.Falling or Kind.Rolling) w.Put(flight.Pit);
        if (HasStart(flight.Kind)) w.Put(flight.Start);
        if (HasEnd(flight.Kind)) w.Put(flight.End);
        if (flight.Kind is Kind.FromHand or Kind.IntoShaft or Kind.OntoPit) w.PutHalf(flight.Delay);
        if (flight.Kind is Kind.FromHand or Kind.Between) w.PutHalf(flight.Size);
        if (flight.Kind != Kind.ToRobot) return;
        w.PutHalf(flight.Duration);
        w.PutHalf(flight.Rise);
        w.PutHalf(flight.ShrinkStart);
    }

    private static Flight Read(NetDataReader r)
    {
        var flight = new Flight { Kind = (Kind)r.GetByte(), Color = r.GetSByte() };
        if (flight.Kind is Kind.IntoShaft or Kind.Falling or Kind.Rolling) flight.Pit = r.GetInt();
        if (HasStart(flight.Kind)) flight.Start = r.GetVector();
        if (HasEnd(flight.Kind)) flight.End = r.GetVector();
        if (flight.Kind is Kind.FromHand or Kind.IntoShaft or Kind.OntoPit) flight.Delay = r.GetHalf();
        if (flight.Kind is Kind.FromHand or Kind.Between) flight.Size = r.GetHalf();
        if (flight.Kind != Kind.ToRobot) return flight;
        flight.Duration = r.GetHalf();
        flight.Rise = r.GetHalf();
        flight.ShrinkStart = r.GetHalf();
        return flight;
    }

    private static bool HasStart(Kind kind) => kind is Kind.ToHand or Kind.ToNozzle or Kind.ToVacuum or Kind.ToRobot or Kind.Between or Kind.Rolling;

    private static bool HasEnd(Kind kind) => kind is not (Kind.ToHand or Kind.ToNozzle or Kind.Falling);

    private void Launch(int player, Flight flight)
    {
        var at = HasStart(flight.Kind) ? flight.Start : flight.End;
        var viewer = World.Viewer;
        if (viewer == null || (flight.Kind != Kind.Falling && Vector3.Distance(viewer.position, at) > ViewDistance)) return;
        Show(player, flight);
    }

    private void Show(int player, Flight flight)
    {
        var balls = World.BallService;
        var hand = World.HandOf(player);
        var color = flight.Color >= 0 && (flight.Color < balls.ColorCount || BallService.IsSpecialColor(flight.Color)) ? flight.Color : 0;
        var scale = balls.BallScale;
        switch (flight.Kind)
        {
            case Kind.ToHand when hand != null:
                balls._flightSystem.LaunchToTarget(flight.Start, hand, balls.GetColorMaterial(color), scale,
                    balls.collectFlightDuration * UnityEngine.Random.Range(0.85f, 1.15f), 0.25f, 1f);
                break;
            case Kind.ToNozzle when hand != null:
                var vacuum = LocalPlayer.HandVacuum?.HandVacuumBehaviourData;
                balls._flightSystem.LaunchToTarget(flight.Start, hand, balls.GetColorMaterial(color), scale,
                    vacuum?.FlightDuration ?? balls.collectFlightDuration, vacuum?.ArrivalScale ?? 0.25f, vacuum?.DespawnAt ?? 1f);
                break;
            case Kind.ToVacuum:
                balls.LaunchBallIntoVacuum(flight.Start, flight.End, balls.GetColor(color), scale);
                break;
            case Kind.ToRobot:
                balls.LaunchBallIntoVacuum(flight.Start, flight.End, balls.GetColor(color), scale, flight.Duration, flight.Rise, flight.ShrinkStart);
                break;
            case Kind.FromHand when hand != null:
                balls.LaunchBallShrinkingFrom(hand.position, flight.End, color, flight.Size, null);
                break;
            case Kind.Between:
                balls.LaunchBallShrinkingFrom(flight.Start, flight.End, color, flight.Size, null);
                break;
            case Kind.IntoShaft when hand != null && World.Pits.Find(flight.Pit) is { } shaft:
                ThrowIntoShaft(shaft, hand.position, flight.End, balls.GetColor(color));
                break;
            case Kind.OntoPit when hand != null:
                balls._flightSystem.LaunchArcFrom(hand.position, flight.End, balls.GetColor(color), scale, balls.rolledInFlightDuration, balls.rolledInFlightArcHeight, null);
                break;
            case Kind.Falling when World.Pits.Find(flight.Pit) is { } fountain:
                fountain.LaunchShaftDelivery(flight.Color, false, true); // lucky hits are in Payouts
                break;
            case Kind.Rolling when World.Pits.Find(flight.Pit) is { } fountain:
                fountain.LaunchRolledIntoShaft(flight.Start, flight.End, Quaternion.identity, color, scale);
                break;
        }
    }

    // The game's own throw starts at this player's camera
    private void ThrowIntoShaft(BallPit shaft, Vector3 hand, Vector3 rim, Color color)
    {
        var (balls, scale, depth) = (World.BallService, shaft.BakedBallScale, Mathf.Max(0.5f, shaft.shaftDropDepth));
        var fall = new Action(() =>
        {
            if (balls == null) return;
            if (World.Viewer is { } viewer && Vector3.Distance(viewer.position, rim) < HearDistance) balls.OnDepositBallLanded();
            balls.LaunchBallDropDownShaft(rim, rim + Vector3.down * depth, color, scale, Mathf.Sqrt(2f * depth / 9.81f), Mathf.Sqrt(ShrinkDepth), null);
        });
        balls._flightSystem.LaunchArcFrom(hand, rim, color, scale, balls.rolledInFlightDuration, balls.rolledInFlightArcHeight,
            DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(fall));
    }

    private void Forget()
    {
        _new.Clear();
        _waiting.Clear();
        _colors.Clear();
    }
}
