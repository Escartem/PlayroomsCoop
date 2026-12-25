using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// The host's side: lets guests in and sends numbers and clock
internal sealed partial class WorldSync
{
    private const float MoneyInterval = 2f, AllInterval = 60f; // repeated even without changes
    private const int MaxNumbers = 200;

    private readonly HostNumbers _host = new();
    private readonly HashSet<int> _waiting = new(); // asked for the world
    private readonly Dictionary<int, int> _guests = new(); // in the world, with their last confirmed change
    private float _nextClock, _nextMoney, _nextAll;
    private int _toldPhase = -1;
    private bool _sentAll;
    private bool _hasPlayed; // the world was open before
    private bool _endsRoom; // on the way to the main menu

    // Guests need the new save for the next death
    public void OnSaved()
    {
        if (!_open || !IsHost || _guests.Count == 0) return;
        Guarded("send the save", () => SendParcel(WorldCopy.ReadLastSave(_host.Era), _guests.Keys));
    }

    // Guests see the reset too. Their new world arrives behind the banner.
    public void OnResetStarted()
    {
        if (!_open || !IsHost) return;
        Begin(WorldMessage.Reset);
        SendToOthers();
    }

    // The host reset the mall for the next stage.
    // At night, the game wouldn't start a new day for that.
    public void OnReset()
    {
        if (!_open || !IsHost || _guests.Count == 0) return;
        SendWorldAgain();
        if (IsNight) _clock.WakeUp();
    }

    // For changes that are too big to send one by one
    public void SendWorldAgain()
    {
        foreach (var guest in _guests.Keys) _waiting.Add(guest);
        _guests.Clear();
        _openSince = Time.unscaledTime;
    }

    private void OpenHost()
    {
        _toldPhase = -1;
        _hasPlayed = true;
        _host.Reset(GameNumbers.ReadAll());
    }

    private void CloseHost()
    {
        if (_endsRoom) return; // the session's goodbye is enough
        Begin(WorldMessage.Closed);
        SendToOthers();
        foreach (var guest in _guests.Keys) _waiting.Add(guest);
        _guests.Clear();
    }

    private void TickHost()
    {
        if (!_open)
        {
            Status = "Continue your game and the others can join you in it";
            if (_hasPlayed && WorldCopy.InMenu) CoopNet.Instance.LeaveSoon(null); // Coop.exe says so beforehand
            return;
        }

        Status = "";
        var now = Time.unscaledTime;
        if (_waiting.Count > 0 && now - _openSince > SettleTime && !_enemies.IsDeathFlowActive) LetIn();

        var turned = _toldPhase != (int)_clock._phase; // sent right away, so night falls together
        if (now < _nextSend && !turned) return;
        _toldPhase = (int)_clock._phase;
        _nextSend = now + SendInterval;

        Balls.Flush();
        NoteMoney();
        if (now >= _nextCheck)
        {
            _nextCheck = now + CheckInterval;
            _host.Check(GameNumbers.ReadAll());
        }

        if (now >= _nextAll && _guests.Count > 0)
        {
            _nextAll = now + AllInterval;
            _sentAll = false;
        }

        SendNumbers();
        EachPart(x => x.Send(now));
        if (_guests.Count == 0 || (now < _nextClock && !turned)) return;
        _nextClock = now + ClockInterval;
        Begin(WorldMessage.Clock);
        _writer.Put((byte)_clock._phase);
        _writer.Put(_clock._timer);
        _writer.Put(_clock.CurrentDay);
        SendToOthers();
    }

    private void LetIn()
    {
        // Send what's waiting first, the world packed below already has it
        Balls.Flush();
        Pits.Flush();
        SendNumbers();
        var arriving = _waiting.ToArray();
        _waiting.Clear();
        Guarded("send the world", () =>
        {
            _host.Reset(GameNumbers.ReadAll());
            var world = WorldCopy.ReadNow(_host.Era);
            foreach (var (key, value) in _host.All) world.Numbers[key] = value;
            SendParcel(world, arriving);
            SendParcel(WorldCopy.ReadLastSave(_host.Era), arriving);
            foreach (var guest in arriving) _guests[guest] = _host.DoneFor(guest);
            foreach (var guest in arriving) EachPart(x => x.Welcome(guest));
        });
    }

