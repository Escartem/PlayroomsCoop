using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// The same ball on a host and a guest, with late and lost packets
internal static class BallMotionTest
{
    private const float Step = 0.02f, SendEvery = 0.1f;
    private static readonly BallKey Ball = new(1, 7);

    private sealed class Game
    {
        public Vector3 At, Speed;
        public Vector3 Player;
        public BallMotion Motion = new(Vector3.Zero);
        public readonly DisputedBalls Disputed = new();
        public readonly List<(float Arrives, BallMotion.News News, Vector3 At, bool Settles)> Inbox = new();
        public int Sent;
    }

    public static void Run()
    {
        var push = new Vector3(3f, 0f, 1f);
        var (host, guest) = Play(1, 6f, (t, isHost) => isHost || t is < 0.5f or > 1.5f ? null : push);
        Check($"a ball that a guest pushed {guest.At.Length():0.0} m is at the same place for the host ({Apart(host, guest) * 100f:0.0} cm apart)", guest.At.Length() > 2f && Apart(host, guest) < 0.03f);
        Check($"and the host, who only follows, sends nothing about it ({host.Sent})", host.Sent == 0);

        (host, guest) = Play(2, 4f, (_, _) => null);
        Check("a ball that nobody touches costs nothing", host.Sent + guest.Sent == 0 && Apart(host, guest) == 0f);

        var (worst, most) = (0f, 0);
        for (var seed = 0; seed < 300; seed++)
        {
            var random = new Random(seed);
            var pushes = new[] { Random(random), Random(random), Random(random), Random(random) };
            var starts = new[] { random.NextSingle() * 2f, random.NextSingle() * 2f, random.NextSingle() * 4f, random.NextSingle() * 4f };
            (host, guest) = Play(seed, 14f, (t, isHost) =>
            {
                for (var i = isHost ? 0 : 1; i < 4; i += 2) if (t > starts[i] && t < starts[i] + 0.6f) return pushes[i];
                return null;
            });
            worst = MathF.Max(worst, Apart(host, guest));
            most = Math.Max(most, host.Sent + guest.Sent);
        }

        Check($"pushed by both at random 300 times, it ends at the same place every time (worst {worst * 100f:0.0} cm, at most {most} messages)", worst < 0.11f);
        Check("the closer player's ball counts, and the host's when it's about the same", BallMotion.IsCloser(1f, 3f, false) && !BallMotion.IsCloser(3f, 1f, true) && BallMotion.IsCloser(2f, 1.9f, true) && !BallMotion.IsCloser(1.9f, 2f, false));
        var lost = new BallMotion(Vector3.Zero);
        lost.Hear(new Vector3(float.NaN, 0f, 0f), 1f, false);
        Check("nonsense never becomes a speed", float.IsFinite(lost.Steer(Vector3.Zero, 1f).Length()));
    }

    private static Vector3 Random(Random random) => new(random.NextSingle() * 8f - 4f, 0f, random.NextSingle() * 8f - 4f);

    private static float Apart(Game a, Game b) => Vector3.Distance(a.At, b.At);

    private static (Game Host, Game Guest) Play(int seed, float seconds, Func<float, bool, Vector3?> push)
    {
        var random = new Random(seed);
        Game host = new() { Player = new(-1f, 0f, 0f) }, guest = new() { Player = new(1f, 0f, 0f) };
        var nextSend = 0f;
        for (var now = 0f; now < seconds; now += Step)
        {
            foreach (var (game, isHost) in new[] { (host, true), (guest, false) })
            {
                if (push(now, isHost) is { } speed) game.Speed = speed;
                game.Speed *= 0.94f;
                if (game.Speed.Length() < 0.05f) game.Speed = Vector3.Zero;
                if (game.Motion.IsLost(now))
                {
                    game.At = game.Motion.Shared;
                    game.Motion.Rest(game.At, now, false);
                }

                if (game.Motion.Follows) game.Speed = game.Motion.Steer(game.At, now);
                game.At += game.Speed * Step;
                Receive(game, isHost, now);
            }

            if (now < nextSend) continue;
            nextSend = now + SendEvery;
            Send(host, guest, true, now, random);
            Send(guest, host, false, now, random);
        }

        return (host, guest);
    }

    private static void Send(Game from, Game to, bool isHost, float now, Random random)
    {
        var news = from.Motion.Look(from.At, now);
        if (news != BallMotion.News.None)
        {
            if (isHost) from.Disputed.Note(Ball, 0, now);
            Post(news, from.Motion.Shared, false);
        }

        if (!isHost) return;
        foreach (var ball in from.Disputed.Take(now))
        {
            if (from.Motion.Leads || from.Motion.Follows) from.Disputed.Note(ball, -1, now);
            else Post(BallMotion.News.Rested, from.At, true);
        }

        void Post(BallMotion.News what, Vector3 at, bool settles)
        {
            from.Sent++;
            if (what == BallMotion.News.Moved && random.Next(5) == 0) return; // lost
            var sure = to.Inbox.Where(x => x.News == BallMotion.News.Rested).Select(x => x.Arrives).DefaultIfEmpty(0f).Max();
            var arrives = now + 0.05f + 0.1f * random.NextSingle();
            to.Inbox.Add((what == BallMotion.News.Rested ? MathF.Max(arrives, sure + 0.001f) : arrives, what, at, settles));
        }
    }

    private static void Receive(Game game, bool isHost, float now)
    {
        foreach (var message in game.Inbox.Where(x => x.Arrives <= now).OrderBy(x => x.Arrives).ToList())
        {
            game.Inbox.Remove(message);
            if (isHost) game.Disputed.Note(Ball, 1, now);
            var other = -game.Player;
            var isCloser = BallMotion.IsCloser(Vector3.Distance(game.Player, message.At), Vector3.Distance(other, message.At), isHost);
            if (message.News == BallMotion.News.Moved) game.Motion.Hear(message.At, now, isCloser);
            else if (game.Motion.Rest(message.At, now, isCloser)) (game.At, game.Speed) = (message.At, Vector3.Zero);
        }
    }
}
