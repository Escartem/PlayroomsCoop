using System.Collections.Generic;
using UnityEngine;

namespace PlayroomsCoop;

// A held tool or object. Only the meshes are copied.
internal sealed class HeldItem
{
    public readonly GameObject Root;
    public Vector3 HalfSize { get; private set; } = new(0.1f, 0.1f, 0.1f);

    private HeldItem(string name, Transform parent)
    {
        Root = new GameObject(name);
        Root.transform.SetParent(parent, false);
    }

    // shown is origin or one of its children, and can be inactive
    public static HeldItem Copy(Transform origin, Transform shown, Transform parent, bool centred, List<(Transform What, float Height)> onTop = null)
    {
        var item = new HeldItem($"Held {origin.name}", parent);
        var parts = 0;
        Vector3 min = Vector3.positiveInfinity, max = Vector3.negativeInfinity;
        Add(origin, shown, 0f);
        if (parts == 0)
        {
            Plugin.Logger.LogWarning($"[item] {origin.name} has nothing to show");
            return item;
        }

        // The hands hold the lowest one
        item.HalfSize = (max - min) * 0.5f;
        var middle = (max + min) * 0.5f;
        if (onTop != null) foreach (var (what, height) in onTop) Add(what, what, height);
        for (var i = 0; centred && i < item.Root.transform.childCount; i++) item.Root.transform.GetChild(i).localPosition -= middle;
        Plugin.Logger.LogInfo($"[item] copied {origin.name}: {parts} meshes, size {(max - min).ToString()}");
        return item;

        void Add(Transform from, Transform visible, float height)
        {
            var back = Quaternion.Inverse(from.rotation);
            foreach (var renderer in visible.GetComponentsInChildren<MeshRenderer>(true))
            {
                if (!renderer.enabled || !IsOn(renderer.transform, visible)) continue;
                var filter = renderer.GetComponent<MeshFilter>();
                var mesh = filter == null ? null : filter.sharedMesh;
                if (mesh == null) continue;

                var source = renderer.transform;
                var part = new GameObject(source.name).transform;
                part.SetParent(item.Root.transform, false);
                part.localPosition = back * (source.position - from.position) + Vector3.up * height;
                part.localRotation = back * source.rotation;
                part.localScale = source.lossyScale;
                part.gameObject.AddComponent<MeshFilter>().sharedMesh = mesh;
                part.gameObject.AddComponent<MeshRenderer>().sharedMaterials = renderer.sharedMaterials;
                parts++;

                var bounds = mesh.bounds;
                for (var corner = 0; corner < 8; corner++)
                {
                    var sign = new Vector3((corner & 1) * 2 - 1, (corner & 2) - 1, (corner & 4) / 2 - 1);
                    var point = part.localPosition + part.localRotation * Vector3.Scale(part.localScale, bounds.center + Vector3.Scale(bounds.extents, sign));
                    min = Vector3.Min(min, point);
                    max = Vector3.Max(max, point);
                }
            }
        }
    }

    private static bool IsOn(Transform part, Transform top)
    {
        for (; part != null && part != top; part = part.parent)
            if (!part.gameObject.activeSelf) return false;
        return true;
    }

    public void Destroy() => Object.Destroy(Root);
}
