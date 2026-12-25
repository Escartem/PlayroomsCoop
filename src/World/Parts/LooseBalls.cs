using System.Collections.Generic;
using System.Linq;
using Il2CppInterop.Runtime;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

// Golden balls, and balls and candy from gifts. They have no spot, so each gets a number.
internal sealed class LooseBalls : WorldPart
{
    private const int PerMessage = 200;
    private const float TurnLimit = 10f;

    private enum Kind : byte { Gold, Plain, Candy }

    private readonly Dictionary<int, Loose> _balls = new();
    private readonly List<(int Id, Vector3 Position, Vector3 Velocity)> _new = new();
    private readonly List<int> _gone = new();
    private readonly List<int> _rising = new(); // turning golden in this game
    private readonly Dictionary<int, Turning> _turning = new(); // in another game
    private int _next = new System.Random().Next();

    private sealed class Loose
    {
        public Ball Ball;
        public Kind Kind;
        public int Color;
        public string Gift = "";
        public bool IsChecked; // for turning golden

        // Ball objects are reused, so check the kind too
        public bool IsOut => Ball != null && SeasonalBallRain.IsStillOut(Ball) && Kind switch
        {
            Kind.Gold => Ball.GoldenValueCents > 0,
            Kind.Candy => Ball.IsCandy,
            _ => !Ball.IsCandy && Ball.GoldenValueCents == 0,
        };
    }

    private sealed class Turning
    {
        public Vector3 Target;
        public Material Golden;
        public ParticleSystem Trail;
        public RigidbodyConstraints Constraints;
        public float Until;
        public bool HasRisen;
    }

    public LooseBalls(WorldSync world) : base(world) { }

    public override void Open()
    {
        Forget();
        if (!World.IsHost) return;
        // Leftovers from opened gifts
        foreach (var gift in Object.FindObjectsByType<SeasonalGiftBox>(FindObjectsInactive.Include))
            for (var i = 0; gift._candies != null && i < gift._candies.Count; i++)
                if (gift._candies[i] is { } candy && candy != null) OnSpilled(gift, candy, true, candy.transform.position, Vector3.zero);
    }

    public override void Close() => Forget();

    public override void Restoring()
    {
        foreach (var loose in _balls.Values.ToArray())
            if (World.BallService != null && loose.IsOut) World.BallService.DespawnLooseBall(loose.Ball);
        Forget();
    }

    // Null once it's gone
    public Ball Find(int id) => _balls.TryGetValue(id, out var loose) && loose.IsOut && !IsTurning(id) ? loose.Ball : null;

    public int? IdOf(Ball ball)
    {
        foreach (var (id, loose) in _balls) if (loose.Ball != null && loose.Ball.Pointer == ball.Pointer) return id;
        return null;
    }

    // Turning golden also moves it, which is shared separately
    public bool IsTurning(int id) => _turning.ContainsKey(id) || _rising.Contains(id);

    // In this game

    public void OnGold(Ball ball, Vector3 position, Vector3 velocity)
    {
        if (!World.IsApplying && ball != null) Add(new Loose { Ball = ball, Kind = Kind.Gold, Color = -1 }, position, velocity);
    }

    public void OnSpilled(SeasonalGiftBox gift, Ball ball, bool candy, Vector3 position, Vector3 velocity)
    {
        if (World.IsApplying || ball == null) return;
        Add(new Loose { Ball = ball, Kind = candy ? Kind.Candy : Kind.Plain, Color = ball.ColorIndex, Gift = candy ? gift.name : "" }, position, velocity);
    }

    public void OnRise(Vector3 at)
    {
        if (NearestRising(at) is { } id) SendRise(id, -1);
    }

    public void OnTurned(Vector3 at)
    {
        if (NearestRising(at) is not { } id) return;
        _rising.Remove(id);
        SendGoldAt(WorldMessage.GoldTurned, id, at);
    }

    // The game swaps the ball right away, but the new one only looks golden at the top
    private void FindRising()
    {
        foreach (var (id, loose) in _balls)
        {
            if (loose.IsChecked || loose.Kind != Kind.Gold || !loose.IsOut) continue;
            loose.IsChecked = true;
            var color = ColorOf(loose.Ball);
            if (color < 0) continue;
            _rising.Add(id);
            SendRise(id, color);
        }
    }

    private int? NearestRising(Vector3 at)
    {
        if (World.IsApplying) return null;
        FindRising();
        if (_rising.Count == 0) return null;
        return _rising.OrderBy(x => _balls.TryGetValue(x, out var loose) && loose.Ball != null ? (loose.Ball.transform.position - at).sqrMagnitude : float.MaxValue).First();
    }

