using System;
using System.Buffers.Binary;
using System.Collections.Concurrent;
using System.Collections.Generic;
using System.IO;
using System.Net.WebSockets;
using System.Security.Cryptography;
using System.Text;
using System.Threading;
using System.Threading.Tasks;
using LiteNetLib.Utils;

namespace PlayroomsCoop;

// Connects through the relay. A message is one or more parts:
// target (1 byte, a bit per player), length (2 bytes), data.
internal sealed class RelayTransport : ITransport
{
    public const int CodeLength = 6;
    private const string Letters = "ABCDEFGHJKMNPQRSTUVWXYZ"; // no I, L and O, easy to misread

    private const int ConnectMs = 15_000;
    private const int RetryMs = 5000;
    private const int KeepTryingMs = 5 * 60 * 1000;
    private const int WaitForHostMs = 45_000; // in case the host reconnects
    private const int PingMs = 10_000;
    private const int SilenceMs = 30_000;
    private const int MaxMessage = 32 * 1024;

    // Close codes from relay/src/index.js
    private const int HostGone = 4001, WrongVersion = 4003, NoRoom = 4004, Full = 4008, Taken = 4009;

    private enum EventKind { Open, Text, Data, Closed, Stopped }

    private readonly record struct Event(EventKind Kind, string Text = null, byte[] Data = null, ClientWebSocket Socket = null);

    private readonly record struct Part(byte For, bool Sure, int About, byte[] Data);

    private readonly ConcurrentQueue<Event> _events = new();
    private readonly CancellationTokenSource _stop = new();
    private readonly List<Part> _parts = new();
    private readonly SortedSet<int> _others = new();
    private readonly string _relay;
    private readonly string _version;
    private readonly string _secret = Convert.ToHexString(RandomNumberGenerator.GetBytes(16)); // so nobody else can reopen this room
    private ClientWebSocket _socket;
    private Task _sending = Task.CompletedTask;
    private long _heard;
    private long _polled;
    private long _pinged;
    private int _me;

    public bool IsHost { get; }
    public string Code { get; private set; }
    public bool Open => _socket != null;
    public bool Stopped { get; private set; }
    public bool AnyoneThere => _others.Count > 0;
    public string Status { get; private set; }

    public event Action<int> Joined;
    public event Action<int> Left;
    public event Action<int, NetDataReader> Received;

    private RelayTransport(string relay, string code, string version)
    {
        IsHost = code == null;
        _relay = relay.Trim().TrimEnd('/');
        if (_relay.StartsWith("http")) _relay = "ws" + _relay[4..]; // https becomes wss
        _version = version;
        Code = code;
        Status = IsHost ? "Opening a room..." : $"Joining {code}...";
        _heard = _polled = Environment.TickCount64;
        _ = Run(code);
    }

    public static RelayTransport Host(string relay, string version) => new(relay, null, version);

    public static RelayTransport Join(string relay, string code, string version) => new(relay, code, version);

    // Finds the code in typed or pasted text, or null
    public static string ReadCode(string text)
    {
        var code = text?.Trim().ToUpperInvariant();
        if (code?.Length != CodeLength) return null;
        foreach (var c in code) if (c is < 'A' or > 'Z') return null;
        return code;
    }

    public void Poll()
    {
        var now = Environment.TickCount64;
        if (now - _polled > 5000) Volatile.Write(ref _heard, now); // the game was loading and sent no pings
        _polled = now;

        while (_events.TryDequeue(out var e)) Handle(e);
        if (_socket != null && now - Volatile.Read(ref _heard) > SilenceMs) _socket.Abort(); // Run reconnects
    }

    public void SendLatest(NetDataWriter data, int about, int except) => Add(data, false, about, ITransport.Everyone, except);

    public void SendSure(NetDataWriter data, int only, int except) => Add(data, true, 0, only, except);

    public void Flush()
    {
        var now = Environment.TickCount64;
        var ping = now - _pinged > PingMs;
        if (_socket == null || !_sending.IsCompleted || (_parts.Count == 0 && !ping)) return;
        _ = _sending.Exception; // Run reports it

        if (ping) _pinged = now;
        _sending = Send(_socket, _parts.Count > 0 ? Pack() : null, ping, _stop.Token);
    }

