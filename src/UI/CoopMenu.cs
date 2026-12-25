using System;
using Il2CppInterop.Runtime.Attributes;
using TwoPixels.Player;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.InputSystem;

namespace PlayroomsCoop;

// Adds the co-op windows and shows the mod's messages. Shift+F8 opens a plain panel for tests.
// It's keyboard only, OnGUI gets no clicks with the new input system. Enter and Escape are taken by the game.
public class CoopMenu : MonoBehaviour
{
    private const float RefreshInterval = 0.25f;
    private const string Title = "<b>CO-OP</b>";

    private readonly Notices _notices = new();
    private string _typed = "";
    private string _name; // while typing a new one
    private bool _open;
    private bool _failed;
    private JoinWindow _join;
    private HostProgram _program;
    private float _nextRefresh;
    private PlayerInput _silenced;
    private GUIStyle _style;
    private GUIContent _content;
    private string _shown;

    public CoopMenu(IntPtr pointer) : base(pointer) { }

    internal static CoopMenu Instance { get; private set; }

    private void Start()
    {
        Instance = this;
        useGUILayout = false;
    }

    [HideFromIl2Cpp]
    internal void Show(string text, bool mustSee) => _notices.Add(text, mustSee);

    [HideFromIl2Cpp]
    internal void AddToMainMenu(Windows95MainMenu menu) => TryJoin(() => _join = new JoinWindow(menu));

    [HideFromIl2Cpp]
    internal void LinkMainMenu() => TryJoin(() => _join?.Link());

    // Host only, guests leave through the main menu
    [HideFromIl2Cpp]
    internal void AddToDesktop(Windows95Desktop desktop)
    {
        if (WorldCopy.IsCopy || _program?.IsOn(desktop) == true) return;
        TryProgram(() => _program = new HostProgram(desktop));
    }

    // The desktop's icons plus Coop.exe, or null for no change
    [HideFromIl2Cpp]
    internal Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> WithIcon(
        Windows95Desktop desktop, Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> icons)
    {
        Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> all = null;
        if (_program?.IsOn(desktop) == true) TryProgram(() => all = _program.WithIcon(icons));
        return all;
    }

    [HideFromIl2Cpp]
    internal void LinkProgram(Windows95Desktop desktop, Windows95Window window)
    {
        if (_program?.IsOn(desktop) == true) TryProgram(() => _program.FillGroup(window));
    }

    [HideFromIl2Cpp]
    private void TryJoin(Action action) => Try("the main menu", action, () => _join = null);

    [HideFromIl2Cpp]
    private void TryProgram(Action action) => Try("the computer", action, () => _program = null);

    // Game updates can break the windows, the panel has to work anyway
    [HideFromIl2Cpp]
    private static void Try(string what, Action action, Action giveUp)
    {
        try
        {
            action();
        }
        catch (Exception e)
        {
            Plugin.Logger.LogError($"[menu] can't use {what}, Shift+F8 opens a plain panel instead: {e}");
            giveUp();
        }
    }

    private void Update()
    {
        if (_failed) return;
        try
        {
            var keys = Keyboard.current;
            if (CoopNet.Instance == null) return;
            if (keys != null && Typing.Pressed(keys, Key.F8) && (_open || keys.shiftKey.isPressed)) SetOpen(!_open);
            else if (keys != null && _open) ReadKeys(keys, CoopNet.Instance);
            TickWindows();
        }
        catch (Exception e)
        {
            _failed = true;
            SetOpen(false);
            Plugin.Logger.LogError($"[menu] stopped: {e}");
        }
    }

    [HideFromIl2Cpp]
    private void TickWindows()
    {
        var refresh = Time.unscaledTime >= _nextRefresh;
        if (refresh) _nextRefresh = Time.unscaledTime + RefreshInterval;
        if (_join?.IsOpen == true) TryJoin(() => Tick(_join, refresh));
        if (_program?.IsOpen == true) TryProgram(() => Tick(_program, refresh));
        StatsSwitch.Tick();
        _notices.Tick(WorldCopy.InMenu ? _join : _program?.IsOpen == true ? _program : null);
    }

    [HideFromIl2Cpp]
    private static void Tick(CoopWindow window, bool refresh)
    {
        window.Tick();
        if (refresh) window.Refresh();
    }

    private void OnGUI()
    {
        if (_failed || !_open || CoopNet.Instance == null) return;
        try
        {
            Draw(Panel(CoopNet.Instance));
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
        if (Typing.Pressed(keys, Key.F7) || _name != null)
        {
            ReadName(keys);
            return;
        }

        if (Typing.Pressed(keys, Key.F6)) Plugin.Settings.Model = PlayerModel.After(Plugin.Settings.Model);
        else if (Typing.Pressed(keys, Key.F9) && net.Active) net.Leave();
        else if (Typing.Pressed(keys, Key.F9) && CoopNet.Relay != null) net.HostRoom();
        else if (Typing.Pressed(keys, Key.F10) && !net.Active) net.TryAlone();
        else if (Typing.Pressed(keys, Key.F11) && !net.Active && WorldCopy.InWorld && !WorldCopy.IsCopy) TryCopy();
        else if (Typing.Pressed(keys, Key.Backspace) && _typed.Length > 0) _typed = _typed[..^1];

        var letter = Typing.Letter(keys);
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
        if (Typing.Pressed(keys, Key.F7))
        {
            var name = _name?.Trim();
            if (name?.Length > 0) Plugin.Settings.PlayerName = name;
            _name = _name == null ? "" : null;
            return;
        }

        _name = Typing.EditName(keys, _name);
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
    private string Panel(CoopNet net)
    {
        var settings = Plugin.Settings;
        if (_name != null) return $"{Title}\n\nYour new name:\n{Big(_name + "_")}\n\nF7  Save it\n{Gray($"F8  Close, keep \"{settings.PlayerName}\"")}";
        return $"{Title}\n\n{(net.Active ? RoomText(net) : StartText(net))}\n\n" +
               $"F7  Change your name ({settings.PlayerName})\nF6  Change how others see you ({MenuText.Look})\n{Gray("F8  Close")}";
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
        if (CoopNet.Relay == null) return $"{MenuText.NoRelay}\n\n{alone}";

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
        var box = new Rect(unit * 2, unit * 2, unit * 32, unit * 24);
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
