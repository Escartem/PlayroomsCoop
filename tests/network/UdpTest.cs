using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using System.Threading;
using LiteNetLib;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

internal static class UdpTest
{
    private const int Port = 27991;

    public static void Run()
    {
        var host = Host();
        var ann = Join("Ann", 1);
        var bob = Join("Bob", 2);
        var notices = new List<string>();
        host.Notice += notices.Add;
        Wait(1.5f, host, ann, bob);
        Check($"everyone sees the other two ({Names()})", Names() == "Ann,Ann,Bob,Bob,Host,Host");
        Check("the player's state arrives intact", BobIsIntact());

        CheckMonsters(host, ann, bob);

        var cat = Join("Cat", 4, game: "2.0");
        Wait(1f, host, ann, bob, cat);
        Check("a fourth player joins, with a warning about their game version",
            Names() == "Ann,Ann,Ann,Bob,Bob,Bob,Cat,Cat,Cat,Host,Host,Host" && notices.Any(x => x.Contains("2.0")));
        cat.Dispose();
        bob.Dispose();
        Wait(1f, host, ann);
        Check($"only the players who left are gone ({Names()})", Names() == "Ann,Host" && notices.Contains("Bob left"));

        var eve = Join("Eve", 3, password: "wrong");
        Wait(1f, host, ann, eve);
        Check($"a wrong password is refused ({Names()})", Names() == "Ann,Host");
        eve.Dispose();

        SendGarbage(host, ann);
        Check("garbage doesn't break the host, NaN is dropped", !Names().Contains("NaN") && Names().Contains("Host"));

        Kill(host);
        Wait(0.5f, ann);
        Check($"a host that vanished is gone ({Names()}), but didn't leave on purpose", !Names().Contains("Host") && !ann.HostLeft);
        host.Dispose();

        host = Host();
        Wait(7f, host, ann);
        Check($"a guest reconnects by itself ({Names()})", Names() == "Ann,Host");
        host.End(TimeSpan.FromSeconds(0.5));
        Wait(0.5f, ann);
        Check($"guests are told when the host leaves ({Names()})", ann.HostLeft && Names() == "");
        ann.Dispose();
    }

    private static Session Host() => new(UdpTransport.Host(Port, $"{Session.Version}:pw", localOnly: true), Player("Host", 0), "1.0");

    private static Session Join(string name, float x, string password = "pw", string game = "1.0") =>
        new(UdpTransport.Join("127.0.0.1", Port, $"{Session.Version}:{password}"), Player(name, x), game);

    private static void CheckMonsters(Session host, Session ann, Session bob)
    {
        int atHost = 0, atBob = 0, atAnn = 0;
        ann.OwnMonsters = w =>
        {
            w.Put(77);
            return true;
        };
        bob.OwnMonsters = _ => false;
        host.OthersMonsters = (_, r) => atHost += r.GetInt() == 77 ? 1 : 0;
        bob.OthersMonsters = (_, r) => atBob += r.GetInt() == 77 ? 1 : 0;
        ann.OthersMonsters = (_, _) => atAnn++;
        Wait(1f, host, ann, bob);
        Check($"a player's monsters reach the others and not themselves ({atHost}, {atBob}, {atAnn})", atHost > 10 && atBob > 10 && atAnn == 0);

        bob.OthersMonsters = (_, r) =>
        {
            r.GetLong();
            r.GetLong();
        };
        Wait(0.5f, host, ann, bob);
        Check("reading past the end of a packet doesn't end the session", bob.Transport.AnyoneThere && Names() == "Ann,Ann,Bob,Bob,Host,Host");
        ann.OwnMonsters = null;
    }

    private static void SendGarbage(Session host, Session ann)
    {
        var client = new NetManager(new EventBasedNetListener());
        client.Start();
        var peer = client.Connect("127.0.0.1", Port, $"{Session.Version}:pw");
        void Poll(int times)
        {
            for (var i = 0; i < times; i++)
            {
                client.PollEvents();
                host.Tick(null);
                ann.Tick(null);
                Thread.Sleep(5);
            }
        }

        Poll(60);
        foreach (var packet in Garbage()) peer.Send(packet, DeliveryMethod.ReliableOrdered);
        Poll(100);
        client.Stop();
    }

    // Without saying goodbye
    private static void Kill(Session session)
    {
        var field = typeof(UdpTransport).GetField("_net", BindingFlags.NonPublic | BindingFlags.Instance);
        ((NetManager)field!.GetValue(session.Transport))!.Stop();
    }
}
