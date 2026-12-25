using System;
using System.Collections.Generic;
using System.Diagnostics;
using System.Linq;
using System.Threading;
using LiteNetLib.Utils;
using PlayroomsCoop;

// Sends two worlds to a guest that is busy loading for six seconds, with other packets in between.
// Usage: "udp", or "relay" and the relay's address with the key.

const int port = 27995, laterPackets = 200;
const byte parcel = 1, later = 2, state = 3;
const long loadsFrom = 1500, loadsUntil = 7500, endsAt = 14000;

ITransport host, guest;
switch (args.FirstOrDefault())
{
    case "udp":
        host = UdpTransport.Host(port, "test", true);
        guest = UdpTransport.Join("127.0.0.1", port, "test");
        break;
    case "relay" when args.Length == 2:
        var room = RelayTransport.Host(args[1], "test");
        host = room;
        WaitUntil(() => room.Open, room);
        guest = RelayTransport.Join(args[1], room.Code, "test");
        break;
    default:
        Console.WriteLine("Usage: udp | relay <address>");
        return 2;
}

var world = new byte[501 * 1024];
new Random(1).NextBytes(world);
var inbox = new ParcelInbox();
var worlds = new List<byte[]>();
var order = new List<int>();
int states = 0, disconnects = 0;
var joined = false;
host.Joined += _ => joined = true;
host.Left += _ => disconnects++;
guest.Left += _ => disconnects++;
guest.Received += (_, r) =>
{
    switch (r.GetByte())
    {
        case parcel:
            if (inbox.Add(r.GetInt(), r.GetInt(), r.GetBytesWithLength()) is { } whole) worlds.Add(whole);
            break;
        case later:
            order.Add(r.GetInt());
            break;
        case state:
            states++;
            break;
    }
};
WaitUntil(() => joined, host, guest);

var writer = new NetDataWriter();
var clock = Stopwatch.StartNew();
SendWorld();
SendWorld();
long arrivedAt = 0, nextSend = 0;
var sent = 0;
while (clock.ElapsedMilliseconds < endsAt)
{
    var now = clock.ElapsedMilliseconds;
    var isLoading = now is > loadsFrom and < loadsUntil;
    host.Poll();
    if (!isLoading) guest.Poll();
    if (now >= nextSend)
    {
        nextSend += 50;
        Begin(state);
        host.SendLatest(writer, 0);
        if (sent < laterPackets)
        {
            Begin(later).Put(sent++);
            host.SendSure(writer, 1);
        }

        host.Flush();
        if (!isLoading) guest.Flush();
    }

    if (worlds.Count == 2 && arrivedAt == 0) arrivedAt = now;
    Thread.Sleep(5);
}

var passed = joined && worlds.Count == 2 && worlds.All(x => x.AsSpan().SequenceEqual(world))
    && order.SequenceEqual(Enumerable.Range(0, laterPackets)) && disconnects == 0;
Console.WriteLine($"{(passed ? "PASS" : "FAIL")} {args[0]}: {worlds.Count}/2 worlds of {world.Length / 1024} KB after {arrivedAt} ms, " +
                  $"{order.Count}/{laterPackets} later packets, {states} states, {disconnects} disconnects");
host.Dispose();
guest.Dispose();
return passed ? 0 : 1;

NetDataWriter Begin(byte type)
{
    writer.Reset();
    writer.Put(type);
    return writer;
}

void SendWorld()
{
    for (var from = 0; from < world.Length; from += ParcelInbox.PieceSize)
    {
        Begin(parcel);
        writer.Put(world.Length);
        writer.Put(from);
        writer.PutBytesWithLength(world, from, (ushort)Math.Min(ParcelInbox.PieceSize, world.Length - from));
        host.SendSure(writer, 1);
    }
}

static void WaitUntil(Func<bool> done, params ITransport[] transports)
{
    var waited = Stopwatch.StartNew();
    while (!done() && waited.ElapsedMilliseconds < 10000)
    {
        foreach (var transport in transports)
        {
            transport.Poll();
            transport.Flush();
        }

        Thread.Sleep(15);
    }
}
