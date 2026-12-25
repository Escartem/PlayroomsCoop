using System;
using UnityEngine;
using Object = UnityEngine.Object;

namespace PlayroomsCoop;

// The game's flashlight has no mesh, so this one is made of cylinders and a copy of the light
internal sealed class HeldFlashlight
{
    private readonly GameObject _root;
    private readonly GameObject _body;
    private readonly Material _lens;
    private Light _light;
    private bool _on;
    private bool _failed;

    public HeldFlashlight(Transform parent)
    {
        _root = new GameObject("Flashlight");
        _root.transform.SetParent(parent, false);
        _body = new GameObject("Body");
        _body.transform.SetParent(_root.transform, false);
        var metal = Look.NewMaterial(new Color(0.08f, 0.08f, 0.09f));
        _lens = Look.NewMaterial(new Color(1f, 0.95f, 0.8f));
        Cylinder(metal, 0f, 0.034f, 0.16f);
        Cylinder(metal, 0.1f, 0.05f, 0.05f);
        Cylinder(_lens, 0.126f, 0.043f, 0.004f);
        _root.SetActive(false);
    }

    // Null while it's off
    public Light Light => _on && _light != null && _light.isActiveAndEnabled ? _light : null;

    public void Set(bool held, bool on, bool showBody, Vector3 position, Quaternion rotation)
    {
        if (_root.activeSelf != held) _root.SetActive(held);
        if (!held) return;
        _root.transform.localPosition = position;
        _root.transform.localRotation = rotation;
        if (_body.activeSelf != showBody) _body.SetActive(showBody);
        if (on == _on) return;
        _on = on;
        if (_lens != null) _lens.SetColor("_EmissiveColor", on ? new Color(60f, 55f, 45f) : Color.black);
        try
        {
            if (on && !_failed) CopyLight();
        }
        catch (Exception e)
        {
            _failed = true;
            Plugin.Logger.LogWarning($"[item] can't copy the flashlight's light: {e}");
        }

        if (_light != null) _light.enabled = on;
    }

    private void CopyLight()
    {
        var source = LocalPlayer.Flashlight?.FlashlightBehaviourData?.LightSource;
        if (source == null) return;
        if (_light == null)
        {
            var copy = Object.Instantiate(source.gameObject, _root.transform, false);
            copy.name = "Light";
            foreach (var script in copy.GetComponents<MonoBehaviour>())
                if (script.GetIl2CppType().Name != "HDAdditionalLightData") Object.DestroyImmediate(script);
            copy.transform.localPosition = new Vector3(0f, 0f, 0.14f);
            copy.transform.localRotation = Quaternion.identity;
            copy.SetActive(true);
            _light = copy.GetComponent<Light>();
            Plugin.Logger.LogInfo($"[item] copied the flashlight: intensity {_light.intensity}, range {_light.range}, angle {_light.spotAngle}");
        }

        if (source.intensity > 0f) _light.intensity = source.intensity;
        if (source.range > 0f) _light.range = source.range;
        _light.spotAngle = source.spotAngle;
        _light.innerSpotAngle = source.innerSpotAngle;
    }

    private void Cylinder(Material material, float z, float width, float length)
    {
        var part = Look.Part(PrimitiveType.Cylinder, _body.transform, material).transform;
        part.localPosition = new Vector3(0f, 0f, z);
        part.localRotation = Quaternion.Euler(90f, 0f, 0f);
        part.localScale = new Vector3(width, length / 2f, width); // Unity cylinders are 2 units tall
    }
}
