using LiteNetLib.Utils;
using TwoPixels.BackroomCleaner;
using TwoPixels.Ball;
using TwoPixels.Room;
using UnityEngine;

namespace PlayroomsCoop;

// The pause menu's help page: resetting balls, calling machines home, restarting the day
internal sealed class HelpPage : WorldPart
{
    private enum Kind : byte { Balls, Machines, Day }

    private RoomService _rooms;

    public HelpPage(WorldSync world) : base(world) { }

    public void OnBallsReset(RoomObject room)
    {
        if (World.IsApplying || room == null) return;
        Begin(Kind.Balls).Put(room.RoomId);
        World.SendToOthers();
    }

    // Guests' machines follow the host's, so the host has to call them
    public void OnMachinesCalled()
    {
        if (World.IsApplying || World.IsHost) return;
        Begin(Kind.Machines);
        World.SendToOthers();
    }

    public void OnDayRestarted()
    {
        if (World.IsApplying || !World.IsHost) return;
        Begin(Kind.Day);
        World.SendToOthers();
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Help) return false;
        switch ((Kind)r.GetByte())
        {
            case Kind.Balls:
                var id = r.GetString();
                if (_rooms == null) _rooms = Object.FindAnyObjectByType<RoomService>();
                var room = _rooms == null ? null : _rooms.FindRoom(id);
                if (room == null) break;
                World.Apply(() => World.BallService.ResetRoomBalls(room));
                CoopNet.Instance.Say("Another player reset the balls of a room");
                break;
            case Kind.Machines when World.IsHost:
                World.Apply(() => DeviceHomecoming.ReturnAllHome(true));
                break;
            case Kind.Day when !World.IsHost:
                CoopNet.Instance.Say("The host starts the day over");
                World.Apply(GameManager.Instance.RestartDay);
                break;
        }

        return true;
    }

    private NetDataWriter Begin(Kind kind)
    {
        var w = World.Begin(WorldMessage.Help);
        w.Put((byte)kind);
        return w;
    }
}
