using System;
using Il2CppInterop.Runtime;
using TMPro;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsCoop;

// "Join Co-op" in the main menu. Rooms are made in HostProgram.
internal sealed class JoinWindow : CoopWindow
{
    private const string Title = "Join Co-op";
    private const float Width = 600f, Height = 439f; // same as the credits
    private const float Left = 14f, Inside = 566f, Half = 278f, Right = 302f;
    private const float MaxEntry = 44f; // the menu's button height

    private readonly Windows95MainMenu _menu;
    private readonly RectTransform _list; // of the main menu's buttons
    private readonly Button _entry;
    private readonly float _listHeight;
    private readonly Button _join, _name, _look, _back;
    private readonly TextMeshProUGUI _status, _joinLabel;

    public JoinWindow(Windows95MainMenu menu)
        : base(menu.creditsWindow, new Win95RuntimeKit(menu.creditsWindow, menu.transform), menu.dialog, Title, new Vector2(Width, Height), MaxEntry)
    {
        _menu = menu;
        Window.OnCloseRequested = DelegateSupport.ConvertDelegate<Il2CppSystem.Action<Windows95Window>>(new Action<Windows95Window>(_ => menu.CloseSubWindow()));
        _status = AddField(Left, 14f, Inside, 211f, 17f);
        _join = AddButton("Button_Join", Left, 237f, Inside, JoinOrLeave, out _joinLabel);
        _name = AddNameButton(Left, 289f, Half);
        _look = AddLookButton(Right, 289f, Half);
        _back = AddButton("Button_Back", 197f, 349f, 200f, menu.CloseSubWindow, out var back);
        back.text = "Back";

        var settings = menu.SettingsButton;
        _list = settings.transform.parent.Cast<RectTransform>();
        _listHeight = _list.rect.height;
        _entry = UnityEngine.Object.Instantiate(settings.gameObject, _list).GetComponent<Button>();
        _entry.name = "Button_Coop";
        _entry.transform.SetSiblingIndex(settings.transform.GetSiblingIndex());
        GameUi.Write(GameUi.TakeLabel(_entry), Title);
        GameUi.TakeButton(_entry, Open);

        Refresh();
        Link();
    }

    protected override Button[] Buttons => new[] { _join, _name, _look, _back };

    protected override bool CanTell => _menu != null && (_menu.canvasGroup == null || _menu.canvasGroup.interactable);

    public override void Tick()
    {
        base.Tick();
        if (!WorldCopy.Entering) return;
        if (Dialog.IsOpen) Dialog.Hide();
        if (IsOpen) _menu.CloseSubWindow();
    }

    public override void Refresh()
    {
        base.Refresh();
        var net = CoopNet.Instance;
        if (net == null) return;
        GameUi.Write(_status, CoopNet.Relay == null ? MenuText.NoRelay
            : net.Active ? MenuText.Room(net)
            : "Your friend opens Coop.exe on the computer in their game, creates a room and sends you the code.\n\n" +
              "Enter it here, and you appear in their world.");
        GameUi.Write(_joinLabel, net.Active ? "Leave the room" : "Enter a code...");
        Enable(_join, _joinLabel, net.Active || CoopNet.Relay != null);
    }

    // Called after the game has linked its own buttons
    public void Link()
    {
        if (!IsThere) return;
        FitButtons();
        var below = _menu.SettingsButton;
        var above = below.navigation.selectOnUp;
        if (above != null && above.Pointer == _entry.Pointer) return;
        var mine = below.navigation;
        (mine.mode, mine.selectOnUp, mine.selectOnDown) = (Navigation.Mode.Explicit, above, below);
        _entry.navigation = mine;
        var next = below.navigation;
        next.selectOnUp = _entry;
        below.navigation = next;
        if (above == null) return;
        var previous = above.navigation;
        previous.selectOnDown = _entry;
        above.navigation = previous;
    }

    private void Open()
    {
        if (!IsThere || !CanTell || _menu.HasSubWindow) return;
        Refresh();
        _menu.OpenSubWindow(Window);
        FillGroup(_menu._subGroup);
        _menu._subGroup.Focus();
    }

    // Shrinks the buttons so one more fits
    private void FitButtons()
    {
        var shown = 0;
        for (var i = 0; i < _list.childCount; i++) if (_list.GetChild(i).gameObject.activeSelf) shown++;
        var spacing = _list.GetComponent<VerticalLayoutGroup>() is var group && group != null ? group.spacing : 0f;
        var height = Mathf.Min(MaxEntry, Mathf.Floor((_listHeight - spacing * (shown - 1)) / shown));
        for (var i = 0; i < _list.childCount; i++)
        {
            var button = _list.GetChild(i).Cast<RectTransform>();
            if (Mathf.Approximately(button.sizeDelta.y, height)) continue;
            button.sizeDelta = new Vector2(button.sizeDelta.x, height);
            var element = button.GetComponent<LayoutElement>();
            if (element == null) continue;
            if (element.minHeight > 0f) element.minHeight = height;
            if (element.preferredHeight > 0f) element.preferredHeight = height;
        }
    }

    private void JoinOrLeave()
    {
        if (CoopNet.Instance.Active) CoopNet.Instance.Leave();
        else AskCode();
    }

    private void AskCode() =>
        Ask("Type the code of the room:", RelayTransport.ReadCode(GUIUtility.systemCopyBuffer) ?? "", "Join", typed =>
        {
            if (RelayTransport.ReadCode(typed) is { } code) CoopNet.Instance.JoinRoom(code);
            else if (typed?.Trim().Length > 0) Next = () => Tell($"A code has {RelayTransport.CodeLength} letters.");
        });
}
