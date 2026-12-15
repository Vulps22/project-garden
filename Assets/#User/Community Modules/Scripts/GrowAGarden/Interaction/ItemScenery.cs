using Fusion;
using UnityEngine;
using Vulps22.Test.GrowAGarden.Warehouse;

namespace Vulps22.Test.GrowAGarden.Interaction
{
    /// <summary>
    /// A stored item shown as scenery (a warehouse box, a backpack bubble): its prefab's meshes only, nothing networked,
    /// shrunk to fit a size when it is bigger. The parts sit under a "Fit" child, so the caller places the root.
    /// </summary>
    public static class ItemScenery
    {
        /// <summary>
        /// The item's look under parent, at its pose, or null when no registered prefab has the id. standOnFloor: its
        /// bottom at floor below the root (a shelf board); otherwise centred on the root (a bubble).
        /// </summary>
        public static GameObject Build(string itemId, Transform parent, Vector3 position, Quaternion rotation, float size, bool standOnFloor, float floor = 0f)
        {
            NetworkObject prefab = WarehouseCourier.PrefabFor(itemId);
            if (prefab == null) { Logger.Warn($"Build() 'ItemScenery' — no prefab for '{itemId}'"); return null; }

            var shown = new GameObject($"Stored {itemId}");
            shown.transform.SetParent(parent, false);
            shown.transform.SetPositionAndRotation(position, rotation);
            var fit = new GameObject("Fit").transform;
            fit.SetParent(shown.transform, false);

            Matrix4x4 toRoot = prefab.transform.worldToLocalMatrix;
            bool any = false;
            var bounds = new Bounds();
            foreach (MeshFilter filter in prefab.GetComponentsInChildren<MeshFilter>(true))
            {
                if (filter.sharedMesh == null || !filter.TryGetComponent(out MeshRenderer source) || !source.enabled) continue;
                Matrix4x4 local = toRoot * filter.transform.localToWorldMatrix;
                var part = new GameObject(filter.name, typeof(MeshFilter), typeof(MeshRenderer));
                part.transform.SetParent(fit, false);
                part.transform.localPosition = local.GetPosition();
                part.transform.localRotation = local.rotation;
                part.transform.localScale = local.lossyScale;
                part.GetComponent<MeshFilter>().sharedMesh = filter.sharedMesh;
                var renderer = part.GetComponent<MeshRenderer>();
                renderer.sharedMaterials = source.sharedMaterials;
                renderer.shadowCastingMode = UnityEngine.Rendering.ShadowCastingMode.Off;

                Bounds b = filter.sharedMesh.bounds;
                for (int i = 0; i < 8; i++)
                {
                    Vector3 corner = local.MultiplyPoint3x4(b.center + Vector3.Scale(b.extents, new Vector3(i & 1, (i >> 1) & 1, (i >> 2) & 1) * 2f - Vector3.one));
                    if (!any) { bounds = new Bounds(corner, Vector3.zero); any = true; }
                    else bounds.Encapsulate(corner);
                }
            }

            float largest = Mathf.Max(bounds.size.x, bounds.size.y, bounds.size.z);
            float scale = largest > size ? size / largest : 1f;
            fit.localScale = Vector3.one * scale;
            fit.localPosition = standOnFloor
                ? new Vector3(-bounds.center.x, -bounds.min.y, -bounds.center.z) * scale + Vector3.down * floor
                : -bounds.center * scale;
            return shown;
        }

        /// <summary>How much Build shrank a look: 1 when it fitted as it was.</summary>
        public static float ScaleOf(GameObject shown)
        {
            Transform fit = shown == null ? null : shown.transform.Find("Fit");
            return fit == null ? 1f : fit.localScale.x;
        }
    }
}
