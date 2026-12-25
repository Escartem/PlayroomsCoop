using System.Collections.Generic;
using System.IO;

namespace PlayroomsCoop;

// Contents of textures.bin: a count, then width, height and pixels for each part in model.bin
internal static class TexturePack
{
    private const uint MaxSize = 16384; // Unity's limit

    // RGBA, bottom row first
    public readonly record struct Picture(int Width, int Height, byte[] Pixels);

    public static List<Picture> Load(string path)
    {
        using var r = PackedFile.Open(path, "PCT2");
        var pictures = new List<Picture>();
        for (var left = r.ReadUInt32(); left > 0; left--)
        {
            var (width, height) = (r.ReadUInt32(), r.ReadUInt32());
            if (width is 0 or > MaxSize || height is 0 or > MaxSize) throw new InvalidDataException($"{path} is damaged");
            var pixels = r.ReadBytes((int)(width * height * 4));
            if (pixels.Length < width * height * 4) throw new InvalidDataException($"{path} is cut off");
            pictures.Add(new Picture((int)width, (int)height, pixels));
        }

        return pictures;
    }
}
