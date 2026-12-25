using System;
using System.Collections.Generic;
using System.Linq;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

// One end of a connection. The host is player 0 and passes the players' states on.
internal sealed class Session : IDisposable
{
    private enum Packet : byte { State = 1, Left = 2, Hello = 3, World = 4, Monsters = 5, Bye = 6 }

    public delegate bool StateSource(out PlayerState state);

    public const string Version = "PlayroomsCoop-12";
    private const float SendInterval = 0.05f;
    private const float HideAfter = 3f;
    private const float LogInterval = 10f;
    private const int MonstersAbout = 200; // for SendLatest, plus the hunted player

    private readonly NetDataWriter _writer = new();
    private readonly Dictionary<int, RemoteAvatar> _avatars = new();
    private readonly Dictionary<int, string> _names = new();
    private readonly ITransport _net;
    private readonly StateSource _local;
    private readonly string _label;
    private readonly string _gameVersion;
    private readonly bool _showAvatars;
    private float _nextSend;
    private float _nextLog;
    private string _lastStatus;

    public ITransport Transport => _net;
    public IEnumerable<string> Players => _names.Values;

    // They left on purpose, so don't reconnect
    public bool HostLeft { get; private set; }

    // A message for the player
    public event Action<string> Notice;

    // Packets for WorldSync, with the sender
    public event Action<int, NetDataReader> World;

    // Whether everyone is in the same world
    public bool ShowsOthers = true;

    // Returns false if there are none
    public Func<NetDataWriter, bool> OwnMonsters;

    public Action<int, NetDataReader> OthersMonsters;

    public IEnumerable<(int Id, Vector3 Position)> Others => _avatars.Select(x => (x.Key, x.Value.Position));

    // Players to bump into
    public IEnumerable<Ahead> Solid => _avatars.Values.Select(x => x.Solid).Where(x => x != null);

    public Session(ITransport net, StateSource local, string gameVersion, bool showAvatars = true)
    {
        (_net, _local, _gameVersion, _showAvatars) = (net, local, gameVersion, showAvatars);
        _label = net.IsHost ? "host" : "client";
        net.Joined += OnJoined;
        net.Left += OnLeft;
        net.Received += OnReceived;
    }

    public void Tick(Transform viewer)
    {
        _net.Poll();
        if (_net.Status != _lastStatus) Log(_lastStatus = _net.Status);

        var now = Time.unscaledTime;
        if (now >= _nextSend)
        {
            _nextSend = now + SendInterval;
            if (_net.AnyoneThere && _local(out var state))
            {
                WriteState(0, state); // the host ignores the id and knows the sender
                _net.SendLatest(_writer, 0);
            }

            if (_net.AnyoneThere && OwnMonsters != null)
            {
                StartMonsters(0);
                if (OwnMonsters(_writer)) _net.SendLatest(_writer, MonstersAbout);
            }

            _net.Flush();
        }

        foreach (var (id, avatar) in _avatars.ToArray())
        {
            if (!ShowsOthers || now - avatar.LastUpdate > HideAfter) Remove(id);
            else avatar.Tick(viewer);
        }

        if (now < _nextLog || _avatars.Count == 0) return;
        _nextLog = now + LogInterval;
        foreach (var (id, avatar) in _avatars) Log($"player {id} is at {avatar.Position.ToString()}");
    }

    // A player's hand or vacuum nozzle. Null without a body.
    public Transform HandOf(int id) => _avatars.TryGetValue(id, out var avatar) ? avatar.Hand : null;

    // The others' flashlights that are on
    public IEnumerable<UnityEngine.Light> Lights => _avatars.Values.Select(x => x.Light).Where(x => x != null);

    public string NameOf(int id) => _names.GetValueOrDefault(id, id == 0 ? "The host" : $"Player {id}");

    // Starts a packet that raises World on the other side. from is the original sender if the host passes it on.
    public static void StartWorldPacket(NetDataWriter writer, int from = 0)
    {
        writer.Reset();
        writer.Put((byte)Packet.World);
        writer.Put(from);
    }

    public void Dispose() => End(TimeSpan.Zero);

