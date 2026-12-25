using System;
using System.Collections.Generic;
using System.IO;
using System.IO.Compression;
using System.Text;

namespace PlayroomsCoop;

// What a guest needs to open the host's world, or to go back to its last save
internal sealed class WorldParcel
{
    // The host's own things, like held balls. Guests start without them.
    private static readonly string[] Personal =
    {
        "BallService_Save", "BallService_Save_Colors", "BallService_Save_Tank", "BallService_Save_TankColors",
        "Flashlight_Save", "Flashlight_Recharge_Save",
    };

    // True for the current world, false for the last save
    public bool Now;
    public int Era;
    public string EventId = "";
    public int Mode;
    public byte[] Save = Array.Empty<byte>();
    public byte[] Profile = Array.Empty<byte>();
    public Dictionary<string, int> Home = new();

    // What the game has to show once it's loaded
    public Dictionary<NumberKey, int> Numbers = new();

    public byte[] Pack()
    {
        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.Fastest, true))
        using (var w = new BinaryWriter(zip))
        {
            w.Write(Now);
            w.Write(Era);
            w.Write(EventId);
            w.Write(Mode);
            WriteBytes(w, Without(Save, Personal));
            WriteBytes(w, Profile);
            w.Write(Home.Count);
            foreach (var (key, value) in Home)
            {
                w.Write(key);
                w.Write(value);
            }

            w.Write(Numbers.Count);
            foreach (var (key, value) in Numbers)
            {
                w.Write((byte)key.Kind);
                w.Write(key.Name);
                w.Write(value);
            }
        }

        return packed.ToArray();
    }

    public static WorldParcel Unpack(byte[] packed)
    {
        using var r = new BinaryReader(new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress));
        var parcel = new WorldParcel { Now = r.ReadBoolean(), Era = r.ReadInt32(), EventId = r.ReadString(), Mode = r.ReadInt32() };
        parcel.Save = ReadBytes(r);
        parcel.Profile = ReadBytes(r);
        for (var left = r.ReadInt32(); left > 0; left--) parcel.Home[r.ReadString()] = r.ReadInt32();
        for (var left = r.ReadInt32(); left > 0; left--)
            parcel.Numbers[new NumberKey((NumberKind)r.ReadByte(), r.ReadString())] = r.ReadInt32();
        return parcel;
    }

    // Removes top-level entries from an EasySave file. It isn't valid JSON, keys can be bare numbers.
    // An entry starts after one tab and ends at a brace after one tab, or at the second one for objects.
    internal static byte[] Without(byte[] save, IReadOnlyList<string> keys)
    {
        var text = Encoding.UTF8.GetString(save);
        foreach (var key in keys)
        {
            var start = text.IndexOf($"\n\t\"{key}\" : {{", StringComparison.Ordinal);
            if (start < 0) continue;
            var end = text.IndexOf("\n\t}", start, StringComparison.Ordinal);
            if (end < 0) continue;
            end += 3;
            if (string.CompareOrdinal(text, end, "\r\n\t}", 0, 4) == 0) end += 4;
            if (end < text.Length && text[end] == ',') end++;
            else start = text.LastIndexOf(',', start); // last entry, so remove the comma before it
            if (text[end - 1] == ',' && text[start - 1] == '\r') start--;
            if (start < 0) continue;
            text = text.Remove(start, end - start);
        }

        return Encoding.UTF8.GetBytes(text);
    }

    private static void WriteBytes(BinaryWriter w, byte[] bytes)
    {
        w.Write(bytes.Length);
        w.Write(bytes);
    }

    private static byte[] ReadBytes(BinaryReader r)
    {
        var length = r.ReadInt32();
        var bytes = r.ReadBytes(length);
        return bytes.Length == length ? bytes : throw new EndOfStreamException("the world arrived incomplete");
    }
}
