using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.Ball;
using TwoPixels.Room;
using UnityEngine;

namespace PlayroomsCoop;

// A room's balls. Their spots have the same numbers in every game.
internal sealed class RoomBalls : WorldPart
{
    private const int PerMessage = 2000;

    private readonly Dictionary<string, List<int>> _collected = new(); // not sent yet, by room
    private readonly Dictionary<string, RoomObject> _rooms = new();
    private readonly Dictionary<IntPtr, string> _roomIds = new();

    public RoomBalls(WorldSync world) : base(world) { }

    public override void Open()
    {
        _collected.Clear();
        _rooms.Clear();
        _roomIds.Clear();
    }

    public void OnCollected(BallSpot spot)
    {
        if (!World.IsOpen || World.IsApplying) return;
        var room = spot.Room;
        if (room == null) return;
        if (!_roomIds.TryGetValue(room.Pointer, out var id)) _roomIds[room.Pointer] = id = room.RoomId;
        if (!_collected.TryGetValue(id, out var spots)) _collected[id] = spots = new();
        spots.Add(spot.SpotIndex);
    }

    public void OnReturned(RoomObject room, int spot, Vector3 position, Vector3 velocity)
    {
        if (!World.IsOpen || World.IsApplying) return;
        Flush(); // or the others collect it again
        var w = World.Begin(WorldMessage.BallBack);
        w.Put(World.Era);
        w.Put(room.RoomId);
        w.Put(spot);
        w.Put(position);
        w.Put(velocity);
        World.SendToOthers();
    }

    // Called by WorldSync, because balls have to go out before the numbers
    public void Flush()
    {
        foreach (var (room, spots) in _collected)
        {
            for (var from = 0; from < spots.Count; from += PerMessage)
            {
                var w = World.Begin(WorldMessage.Balls);
                w.Put(World.Era);
                w.Put(room);
                var count = Math.Min(PerMessage, spots.Count - from);
                w.Put((ushort)count);
                for (var i = 0; i < count; i++) w.Put(spots[from + i]);
                World.SendToOthers();
            }
        }

        _collected.Clear();
    }

    public void DropUnsent() => _collected.Clear();

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Balls:
                var id = r.GetString();
                var spots = new int[r.GetUShort()];
                for (var i = 0; i < spots.Length; i++) spots[i] = r.GetInt();
                var room = FindRoom(id);
                if (room != null) World.Apply(() => Collect(room, spots));
                return true;
            case WorldMessage.BallBack:
                var (home, spot, position, velocity) = (FindRoom(r.GetString()), r.GetInt(), r.GetVector(), r.GetVector());
                if (home != null && home.HasSpot(spot) && home.IsSpotCollected(spot)) World.Apply(() => home.RestoreCollectedBall(spot, position, velocity));
                return true;
            default:
                return false;
        }
    }

    private void Collect(RoomObject room, int[] spots)
    {
        foreach (var index in spots)
        {
            if (!room.HasSpot(index) || room.IsSpotCollected(index)) continue;
            var spot = room._ballSpots[room.SpotSlot(index)];
            var ball = spot.Instance;
            if (ball != null)
            {
                World.BallService.RemoveActive(ball);
                World.BallService.ReturnBallInstance(spot);
            }

            spot.Collect(true);
        }
    }

    private RoomObject FindRoom(string id)
    {
        if (_rooms.TryGetValue(id, out var room) && room != null) return room;
        foreach (var found in UnityEngine.Object.FindObjectsByType<RoomObject>(FindObjectsInactive.Include)) _rooms[found.RoomId] = found;
        return _rooms.GetValueOrDefault(id);
    }
}
