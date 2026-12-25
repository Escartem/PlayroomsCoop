using System;
using System.Linq;
using System.Net;
using LiteNetLib;
using LiteNetLib.Utils;

namespace PlayroomsCoop;

// Connects directly to the host, which needs an open port or a VPN
internal sealed class UdpTransport : ITransport
{
    private const int RetryMs = 5000;

    private readonly EventBasedNetListener _listener = new();
    private readonly NetManager _net;
    private readonly string _address;
    private readonly int _port;
    private readonly string _key;
    private long _nextRetry;

    public bool IsHost { get; }
    public bool AnyoneThere => _net.ConnectedPeersCount > 0;
    public string Status { get; private set; }

    public event Action<int> Joined;
    public event Action<int> Left;
    public event Action<int, NetDataReader> Received;

    private UdpTransport(bool isHost, string address, int port, string key)
    {
        (IsHost, _address, _port, _key) = (isHost, address, port, key);
        _net = new NetManager(_listener) { AutoRecycle = true };
        _listener.ConnectionRequestEvent += request =>
        {
            if (IsHost && _net.ConnectedPeersCount < ITransport.MaxPlayers) request.AcceptIfKey(_key);
            else request.Reject();
        };
        _listener.PeerConnectedEvent += peer =>
        {
            peer.Tag = IsHost ? FreeId() : 0;
            if (!IsHost) Status = $"Connected to {_address}";
            Joined?.Invoke((int)peer.Tag);
        };
        _listener.PeerDisconnectedEvent += (peer, info) =>
        {
            if (!IsHost) Status = $"Can't reach {_address}:{_port} ({info.Reason})";
            if (peer.Tag is not int id) return;
            if (info.AdditionalData is { AvailableBytes: > 0 } goodbye) Received?.Invoke(id, goodbye);
            Left?.Invoke(id);
        };
        _listener.NetworkReceiveEvent += (peer, reader, _, _) =>
        {
            if (peer.Tag is int id) Received?.Invoke(id, reader);
        };
    }

    public static UdpTransport Host(int port, string key, bool localOnly)
    {
        var t = new UdpTransport(true, null, port, key);
        var started = localOnly ? t._net.Start(IPAddress.Loopback, IPAddress.IPv6Loopback, port) : t._net.Start(port);
        t.Status = started ? $"Hosting on UDP port {port}{(localOnly ? " (this PC only)" : "")}" : $"Can't open UDP port {port}, is it in use?";
        return t;
    }

    public static UdpTransport Join(string address, int port, string key)
    {
        var t = new UdpTransport(false, address, port, key) { Status = $"Connecting to {address}:{port}" };
        t._net.Start();
        return t;
    }

    public void Poll()
    {
        _net.PollEvents();
        if (IsHost || _net.FirstPeer != null || Environment.TickCount64 < _nextRetry) return;
        _nextRetry = Environment.TickCount64 + RetryMs;
        _net.Connect(_address, _port, _key);
    }

    public void SendLatest(NetDataWriter data, int about, int except) => Send(data, DeliveryMethod.Sequenced, ITransport.Everyone, except);

    public void SendSure(NetDataWriter data, int only, int except) => Send(data, DeliveryMethod.ReliableOrdered, only, except);

    public void Flush() { }

    public void End(NetDataWriter goodbye, TimeSpan wait)
    {
        if (goodbye != null) _net.DisconnectAll(goodbye.Data, 0, goodbye.Length);
        _net.Stop();
    }

    public void Dispose() => End(null, TimeSpan.Zero);

    private void Send(NetDataWriter data, DeliveryMethod method, int only, int except)
    {
        foreach (var peer in _net.ConnectedPeerList)
        {
            if (peer.Tag is int id && id != except && (only == ITransport.Everyone || only == id)) peer.Send(data, method);
        }
    }

    private int FreeId()
    {
        var taken = _net.ConnectedPeerList.Select(p => p.Tag).OfType<int>().ToArray();
        return Enumerable.Range(1, ITransport.MaxPlayers + 1).First(id => !taken.Contains(id));
    }
}
