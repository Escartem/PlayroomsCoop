using System;
using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using Il2CppInterop.Runtime.InteropTypes.Arrays;
using LiteNetLib.Utils;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// Balls in the ball pits, in the same places in every game. The host wins if they differ.
internal sealed class Pits : WorldPart
{
    private const int PerMessage = 200;
    private const float CheckInterval = 5f;
    private const float SettleTime = 3f; // without new balls, before comparing
    private const float AskInterval = 10f;
    private const int MaxFixes = 5;
    private const float HoldTime = 0.5f;

    private enum How : byte { Thrown, Rolled, Dropped }

    private readonly Dictionary<int, SharedPit> _pits = new();
    private readonly Dictionary<IntPtr, SharedPit> _byPointer = new();
    private readonly List<(float At, SharedPit Pit, NewBall Ball, int Slot, int Generation, int Player)> _thrown = new(); // still in someone's hand
    private readonly List<HeldBall> _held = new();
    private float _nextCheck;
    private bool _letIn;

    private struct NewBall
    {
        public How How;
        public byte Color;
        public ushort Place; // the same in every game, unlike the slot
        public float Delay;
        public Vector3 Start;
    }

    private sealed class HeldBall
    {
        public Ball Ball;
        public BallPit Pit;
        public BallSpot Owner;
        public float Until;
    }

    private sealed class SharedPit
    {
        public int Id;
        public BallPit Pit;
        public readonly List<NewBall> New = new(); // not sent yet
        public (int Amount, int Reserved, int Purity, int Generation) Seen;
        public float ChangedAt;
        public int? Hash;
        public int Differs; // checks in a row
        public int Fixes;
        public float AskedAt = float.NegativeInfinity;

        public bool HasSettled(float now) => New.Count == 0 && now - ChangedAt > SettleTime && Pit._pendingFlightColors is not { Count: > 0 };
    }

    public Pits(WorldSync world) : base(world) { }

    public override void Open()
    {
        Forget();
        FindPits();
    }

    public override void Close() => Forget();

    public override void Restoring() => DropUnsent();

    public override void Restored()
    {
        DropUnsent();
        foreach (var pit in _pits.Values) (pit.ChangedAt, pit.Differs, pit.Fixes) = (Time.unscaledTime, 0, 0);
    }

    public static int IdOf(BallPit pit) => string.IsNullOrEmpty(pit.BallPitId) ? SceneName.ByPosition(pit.transform) : SceneName.ByName(pit.BallPitId);

    // Also finds the fountain. Can be null.
    public BallPit Find(int id) => FindShared(id)?.Pit;

    // In this game

    public void OnThrown(BallPit pit, int slot, float delay) => Add(pit, slot, new NewBall { How = How.Thrown, Delay = delay });

    public void OnRolled(BallPit pit, int slot, Vector3 start) => Add(pit, slot, new NewBall { How = How.Rolled, Start = start });

    public void OnDropped(BallPit pit, int slot) => Add(pit, slot, new NewBall { How = How.Dropped });

    private void Add(BallPit pit, int slot, NewBall ball)
    {
        if (World.IsApplying || pit.IsEndless) return;
        if (!_byPointer.TryGetValue(pit.Pointer, out var shared))
        {
            FindPits();
            if (!_byPointer.TryGetValue(pit.Pointer, out shared)) return;
        }

        ball.Color = pit._positionColors[slot];
        ball.Place = (ushort)pit._slotBakedIndex[slot];
        shared.New.Add(ball);
    }

    // The same ball often rolls into a pit in several games. The closest one counts it, the others wait.
    // Returns false while waiting.
    public bool MayRollIn(BallPit pit, Ball ball)
    {
        if (_letIn || ball == null || !World.HasCompany || World.IsNearest(ball.transform.position)) return true;
        if (_held.Any(x => x.Ball.Pointer == ball.Pointer)) return false;
        _held.Add(new HeldBall { Ball = ball, Pit = pit, Owner = ball.Owner, Until = Time.unscaledTime + HoldTime });
        return false;
    }

    public override void Tick(float now)
    {
        for (var i = _held.Count - 1; i >= 0; i--)
        {
            if (now < _held[i].Until) continue;
            var held = _held[i];
            _held.RemoveAt(i);
            if (held.Pit == null || !IsStillOut(held)) continue;
            _letIn = true;
            try
            {
                held.Pit.OnBallRolledIn(held.Ball);
            }
            finally
            {
                _letIn = false;
            }
        }

        for (var i = _thrown.Count - 1; i >= 0; i--)
        {
            if (now < _thrown[i].At) continue;
            var (_, pit, ball, slot, generation, player) = _thrown[i];
            _thrown.RemoveAt(i);
            if (pit.Pit != null) Fly(pit.Pit, ball, slot, generation, World.HandOf(player));
        }
    }

