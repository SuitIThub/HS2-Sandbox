using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Cycles a variable through a set of integers described by an interpolatable text field. The text is a
    /// comma-separated list of single numbers and/or inclusive ranges, e.g. <c>"1-10"</c>, <c>"1,2,3,5"</c>,
    /// <c>"1-3,6"</c>, <c>"1-10,12,14-20"</c>. Each run writes the next number (as an int) to the variable and
    /// wraps back to the start after the last one. A descending range like <c>"5-1"</c> counts down.
    /// Parsing/querying lives in <see cref="NumberRange"/>.
    /// </summary>
    public partial class RangeCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';

        public override string TypeId => "range";

        // 0 next, 1 rev, 2 first, 3 last, 4 list
        private static readonly string[] ModeLabels = { "next", "rev", "first", "last", "list" };
        private static readonly string ModeTooltip =
            "next: advance through values (cycles)\nrev: advance from last to first\nfirst: always the first value\nlast: always the last value\nlist: write the whole range into a list variable";

        private string _variableName = "";
        private string _rangeText = "";
        private int _modeIndex;

        public override string GetDisplayLabel() => $"Range ({ModeLabels[Mathf.Clamp(_modeIndex, 0, ModeLabels.Length - 1)]})";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Variable", GUILayout.Width(54));
            _variableName = GUILayout.TextField(_variableName ?? "", GUILayout.MinWidth(70), GUILayout.ExpandWidth(false));
            GUILayout.Label(new GUIContent("Range", "Numbers/ranges, e.g. 1-10, 1,2,3,5, 1-3,6 (interpolatable)"), GUILayout.Width(40));
            _rangeText = GUILayout.TextField(_rangeText ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(new GUIContent(ModeLabels[_modeIndex], ModeTooltip), GUILayout.Width(46)))
                _modeIndex = (_modeIndex + 1) % ModeLabels.Length;
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string key = (_variableName ?? "").Trim();
            if (key.Length == 0) { onComplete(); return; }

            string text = ctx.Variables.Interpolate(_rangeText ?? "").Trim();
            if (!NumberRange.TryParse(text, out var segments, out int total) || total <= 0) { onComplete(); return; }

            switch (_modeIndex)
            {
                case 4: // list — write the whole expanded range as a list variable
                    ctx.Variables.SetList(key, ExpandToStrings(segments));
                    break;
                case 2: // first
                    ctx.Variables.SetInt(key, NumberRange.ValueAt(segments, 0));
                    break;
                case 3: // last
                    ctx.Variables.SetInt(key, NumberRange.ValueAt(segments, total - 1));
                    break;
                default: // 0 next, 1 rev — advance a per-variable index (cycling)
                {
                    string idxKey = RangeIndexKey(key);
                    int index = ctx.ListIndices.TryGetValue(idxKey, out int idx) ? idx : 0;
                    int pos = index % total;
                    if (_modeIndex == 1) pos = total - 1 - pos; // rev: last → first
                    ctx.Variables.SetInt(key, NumberRange.ValueAt(segments, pos));
                    ctx.ListIndices[idxKey] = index + 1;
                    break;
                }
            }
            onComplete();
        }

        public override void SimulateVariableEffects(TimelineVariableStore store)
        {
            string key = (_variableName ?? "").Trim();
            if (key.Length == 0) return;
            string text = store.Interpolate(_rangeText ?? "").Trim();
            bool ok = NumberRange.TryParse(text, out var segments, out int total) && total > 0;
            if (_modeIndex == 4) // list — register as a list variable
            {
                store.SetList(key, ok ? ExpandToStrings(segments) : new List<string>());
            }
            else
            {
                int val = ok ? NumberRange.ValueAt(segments, _modeIndex == 3 ? total - 1 : 0) : 0;
                store.SetInt(key, val);
            }
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) return "Variable name is empty";
            if (string.IsNullOrWhiteSpace(_rangeText)) return "Range is empty";
            if (vars == null) return null;
            if (!vars.IsValidInterpolation(_rangeText ?? "")) return "Unknown variable in range";
            // Only parse-validate when the text is fully resolved (no leftover variable markers).
            string resolved = vars.Interpolate(_rangeText ?? "").Trim();
            if (resolved.IndexOf('%') < 0)
            {
                if (!NumberRange.TryParse(resolved, out _, out int total) || total <= 0)
                    return "Invalid range — use e.g. 1-10, 1,2,3, 1-3,6";
            }
            return null;
        }

        public override string SerializePayload()
        {
            string name = (_variableName ?? "").Replace(PayloadSeparator.ToString(), "");
            string range = (_rangeText ?? "").Replace(PayloadSeparator.ToString(), "");
            return name + PayloadSeparator + range + PayloadSeparator + _modeIndex;
        }

        public override void DeserializePayload(string payload)
        {
            _variableName = "";
            _rangeText = "";
            _modeIndex = 0;
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 1) _variableName = p[0] ?? "";
            if (p.Length >= 2) _rangeText = p[1] ?? "";
            if (p.Length >= 3 && int.TryParse(p[2], out int m) && m >= 0 && m < ModeLabels.Length) _modeIndex = m;
        }

        private static List<string> ExpandToStrings(List<(int start, int end)> segments)
        {
            var nums = NumberRange.Expand(segments);
            var result = new List<string>(nums.Count);
            foreach (int n in nums) result.Add(n.ToString());
            return result;
        }

        private static string RangeIndexKey(string variableName) => "range:" + variableName;
    }
}