    // color is the old look while it waits, -1 when it rises
    private void SendRise(int id, int color)
    {
        SendNew();
        var w = World.Begin(WorldMessage.GoldRise);
        w.Put(World.Era);
        w.Put(id);
        w.Put((sbyte)color);
        World.SendToOthers();
    }

    public override void Send(float now)
    {
        SendNew();
        FindRising();
        for (var i = _rising.Count - 1; i >= 0; i--)
        {
            if (_balls.TryGetValue(_rising[i], out var loose) && loose.IsOut) SendGoldAt(WorldMessage.GoldMove, _rising[i], loose.Ball.transform.position);
            else _rising.RemoveAt(i);
        }

        foreach (var (id, loose) in _balls) if (!loose.IsOut) _gone.Add(id);
        foreach (var id in _gone) _balls.Remove(id);
        for (var from = 0; from < _gone.Count; from += PerMessage)
        {
            var w = World.Begin(WorldMessage.LooseGone);
            w.Put(World.Era);
            var count = System.Math.Min(PerMessage, _gone.Count - from);
            w.Put((ushort)count);
            for (var i = from; i < from + count; i++) w.Put(_gone[i]);
            World.SendToOthers();
        }

        _gone.Clear();
    }

    public override void Welcome(int guest)
    {
        SendNew();
        var all = _balls.Where(x => x.Value.IsOut).Select(x => (x.Key, x.Value.Ball.transform.position, Vector3.zero)).ToList();
        foreach (var _ in Write(all)) World.SendTo(guest);
    }

    public override void Tick(float now)
    {
        if (_turning.Count == 0) return;
        var step = 1f - Mathf.Exp(-12f * Time.unscaledDeltaTime);
        foreach (var (id, turning) in _turning.ToArray())
        {
            if (!_balls.TryGetValue(id, out var loose) || !loose.IsOut) FinishTurn(id, null);
            else if (now > turning.Until) FinishTurn(id, loose.Ball);
            else loose.Ball.transform.position = Vector3.Lerp(loose.Ball.transform.position, turning.Target, step);
        }
    }

    // From other players

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Loose:
                var gift = r.GetString();
                var box = gift.Length == 0 ? null : FindOpened(gift);
                var count = r.GetUShort();
                World.Apply(() =>
                {
                    for (var i = 0; i < count; i++) Show(r.GetInt(), (Kind)r.GetByte(), r.GetSByte(), gift, box, r.GetVector(), r.GetVector());
                });
                return true;
            case WorldMessage.LooseGone:
                for (var left = r.GetUShort(); left > 0; left--)
                {
                    var id = r.GetInt();
                    FinishTurn(id, null);
                    if (_balls.Remove(id, out var loose) && loose.IsOut) World.BallService.DespawnLooseBall(loose.Ball);
                }

