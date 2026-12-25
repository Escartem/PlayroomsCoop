using System;
using System.Collections.Generic;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Smooth playback with late or rare updates
internal static class ClockTest
{
    private const float Frame = 1 / 60f;
    private const float SentAt = 100f; // the sender's clock at the start
    private const float Travel = 0.04f;

    public static void Run()
    {
        CheckLine("a steady line", jitter: 0.005f, stall: 0f);
        CheckLine("an uneven line", jitter: 0.06f, stall: 0f);
        CheckLine("a line that stalls for 0.3 s every 2 s", jitter: 0.02f, stall: 0.3f);

        var slow = new List<(float At, float Sent)>();
        for (var i = 0; i < 80; i++) slow.Add((i * 0.5f + Travel, SentAt + i * 0.5f));
        var (dry, _, _) = Play(slow, until: 39f, countFrom: 12f); // it takes a few updates to notice
        Check($"a sender at 2 fps: out of updates in {dry:P1} of frames", dry < 0.02f);
    }

    private static void CheckLine(string name, float jitter, float stall)
    {
        const float gap = 0.05f;
        const int cycle = 40, stallFrom = 34; // updates
        var random = new Random(3);
        var updates = new List<(float At, float Sent)>();
        var last = 0f;
        for (var i = 0; i < 1200; i++)
        {
            var at = i * gap + Travel + (float)random.NextDouble() * jitter;
            if (stall > 0 && i % cycle >= stallFrom) at = Math.Max(at, (i / cycle * cycle + stallFrom) * gap + Travel + stall);
            last = Math.Max(at, last);
            updates.Add((last, SentAt + i * gap));
        }

        var (dry, speedError, isBackwards) = Play(updates, until: 59f, countFrom: 8f);
        Check($"{name}: out of updates in {dry:P1} of frames, speed off by at most {speedError:P0}", dry < 0.02f && speedError < 0.2f && !isBackwards);
    }

    private static (float Dry, float SpeedError, bool IsBackwards) Play(List<(float At, float Sent)> updates, float until, float countFrom)
    {
        var clock = new PlaybackClock();
        int next = 0, dry = 0, frames = 0;
        float newest = 0f, shown = float.NaN, worst = 0f;
        var isBackwards = false;
        for (var now = 0.1f; now < until; now += Frame)
        {
            for (; next < updates.Count && updates[next].At <= now; next++)
            {
                newest = updates[next].Sent;
                clock.Hear(newest, now);
            }

            var time = clock.Show(now);
            if (now > 1f && !float.IsNaN(shown))
            {
                worst = Math.Max(worst, Math.Abs(time - shown - Frame));
                isBackwards |= time < shown;
            }

            shown = time;
            if (now <= countFrom) continue;
            frames++;
            if (time > newest) dry++;
        }

        return ((float)dry / frames, worst / Frame, isBackwards);
    }
}