    // Ball objects are reused, so check the spot too
    private static bool IsStillOut(HeldBall held) => held.Ball != null && !held.Ball.IsPooled && held.Ball.gameObject.activeInHierarchy
        && held.Ball.Owner?.Pointer == held.Owner?.Pointer;

    public override void Send(float now)
    {
        Flush();
        foreach (var pit in _pits.Values)
        {
            if (pit.Pit == null || pit.Pit.IsEndless) continue;
            var seen = (pit.Pit.BallAmount, pit.Pit._reservedSlots, pit.Pit._purity, pit.Pit._setupGeneration);
            if (seen != pit.Seen) (pit.Seen, pit.ChangedAt, pit.Hash) = (seen, now, null);
        }

        if (!World.IsHost || !World.HasCompany || now < _nextCheck) return;
        _nextCheck = now + CheckInterval;
        var settled = _pits.Values.Where(x => x.Pit != null && !x.Pit.IsEndless && x.HasSettled(now)).ToList();
        if (settled.Count == 0) return;
        var w = World.Begin(WorldMessage.PitCheck);
        w.Put(World.Era);
        w.Put((byte)Math.Min(settled.Count, byte.MaxValue));
        foreach (var pit in settled.Take(byte.MaxValue))
        {
            w.Put(pit.Id);
            w.Put(HashOf(pit));
        }

        World.SendToOthers();
    }

    // Also runs before a world is packed, or that guest gets them twice
    public void Flush()
    {
        foreach (var pit in _pits.Values)
        {
            if (pit.New.Count == 0) continue;
            for (var from = 0; pit.Pit != null && from < pit.New.Count; from += PerMessage)
            {
                var w = World.Begin(WorldMessage.PitBalls);
                w.Put(World.Era);
                w.Put(pit.Id);
                w.Put(pit.Pit._isCompleted);
                w.Put((byte)pit.Pit._purity);
                w.Put((byte)Math.Min(PerMessage, pit.New.Count - from));
                foreach (var ball in pit.New.Skip(from).Take(PerMessage))
                {
                    w.Put((byte)ball.How);
                    w.Put(ball.Color);
                    w.Put(ball.Place);
                    if (ball.How == How.Thrown) w.PutHalf(ball.Delay);
                    if (ball.How == How.Rolled) w.Put(ball.Start);
                }

                World.SendToOthers();
            }

            pit.New.Clear();
        }
    }