                return true;
            case WorldMessage.GoldRise:
                StartTurn(r.GetInt(), r.GetSByte());
                return true;
            case WorldMessage.GoldMove:
                if (_turning.TryGetValue(r.GetInt(), out var turning)) turning.Target = r.GetVector();
                return true;
            case WorldMessage.GoldTurned:
                var (gold, at) = (r.GetInt(), r.GetVector());
                if (!_turning.ContainsKey(gold) || !_balls.TryGetValue(gold, out var turned) || !turned.IsOut) return true;
                turned.Ball.transform.position = at;
                FinishTurn(gold, turned.Ball);
                return true;
            default:
                return false;
        }
    }

    private static SeasonalGiftBox FindOpened(string name)
    {
        foreach (var box in Object.FindObjectsByType<SeasonalGiftBox>(FindObjectsInactive.Include))
            if (box.name == name && !box._removed) return box;
        return null;
    }

    private void Show(int id, Kind kind, int color, string gift, SeasonalGiftBox box, Vector3 position, Vector3 velocity)
    {
        if (_balls.ContainsKey(id) || !position.IsFinite() || !velocity.IsFinite()) return;
        var service = World.BallService;
        Ball ball;
        if (kind == Kind.Gold)
        {
            var rain = SeasonalBallRain.Current;
            if (rain == null) return;
            if (rain._ballService == null) rain._ballService = service;
            rain.RegisterGoldenValue(); // guests have no rain, which would do this
            ball = rain.SpawnRainGold(position, velocity);
        }
        else
        {
            var candy = kind == Kind.Candy ? SeasonalEvent.Active : null;
            ball = service.SpawnLooseBall(position, velocity, box == null ? null : box.transform.parent, candy?.CandyVisual, candy?.CandyScale ?? 1f);
            if (ball != null && kind == Kind.Plain && color >= 0)
            {
                ball.SetColor(color, service.GetColor(color), service.GetColorMaterial(color));
            }
            else if (ball != null && kind == Kind.Candy && box != null)
            {
                // Also counts for the gift
                var taken = DelegateSupport.ConvertDelegate<Il2CppSystem.Action>(new System.Action(box.OnCandyCollected));
                var before = ball.OnBallCollected;
                box._candies.Add(ball); // or the gift spills it again
                ball.OnBallCollected = before == null ? taken : Il2CppSystem.Delegate.Combine(before, taken).Cast<Il2CppSystem.Action>();
            }
        }

        if (ball == null) return;
        Reuse(ball);
        _balls[id] = new Loose { Ball = ball, Kind = kind, Color = color, Gift = gift, IsChecked = true };
    }

    private void StartTurn(int id, int color)
    {
        var feedback = SeasonalPayoutFeedback.Instance;
        if (feedback == null || !_balls.TryGetValue(id, out var loose) || !loose.IsOut) return;
        var ball = loose.Ball;
        var at = ball.transform.position;
        if (!_turning.TryGetValue(id, out var turning))
        {
            _turning[id] = turning = new Turning { Target = at, Golden = ball.MeshRenderer.sharedMaterial, Constraints = ball.Body.constraints };
            ball.Pin();
        }

        turning.Until = Time.unscaledTime + TurnLimit;
        if (color >= 0) ball.MeshRenderer.sharedMaterial = World.BallService.GetColorMaterial(color);
        else if (!turning.HasRisen)
        {
            turning.HasRisen = true;
            World.Apply(() =>
            {
                feedback.PlayGoldenRise(at);
                turning.Trail = feedback.StartGoldenTrail(ball.transform);
            });
        }
    }

    // ball is null if it's gone
    private void FinishTurn(int id, Ball ball)
    {
        if (!_turning.Remove(id, out var turning)) return;
        var feedback = SeasonalPayoutFeedback.Instance;
        World.Apply(() =>
        {
            if (feedback != null && turning.Trail != null) feedback.EndGoldenTrail(turning.Trail);
            if (ball == null) return;
            ball.MeshRenderer.sharedMaterial = turning.Golden;
            if (feedback != null) feedback.PlayGoldenTurn(ball.transform.position);
            ball.Body.constraints = turning.Constraints;
            ball.Body.useGravity = true;
        });
    }

    private void Add(Loose loose, Vector3 position, Vector3 velocity)
    {
        Reuse(loose.Ball);
        _balls[unchecked(++_next)] = loose;
        _new.Add((_next, position, velocity));
    }

    // Forgets the old ball, its object is used for a new one
    private void Reuse(Ball ball)
    {
        foreach (var (id, old) in _balls)
        {
            if (old.Ball == null || old.Ball.Pointer != ball.Pointer) continue;
            _gone.Add(id);
            _balls.Remove(id);
            _rising.Remove(id);
            return;
        }
    }

    private void SendNew()
    {
        if (_new.Count == 0) return;
        foreach (var _ in Write(_new)) World.SendToOthers();
        _new.Clear();
    }

    // Yields whenever a message is ready to send
    private IEnumerable<bool> Write(List<(int Id, Vector3 Position, Vector3 Velocity)> balls)
    {
        foreach (var gift in balls.Where(x => _balls.ContainsKey(x.Id)).GroupBy(x => _balls[x.Id].Gift).ToArray())
        {
            foreach (var part in gift.Chunk(PerMessage))
            {
                var w = World.Begin(WorldMessage.Loose);
                w.Put(World.Era);
                w.Put(gift.Key);
                w.Put((ushort)part.Length);
                foreach (var (id, position, velocity) in part)
                {
                    var loose = _balls[id];
                    w.Put(id);
                    w.Put((byte)loose.Kind);
                    w.Put((sbyte)Mathf.Clamp(loose.Color, -1, sbyte.MaxValue));
                    w.Put(position);
                    w.Put(velocity);
                }

                yield return true;
            }
        }
    }

    private void SendGoldAt(WorldMessage message, int id, Vector3 at)
    {
        var w = World.Begin(message);
        w.Put(World.Era);
        w.Put(id);
        w.Put(at);
        World.SendToOthers();
    }

    private int ColorOf(Ball ball)
    {
        var material = ball.MeshRenderer.sharedMaterial;
        for (var i = 0; material != null && i < World.BallService.ColorCount; i++)
            if (World.BallService.GetColorMaterial(i) is var known && known != null && known.Pointer == material.Pointer) return i;
        return -1;
    }

    private void Forget()
    {
        foreach (var id in _turning.Keys.ToArray()) FinishTurn(id, null);
        _balls.Clear();
        _new.Clear();
        _gone.Clear();
        _rising.Clear();
    }
}
