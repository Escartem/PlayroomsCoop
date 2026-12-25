using System;
using System.IO;
using System.IO.Compression;
using System.Runtime.InteropServices;

namespace PlayroomsCoop;

// The changed pixels in a rectangle of a board, so two players don't paint over each other
internal readonly record struct BoardChange(int X, int Y, int Width, int Height)
{
    private const uint Unchanged = 0, Clear = 0x00FFFFFF; // clear pixels can't be 0, that means unchanged

    // Null if nothing changed
    public static BoardChange? Find(ReadOnlySpan<uint> now, ReadOnlySpan<uint> before, int width)
    {
        int left = width, right = -1, top = -1, bottom = -1;
        for (var y = 0; y < now.Length / width; y++)
        {
            var row = now.Slice(y * width, width);
            var old = before.Slice(y * width, width);
            if (row.SequenceEqual(old)) continue;
            if (top < 0) top = y;
            bottom = y;
            for (var x = 0; x < left; x++) if (row[x] != old[x]) left = x;
            for (var x = width - 1; x > right; x--) if (row[x] != old[x]) right = x;
        }

        return top < 0 ? null : new BoardChange(left, top, right - left + 1, bottom - top + 1);
    }

    public (BoardChange First, BoardChange Second) Halves()
    {
        var half = Height / 2;
        return (this with { Height = half }, this with { Y = Y + half, Height = Height - half });
    }

    public bool FitsIn(int width, int height) => Width > 0 && Height > 0 && X >= 0 && Y >= 0 && X + Width <= width && Y + Height <= height;

    public byte[] Pack(ReadOnlySpan<uint> now, ReadOnlySpan<uint> before, int width)
    {
        var changed = new uint[Width * Height];
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
            {
                var at = (Y + y) * width + X + x;
                if (now[at] != before[at]) changed[y * Width + x] = now[at] == Unchanged ? Clear : now[at];
            }
        }

        using var packed = new MemoryStream();
        using (var zip = new DeflateStream(packed, CompressionLevel.Fastest, true)) zip.Write(MemoryMarshal.AsBytes<uint>(changed));
        return packed.ToArray();
    }

    // 0 where nothing changed. Null if there aren't enough pixels.
    public uint[] Unpack(byte[] packed)
    {
        var changed = new uint[Width * Height];
        var left = MemoryMarshal.AsBytes(changed.AsSpan());
        using var zip = new DeflateStream(new MemoryStream(packed), CompressionMode.Decompress);
        while (left.Length > 0)
        {
            var count = zip.Read(left);
            if (count == 0) return null;
            left = left[count..];
        }

        return changed;
    }

    public void Paint(ReadOnlySpan<uint> changed, Span<uint> onto, int width)
    {
        for (var y = 0; y < Height; y++)
        {
            for (var x = 0; x < Width; x++)
                if (changed[y * Width + x] is var color && color != Unchanged) onto[(Y + y) * width + X + x] = color;
        }
    }
}
