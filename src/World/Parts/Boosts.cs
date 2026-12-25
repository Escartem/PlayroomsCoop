using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using TwoPixels.Coffee;
using UnityEngine;

namespace PlayroomsCoop;

// Coffee and fruit: when one player has some, everyone gets the boost
internal sealed class Boosts : WorldPart
{
    public const int Coffee = -1; // others are fruits

    private const float TryFor = 5f, TryInterval = 0.5f; // a new world can end the boost again

    private readonly Dictionary<int, (float Ends, float Until)> _wanted = new();
    private float _nextTry;

    public Boosts(WorldSync world) : base(world) { }

    public override void Open() => _wanted.Clear();

    public override void Close() => _wanted.Clear();

    public override void Restoring() => _wanted.Clear();

    public void OnStarted(int what)
    {
        if (World.IsApplying || !IsActive(what)) return;
        Write(what);
        World.SendToOthers();
    }

    public override void Welcome(int guest)
    {
        var fruit = Find<FruitBasketStation>();
        foreach (var what in new[] { Coffee, fruit == null ? Coffee : fruit.ActiveFruit }.Distinct())
        {
            if (!IsActive(what)) continue;
            Write(what);
            World.SendTo(guest);
        }
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Boost) return false;
        var (what, left) = (r.GetInt(), r.GetFloat());
        if (!(left > 0f)) return true;
        _wanted[what] = (Time.time + left, Time.time + TryFor);
        _nextTry = 0f;
        Plugin.Logger.LogInfo($"[boost] {(what == Coffee ? "coffee" : $"fruit {what}")} from {World.NameOf(from)}, {left:F0} s left");
        return true;
    }

    public override void Send(float now)
    {
        if (_wanted.Count == 0 || now < _nextTry) return;
        _nextTry = now + TryInterval;
        foreach (var (what, (ends, until)) in _wanted.ToArray())
        {
            if (!IsActive(what)) World.Apply(() => Start(what, ends - Time.time));
            if (Time.time >= until) _wanted.Remove(what);
        }
    }

    private void Write(int what)
    {
        var w = World.Begin(WorldMessage.Boost);
        w.Put(what);
        w.Put(what == Coffee ? Find<CoffeeStation>().BoostRemaining : Find<FruitBasketStation>().BoostRemaining);
    }

    // For fruits, whether any of them is active. There can only be one.
    private static bool IsActive(int what)
    {
        if (what == Coffee) return Find<CoffeeStation>() is var coffee && coffee != null && coffee.IsBoostActive;
        return Find<FruitBasketStation>() is var fruit && fruit != null && fruit.IsBoostActive;
    }

    private static void Start(int what, float left)
    {
        if (left <= 0f) return;
        if (what == Coffee)
        {
            var coffee = Find<CoffeeStation>();
            if (coffee == null) return;
            coffee.StartBoost();
            if (coffee.IsBoostActive) coffee._boostRemaining = left;
        }
        else
        {
            var fruit = Find<FruitBasketStation>();
            if (fruit == null) return;
            fruit.StartBoost(what);
            if (fruit.IsBoostActive) fruit._boostRemaining = left;
        }
    }

    private static T Find<T>() where T : Object => Object.FindObjectsByType<T>(FindObjectsInactive.Include).FirstOrDefault();
}
