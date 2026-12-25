using TMPro;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsCoop;

// Coop.exe on the game's computer. The desktop is rebuilt on every use, so this is added every time.
// Copied from the mail program, the only one that every desktop has.
internal sealed class HostProgram : CoopWindow
{
    private const string Title = "Coop.exe";
    private const float Width = 400f, Height = 242f;
    private const float Left = 2f, Inside = 390f, Half = 193f, Right = 199f, ButtonHeight = 26f;

    private readonly Windows95Desktop _desktop;
    private readonly Win95ListRow _icon;
    private readonly Button _create, _close, _name, _look;
    private readonly TextMeshProUGUI _status, _createLabel, _closeLabel;

    public HostProgram(Windows95Desktop desktop)
        : base(desktop.mailWindow, new Win95RuntimeKit(desktop.mailWindow, desktop.mailWindow.transform.parent),
            desktop.messageBox, Title, new Vector2(Width, Height), ButtonHeight)
    {
        _desktop = desktop;
        Windows95Desktop.PlaceEventWindow(Window, Width, Height);
        _status = AddField(Left, 2f, Inside, 122f, 14f);
        _create = AddButton("Button_Create", Left, 130f, Half, CreateOrCopy, out _createLabel);
        _close = AddButton("Button_CloseRoom", Right, 130f, Half, () => CoopNet.Instance.Leave(), out _closeLabel);
        _closeLabel.text = "Close the room";
        _name = AddNameButton(Left, 160f, Half);
        _look = AddLookButton(Right, 160f, Half);
        AddText("Hint", Left + 4f, 192f, Inside - 8f, 18f, "The room closes when you go to the main menu.", 12f);
        desktop.HookWindow(Window);
        Window.SetOpen(false);
        _icon = AddIcon();
        Refresh();
    }

    protected override Button[] Buttons => new[] { _create, _close, _name, _look };

    public bool IsOn(Windows95Desktop desktop) => IsThere && _desktop != null && _desktop.Pointer == desktop.Pointer;

    // The desktop also has to place, color and select this icon
    public Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> WithIcon(Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow> icons)
    {
        var all = new Il2CppSystem.Collections.Generic.List<Win95ListRow>(icons);
        all.Add(_icon);
        return all.Cast<Il2CppSystem.Collections.Generic.IEnumerable<Win95ListRow>>();
    }

    // For arrow keys and controllers
    public void FillGroup(Windows95Window window)
    {
        if (window != null && window.Pointer == Window.Pointer) FillGroup(_desktop._windowGroup);
    }

    public override void Refresh()
    {
        base.Refresh();
        var net = CoopNet.Instance;
        if (net == null) return;
        GameUi.Write(_status, CoopNet.Relay == null ? MenuText.NoRelay
            : net.Active ? MenuText.Room(net)
            : "Create a room and send its code to your friends.\n\nThey enter it under \"Join Co-op\" in their main menu and appear in your world.");
        GameUi.Write(_createLabel, net.Active ? "Copy the code" : "Create a room");
        Enable(_create, _createLabel, net.Active ? net.RoomCode != null : CoopNet.Relay != null);
        Enable(_close, _closeLabel, net.Active);
    }

    private Win95ListRow AddIcon()
    {
        var copy = _desktop.CopyMailIcon();
        copy.name = "Icon_Coop";
        GameUi.StopTranslating(copy);
        foreach (var label in copy.GetComponentsInChildren<TextMeshProUGUI>(true)) label.text = Title;
        var icon = copy.GetComponent<Win95ListRow>();
        Windows95Desktop.SwapPicture(icon, "Icon_Mail", CoopIcon.Sprite);
        _desktop.HookIcon(icon, Window);
        return icon;
    }

    private static void CreateOrCopy()
    {
        var net = CoopNet.Instance;
        if (!net.Active) net.HostRoom();
        else if (net.RoomCode != null) GUIUtility.systemCopyBuffer = net.RoomCode;
    }
}