    // Fits as many waiting parts as possible into one message
    private byte[] Pack()
    {
        var stream = new MemoryStream();
        var sent = 0;
        Span<byte> head = stackalloc byte[3];
        foreach (var part in _parts)
        {
            if (sent > 0 && stream.Length + head.Length + part.Data.Length > MaxMessage) break;
            head[0] = part.For;
            BinaryPrimitives.WriteUInt16LittleEndian(head[1..], (ushort)part.Data.Length);
            stream.Write(head);
            stream.Write(part.Data);
            sent++;
        }

        _parts.RemoveRange(0, sent);
        return stream.ToArray();
    }

    public void Dispose() => End(null, TimeSpan.Zero);

    public void End(NetDataWriter goodbye, TimeSpan wait)
    {
        var socket = _socket;
        byte[] last = null;
        if (goodbye != null && socket != null && AnyoneThere)
        {
            _parts.Clear();
            Add(goodbye, true, 0, ITransport.Everyone, ITransport.Everyone);
            last = Pack();
        }

        _socket = null;
        var closing = Close(socket, last);
        if (wait > TimeSpan.Zero) closing.Wait(wait);
    }

    private async Task Close(ClientWebSocket socket, byte[] last)
    {
        try
        {
            if (socket == null) return;
            using var limit = new CancellationTokenSource(2000);
            if (last != null)
            {
                await _sending.WaitAsync(limit.Token).ConfigureAwait(false); // sockets send one message at a time
                await socket.SendAsync(last, WebSocketMessageType.Binary, true, limit.Token).ConfigureAwait(false);
            }

            await socket.CloseOutputAsync(WebSocketCloseStatus.NormalClosure, null, limit.Token).ConfigureAwait(false);
        }
        catch (Exception)
        {
            // The relay will notice a little later
        }
        finally
        {
            _stop.Cancel();
        }
    }

    private void Add(NetDataWriter data, bool sure, int about, int only, int except)
    {
        if (_socket == null || !AnyoneThere) return;
        var to = 0;
        foreach (var id in _others) if (id != except && (only == ITransport.Everyone || only == id)) to |= 1 << id;
        if (to == 0) return;
        if (data.Length > MaxMessage - 3) throw new ArgumentException($"packet of {data.Length} bytes is too big");
        if (!sure) _parts.RemoveAll(p => !p.Sure && p.About == about);
        _parts.Add(new Part((byte)to, sure, about, data.CopyData()));
    }

    private void Handle(Event e)
    {
        switch (e.Kind)
        {
            case EventKind.Open:
                _socket = e.Socket;
                _pinged = Environment.TickCount64;
                break;
            case EventKind.Text:
                var words = e.Text.Split(' ');
                if (words.Length != 2 || !int.TryParse(words[1], out var id) || id is < 0 or > ITransport.MaxPlayers) break;
                if (words[0] == "you")
                {
                    _me = id;
                    Status = IsHost ? $"Room {Code} is open" : $"In room {Code}";
                    if (!IsHost) AddPlayer(0);
                }
                else if (words[0] == "joined") AddPlayer(id);
                else if (words[0] == "left") RemovePlayer(id);
                break;
            case EventKind.Data:
                Read(e.Data);
                break;
            case EventKind.Closed:
            case EventKind.Stopped:
                _socket = null;
                _parts.Clear();
                foreach (var other in new List<int>(_others)) RemovePlayer(other);
                Stopped = e.Kind == EventKind.Stopped;
                Status = Stopped ? e.Text : $"{e.Text}. Trying again...";
                break;
        }
    }

    private void AddPlayer(int id)
    {
        if (_others.Add(id)) Joined?.Invoke(id);
    }

    private void RemovePlayer(int id)
    {
        if (_others.Remove(id)) Left?.Invoke(id);
    }

    private void Read(byte[] message)
    {
        var from = 0;
        var at = 0;
        if (IsHost)
        {
            if (message.Length == 0 || !_others.Contains(from = message[0])) return;
            at = 1;
        }

        while (at + 3 <= message.Length)
        {
            var mine = (message[at] & (1 << _me)) != 0;
            var length = BinaryPrimitives.ReadUInt16LittleEndian(message.AsSpan(at + 1));
            at += 3;
            if (at + length > message.Length) return;
            if (mine) Received?.Invoke(from, new NetDataReader(message, at, at + length));
            at += length;
        }
    }

    private static async Task Send(ClientWebSocket socket, byte[] message, bool ping, CancellationToken stop)
    {
        if (message != null) await socket.SendAsync(message, WebSocketMessageType.Binary, true, stop).ConfigureAwait(false);
        if (ping) await socket.SendAsync(Encoding.ASCII.GetBytes("ping"), WebSocketMessageType.Text, true, stop).ConfigureAwait(false);
    }

    // Everything below runs on a background thread and talks to the game through _events

