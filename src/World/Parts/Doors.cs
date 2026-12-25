using System;
using System.Collections.Generic;
using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Interactables;
using TwoPixels.School;
using UnityEngine;

namespace PlayroomsCoop;

// Doors, lockers, fans and lifts. The event's gates and calendar doors follow statistics instead.
internal sealed class Doors : WorldPart
{
    private const float SearchInterval = 10f, CompareInterval = 5f;
    private const float TryFor = 4f, TryInterval = 0.25f; // moving doors ignore input

    private readonly Dictionary<int, Door> _doors = new();
    private float _nextSearch, _nextCompare;

    private sealed class Door
    {
        public MonoBehaviour Part;
        public Func<bool> IsOpen;
        public Action<bool> Move;
        public bool Known; // the shared state
        public float ChangedAt = float.NegativeInfinity;
        public float TryUntil = float.NegativeInfinity, NextTry;
        public bool WasAway; // its room was off, so it missed changes
        public bool IsUsable => Part != null && Part.isActiveAndEnabled;
    }

    public Doors(WorldSync world) : base(world) { }

    public override void Open()
    {
        _doors.Clear();
        _nextSearch = Time.unscaledTime + SearchInterval;
        Search();
        _nextCompare = Time.unscaledTime + CompareInterval;
    }

    public override void Close() => _doors.Clear();

    public override void Restored()
    {
        foreach (var door in _doors.Values)
        {
            if (door.Part != null) door.Known = door.IsOpen();
            door.TryUntil = float.NegativeInfinity;
        }
    }

    public override void Send(float now)
    {
        if (now >= _nextSearch)
        {
            _nextSearch = now + SearchInterval;
            Search();
        }

        foreach (var (key, door) in _doors)
        {
            if (!door.IsUsable)
            {
                door.WasAway = true;
                continue;
            }

            var open = door.IsOpen();
            if (door.WasAway && open != door.Known) (door.TryUntil, door.NextTry) = (now + TryFor, now);
            door.WasAway = false;
            if (now < door.TryUntil)
            {
                if (open == door.Known) door.TryUntil = float.NegativeInfinity;
                else if (now >= door.NextTry)
                {
                    door.NextTry = now + TryInterval;
                    World.Apply(() => door.Move(door.Known));
                }

                continue;
            }

            if (open == door.Known) continue;
            door.Known = open;
            door.ChangedAt = now;
            var w = World.Begin(WorldMessage.Door);
            w.Put(key);
            w.Put(open);
            World.SendToOthers();
        }

        if (!World.IsHost || now < _nextCompare) return;
        _nextCompare = now + CompareInterval;
        WriteAll();
        World.SendToOthers();
    }

    public override void Welcome(int guest)
    {
        WriteAll();
        World.SendTo(guest);
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        var now = Time.unscaledTime;
        if (message == WorldMessage.Door)
        {
            var (key, open) = (r.GetInt(), r.GetBool());
            if (_doors.TryGetValue(key, out var door)) Want(door, open, now);
            else if (LogLimit.Allows("unknown door")) Plugin.Logger.LogInfo($"[door] {World.NameOf(from)} moved one that isn't here");
            return true;
        }

        if (message != WorldMessage.Doors) return false;
        var isOpen = new HashSet<int>();
        for (var left = r.GetUShort(); left > 0; left--) isOpen.Add(r.GetInt());
        foreach (var (key, door) in _doors)
            if (now - door.ChangedAt > 2f && now >= door.TryUntil) Want(door, isOpen.Contains(key), now); // or a new change is still on its way
        return true;
    }

    private static void Want(Door door, bool open, float now)
    {
        door.Known = open;
        door.ChangedAt = now;
        (door.TryUntil, door.NextTry) = (now + TryFor, now);
    }

    private void WriteAll()
    {
        var open = new List<int>();
        foreach (var (key, door) in _doors) if (door.Known) open.Add(key);
        var w = World.Begin(WorldMessage.Doors);
        w.Put((ushort)open.Count);
        foreach (var key in open) w.Put(key);
    }

    private void Search()
    {
        var before = _doors.Count;
        foreach (var door in All<DoorInteractable>())
            Add(door, () => door._isOpen, open =>
            {
                if (!open || door.IsUnlocked()) door.Interact(null);
            });
        foreach (var door in All<SeasonalSwingDoor>())
            Add(door, () => door.IsOpen, open =>
            {
                if (open) door.Open();
                else door.Interact(null);
            });
        foreach (var locker in All<LockerDoor>()) Add(locker, () => locker.IsOpen, locker.SetOpen);
        foreach (var fan in All<FanInteractable>()) Add(fan, () => fan.IsOn, _ => fan.Interact(null));
        foreach (var lift in All<ElevatorInteractable>())
            Add(lift, () => lift.IsOpen, open =>
            {
                if (open) lift.Open(); // they close by themselves
            });
        if (_doors.Count != before) Plugin.Logger.LogInfo($"[door] {_doors.Count} doors, lockers, fans and lifts are shared");
    }

    private static IEnumerable<T> All<T>() where T : UnityEngine.Object => UnityEngine.Object.FindObjectsByType<T>(FindObjectsInactive.Include);

    private void Add(MonoBehaviour part, Func<bool> isOpen, Action<bool> move)
    {
        var key = SceneName.ByPosition(part.transform);
        if (_doors.TryGetValue(key, out var known) && known.Part != null) return;
        _doors[key] = new Door { Part = part, IsOpen = isOpen, Move = move, Known = isOpen() };
    }
}
