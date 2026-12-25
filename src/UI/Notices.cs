using System.Collections.Generic;
using System.Linq;
using TMPro;
using TwoPixels.UserInterfaces.HUD;
using TwoPixels.Windows95;
using UnityEngine;

namespace PlayroomsCoop;

// Shows messages in the world, or as a message box in the main menu and Coop.exe
internal sealed class Notices
{
    private const float ShowTime = 6f;
    private const float MaxAge = 60f; // how long a message waits until it can be shown

    private readonly List<(string Text, bool MustSee, float Since)> _waiting = new();
    private readonly List<(string Text, float Until)> _shown = new();
    private TMP_Text _label;

    // mustSee shows it in a message box
    public void Add(string text, bool mustSee) => _waiting.Add((text, mustSee, Time.unscaledTime));

    // An open co-op window shows the less important messages itself
    public void Tick(CoopWindow window)
    {
        var now = Time.unscaledTime;
        _waiting.RemoveAll(x => now - x.Since > MaxAge || (window != null && !x.MustSee));
        if (window != null)
        {
            if (_waiting.Count > 0 && window.Tell(_waiting[0].Text)) _waiting.RemoveAt(0);
        }
        else if (WorldCopy.InWorld && !Windows95Terminal.AnyOpen)
        {
            foreach (var (text, _, _) in _waiting) _shown.Add((text, now + ShowTime));
            _waiting.Clear();
        }

        _shown.RemoveAll(x => now > x.Until);
        if (_label == null && (_shown.Count == 0 || !MakeLabel())) return;
        GameUi.Write(_label, string.Join("\n", _shown.Select(x => x.Text)));
    }

    private bool MakeLabel()
    {
        var progress = Object.FindAnyObjectByType<ProgressHUD>();
        if (progress == null) return false;
        _label = Object.Instantiate(progress.rows[0].labelText.gameObject, progress.transform.parent).GetComponent<TMP_Text>();
        _label.name = "CoopNotices";
        _label.alignment = TextAlignmentOptions.TopLeft;
        var place = _label.rectTransform;
        place.anchorMin = place.anchorMax = new Vector2(0f, 0.5f);
        place.pivot = new Vector2(0f, 1f);
        place.anchoredPosition = new Vector2(50f, -150f);
        place.sizeDelta = new Vector2(1400f, 300f);
        return true;
    }
}
