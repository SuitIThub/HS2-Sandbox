using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Defines a list variable by name. The list is edited via the list editor. Used by Set list rule and List commands when "use list variable" is checked.
    /// </summary>
    public partial class SetListCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';
        private const char ValuesSeparator = '\u0002';

        public override string TypeId => "set_list";

        private string _variableName = "";
        private readonly List<TimelineListEntry> _values = new List<TimelineListEntry>();

        public override string GetDisplayLabel() => "Set List";

        public IReadOnlyList<TimelineListEntry> GetEntries() => _values;

        public void SetEntries(IReadOnlyList<TimelineListEntry> values)
        {
            TimelineListEntry.Replace(_values, values);
        }

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Variable", GUILayout.Width(48));
            _variableName = GUILayout.TextField(_variableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(false));
            if (GUILayout.Button("Edit list...", GUILayout.Width(70), GUILayout.Height(18)))
            {
                ctx.OpenListEditor?.Invoke(() => _values, SetEntries);
            }
            GUILayout.Label(TimelineListEntry.Preview(_values, 40), GUILayout.MinWidth(60), GUILayout.ExpandWidth(true), GUILayout.Height(18));
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) { onComplete(); return; }
            ctx.Variables.SetListEntries(_variableName.Trim(), _values);
            onComplete();
        }

        public override void SimulateVariableEffects(TimelineVariableStore store)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) return;
            store.SetListEntries(_variableName.Trim(), _values);
        }

        public override string SerializePayload()
        {
            string name = (_variableName ?? "").Replace("\u0001", "").Replace("\u0002", "");
            return name + PayloadSeparator + TimelineListEntry.JoinPayload(_values, ValuesSeparator);
        }

        public override void DeserializePayload(string payload)
        {
            _variableName = "";
            _values.Clear();
            if (string.IsNullOrEmpty(payload)) return;
            int sep = payload.IndexOf(PayloadSeparator);
            if (sep >= 0)
            {
                _variableName = payload.Substring(0, sep);
                TimelineListEntry.Replace(_values, TimelineListEntry.SplitPayload(payload.Substring(sep + 1), ValuesSeparator));
            }
            else
                _variableName = payload;
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) return "Variable name is empty";
            return null;
        }
    }
}