    public void End(TimeSpan wait)
    {
        foreach (var id in _avatars.Keys.ToArray()) Remove(id);
        NetDataWriter goodbye = null;
        if (_net.IsHost)
        {
            goodbye = new NetDataWriter();
            goodbye.Put((byte)Packet.Bye);
            goodbye.Put(0);
        }

        _net.End(goodbye, wait);
    }

    private void OnJoined(int id)
    {
        Log($"connected: player {id}");
        _writer.Reset();
        _writer.Put((byte)Packet.Hello);
        _writer.Put(0);
        _writer.Put(_gameVersion);
        _net.SendSure(_writer, only: id);
    }

    private void OnLeft(int id)
    {
        Log($"disconnected: player {id}");
        if (!_net.IsHost)
        {
            foreach (var other in _names.Keys.Concat(_avatars.Keys).Distinct().ToArray()) Forget(other);
            return;
        }

        Forget(id);
        _writer.Reset();
        _writer.Put((byte)Packet.Left);
        _writer.Put(id);
        _net.SendSure(_writer);
    }

    private void OnReceived(int from, NetDataReader reader)
    {
        if (!reader.TryGetByte(out var type) || !reader.TryGetInt(out var id)) return;
        if (_net.IsHost) id = from;
        if (id is < 0 or > ITransport.MaxPlayers) return;

        switch ((Packet)type)
        {
            case Packet.State when PlayerState.TryRead(reader, out var state):
                if (_net.IsHost)
                {
                    WriteState(id, state);
                    _net.SendLatest(_writer, id, except: id);
                }

                if (LogLimit.Allows($"{_label} got state of player {id}"))
                    Log($"player {id}: {RemoteAvatar.Describe(state).Replace("\n", ", ")} at {state.Feet.ToString()}");
                if (!_names.ContainsKey(id)) Notice?.Invoke($"{state.Name} joined");
                _names[id] = state.Name;
                Show(id, state);
                break;
            case Packet.Left when !_net.IsHost:
                Forget(id);
                break;
            case Packet.Monsters:
                if (_net.IsHost)
                {
                    StartMonsters(id);
                    _writer.Put(reader.RawData, reader.Position, reader.AvailableBytes);
                    _net.SendLatest(_writer, MonstersAbout + id, except: id);
                }

                ReadMonsters(id, reader);
                break;
            case Packet.Bye when !_net.IsHost:
                HostLeft = true;
                break;
            case Packet.World:
                World?.Invoke(id, reader);
                break;
            case Packet.Hello when reader.TryGetString(out var version) && version != _gameVersion:
                Log($"player {id} runs game version {version}, this is {_gameVersion}");
                Notice?.Invoke($"Your game versions differ ({_gameVersion} here, {version} there), some things may not match");
                break;
        }
    }

    private void StartMonsters(int id)
    {
        _writer.Reset();
        _writer.Put((byte)Packet.Monsters);
        _writer.Put(id);
    }

    private void ReadMonsters(int id, NetDataReader reader)
    {
        try
        {
            OthersMonsters?.Invoke(id, reader);
        }
        catch (Exception e) // an incomplete packet
        {
            if (LogLimit.Allows($"{_label} bad monsters")) Log($"can't read the monsters of player {id}: {e.Message}");
        }
    }

    private void WriteState(int id, PlayerState state)
    {
        _writer.Reset();
        _writer.Put((byte)Packet.State);
        _writer.Put(id);
        state.Write(_writer);
    }

    private void Show(int id, PlayerState state)
    {
        if (!_showAvatars || !ShowsOthers) return;
        if (!_avatars.TryGetValue(id, out var avatar)) _avatars[id] = avatar = new RemoteAvatar(id);
        avatar.SetState(state);
    }

    private void Forget(int id)
    {
        if (_names.Remove(id, out var name)) Notice?.Invoke($"{name} left");
        Remove(id);
    }

    private void Remove(int id)
    {
        if (_avatars.Remove(id, out var avatar)) avatar.Destroy();
    }

    private void Log(string text) => Plugin.Logger.LogInfo($"[net:{_label}] {text}");
}
