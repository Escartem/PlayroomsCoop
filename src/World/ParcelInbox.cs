using System.IO;

namespace PlayroomsCoop;

// Puts a parcel back together. Pieces arrive in order.
internal sealed class ParcelInbox
{
    public const int PieceSize = 16 * 1024;
    private const int MaxSize = 64 * 1024 * 1024;

    private byte[] _data;
    private int _have;

    public float Progress => _data == null ? 0f : (float)_have / _data.Length;

    // Returns the parcel with the last piece, null before
    public byte[] Add(int total, int offset, byte[] piece)
    {
        if (total is <= 0 or > MaxSize) throw new InvalidDataException($"a world of {total} bytes");
        if (offset == 0) (_data, _have) = (new byte[total], 0);
        if (_data == null || _data.Length != total || offset != _have || offset + piece.Length > total)
            throw new InvalidDataException("the world arrived in the wrong order");
        piece.CopyTo(_data, offset);
        _have += piece.Length;
        if (_have < total) return null;
        var whole = _data;
        (_data, _have) = (null, 0);
        return whole;
    }
}
