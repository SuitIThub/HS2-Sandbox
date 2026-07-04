using System;
using System.Collections.Generic;
using System.Text;
using UnityEngine;
using UnityEngine.UI;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Enables/disables all GDC Wardrobe layers at once.
    ///
    /// The GDC plugin is obfuscated and its window is IMGUI (no uGUI controls to click), but each layer it loads
    /// is a child GameObject of the character named "GDCLayer_&lt;n&gt;" (sibling of the ct_clothes* parts). The
    /// window's per-layer toggle simply calls <c>SetActive</c> on that GameObject, so we do the same directly.
    /// Note: changing the GameObject directly does not refresh the GDC window's own checkboxes (acceptable).
    /// <see cref="DumpHierarchy"/> remains available for diagnostics.
    /// </summary>
    public static class GdcWardrobeStateCache
    {
        private const string LayerNamePrefix = "GDCLayer";

        /// <summary>Activates (<paramref name="on"/> true) or deactivates every GDC layer on every character. Returns true if any layer was found.</summary>
        public static bool SetAllLayers(bool on)
        {
            var layers = FindLayerObjects();
            if (layers.Count == 0)
            {
                SandboxServices.Log.LogWarning($"GDC Wardrobe: no layers (GameObjects named '{LayerNamePrefix}_*') found. Load a GDC layer first.");
                return false;
            }

            int changed = 0;
            foreach (var go in layers)
            {
                if (go == null) continue;
                if (go.activeSelf != on)
                {
                    go.SetActive(on);
                    changed++;
                }
            }
            SandboxServices.Log.LogInfo($"GDC Wardrobe: set {layers.Count} layer(s) to {(on ? "On" : "Off")} ({changed} changed).");
            return true;
        }

        /// <summary>Finds all GDC layer GameObjects ("GDCLayer_*") across characters, including currently inactive ones.</summary>
        private static List<GameObject> FindLayerObjects()
        {
            var result = new List<GameObject>();
            // FindObjectsOfTypeAll also returns inactive objects, so disabled layers can be re-enabled.
            var all = Resources.FindObjectsOfTypeAll<Transform>();
            foreach (var t in all)
            {
                if (t == null) continue;
                var go = t.gameObject;
                if (!go.scene.IsValid()) continue; // skip prefab assets, keep scene instances only
                if ((t.name ?? "").StartsWith(LayerNamePrefix, StringComparison.OrdinalIgnoreCase))
                    result.Add(go);
            }
            return result;
        }

        /// <summary>Logs the hierarchy of every GDC-named GameObject's root in the scene, for diagnostics.</summary>
        public static void DumpHierarchy()
        {
            var roots = new HashSet<Transform>();
            var allTransforms = Resources.FindObjectsOfTypeAll<Transform>();
            foreach (var t in allTransforms)
            {
                if (t == null) continue;
                if (!t.gameObject.scene.IsValid()) continue;
                if ((t.name ?? "").IndexOf("gdc", StringComparison.OrdinalIgnoreCase) < 0) continue;
                Transform root = t;
                while (root.parent != null) root = root.parent;
                roots.Add(root);
            }

            if (roots.Count == 0)
            {
                SandboxServices.Log.LogWarning("GDC Wardrobe dump: no GDC-named GameObjects found in the scene.");
                return;
            }

            foreach (var root in roots)
            {
                var sb = new StringBuilder();
                sb.AppendLine($"GDC Wardrobe hierarchy dump — root '{root.name}':");
                DumpTransform(root, 0, sb);
                SandboxServices.Log.LogInfo(sb.ToString());
            }
        }

        private static void DumpTransform(Transform t, int depth, StringBuilder sb)
        {
            if (t == null || depth > 12) return;
            string indent = new string(' ', depth * 2);
            string comps = "";
            var all = t.GetComponents<Component>();
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == null) continue;
                if (comps.Length > 0) comps += ",";
                comps += all[i].GetType().Name;
            }
            string extra = "";
            var tog = t.GetComponent<Toggle>();
            if (tog != null) extra += $" [Toggle isOn={tog.isOn}]";
            var txt = t.GetComponent<Text>();
            if (txt != null && !string.IsNullOrEmpty(txt.text)) extra += $" text='{txt.text}'";
            sb.AppendLine($"{indent}{t.name} ({comps}) active={t.gameObject.activeInHierarchy}{extra}");
            for (int i = 0; i < t.childCount; i++)
                DumpTransform(t.GetChild(i), depth + 1, sb);
        }
    }
}
