using System;
using System.Collections.Generic;
using System.Linq;
using System.Numerics;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Two games, each sees the other player a bit late
internal static class ContactTest
{
    private const float Step = 0.02f;
    private const int Delay = 8; // steps, 0.16 s

    public static void Run()
    {
        var walk = new Vector3(4f, 0f, 0f);
        var (a, b, closest) = Play(new(0, 0, 0), new(2, 0, 0.05f), walk, Vector3.Zero, 3f);
        Check($"walking into someone pushes them along (by {b.X - 2f:0.0} m in 3 s), but never through them ({closest:0.00} m)", b.X > 4f && closest > 0.3f);

        (a, b, closest) = Play(new(0, 0, 0), new(3, 0, 0.05f), walk, -walk, 3f);
        Check($"two players walking at each other have to go around ({closest:0.00} m)", closest > 0.3f);

        (a, b, closest) = Play(new(0, 0, 0), new(1, 0, 0), walk, Vector3.Zero, 3f, wall: 1f);
        Check($"someone against a wall can't be walked through ({closest:0.00} m)", a.X < b.X && closest > 0.25f);

        (a, b, _) = Play(Vector3.Zero, Vector3.Zero, Vector3.Zero, Vector3.Zero, 2f);
        var apart = Vector3.Distance(a, b);
        var (a2, b2, _) = Play(a, b, Vector3.Zero, Vector3.Zero, 2f);
        Check($"two players starting at the same spot step apart ({apart:0.00} m) and then stand still", apart > 0.6f && Vector3.Distance(a, a2) + Vector3.Distance(b, b2) < 0.1f);

        Check("walking away or at a distance isn't slowed", Contact.Limit(-walk, Vector3.Zero, At(0.5f, 0f)) == -walk && Contact.Limit(walk, Vector3.Zero, At(1f, 0f)) == walk);
        Check("nor is anyone on another floor", Contact.Limit(walk, Vector3.Zero, At(0.4f, 3f)) == walk);
        Check("nor by a player who isn't shown yet", Contact.Limit(walk, Vector3.Zero, new Ahead()) == walk);
    }

    private static Ahead At(float x, float y)
    {
        var other = new Ahead();
        other.Show(new Vector3(x, y, 0f), Step);
        return other;
    }

    private static (Vector3 A, Vector3 B, float Closest) Play(Vector3 a, Vector3 b, Vector3 speedA, Vector3 speedB, float seconds, float wall = float.MaxValue)
    {
        var (seenA, seenB) = (new Queue<Vector3>(Enumerable.Repeat(a, Delay)), new Queue<Vector3>(Enumerable.Repeat(b, Delay)));
        var (aheadA, aheadB) = (new Ahead(), new Ahead());
        var closest = float.MaxValue;
        for (var time = 0f; time < seconds; time += Step)
        {
            aheadA.Show(seenA.Dequeue(), Step);
            aheadB.Show(seenB.Dequeue(), Step);
            var (nextA, nextB) = (a + Contact.Limit(speedA, a, aheadB) * Step, b + Contact.Limit(speedB, b, aheadA) * Step);
            (a, b) = (nextA, nextB with { X = MathF.Min(nextB.X, wall) });
            seenA.Enqueue(a);
            seenB.Enqueue(b);
            closest = MathF.Min(closest, Vector3.Distance(a, b));
        }

        return (a, b, closest);
    }
}
