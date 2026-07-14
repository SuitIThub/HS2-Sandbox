using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// "open" mode (default): opens a floating window showing a variable's name and current value (live while the
    /// timeline runs). Supported value types: string, int, bool. Re-opening for a variable that already has a window
    /// is a no-op. "close" mode: closes the window for that variable. All windows also close when the timeline ends.
    /// Routing/UI is handled by the runner via <see cref="TimelineContext.OpenDisplay"/> / <see cref="TimelineContext.CloseDisplay"/>.
    /// </summary>
    public partial class DisplayCommand : TimelineCommand
    {
        private const char PayloadSeparator = (char)1;

        private string _variableName = "";
        private int _modeIndex; // 0 open, 1 close

        private static readonly string[] ModeLabels = { "open", "close" };
        private static readonly string ModeTooltip = "open: show a live value window for the variable\nclose: close the window for the variable";

        public override string TypeId => "display";

        private bool IsClose => _modeIndex == 1;

        public override string GetDisplayLabel()
        {
            string n = (_variableName ?? "").Trim();
            string verb = IsClose ? "Close Display" : "Display";
            return string.IsNullOrEmpty(n) ? verb : $"{verb}: {n}";
        }

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label(new GUIContent("Var", "Variable name (string/int/bool), or an override token like %TIME (elapsed run time)"), GUILayout.Width(28));
            _variableName = GUILayout.TextField(_variableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(new GUIContent(ModeLabels[Mathf.Clamp(_modeIndex, 0, ModeLabels.Length - 1)], ModeTooltip), GUILayout.Width(52)))
                _modeIndex = (_modeIndex + 1) % ModeLabels.Length;
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string name = (_variableName ?? "").Trim();
            if (!string.IsNullOrEmpty(name))
            {
                if (IsClose)
                    ctx.CloseDisplay?.Invoke(name);
                else
                    ctx.OpenDisplay?.Invoke(name);
            }
            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_variableName))
                return "Variable name is empty";
            return null;
        }

        public override string SerializePayload() => (_variableName ?? "") + PayloadSeparator.ToString() + _modeIndex;

        public override void DeserializePayload(string payload)
        {
            _variableName = "";
            _modeIndex = 0;
            if (string.IsNullOrEmpty(payload)) return;
            int sep = payload.IndexOf(PayloadSeparator);
            if (sep < 0)
            {
                // Legacy payload: just the variable name (open mode).
                _variableName = payload;
                return;
            }
            _variableName = payload.Substring(0, sep);
            string modePart = payload.Substring(sep + 1);
            if (int.TryParse(modePart, out int m) && m >= 0 && m < ModeLabels.Length) _modeIndex = m;
        }

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _modeIndex, i => _modeIndex = i);
        }
    }
}
