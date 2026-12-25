using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using UnityEngine;

namespace PlayroomsCoop;

internal enum GrateMove : byte { Rattle, Open, Close }

// Grates for elves, and wall vents that swallow balls
internal sealed class Vents : WorldPart
{
    private const float HostMargin = 0.5f, GuestMargin = 1.5f; // different, so a vent never runs in two games

    public Vents(WorldSync world) : base(world) { }

    // Vents pay for what they swallow, so each only runs for the closest player
    public bool RunsHere(BallVent vent)
    {
        if (World.IsHost && (!World.IsOpen || World.Others.Count == 0)) return true;
        var viewer = World.Viewer;
        if (!World.IsOpen || viewer == null) return World.IsHost;
        var at = vent.transform.position;
        var mine = Vector3.Distance(viewer.position, at);
        foreach (var (_, other) in World.Others)
        {
            var theirs = Vector3.Distance(other, at);
            if (World.IsHost ? theirs + HostMargin < mine : mine + GuestMargin >= theirs) return false;
        }

        return World.Others.Count > 0;
    }

    public void OnGrate(SeasonalElfVent vent, GrateMove move, float seconds = 0f, float strength = 0f)
    {
        if (!World.IsOpen || World.IsApplying || World.Scares.IsStarting) return; // Scares sends its own rattles
        var w = World.Begin(WorldMessage.Grate);
        w.Put(vent.InsidePosition);
        w.Put((byte)move);
        w.Put(seconds);
        w.Put(strength);
        World.SendToOthers();
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Grate) return false;
        var (inside, move, seconds, strength) = (r.GetVector(), (GrateMove)r.GetByte(), r.GetFloat(), r.GetFloat());
        if (Find(inside) is { } vent) World.Apply(() => Move(vent, move, seconds, strength));
        return true;
    }

    public static SeasonalElfVent Find(Vector3 inside)
    {
        foreach (var vent in SeasonalElfVent.Vents)
            if (vent != null && (vent.InsidePosition - inside).sqrMagnitude < 0.25f) return vent;
        return null;
    }

    private static void Move(SeasonalElfVent vent, GrateMove move, float seconds, float strength)
    {
        if (move == GrateMove.Open) vent.Open();
        else if (move == GrateMove.Close) vent.Close();
        else if (strength > 0f) vent.Rattle(seconds, strength);
        else vent.Rattle(seconds);
    }
}
