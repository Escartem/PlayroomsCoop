using System.IO;
using System.IO.Compression;
using System.Text;

namespace PlayroomsCoop;

// Opens model.bin and textures.bin: a 4 letter format name, then zlib data
internal static class PackedFile
{
    public static BinaryReader Open(string path, string format)
    {
        var data = File.ReadAllBytes(path);
        if (data.Length < 4 || Encoding.ASCII.GetString(data, 0, 4) != format) throw new InvalidDataException($"{path} is not a {format} file");
        var unpacked = new ZLibStream(new MemoryStream(data, 4, data.Length - 4), CompressionMode.Decompress);
        return new BinaryReader(new BufferedStream(unpacked, 1 << 16)); // most reads are only a few bytes
    }
}
