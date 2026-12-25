using System;
using LiteNetLib.Utils;
using UnityEngine;

namespace PlayroomsCoop;

[Flags]
internal enum PlayerFlags : byte
{
    None = 0,
    Crouching = 1,
    FlashlightOn = 2,
    UsingTool = 4,
    Airborne = 8,
    BetterShovel = 16,
    Hiding = 32,
}

// What the others need to draw a player
internal struct PlayerState
{
    private const int MaxText = 48;

    public float Time; // on the sender's clock
    public string Name;
    public string Model; // see PlayerModel
    public Vector3 Feet;
    public float Yaw;
    public float Pitch;
    public float Eyes; // camera height above the feet
    public PlayerFlags Flags;
    public string Tool;
    public string RightItem; // see Carryables
    public string LeftItem;

    public readonly bool Has(PlayerFlags flag) => (Flags & flag) != 0;

    public void Write(NetDataWriter w)
    {
        w.Put(Time);
        w.Put(Name ?? "", MaxText);
        w.Put(Model ?? "", MaxText);
        w.Put(Feet.x); w.Put(Feet.y); w.Put(Feet.z);
        w.Put(Yaw); w.Put(Pitch); w.Put(Eyes);
        w.Put((byte)Flags);
        w.Put(Tool ?? "", MaxText);
        w.Put(RightItem ?? "", MaxText);
        w.Put(LeftItem ?? "", MaxText);
    }

    // Returns false for incomplete packets and numbers that aren't finite
    public static bool TryRead(NetDataReader r, out PlayerState s)
    {
        s = default;
        try
        {
            s.Time = r.GetFloat();
            s.Name = r.GetString(MaxText);
            s.Model = r.GetString(MaxText);
            s.Feet = new Vector3(r.GetFloat(), r.GetFloat(), r.GetFloat());
            s.Yaw = r.GetFloat();
            s.Pitch = r.GetFloat();
            s.Eyes = r.GetFloat();
            s.Flags = (PlayerFlags)r.GetByte();
            s.Tool = r.GetString(MaxText);
            s.RightItem = r.GetString(MaxText);
            s.LeftItem = r.GetString(MaxText);
        }
        catch (Exception)
        {
            return false;
        }

        if (r.AvailableBytes < 0) return false; // read past the end
        return float.IsFinite(s.Time) && float.IsFinite(s.Feet.x) && float.IsFinite(s.Feet.y) && float.IsFinite(s.Feet.z)
               && float.IsFinite(s.Yaw) && float.IsFinite(s.Pitch) && float.IsFinite(s.Eyes);
    }
}
