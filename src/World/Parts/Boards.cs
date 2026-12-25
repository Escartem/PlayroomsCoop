using System;
using System.Collections.Generic;
using Il2CppInterop.Runtime;
using LiteNetLib.Utils;
using TwoPixels.Whiteboard;
using UnityEngine;

namespace PlayroomsCoop;

// The drawing boards. They're compared four times a second, which also catches wiping and undo.
internal sealed class Boards : WorldPart
{
    private const float Interval = 0.25f;
    private const int MaxPiece = 24 * 1024; // the relay's limit is 32 KB

    private readonly Dictionary<string, Board> _boards = new();
    private float _next;
    private bool _isStale; // after loading

    private sealed class Board
    {
        public Whiteboard Game;
        public uint[] Known; // what the others see
        public uint[] Blank; // guests start with this one
    }

    public Boards(WorldSync world) : base(world) { }

    public override void Open()
    {
        _boards.Clear();
        _isStale = false;
        foreach (var board in UnityEngine.Object.FindObjectsByType<Whiteboard>(FindObjectsInactive.Include))
            if (!string.IsNullOrEmpty(board.BoardId)) _boards[board.BoardId] = new Board { Game = board };
        foreach (var board in _boards.Values) IsUsable(board);
    }

    public override void Close() => _boards.Clear();

    public override void Restoring() => _isStale = true;

    public override void Restored()
    {
        Refresh();
        if (World.IsHost) SendAll(ITransport.Everyone);
    }

    public override void Welcome(int guest)
    {
        Refresh();
        SendAll(guest);
    }

    public override void Send(float now)
    {
        if (now < _next) return;
        _next = now + Interval;
        if (!World.HasCompany) _isStale = true;
        Refresh();
        foreach (var (id, board) in _boards)
        {
            if (!IsUsable(board)) continue;
            Send(id, board, board.Known, ITransport.Everyone);
            Pixels(board.Game).CopyTo(board.Known);
        }
    }

    public override bool Read(WorldMessage message, int from, NetDataReader r)
    {
        if (message != WorldMessage.Board) return false;
        var id = r.GetString();
        var change = new BoardChange(r.GetUShort(), r.GetUShort(), r.GetUShort(), r.GetUShort());
        var packed = r.GetBytesWithLength();
        Refresh();
        if (!_boards.TryGetValue(id, out var board) || !IsUsable(board)) return true;

        var game = board.Game;
        var width = game.textureWidth;
        if (!change.FitsIn(width, board.Known.Length / width) || change.Unpack(packed) is not { } colors) return true;
        change.Paint(colors, Pixels(game), width);
        change.Paint(colors, board.Known, width);
        var snapshot = Snapshot(game); // unfinished lines and shapes are drawn on top of this
        if (snapshot.Length == board.Known.Length) change.Paint(colors, snapshot, width);
        Show(game);
        return true;
    }

    // After loading, the boards come from the save, so there's nothing to send
    private void Refresh()
    {
        if (!_isStale) return;
        _isStale = false;
        foreach (var board in _boards.Values)
            if (IsUsable(board)) Pixels(board.Game).CopyTo(board.Known);
    }

    private void SendAll(int only)
    {
        foreach (var (id, board) in _boards)
            if (IsUsable(board)) Send(id, board, board.Blank, only);
    }

    private void Send(string id, Board board, uint[] before, int only)
    {
        var width = board.Game.textureWidth;
        if (BoardChange.Find(Pixels(board.Game), before, width) is { } change) Send(id, board, before, change, only);
    }

    private void Send(string id, Board board, uint[] before, BoardChange change, int only)
    {
        var packed = change.Pack(Pixels(board.Game), before, board.Game.textureWidth);
        if (packed.Length > MaxPiece && change.Height > 1)
        {
            var (first, second) = change.Halves();
            Send(id, board, before, first, only);
            Send(id, board, before, second, only);
            return;
        }

        var w = World.Begin(WorldMessage.Board);
        w.Put(World.Era);
        w.Put(id);
        w.Put((ushort)change.X);
        w.Put((ushort)change.Y);
        w.Put((ushort)change.Width);
        w.Put((ushort)change.Height);
        w.PutBytesWithLength(packed);
        if (only == ITransport.Everyone) World.SendToOthers();
        else World.SendTo(only);
    }

    private bool IsUsable(Board board)
    {
        if (board.Game == null || board.Game._workTexture == null) return false;
        var pixels = Pixels(board.Game);
        if (pixels.Length == 0) return false;
        if (board.Known?.Length == pixels.Length) return true;
        board.Known = pixels.ToArray();
        board.Blank = World.IsHost ? ReadBlank(board.Game) : null;
        return true;
    }

    // The game can only show a blank board, so the drawing is put back afterwards
    private static uint[] ReadBlank(Whiteboard board)
    {
        var drawing = Pixels(board).ToArray();
        board.ResetToBase();
        var blank = Pixels(board).ToArray();
        drawing.CopyTo(Pixels(board));
        board._textureDirty = true;
        board.FlushTexture();
        return blank;
    }

    // Also makes the host's game save it
    private static void Show(Whiteboard board)
    {
        board._textureDirty = true;
        board._paintedSinceLoad = true;
        board._cachedPng = null;
        board.FlushTexture();
    }

    // Separate, so it only runs once there is a board
    private static class Offsets
    {
        public static readonly int Pixels = Of("_pixels"), Snapshot = Of("_snapshot");

        private static int Of(string field) =>
            (int)IL2CPP.il2cpp_field_get_offset(IL2CPP.GetIl2CppField(Il2CppClassPointerStore<Whiteboard>.NativeClassPtr, field));
    }

    private static Span<uint> Pixels(Whiteboard board) => ReadArray(board, Offsets.Pixels);

    private static Span<uint> Snapshot(Whiteboard board) => ReadArray(board, Offsets.Snapshot);

    // The texture's memory. It can move after an update, so always ask again.
    // A NativeArray starts with its address and length.
    private static unsafe Span<uint> ReadArray(Whiteboard board, int offset)
    {
        var array = (byte*)board.Pointer + offset;
        var address = *(uint**)array;
        return address == null ? default : new Span<uint>(address, *(int*)(array + sizeof(void*)));
    }
}
