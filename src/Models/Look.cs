using System;
using TMPro;
using UnityEngine;

namespace PlayroomsCoop;

// Materials, shapes and labels for HDRP
internal static class Look
{
    private static Shader _shader;

    public static Material NewMaterial(Color color, Texture2D texture = null)
    {
        if (_shader == null) _shader = FindShader();
        if (_shader == null) return null;
        var material = new Material(_shader) { hideFlags = HideFlags.HideAndDontSave };
        material.SetFloat("_Smoothness", 0.1f);
        if (texture != null) material.SetTexture("_BaseColorMap", texture);
        SetColor(material, color);
        return material;
    }

    public static void SetColor(Material material, Color color)
    {
        if (material != null) material.SetColor("_BaseColor", color);
    }

    // A primitive without its collider
    public static GameObject Part(PrimitiveType type, Transform parent, Material material)
    {
        var part = GameObject.CreatePrimitive(type);
        var collider = part.GetComponent<Collider>();
        if (collider != null) UnityEngine.Object.DestroyImmediate(collider);
        part.transform.SetParent(parent, false);
        if (material != null) part.GetComponent<MeshRenderer>().sharedMaterial = material;
        return part;
    }

    // Text that grows upwards. Null if it fails.
    public static TextMeshPro Label(Transform parent, float size)
    {
        try
        {
            var label = new GameObject("Label");
            label.transform.SetParent(parent, false);
            var text = label.AddComponent<TextMeshPro>();
            text.fontSize = size;
            text.alignment = TextAlignmentOptions.Bottom;
            text.rectTransform.pivot = new Vector2(0.5f, 0f);
            text.rectTransform.sizeDelta = new Vector2(4f, 1f);
            return text;
        }
        catch (Exception e)
        {
            Plugin.Logger.LogWarning($"[look] no label: {e.Message}");
            return null;
        }
    }

    private static Shader FindShader()
    {
        var shader = Shader.Find("HDRP/Lit");
        if (shader != null) return shader;
        foreach (var material in Resources.FindObjectsOfTypeAll<Material>())
        {
            if (material == null || !material.HasProperty("_BaseColorMap")) continue;
            Plugin.Logger.LogWarning($"[look] HDRP/Lit not found, using {material.shader.name}");
            return material.shader;
        }

        Plugin.Logger.LogWarning("[look] no usable shader found, avatars will look wrong");
        return null;
    }
}
