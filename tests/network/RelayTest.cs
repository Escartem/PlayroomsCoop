using System;
using System.Linq;
using System.Net.WebSockets;
using System.Reflection;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

internal static class RelayTest
{
    private const float Patience = 8f;

    public static void Run(string relay)
    {
        Session Join(string code, string name, float x, string version = Session.Version) =>
            new(RelayTransport.Join(relay, code, version), Player(name, x), "1.0");

        var host = new Session(RelayTransport.Host(relay, Session.Version), Player("Host", 0), "1.0");
        Check("a room opens", Until(Patience, () => Transport(host).Open, host));
        var code = Transport(host).Code;
        Check($"the code is six clear letters ({code})", code.Length == 6 && code.All(x => x is >= 'A' and <= 'Z' && !"ILO".Contains(x)));

        var eve = Join("ZZZZZZ", "Eve", 9);
        Until(Patience, () => Transport(eve).Stopped, host, eve);
        Check($"a wrong code: {eve.Transport.Status}", Transport(eve).Stopped && eve.Transport.Status == "No room with that code");
        eve.Dispose();

        eve = Join(code, "Eve", 9, "PlayroomsCoop-1");
        Until(Patience, () => Transport(eve).Stopped, host, eve);
        Check($"another mod version: {eve.Transport.Status}", Transport(eve).Stopped && eve.Transport.Status.Contains("different version"));
        eve.Dispose();

        var ann = Join(code, "Ann", 1);
        var bob = Join(code, "Bob", 2);
        Check("everyone sees the other two", Until(Patience, () => Names() == "Ann,Ann,Bob,Bob,Host,Host", host, ann, bob));
        Check("the player's state arrives intact", BobIsIntact());
        Wait(3f, host, ann, bob);
        Check("they're still there after a while", Names() == "Ann,Ann,Bob,Bob,Host,Host");

        var cat = Join(code, "Cat", 3);
        Until(Patience, () => Names().Contains("Cat,Cat,Cat"), host, ann, bob, cat);
        var dan = Join(code, "Dan", 4);
        Until(Patience, () => Transport(dan).Stopped, host, ann, bob, cat, dan);
        Check($"a fifth player: {dan.Transport.Status}", dan.Transport.Status == "The room is full");
        dan.Dispose();
        cat.Dispose();
        Until(5, () => !Names().Contains("Cat"), host, ann, bob);
        bob.Dispose();
        Check("only the players who left are gone", Until(5, () => Names() == "Ann,Host", host, ann));

        SendGarbage($"{relay.Replace("http", "ws")}/join/{code}?v={Session.Version}", host, ann);
        Check("garbage breaks nothing, NaN is dropped",
            Transport(host).Open && Transport(ann).Open && !Names().Contains("NaN") && Names().Contains("Ann") && Names().Contains("Host"));
        Wait(4f, host, ann);

        Cut(host);
        Wait(0.5f, host, ann);
        var isBack = Until(20, () => Transport(host).Open && Transport(ann).Open && Names() == "Ann,Host", host, ann);
        Check("a lost connection comes back with the same code", isBack && Transport(host).Code == code);

        host.End(TimeSpan.FromSeconds(0.5));
        Check("guests are told at once when the host leaves", Until(2, () => ann.HostLeft && Names() == "", ann));
        ann.Dispose();
        Wait(1f);
    }

    private static RelayTransport Transport(Session session) => (RelayTransport)session.Transport;

    // Joins without the mod. Half of the packets have a valid header.
    private static void SendGarbage(string address, params Session[] sessions)
    {
        using var socket = new ClientWebSocket();
        socket.ConnectAsync(new Uri(address), default).Wait();
        Wait(0.3f, sessions);
        var random = new Random(2);
        foreach (var packet in Garbage())
        {
            var message = packet;
            if (random.Next(2) == 0)
            {
                message = new byte[packet.Length + 3];
                message[0] = 1;
                message[1] = (byte)packet.Length;
                packet.CopyTo(message, 3);
            }

            socket.SendAsync(message, WebSocketMessageType.Binary, true, default).Wait();
        }

        Wait(1f, sessions);
    }

    // Without saying goodbye
    private static void Cut(Session session)
    {
        var field = typeof(RelayTransport).GetField("_socket", BindingFlags.NonPublic | BindingFlags.Instance);
        ((ClientWebSocket)field!.GetValue(session.Transport))!.Abort();
    }
}
