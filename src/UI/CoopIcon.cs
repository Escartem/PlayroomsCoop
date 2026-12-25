using System.IO;
using UnityEngine;

namespace PlayroomsCoop;

// Icon of Coop.exe and the co-op windows
internal static class CoopIcon
{
    private const string File = "Coop.png"; // built into the plugin

    private static Sprite _sprite;

    public static Sprite Sprite
    {
        get
        {
            if (_sprite == null) _sprite = Load();
            return _sprite;
        }
    }

    private static Sprite Load()
    {
        using var file = typeof(CoopIcon).Assembly.GetManifestResourceStream(File);
        using var bytes = new MemoryStream();
        file!.CopyTo(bytes);
        var texture = new Texture2D(2, 2, TextureFormat.RGBA32, false) { filterMode = FilterMode.Point, hideFlags = HideFlags.HideAndDontSave };
        if (!ImageConversion.LoadImage(texture, bytes.ToArray())) throw new InvalidDataException($"can't decode {File}");
        var sprite = Sprite.Create(texture, new Rect(0f, 0f, texture.width, texture.height), new Vector2(0.5f, 0.5f));
        sprite.hideFlags = HideFlags.HideAndDontSave;
        return sprite;
    }
}
