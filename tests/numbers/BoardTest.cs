using System;
using System.Collections.Generic;
using System.Linq;
using static PlayroomsCoop.Program;

namespace PlayroomsCoop;

// Drawing boards as plain pixels
internal static class BoardTest
{
    private const int Width = 1024, Height = 512;
    private const uint White = 0xFFFFFFFF, Red = 0xFF0000FF, Blue = 0xFFFF0000;

    public static void Run()
    {
        FindsTheRectangle();
        DrawingAtTheSameTime();
        ArrivingLater();
        BadData();
    }

    private static void FindsTheRectangle()
    {
        var before = Blank();
        Check("an unchanged board sends nothing", BoardChange.Find(Blank(), before, Width) == null);
        var now = Blank();
        now[3 * Width + 7] = Red;
        now[9 * Width + 2] = Red;
        Check("the rectangle is as small as possible", BoardChange.Find(now, before, Width) == new BoardChange(2, 3, 6, 7));
        now = Blank();
        now[^1] = Red;
        now[0] = Red;
        Check("it can also be the whole board", BoardChange.Find(now, before, Width) == new BoardChange(0, 0, Width, Height));
    }

    // Two players draw over each other, with delay
    private static void DrawingAtTheSameTime()
    {
        var random = new Random(4);
        var (mine, yours) = (new Player(), new Player());
        var largest = 0;
        for (var round = 0; round < 60; round++)
        {
            Stroke(mine.Pixels, random, Red, 0);
            Stroke(yours.Pixels, random, Blue, 1);
            var (fromMe, fromYou) = (mine.Send(), yours.Send());
            foreach (var (_, packed) in fromMe.Concat(fromYou)) largest = Math.Max(largest, packed.Length);
            mine.Receive(fromYou);
            yours.Receive(fromMe);
        }

        Check("two players drawing at the same time end up with the same board", mine.Pixels.SequenceEqual(yours.Pixels));
        Check("and nothing is sent back and forth afterwards", mine.Send().Count == 0 && yours.Send().Count == 0);
        Check($"a stroke is small ({largest} bytes at most)", largest < 24 * 1024);

        Array.Fill(mine.Pixels, White);
        yours.Receive(mine.Send());
        Check("wiping reaches the other player", yours.Pixels.All(x => x == White));
        mine.Pixels[5] = 0;
        yours.Receive(mine.Send());
        Check("so does a clear pixel, though it looks the same as an unchanged one", yours.Pixels[5] == 0x00FFFFFF);
    }

    private static void ArrivingLater()
    {
        var (random, drawer, guest) = (new Random(8), new Player(), new Player());
        for (var i = 0; i < 400; i++) Stroke(drawer.Pixels, random, (uint)random.Next() | 0xFF000000, i % 2);
        drawer.Receive(guest.Send());
        var all = drawer.Send();
        guest.Receive(all);
        Check($"a full board arrives in pieces the relay takes ({all.Count} pieces, {all.Sum(x => x.Packed.Length) / 1024} KB)",
            guest.Pixels.SequenceEqual(drawer.Pixels) && all.All(x => x.Packed.Length <= 24 * 1024));
    }

    private static void BadData()
    {
        Check("a rectangle outside the board is refused", !new BoardChange(1000, 0, 25, 1).FitsIn(Width, Height) && new BoardChange(1000, 0, 24, 1).FitsIn(Width, Height));
        var change = new BoardChange(0, 0, 4, 4);
        var packed = new BoardChange(0, 0, 2, 2).Pack(Blank(), new uint[Width * Height], Width);
        Check("so are too few pixels", change.Unpack(packed) == null);
    }

    private static uint[] Blank() => Enumerable.Repeat(White, Width * Height).ToArray();

    // Everyone has their own rows, so nobody draws on the same pixel
    private static void Stroke(uint[] pixels, Random random, uint color, int row)
    {
        var (x, y) = (random.Next(Width - 60), random.Next(Height / 2 - 60));
        for (var i = 0; i < 60; i++)
            for (var thick = 0; thick < 8; thick++) pixels[((y + i) * 2 + row) * Width + Math.Min(Width - 1, x + i + thick)] = color;
    }

    // Sends like Boards does
    private sealed class Player
    {
        public readonly uint[] Pixels = Blank();
        private readonly uint[] _known = Blank();

        public List<(BoardChange Where, byte[] Packed)> Send()
        {
            var pieces = new List<(BoardChange, byte[])>();
            if (BoardChange.Find(Pixels, _known, Width) is { } change) Add(change);
            Pixels.CopyTo(_known, 0);
            return pieces;

            void Add(BoardChange part)
            {
                var packed = part.Pack(Pixels, _known, Width);
                if (packed.Length > 24 * 1024 && part.Height > 1)
                {
                    Add(part.Halves().First);
                    Add(part.Halves().Second);
                }
                else pieces.Add((part, packed));
            }
        }

        public void Receive(List<(BoardChange Where, byte[] Packed)> pieces)
        {
            foreach (var (where, packed) in pieces)
            {
                var colors = where.Unpack(packed);
                where.Paint(colors, Pixels, Width);
                where.Paint(colors, _known, Width);
            }
        }
    }
}
