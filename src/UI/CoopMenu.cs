using System;
using Il2CppInterop.Runtime.Attributes;
using TwoPixels.Player;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PlayroomsCoop;

// The co-op panel, opened with F8.
// It's keyboard only, OnGUI gets no clicks with the new input system. Enter and Escape are taken by the game.
public class CoopMenu : MonoBehaviour
{
    private const Key FirstKey = Key.Quote, LastKey = Key.Digit0; // any of these can be a letter on some layout
    private const float HintTime = 15f;
    private const int MaxName = 20;
    private const string Title = "<b>CO-OP</b>";

    private string _typed = "";
    private string _name; // while typing a new one
    private bool _open;
    private bool _failed;
    private PlayerInput _silenced;
    private GUIStyle _style;
    private GUIContent _content;
    private string _shown;

    public CoopMenu(IntPtr pointer) : base(pointer) { }

    private void Start() => useGUILayout = false;

    private void Update()
    {
        if (_failed) return;
        try
        {
            var keys = Keyboard.current;
            if (keys == null || CoopNet.Instance == null) return;
            if (Pressed(keys, Key.F8)) SetOpen(!_open);
            else if (_open) ReadKeys(keys, CoopNet.Instance);
        }
        catch (Exception e)
        {
            _failed = true;
            SetOpen(false);
            Plugin.Logger.LogError($"[menu] stopped: {e}");
        }
    }

    private void OnGUI()
    {
        var net = CoopNet.Instance;
        if (_failed || net == null) return;
        var text = _open ? Panel(net) : net.Notice ?? (Time.unscaledTime < HintTime ? "Co-op: press F8" : null);
        if (text == null) return;
        try
        {
            Draw(text);
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogError($"[menu] can't draw: {e}");
        }
    }

    private void OnDestroy() => SetOpen(false);

    [HideFromIl2Cpp]
    private void ReadKeys(Keyboard keys, CoopNet net)
    {
        if (Pressed(keys, Key.F7) || _name != null)
        {
            ReadName(keys);
            return;
        }

        if (Pressed(keys, Key.F6)) Plugin.Settings.Model = PlayerModel.After(Plugin.Settings.Model);
        else if (Pressed(keys, Key.F9) && net.Active) net.Leave();
        else if (Pressed(keys, Key.F9) && CoopNet.Relay != null) net.HostRoom();
        else if (Pressed(keys, Key.F10) && !net.Active) net.TryAlone();
        else if (Pressed(keys, Key.F11) && !net.Active && WorldCopy.InWorld && !WorldCopy.IsCopy) TryCopy();
        else if (Pressed(keys, Key.Backspace) && _typed.Length > 0) _typed = _typed[..^1];

        var letter = Letter(keys);
        if (letter == '\0') return;
        if (keys.ctrlKey.isPressed)
        {
            if (letter == 'C' && net.RoomCode != null) GUIUtility.systemCopyBuffer = net.RoomCode;
            if (letter == 'V' && !net.Active) _typed = RelayTransport.ReadCode(GUIUtility.systemCopyBuffer) ?? _typed;
        }
        else if (!net.Active) _typed += letter;

        if (_typed.Length < RelayTransport.CodeLength || CoopNet.Relay == null) return;
        net.JoinRoom(_typed[..RelayTransport.CodeLength]);
        _typed = "";
    }

    // F7 starts typing a name, and F7 again saves it
    [HideFromIl2Cpp]
    private void ReadName(Keyboard keys)
    {
        if (Pressed(keys, Key.F7))
        {
            var name = _name?.Trim();
            if (name?.Length > 0) Plugin.Settings.PlayerName = name;
            _name = _name == null ? "" : null;
            return;
        }

        if (Pressed(keys, Key.Backspace) && _name.Length > 0) _name = _name[..^1];
        else if (keys.ctrlKey.isPressed)
        {
            if (Letter(keys) == 'V') _name = CleanName(GUIUtility.systemCopyBuffer);
        }
        else if (Pressed(keys, Key.Space)) _name = CleanName(_name + " ");
        else if (Symbol(keys) is var c and not '\0') _name = CleanName(_name + c);
    }

    // Removes line breaks and formatting brackets, and shortens it
    [HideFromIl2Cpp]
    private static string CleanName(string text)
    {
        var name = "";
        foreach (var c in text ?? "")
            if (!char.IsControl(c) && c is not ('<' or '>') && name.Length < MaxName) name += c;
        return name;
    }