    private async Task Run(string code)
    {
        await Task.Yield(); // leaves the game's thread
        var wasIn = false;
        var giveUpAt = Environment.TickCount64 + KeepTryingMs;
        var hostGoneAt = 0L;
        while (!_stop.IsCancellationRequested)
        {
            if (IsHost && !wasIn) code = NewCode();
            using var socket = new ClientWebSocket();
            string problem;
            var closed = 0;
            try
            {
                await Connect(socket, code).ConfigureAwait(false);
                if (await Receive(socket, code).ConfigureAwait(false))
                {
                    wasIn = true;
                    giveUpAt = Environment.TickCount64 + KeepTryingMs;
                    hostGoneAt = 0;
                }

                closed = (int)(socket.CloseStatus ?? 0);
                problem = closed >= 4000 ? socket.CloseStatusDescription : "Lost the connection to the relay";
            }
            catch (Exception e)
            {
                if (_stop.IsCancellationRequested) return;
                problem = Describe(e);
            }

            if (_stop.IsCancellationRequested) return;
            if (closed == Taken && !wasIn) continue; // try another code
            var hopeless = closed == WrongVersion || closed == Taken || (!wasIn && closed is NoRoom or Full);
            if (wasIn && !IsHost && closed is HostGone or NoRoom)
            {
                if (hostGoneAt == 0) hostGoneAt = Environment.TickCount64;
                problem = "Lost the host";
                hopeless |= Environment.TickCount64 - hostGoneAt > WaitForHostMs;
            }

            if (hopeless || Environment.TickCount64 > giveUpAt)
            {
                _events.Enqueue(new Event(EventKind.Stopped, problem));
                return;
            }

            _events.Enqueue(new Event(EventKind.Closed, problem));
            try
            {
                await Task.Delay(RetryMs, _stop.Token).ConfigureAwait(false);
            }
            catch (OperationCanceledException)
            {
                return;
            }
        }
    }

    private async Task Connect(ClientWebSocket socket, string code)
    {
        var address = $"{_relay}/{(IsHost ? "host" : "join")}/{code}?v={Uri.EscapeDataString(_version)}";
        if (IsHost) socket.Options.SetRequestHeader("X-Room-Secret", _secret);
        using var limit = CancellationTokenSource.CreateLinkedTokenSource(_stop.Token);
        limit.CancelAfter(ConnectMs);
        await socket.ConnectAsync(new Uri(address), limit.Token).ConfigureAwait(false);
        Volatile.Write(ref _heard, Environment.TickCount64);
    }

    private static string Describe(Exception e)
    {
        if (e is UriFormatException) return "The address in relay.txt isn't valid";
        if (e.Message.Contains("'404'")) return "The relay refused the address in relay.txt, it has to end with the KEY from wrangler.jsonc";
        return $"Can't reach the relay ({e.GetBaseException().Message.TrimEnd('.')})";
    }

    // Reads until the connection ends. Returns whether the relay let us in.
    private async Task<bool> Receive(ClientWebSocket socket, string code)
    {
        var buffer = new byte[MaxMessage + 1];
        var filled = 0;
        var letIn = false;
        while (true)
        {
            ValueWebSocketReceiveResult result;
            try
            {
                result = await socket.ReceiveAsync(buffer.AsMemory(filled), _stop.Token).ConfigureAwait(false);
            }
            catch (Exception) when (letIn)
            {
                return true; // the connection was cut
            }

            if (result.MessageType == WebSocketMessageType.Close) return letIn;
            Volatile.Write(ref _heard, Environment.TickCount64);
            filled += result.Count;
            if (!result.EndOfMessage)
            {
                if (filled < buffer.Length) continue;
                socket.Abort(); // the relay never sends this much
                return letIn;
            }

            var data = buffer.AsSpan(0, filled).ToArray();
            filled = 0;
            if (result.MessageType == WebSocketMessageType.Binary)
            {
                _events.Enqueue(new Event(EventKind.Data, Data: data));
                continue;
            }

            var text = Encoding.ASCII.GetString(data);
            if (text.StartsWith("you "))
            {
                letIn = true;
                Code = code;
                _events.Enqueue(new Event(EventKind.Open, Socket: socket));
            }

            if (text != "pong") _events.Enqueue(new Event(EventKind.Text, text));
        }
    }

    private static string NewCode()
    {
        var code = new char[CodeLength];
        for (var i = 0; i < code.Length; i++) code[i] = Letters[RandomNumberGenerator.GetInt32(Letters.Length)];
        return new string(code);
    }
}
