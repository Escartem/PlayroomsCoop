using UnityEngine.InputSystem;

namespace PlayroomsCoop;

// Keyboard input without a text field
internal static class Typing
{
    private const Key FirstKey = Key.Quote, LastKey = Key.Digit0; // any of these can be a letter on some layout
    private const int MaxName = 20;

    public static bool Pressed(Keyboard keys, Key key) => keys[key].wasPressedThisFrame;

    // Applies this frame's keys to the name
    public static string EditName(Keyboard keys, string name)
    {
        if (Pressed(keys, Key.Backspace)) return name.Length > 0 ? name[..^1] : name;
        if (keys.ctrlKey.isPressed) return Letter(keys) == 'V' ? CleanName(UnityEngine.GUIUtility.systemCopyBuffer) : name;
        if (Pressed(keys, Key.Space)) return CleanName(name + " ");
        return Symbol(keys) is var c and not '\0' ? CleanName(name + c) : name;
    }

    // Removes line breaks and formatting brackets, and shortens it
    public static string CleanName(string text)
    {
        var name = "";
        foreach (var c in text ?? "")
            if (!char.IsControl(c) && c is not ('<' or '>') && name.Length < MaxName) name += c;
        return name;
    }

    // This frame's letter, in the player's keyboard layout
    public static char Letter(Keyboard keys)
    {
        for (var key = FirstKey; key <= LastKey; key++)
        {
            if (!Pressed(keys, key)) continue;
            var name = keys[key].displayName;
            if (name?.Length == 1 && char.ToUpperInvariant(name[0]) is >= 'A' and <= 'Z' and var letter) return letter;
            if (key is >= Key.A and <= Key.Z) return (char)('A' + (key - Key.A)); // not a Latin layout
        }

        return '\0';
    }

    // Also digits and signs. Some layouts need Shift for digits.
    private static char Symbol(Keyboard keys)
    {
        var shift = keys.shiftKey.isPressed;
        for (var key = FirstKey; key <= LastKey; key++)
        {
            if (!Pressed(keys, key)) continue;
            var label = keys[key].displayName;
            var shown = label?.Length == 1 ? label[0] : '\0';
            if (key is >= Key.Digit1 and <= Key.Digit0)
            {
                var digit = (char)('0' + (key - Key.Digit1 + 1) % 10);
                if (char.IsDigit(shown)) return shift ? '\0' : digit;
                if (shift) return digit;
            }

            if (char.IsLetter(shown)) return shift ? char.ToUpperInvariant(shown) : char.ToLowerInvariant(shown);
            return shown is '-' or '_' or '.' ? shown : '\0';
        }

        for (var key = Key.Numpad0; key <= Key.Numpad9; key++)
            if (Pressed(keys, key)) return (char)('0' + (key - Key.Numpad0));
        return '\0';
    }
}