    // Also digits and signs. Some layouts need Shift for digits.
    [HideFromIl2Cpp]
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

    // This frame's letter, in the player's keyboard layout
    [HideFromIl2Cpp]
    private static char Letter(Keyboard keys)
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

    [HideFromIl2Cpp]
    private void TryCopy()
    {
        SetOpen(false);
        try
        {
            WorldCopy.TryAlone();
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[world] can't copy: {e}");
            CoopNet.Instance.Say("Can't copy this world, see BepInEx\\LogOutput.log");
        }
    }

    [HideFromIl2Cpp]
    private static bool Pressed(Keyboard keys, Key key) => keys[key].wasPressedThisFrame;

    [HideFromIl2Cpp]
    private string Panel(CoopNet net)
    {
        var settings = Plugin.Settings;
        if (_name != null) return $"{Title}\n\nYour new name:\n{Big(_name + "_")}\n\nF7  Save it\n{Gray($"F8  Close, keep \"{settings.PlayerName}\"")}";
        var model = settings.Model.Length > 0 ? settings.Model : "capsule";
        return $"{Title}\n\n{(net.Active ? RoomText(net) : StartText(net))}\n\n" +
               $"F7  Change your name ({settings.PlayerName})\nF6  Change how others see you ({model})\n{Gray("F8  Close")}";
    }

    [HideFromIl2Cpp]
    private static string RoomText(CoopNet net)
    {
        var text = net.Status + "\n";
        if (net.RoomCode is { } code) text += $"{Big(code)}   Ctrl+C copies it\n";
        text += net.Players.Length > 0 ? $"With {net.Players}" : "Nobody else is here yet";
        if (net.World.Length > 0) text += "\n" + net.World;
        return text + "\n\nF9  Leave";
    }

    [HideFromIl2Cpp]
    private string StartText(CoopNet net)
    {
        var alone = "F10  Try it alone (a copy of you follows 3 seconds behind,\n         and elves have a harmless copy beside them)";
        if (WorldCopy.IsCopy) alone += "\n\nThis is a copy of your world, nothing in it is saved";
        else if (WorldCopy.InWorld) alone += "\nF11  Try opening a copy of this world (like quitting to the menu:\n         what you did since this morning is lost)";
        if (CoopNet.Relay == null) return $"Rooms need the relay's address in\nBepInEx\\plugins\\PlayroomsCoop\\relay.txt\n\n{alone}";

        var slots = string.Join(" ", _typed.PadRight(RelayTransport.CodeLength, '_').ToCharArray());
        var notice = net.Notice == null ? "" : "\n" + net.Notice;
        return $"F9  Host a room\n{alone}\n\nOr type a friend's code (Ctrl+V pastes it):\n{Big(slots)}{notice}";
    }

    private static string Big(string text) => $"<size={Size * 2}><b>{text}</b></size>";

    private static string Gray(string text) => $"<color=#aaaaaa>{text}</color>";

    private static int Size => Mathf.RoundToInt(Screen.height / 1080f * 22f);

    [HideFromIl2Cpp]
    private void Draw(string text)
    {
        _style ??= new GUIStyle(GUI.skin.label) { richText = true, wordWrap = true };
        if (_shown != text) (_content, _shown) = (new GUIContent(text), text);
        _style.fontSize = Size;
        var unit = Size;
        var box = new Rect(unit * 2, unit * 2, unit * 32, unit * (_open ? 24 : 2.4f));
        for (var i = 0; i < 3; i++) GUI.Box(box, GUIContent.none, GUI.skin.box); // one alone is too transparent
        GUI.Label(new Rect(box.x + unit, box.y + unit * 0.5f, box.width - unit * 2, box.height - unit), _content, _style);
    }

    // The game gets no keys while the panel is open
    [HideFromIl2Cpp]
    private void SetOpen(bool open)
    {
        if (_open == open) return;
        _open = open;
        _typed = "";
        _name = null;
        if (open)
        {
            var player = PersistentPlayer.Instance;
            var controller = player == null ? null : player.PlayerBehaviourController;
            var input = controller == null ? null : controller.PlayerInput?.PlayerInput;
            if (input == null || !input.inputIsActive) return;
            input.DeactivateInput();
            _silenced = input;
        }
        else
        {
            if (_silenced != null) _silenced.ActivateInput();
            _silenced = null;
        }
    }
}
