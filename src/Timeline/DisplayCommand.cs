using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// "open" mode (default): opens a floating window showing a variable's name and current value (live while the
    /// timeline runs). Supported value types: string, int, bool. With "Custom" checked, the window shows the
    /// interpolated text from the second field instead of the live variable. A later Display for the same name
    /// without Custom clears the override so the live value is shown again. "close" mode: closes the window for
    /// that variable. All windows also close when the timeline ends.
    /// Routing/UI is handled by the runner via <see cref="TimelineContext.OpenDisplay"/> / <see cref="TimelineContext.CloseDisplay"/>.
    /// </summary>
    public partial class DisplayCommand : TimelineCommand
    {
        private const char PayloadSeparator = (char)1;

        private string _variableName = "";
        private int _modeIndex; // 0 open, 1 close
        private bool _useCustomValue;
        private string _customValue = "";

        private static readonly string[] ModeLabels = { "open", "close" };
        private static readonly GUIContent VarLabel = new GUIContent("Var", "Variable name (string/int/bool), or an override token like %TIME (elapsed run time)");
        private static readonly GUIContent ModeOpenContent = new GUIContent("open", "open: show a live value window for the variable\nclose: close the window for the variable");
        private static readonly GUIContent ModeCloseContent = new GUIContent("close", "open: show a live value window for the variable\nclose: close the window for the variable");
        private static readonly GUIContent CustomToggleContent = new GUIContent(" Custom", "Show the text below in the display window instead of the variable's live value");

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
            GUILayout.Label(VarLabel, GUILayout.Width(28));
            _variableName = GUILayout.TextField(_variableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUIContent modeContent = IsClose ? ModeCloseContent : ModeOpenContent;
            if (GUILayout.Button(modeContent, GUILayout.Width(52)))
                _modeIndex = (_modeIndex + 1) % ModeLabels.Length;
            if (!IsClose)
                _useCustomValue = GUILayout.Toggle(_useCustomValue, CustomToggleContent, GUILayout.Width(70));
            GUILayout.EndHorizontal();

            if (!IsClose && _useCustomValue)
            {
                GUILayout.BeginHorizontal();
                GUILayout.Label("Text", GUILayout.Width(28));
                _customValue = GUILayout.TextField(_customValue ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();
            }
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string name = (_variableName ?? "").Trim();
            if (!string.IsNullOrEmpty(name))
            {
                if (IsClose)
                    ctx.CloseDisplay?.Invoke(name);
                else
                {
                    string? custom = _useCustomValue ? ctx.Variables.Interpolate(_customValue ?? "") : null;
                    ctx.OpenDisplay?.Invoke(name, custom);
                }
            }
            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_variableName))
                return "Variable name is empty";
            if (!IsClose && _useCustomValue && vars != null && !vars.IsValidInterpolation(_customValue ?? ""))
                return "Unknown variable in custom text";
            return null;
        }

        public override string SerializePayload()
        {
            string Esc(string s) => (s ?? "").Replace(PayloadSeparator.ToString(), "");
            return Esc(_variableName) + PayloadSeparator + _modeIndex
                   + PayloadSeparator + (_useCustomValue ? "1" : "0")
                   + PayloadSeparator + Esc(_customValue);
        }

        public override void DeserializePayload(string payload)
        {
            _variableName = "";
            _modeIndex = 0;
            _useCustomValue = false;
            _customValue = "";
            if (string.IsNullOrEmpty(payload)) return;
            int sep = payload.IndexOf(PayloadSeparator);
            if (sep < 0)
            {
                // Legacy payload: just the variable name (open mode).
                _variableName = payload;
                return;
            }
            string[] p = payload.Split(PayloadSeparator);
            _variableName = p[0];
            if (p.Length >= 2 && int.TryParse(p[1], out int m) && m >= 0 && m < ModeLabels.Length) _modeIndex = m;
            if (p.Length >= 3) _useCustomValue = p[2] == "1";
            if (p.Length >= 4) _customValue = p[3];
        }

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _modeIndex, i => _modeIndex = i);
            if (IsClose) return;
            b.Toggle("useCustomValue", "Custom", () => _useCustomValue, v => _useCustomValue = v);
            if (_useCustomValue)
                b.Text("customValue", "Text", () => _customValue ?? "", v => _customValue = v,
                    "Shown in the display window instead of the variable's live value");
        }
    }
}