    private void SendParcel(WorldParcel parcel, IEnumerable<int> to)
    {
        var packed = parcel.Pack();
        var players = to.ToArray();
        Plugin.Logger.LogInfo($"[world] sending {(parcel.Now ? "the world" : "the last save")} to {string.Join(", ", players)}: {packed.Length / 1024} KB, era {parcel.Era}");
        for (var offset = 0; offset < packed.Length; offset += ParcelInbox.PieceSize)
        {
            Begin(WorldMessage.Parcel);
            _writer.Put(packed.Length);
            _writer.Put(offset);
            _writer.PutBytesWithLength(packed, offset, (ushort)Math.Min(ParcelInbox.PieceSize, packed.Length - offset));
            foreach (var player in players) SendTo(player);
        }
    }

    private void SendNumbers()
    {
        var changed = _host.TakeChanged();
        var all = !_sentAll;
        _sentAll = true;
        if (all) changed = _host.All.Select(x => (x.Key, x.Value)).ToList();
        else if (Time.unscaledTime >= _nextMoney)
        {
            _nextMoney = Time.unscaledTime + MoneyInterval;
            var money = _host.All.Where(x => x.Key.Kind == NumberKind.Currency).Select(x => (x.Key, x.Value));
            changed = changed.Where(x => x.Key.Kind != NumberKind.Currency).Concat(money).ToList();
        }

        foreach (var (guest, told) in _guests.ToArray())
        {
            var done = _host.DoneFor(guest);
            if (changed.Count == 0 && done == told && !all) continue;
            _guests[guest] = done;
            for (var from = 0; from == 0 || from < changed.Count; from += MaxNumbers)
            {
                var part = changed.Skip(from).Take(MaxNumbers).ToList();
                Begin(WorldMessage.Numbers);
                _writer.Put(_host.Era);
                _writer.Put(done);
                _writer.Put(all);
                _writer.Put(from + MaxNumbers >= changed.Count);
                _writer.Put((ushort)part.Count);
                foreach (var (key, value) in part)
                {
                    _writer.Put((byte)key.Kind);
                    _writer.Put(key.Name);
                    _writer.Put(value);
                }

                SendTo(guest);
            }
        }
    }

    private void OnGuestMessage(int from, WorldMessage message, NetDataReader r)
    {
        if (message == WorldMessage.Ask)
        {
            _guests.Remove(from);
            _host.Forget(from);
            _waiting.Add(from);
            return;
        }

        if (!_open || !_guests.ContainsKey(from)) return;
        switch (message)
        {
            case WorldMessage.Change:
                var change = new NumberChange(r.GetInt(), r.GetInt(), new NumberKey((NumberKind)r.GetByte(), r.GetString()), r.GetBool(), r.GetInt());
                NoteMoney();
                if (_host.FromPlayer(from, change) is { } write) WriteNumbers(new() { write });
                break;
            case WorldMessage.RobotPressed or WorldMessage.Took or WorldMessage.PutDown or WorldMessage.Deposit or WorldMessage.Chairs
                or WorldMessage.Ready or WorldMessage.PitAsk or WorldMessage.Flights or WorldMessage.BallsRolling or WorldMessage.CatPet or WorldMessage.CatPull
                or WorldMessage.Stats or WorldMessage.StatsAsk:
                OnSharedMessage(from, message, r); // these parts pass it on themselves
                break;
            default:
                PassOn(from, r);
                OnSharedMessage(from, message, r);
                break;
        }
    }

    // Sends it to the other guests
    private void PassOn(int from, NetDataReader r)
    {
        if (_guests.Count < 2) return;
        CopyMessage(from, r);
        SendToOthers(except: from);
    }

    // Like PassOn, for data that is sent all the time
    public void PassOnLatest(int from, NetDataReader r, int about)
    {
        if (_guests.Count < 2) return;
        CopyMessage(from, r);
        _session.Transport.SendLatest(_writer, about, except: from);
    }

    private void CopyMessage(int from, NetDataReader r)
    {
        Session.StartWorldPacket(_writer, from);
        _writer.Put(r.RawData, r.Position - 1, r.AvailableBytes + 1); // the type was already read
    }
}
