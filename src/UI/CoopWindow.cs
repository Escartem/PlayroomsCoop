using System;
using Il2CppInterop.Runtime;
using TMPro;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsCoop;

// Base of both co-op windows, which are copies of the game's Windows 95 ones
internal abstract class CoopWindow
{
    private const int MaxText = 40;

    protected readonly Windows95Window Window;
    protected readonly Win95Dialog Dialog;
    protected Action Next; // run next frame, a closing dialog can't open another
    private readonly Win95RuntimeKit _kit;
    private readonly float _buttonHeight;
    private readonly string _title;
    private (int, TMP_InputField.CharacterValidation)? _oldLimits; // the game uses this text field too
    private TextMeshProUGUI _name, _look;

    protected CoopWindow(Windows95Window template, Win95RuntimeKit kit, Win95Dialog dialog, string title, Vector2 size, float buttonHeight)
    {
        if (!kit.IsComplete) throw new InvalidOperationException("the game's windows changed");
        (_kit, Dialog, _title, _buttonHeight) = (kit, dialog, title, buttonHeight);
        Window = Win95RuntimeKit.CloneWindow(template, "Window_Coop", title, CoopIcon.Sprite, size);
        GameUi.StopTranslating(Window.gameObject);
    }

    public bool IsThere => Window != null;
    public bool IsOpen => IsThere && Window.IsOpen;

    // In arrow key and controller order
    protected abstract Button[] Buttons { get; }

    // Whether a message box would be seen now
    protected virtual bool CanTell => IsOpen;

    // Every frame while it's open
    public virtual void Tick()
    {
        if (_oldLimits is { } old && !Dialog.IsOpen)
        {
            (Dialog.inputField.characterLimit, Dialog.inputField.characterValidation) = old;
            _oldLimits = null;
        }

        var next = Next;
        Next = null;
        next?.Invoke();
    }

    // A few times a second while it's open
    public virtual void Refresh()
    {
        GameUi.Write(_name, $"Name: {Plugin.Settings.PlayerName}");
        GameUi.Write(_look, $"Look: {MenuText.Look}");
    }

    // Returns false if no message box can open now
    public bool Tell(string text)
    {
        if (!CanTell || Dialog.IsOpen) return false;
        Dialog.Show(_title, text, "OK", null);
        return true;
    }

    protected TextMeshProUGUI AddField(float x, float y, float width, float height, float fontSize)
    {
        _kit.Field(Window.Client, "Status", x, y, width, height);
        return AddText("StatusText", x + 12f, y + 8f, width - 24f, height - 16f, "", fontSize);
    }

    protected TextMeshProUGUI AddText(string name, float x, float y, float width, float height, string text, float fontSize) =>
        _kit.Text(Window.Client, name, x, y, width, height, text, fontSize, TextAlignmentOptions.MidlineLeft, Win95Palette.WindowText);

    protected Button AddButton(string name, float x, float y, float width, Action action, out TextMeshProUGUI label)
    {
        var button = _kit.Button(Window.Client, name, x, y, width, _buttonHeight, "", out label);
        GameUi.TakeButton(button, () =>
        {
            action();
            Refresh();
        });
        Enable(button, label, true);
        return button;
    }

    // Sets the label's color too, copied ones can be gray
    protected static void Enable(Button button, TextMeshProUGUI label, bool enabled)
    {
        button.interactable = enabled;
        label.color = enabled ? Win95Palette.WindowText : Win95Palette.DisabledText;
    }

    protected Button AddNameButton(float x, float y, float width) => AddButton("Button_Name", x, y, width, AskName, out _name);

    protected Button AddLookButton(float x, float y, float width) =>
        AddButton("Button_Look", x, y, width, () => Plugin.Settings.Model = PlayerModel.After(Plugin.Settings.Model), out _look);

    protected void FillGroup(Win95FocusGroup group)
    {
        var members = new Il2CppSystem.Collections.Generic.List<Selectable>();
        foreach (var button in Buttons) members.Add(button);
        group.Set(members.Cast<Il2CppSystem.Collections.Generic.IReadOnlyList<Selectable>>(), Win95FocusGroup.Axis.Vertical, null, null, null);
    }

    protected void Ask(string question, string text, string button, Action<string> answer)
    {
        var field = Dialog.inputField;
        if (field != null)
        {
            _oldLimits ??= (field.characterLimit, field.characterValidation);
            (field.characterLimit, field.characterValidation) = (MaxText, TMP_InputField.CharacterValidation.None);
        }

        Dialog.ShowInput(_title, question, text, button, DelegateSupport.ConvertDelegate<Il2CppSystem.Action<string>>(new Action<string>(typed =>
        {
            answer(typed);
            Refresh();
        })));
    }

    private void AskName() => Ask("Your name for the others:", Plugin.Settings.PlayerName, "OK", typed =>
    {
        var name = Typing.CleanName(typed).Trim();
        if (name.Length > 0) Plugin.Settings.PlayerName = name;
    });
}
