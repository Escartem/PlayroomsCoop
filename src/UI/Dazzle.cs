using System.Collections.Generic;
using TwoPixels.Windows95;
using UnityEngine;
using UnityEngine.UI;

namespace PlayroomsCoop;

// Blinds this player when someone points a flashlight at their face
internal sealed class Dazzle
{
    private const int GlowSize = 128;
    private const int Solid = 131073; // layers that balls rest on
    private const float Rise = 14f, Fade = 1.6f; // slower to recover
    private const float InFront = 0.3f, NearEye = 0.7f; // skips both players' own bodies

    private GameObject _root;
    private RawImage _white, _glow;
    private Texture2D _texture;
    private float _amount;
    private Vector3 _from;

    public void Tick(Transform viewer, IEnumerable<RemoteAvatar> others)
    {
        var amount = 0f;
        if (viewer != null && Plugin.Settings.Blinding && !Windows95Terminal.AnyOpen)
        {
            var face = LocalPlayer.FaceBelow(viewer.position).ToNumerics();
            foreach (var other in others)
            {
                var (light, (from, way)) = (other.Light, other.Sight);
                var by = Glare.Amount(from.ToNumerics(), way.ToNumerics(), light.spotAngle, light.range, viewer.position.ToNumerics(), face, viewer.forward.ToNumerics());
                if (by <= amount || IsBlocked(from, viewer.position)) continue;
                (amount, _from) = (by, light.transform.position);
            }
        }

        _amount += (amount - _amount) * (1f - Mathf.Exp(-(amount > _amount ? Rise : Fade) * Time.unscaledDeltaTime));
        if (_amount < 0.01f)
        {
            if (amount == 0f) _amount = 0f;
            if (_root != null && _root.activeSelf) _root.SetActive(false);
            return;
        }

        if (_root == null) Make();
        if (!_root.activeSelf) _root.SetActive(true);
        _white.color = new Color(1f, 0.98f, 0.93f, 0.85f * _amount * _amount);
        ShowGlow();
    }

    public void Clear()
    {
        _amount = 0f;
        if (_root != null) Object.Destroy(_root);
        if (_texture != null) Object.Destroy(_texture);
        (_root, _texture) = (null, null);
    }

    private static bool IsBlocked(Vector3 light, Vector3 eye)
    {
        var way = eye - light;
        var length = way.magnitude;
        if (length <= InFront + NearEye) return false;
        way /= length;
        return Physics.Raycast(light + way * InFront, way, length - InFront - NearEye, Solid, QueryTriggerInteraction.Ignore);
    }

    private void ShowGlow()
    {
        var camera = Camera.main;
        var at = camera == null ? Vector3.zero : camera.WorldToViewportPoint(_from);
        _glow.enabled = at.z > 0f;
        if (!_glow.enabled) return;
        var place = _glow.rectTransform;
        place.anchorMin = place.anchorMax = new Vector2(at.x, at.y);
        place.sizeDelta = Vector2.one * (Screen.height * (0.5f + 1.7f * _amount));
        _glow.color = new Color(1f, 0.97f, 0.9f, Mathf.Clamp01(1.3f * _amount));
    }

    private void Make()
    {
        _root = new GameObject("CoopDazzle");
        Object.DontDestroyOnLoad(_root);
        var canvas = _root.AddComponent<Canvas>();
        canvas.renderMode = RenderMode.ScreenSpaceOverlay;
        canvas.sortingOrder = -100; // below the game's texts
        _white = Layer("White");
        _white.rectTransform.anchorMin = Vector2.zero;
        _white.rectTransform.anchorMax = Vector2.one;
        _white.rectTransform.sizeDelta = Vector2.zero;
        _glow = Layer("Glow");
        _texture = new Texture2D(GlowSize, GlowSize, TextureFormat.RGBA32, false) { wrapMode = TextureWrapMode.Clamp };
        for (var y = 0; y < GlowSize; y++)
            for (var x = 0; x < GlowSize; x++)
            {
                var left = Mathf.Clamp01(1f - new Vector2(x - GlowSize / 2f, y - GlowSize / 2f).magnitude * 2f / GlowSize);
                _texture.SetPixel(x, y, new Color(1f, 1f, 1f, left * left * (3f - 2f * left)));
            }

        _texture.Apply();
        _glow.texture = _texture;
    }

    private RawImage Layer(string name)
    {
        var layer = new GameObject(name);
        layer.transform.SetParent(_root.transform, false);
        var image = layer.AddComponent<RawImage>();
        image.raycastTarget = false;
        return image;
    }
}
