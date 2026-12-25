using System;
using TMPro;
using TwoPixels.Services.UserInterface;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsCoop;

// Helpers for the game's menus
internal static class GameUi
{
    private static UserInterfaceService _service;

    public static UserInterfaceService Service
    {
        get
        {
            if (_service == null) _service = UnityEngine.Object.FindAnyObjectByType<UserInterfaceService>();
            return _service == null ? null : _service; // destroyed objects become a real null
        }
    }

    // Takes over a label. Its translation script has to go, or it puts the old text back.
    public static TMP_Text TakeLabel(Component from)
    {
        var label = from.GetComponentInChildren<TMP_Text>(true);
        if (label == null) return null;
        foreach (var other in label.GetComponents<MonoBehaviour>())
            if (other.GetIl2CppType().Namespace is not ("TMPro" or "UnityEngine.UI")) UnityEngine.Object.DestroyImmediate(other);
        return label;
    }

    // Removes the scripts that put the game's text back
    public static void StopTranslating(GameObject copy)
    {
        foreach (var translated in copy.GetComponentsInChildren<Win95LocalizedLabel>(true)) UnityEngine.Object.DestroyImmediate(translated);
    }

    // Replaces what a button does
    public static void TakeButton(Button button, Action action)
    {
        button.onClick = new Button.ButtonClickedEvent();
        button.onClick.AddListener(action);
        button.interactable = true;
    }

    public static void Write(TMP_Text label, string text)
    {
        if (label != null && label.text != text) label.text = text;
    }
}
