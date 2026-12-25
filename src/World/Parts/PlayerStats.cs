using System.Collections.Generic;
using System.IO;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// What each player did, for stats.exe. Guests count for themselves and tell the host.
internal sealed class PlayerStats : WorldPart
{
    private const float SendInterval = 2f, AskInterval = 3f;
    private const int MaxText = 48;

    private readonly Dictionary<int, string> _ids = new(); // host: which list is whose
    private readonly ParcelInbox _inbox = new();
    private int[] _times; // guest: last seen times
    private float _nextSend, _nextAsk;

    public PlayerStats(WorldSync world) : base(world) { }

    // On a guest, what hasn't been sent yet
    public DayCounts Mine { get; } = new();

    // On a guest, everyone's lists from the host
    public List<PlayerCounts> Lists { get; private set; } = new();

    public override void Open()
    {
        Mine.Clear();
        Lists = new List<PlayerCounts>();
        _ids.Clear();
        _times = null;
    }

    public override void Welcome(int guest) => StatsBook.Team.IsTracking = true;

    public override void PlayerLeft(int player) => _ids.Remove(player);

    // Whoever dies from now on plays alone
    public override void Close() => StatsBook.Victim = null;

    // Sends the rest, so the host can count it as lost
    public override void Restoring()
    {
        if (World.IsHost) return;
        SendMine();
        _times = null;
    }

    public override void Send(float now)
    {
        if (World.IsHost || now < _nextSend) return;
        _nextSend = now + SendInterval;
        SendMine();
    }

    // When a guest opens stats.exe
    public void Ask()
    {
        if (Time.unscaledTime < _nextAsk) return;
        _nextAsk = Time.unscaledTime + AskInterval;
        World.Begin(WorldMessage.StatsAsk);
        World.SendToOthers();
    }

    public void OnCaught(int guest) => StatsBook.Victim = _ids.GetValueOrDefault(guest);

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        switch (message)
        {
            case WorldMessage.Stats:
                var (id, name, data) = (r.GetString(MaxText), r.GetString(MaxText), r.GetBytesWithLength());
                if (!World.IsHost || id.Length == 0 || Ledger.Game is not { } ledger) return true;
                _ids[from] = id;
                using (var reader = new BinaryReader(new MemoryStream(data)))
                    StatsBook.Team.Guest(id, name).Day(ledger.CurrentDay - 1).Add(DayCounts.Read(reader));
                return true;
            case WorldMessage.StatsAsk:
                if (World.IsHost) SendLists(from);
                return true;
            case WorldMessage.StatsLists:
                if (_inbox.Add(r.GetInt(), r.GetInt(), r.GetBytesWithLength()) is { } packed) Lists = TeamStats.UnpackLists(packed);
                return true;
            default:
                return false;
        }
    }

    private void SendMine()
    {
        if (Ledger.Game is { } ledger)
        {
            var times = Ledger.ReadTimes(ledger);
            for (var i = 0; _times != null && i < times.Length; i++) Mine[Stat.Walked + i] += Mathf.Max(0, times[i] - _times[i]);
            _times = times;
        }

        if (Mine.IsEmpty) return;
        var data = new MemoryStream();
        using (var writer = new BinaryWriter(data)) Mine.Write(writer);
        Mine.Clear();
        var w = World.Begin(WorldMessage.Stats);
        w.Put(World.Era);
        w.Put(Plugin.Settings.PlayerId, MaxText);
        w.Put(Plugin.Settings.PlayerName, MaxText);
        w.PutBytesWithLength(data.ToArray());
        World.SendToOthers();
    }

    private void SendLists(int guest)
    {
        var packed = TeamStats.PackLists(StatsBook.Split());
        for (var offset = 0; offset < packed.Length; offset += ParcelInbox.PieceSize)
        {
            var w = World.Begin(WorldMessage.StatsLists);
            w.Put(packed.Length);
            w.Put(offset);
            w.PutBytesWithLength(packed, offset, (ushort)Mathf.Min(ParcelInbox.PieceSize, packed.Length - offset));
            World.SendTo(guest);
        }
    }
}