    // From the others

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.PitBalls:
                ReadBalls(from, r);
                return true;
            case WorldMessage.PitCheck:
                for (var left = r.GetByte(); left > 0; left--) Compare(r.GetInt(), r.GetInt());
                return true;
            case WorldMessage.PitAsk:
                if (FindShared(r.GetInt()) is { } asked && World.IsHost && asked.HasSettled(Time.unscaledTime)) SendContents(asked, from);
                return true;
            case WorldMessage.PitContents:
                ReadContents(r);
                return true;
            default:
                return false;
        }
    }

    private void ReadBalls(int from, NetDataReader r)
    {
        var (id, isCompleted, purity) = (r.GetInt(), r.GetBool(), r.GetByte());
        var balls = new NewBall[r.GetByte()];
        for (var i = 0; i < balls.Length; i++)
        {
            balls[i] = new NewBall { How = (How)r.GetByte(), Color = r.GetByte(), Place = r.GetUShort() };
            if (balls[i].How == How.Thrown) balls[i].Delay = r.GetHalf();
            if (balls[i].How == How.Rolled) balls[i].Start = r.GetVector();
        }

        if (FindShared(id) is not { } shared || shared.Pit.IsEndless) return;
        var pit = shared.Pit;
        World.Apply(() =>
        {
            foreach (var ball in balls) PutIn(shared, ball, from);
            if (pit._purity == 0) pit._purity = purity;
            else if (purity != 0 && purity != pit._purity) pit._purity = 1; // mixed
        });
        if (pit.BallAmount >= pit.MaximumBallAmount && !pit._isCompleted)
        {
            // If two players fill it at once, neither sees it full, so the host counts it
            if (World.IsHost && !isCompleted) pit.TryCompletePit();
            pit._isCompleted = true;
            World.Apply(pit.PlayFullEffect);
        }

        World.Apply(() => pit.NotifyBallAmountChanged(true));
    }

    private void PutIn(SharedPit shared, NewBall ball, int player)
    {
        var pit = shared.Pit;
        if (pit.BallAmount < pit.MaximumBallAmount) pit.BallAmount++;
        var (colors, places, slot) = (pit._positionColors, pit._slotBakedIndex, pit._reservedSlots);
        if (colors == null || places == null || slot >= Math.Min(pit.MaximumBallAmount, colors.Length)) return;

        pit._reservedSlots = slot + 1;
        var end = pit.BandEnd(slot);
        for (var i = slot; i < end; i++)
        {
            if (places[i] != ball.Place) continue;
            var jitter = pit.depositAimJitter;
            pit.depositAimJitter = 0f;
            pit.PullSlotTowards(slot, pit._slotPositions[i]);
            pit.depositAimJitter = jitter;
            break;
        }

        colors[slot] = ball.Color < pit._batches.Length ? ball.Color : (byte)0;
        pit.AppendSlot(slot);
        if (ball.How == How.Dropped) pit.LaunchDeliveryDrop(slot, PlaceOf(pit, slot));
        else if (ball.How == How.Thrown && pit.IsShaftWatched()) // despite the name: is this player in the room
            _thrown.Add((Time.unscaledTime + Mathf.Clamp(ball.Delay, 0f, 5f), shared, ball, slot, pit._setupGeneration, player));
        else if (ball.How == How.Rolled && pit.IsShaftWatched()) Fly(pit, ball, slot, pit._setupGeneration, null);
        else pit.CommitSlot(slot);
    }

    private void Fly(BallPit pit, NewBall ball, int slot, int generation, Transform hand)
    {
        if (generation != pit._setupGeneration) return;
        if (ball.How == How.Thrown && hand == null)
        {
            pit.CommitSlot(slot);
            return;
        }

        World.BallService.LaunchBallIntoPit(hand != null ? hand.position : ball.Start, PlaceOf(pit, slot), World.BallService.GetColor(pit._positionColors[slot]),
            pit.BakedBallScale, DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new Action(() => pit.CommitSlot(slot, generation))));
    }

    private static Vector3 PlaceOf(BallPit pit, int slot) => pit.transform.TransformPoint(pit._slotPositions[slot]);

    // Comparing with the host

    private void Compare(int id, int hash)
    {
        var now = Time.unscaledTime;
        if (World.IsHost || FindShared(id) is not { } pit || pit.Pit.IsEndless || !pit.HasSettled(now)) return;
        if (HashOf(pit) == hash)
        {
            pit.Differs = pit.Fixes = 0;
            return;
        }

        if (++pit.Differs < 2 || pit.Fixes >= MaxFixes || now - pit.AskedAt < AskInterval) return;
        pit.AskedAt = now;
        var w = World.Begin(WorldMessage.PitAsk);
        w.Put(World.Era);
        w.Put(pit.Id);
        World.SendToOthers();
    }

    private void SendContents(SharedPit pit, int guest)
    {
        var data = pit.Pit.GetSaveData();
        var w = World.Begin(WorldMessage.PitContents);
        w.Put(World.Era);
        w.Put(pit.Id);
        w.Put(data.BallAmount);
        w.Put(data.Purity);
        w.Put(data.PositionColorCount);
        w.PutBytesWithLength(data.PositionColors);
        World.SendTo(guest);
    }

    private void ReadContents(NetDataReader r)
    {
        var (id, amount, purity, count, colors) = (r.GetInt(), r.GetInt(), r.GetInt(), r.GetInt(), r.GetBytesWithLength());
        if (World.IsHost || FindShared(id) is not { } pit || !pit.HasSettled(Time.unscaledTime)) return;
        pit.Fixes++;
        pit.Differs = 0;
        Plugin.Logger.LogInfo($"[pit] {pit.Pit.BallPitId} has {pit.Pit.BallAmount} balls here and {amount} on the host, taking the host's"
            + (pit.Fixes == MaxFixes ? ", for the last time" : ""));
        World.Apply(() => pit.Pit.Setup(new BallPitSaveData
        {
            BallPitId = pit.Pit.BallPitId, BallAmount = amount, Purity = purity,
            SlotColorCount = 0, SlotColors = new Il2CppStructArray<byte>(0),
            PositionColorCount = count, PositionColors = colors,
        }));
    }

    private static int HashOf(SharedPit pit)
    {
        if (pit.Hash is { } known) return known;
        var data = pit.Pit.GetSaveData();
        byte[] colors = data.PositionColors;
        var hash = unchecked((data.BallAmount * 31 + data.Purity) * 31 + data.PositionColorCount);
        foreach (var color in colors) hash = unchecked(hash * 16777619 ^ color);
        pit.Hash = hash;
        return hash;
    }

    private SharedPit FindShared(int id)
    {
        if (_pits.TryGetValue(id, out var pit) && pit.Pit != null) return pit;
        FindPits();
        return _pits.TryGetValue(id, out pit) && pit.Pit != null ? pit : null;
    }

    private void FindPits()
    {
        _byPointer.Clear();
        foreach (var found in UnityEngine.Object.FindObjectsByType<BallPit>(FindObjectsInactive.Include))
        {
            var id = IdOf(found);
            if (!_pits.TryGetValue(id, out var pit)) _pits[id] = pit = new SharedPit { Id = id, ChangedAt = Time.unscaledTime };
            pit.Pit = found;
            _byPointer[found.Pointer] = pit;
        }
    }

    private void DropUnsent()
    {
        foreach (var pit in _pits.Values) pit.New.Clear();
        _thrown.Clear();
        _held.Clear();
    }

    private void Forget()
    {
        DropUnsent();
        _pits.Clear();
        _byPointer.Clear();
    }
}
