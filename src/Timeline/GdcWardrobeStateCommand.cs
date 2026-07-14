using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Enables or disables ALL layers of the GDC Wardrobe plugin at once by driving its Studio window UI.
    /// The GDC window must be open in Studio. Use the "Dump" button (edit-time) to log the window hierarchy
    /// to the BepInEx console for diagnosing the toggle targeting.
    /// </summary>
    public partial class GdcWardrobeStateCommand : TimelineCommand
    {
        private static readonly string[] StateLabels = { "On", "Off" };

        public override string TypeId => "gdc_wardrobe_state";
        public override string GetDisplayLabel() => "GDC Wardrobe";

        private int _stateIndex; // 0=On (enable all layers), 1=Off (disable all layers)

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("All layers", "Enable or disable every GDC Wardrobe layer"), GUILayout.Width(64));
            _stateIndex = GUILayout.SelectionGrid(_stateIndex, StateLabels, 2, GUILayout.MinWidth(80));
            _stateIndex = Math.Max(0, Math.Min(1, _stateIndex));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            bool on = _stateIndex == 0;
            bool ok = GdcWardrobeStateCache.SetAllLayers(on);
            if (!ok)
                SandboxServices.Log.LogWarning($"GDC Wardrobe: could not set layers {(on ? "On" : "Off")} (is the GDC window open?).");
            onComplete();
        }

        public override string SerializePayload() => _stateIndex.ToString();

        public override void DeserializePayload(string payload)
        {
            _stateIndex = 0;
            if (string.IsNullOrEmpty(payload)) return;
            if (int.TryParse(payload, out int idx))
                _stateIndex = Math.Max(0, Math.Min(1, idx));
        }
    }
}
