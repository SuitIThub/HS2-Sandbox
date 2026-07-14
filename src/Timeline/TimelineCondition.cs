using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Reusable boolean condition over two operands (string or number, interpolatable), shared by
    /// <see cref="WhileCommand"/> and the block-if commands. Comparison is numeric when both
    /// sides are valid int operands, otherwise string. Operators 6/7 test list membership at last/first.
    /// </summary>
    public sealed class TimelineCondition
    {
        private const char Sep = '\u0001';

        // ==, !=, <, <=, >, >=, left is last element of right (6), left is first element of right (7), left is in right (8).
        // Operators 6/7/8 treat Right as a variable name: a list, a dict, or a string holding a NumberRange.
        private static readonly string[] OperatorSymbols = { "==", "≠", "<", "≤", ">", "≥", "∈L", "∈F", "in" };

        public string Left = "";
        public int OperatorIndex; // 0==, 1!=, 2<, 3<=, 4>, 5>=, 6 in last, 7 in first
        public string Right = "";
        public bool Negate;

        public enum EvalResult { False, True, NeedsResolve }

        public string OperatorSymbol =>
            OperatorSymbols[OperatorIndex >= 0 && OperatorIndex < OperatorSymbols.Length ? OperatorIndex : 0];

        /// <summary>Draws the single-row condition editor (Not / Left / operator / Right).</summary>
        public void DrawInlineConfig()
        {
            GUILayout.BeginHorizontal();
            Negate = GUILayout.Toggle(Negate, "Not", GUILayout.Width(40));
            GUILayout.Space(4);
            GUILayout.Label("Left", GUILayout.Width(32));
            Left = GUILayout.TextField(Left ?? "", GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
            if (GUILayout.Button(OperatorSymbol, GUILayout.Width(28)))
                OperatorIndex = (OperatorIndex + 1) % OperatorSymbols.Length;
            GUILayout.Label("Right", GUILayout.Width(36));
            Right = GUILayout.TextField(Right ?? "", GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        /// <summary>
        /// Evaluates the condition. Returns <see cref="EvalResult.NeedsResolve"/> when a numeric operand
        /// references a variable that is not yet resolvable (caller should surface a Resolve prompt and retry).
        /// </summary>
        public EvalResult Evaluate(TimelineContext ctx)
        {
            bool result;
            // Membership operators always treat Right as a variable name (list / dict / range string).
            if (OperatorIndex == 6 || OperatorIndex == 7 || OperatorIndex == 8)
            {
                string leftM = ctx.Variables.Interpolate(Left ?? "");
                result = EvaluateMembership(ctx.Variables, leftM, Right ?? "", OperatorIndex);
            }
            else
            {
                bool numeric = ctx.Variables.IsValidIntOperand(Left ?? "") && ctx.Variables.IsValidIntOperand(Right ?? "");
                if (numeric)
                {
                    if (!ctx.Variables.TryResolveIntOperand(Left ?? "", out int left)) return EvalResult.NeedsResolve;
                    if (!ctx.Variables.TryResolveIntOperand(Right ?? "", out int right)) return EvalResult.NeedsResolve;
                    result = EvaluateNumeric(left, right);
                }
                else
                {
                    string left = ctx.Variables.Interpolate(Left ?? "");
                    string right = ctx.Variables.Interpolate(Right ?? "");
                    result = EvaluateString(left, right);
                }
            }
            if (Negate) result = !result;
            return result ? EvalResult.True : EvalResult.False;
        }

        private bool EvaluateNumeric(int left, int right)
        {
            return OperatorIndex switch
            {
                0 => left == right,
                1 => left != right,
                2 => left < right,
                3 => left <= right,
                4 => left > right,
                5 => left >= right,
                _ => false
            };
        }

        private bool EvaluateString(string left, string right)
        {
            int cmp = string.Compare(left, right, StringComparison.Ordinal);
            return OperatorIndex switch
            {
                0 => cmp == 0,
                1 => cmp != 0,
                2 => cmp < 0,
                3 => cmp <= 0,
                4 => cmp > 0,
                5 => cmp >= 0,
                _ => false
            };
        }

        /// <summary>
        /// Evaluates membership operators (6 = ∈L last, 7 = ∈F first, 8 = in). <paramref name="rightVarName"/>
        /// is a variable name resolved to a list, a dict, or a string holding a <see cref="NumberRange"/>.
        /// For ranges the comparison is numeric; for lists/dicts it is ordinal string comparison.
        /// </summary>
        private bool EvaluateMembership(TimelineVariableStore variables, string left, string rightVarName, int op)
        {
            string name = (rightVarName ?? "").Trim();
            if (string.IsNullOrEmpty(name)) return false;

            if (variables.HasList(name))
            {
                var list = variables.GetList(name);
                if (list == null || list.Count == 0) return false;
                if (op == 6) return string.Equals(left, list[list.Count - 1] ?? "", StringComparison.Ordinal); // ∈L last
                if (op == 7) return string.Equals(left, list[0] ?? "", StringComparison.Ordinal);              // ∈F first
                foreach (var item in list)                                                                     // in
                    if (string.Equals(left, item ?? "", StringComparison.Ordinal)) return true;
                return false;
            }

            if (variables.HasDict(name))
            {
                if (op != 8) return false; // first/last not meaningful for a dict
                var dict = variables.GetDict(name);
                if (dict == null || dict.Count == 0) return false;
                if (dict.ContainsKey(left)) return true; // key match (dict keys are case-insensitive)
                foreach (var kv in dict)
                    if (string.Equals(left, kv.Value ?? "", StringComparison.Ordinal)) return true; // value match
                return false;
            }

            if (variables.HasString(name))
            {
                string rangeText = variables.GetString(name) ?? "";
                if (!NumberRange.TryParse(rangeText, out var segments, out int total) || total <= 0) return false;
                if (!int.TryParse(left.Trim(), out int leftNum)) return false; // a numeric range can't contain a non-number
                if (op == 6) return leftNum == NumberRange.ValueAt(segments, total - 1); // ∈L last
                if (op == 7) return leftNum == NumberRange.ValueAt(segments, 0);          // ∈F first
                return NumberRange.Contains(segments, leftNum);                           // in
            }

            return false;
        }

        public string? GetValidationError(TimelineVariableStore? vars)
        {
            if (vars == null) return null;
            if (!vars.IsValidInterpolation(Left ?? "")) return "Unknown variable in left operand";
            if (OperatorIndex == 6 || OperatorIndex == 7 || OperatorIndex == 8)
            {
                string name = (Right ?? "").Trim();
                if (string.IsNullOrEmpty(name)) return "Variable name is empty";
                if (!vars.HasList(name) && !vars.HasDict(name) && !vars.HasString(name))
                    return $"Variable \"{name}\" not found (expected list, dict, or range string)";
            }
            else if (!vars.IsValidInterpolation(Right ?? ""))
                return "Unknown variable in right operand";
            return null;
        }

        /// <summary>Serializes the four condition fields. Standalone payload for block-if commands.</summary>
        public string Serialize()
        {
            string Esc(string s) => (s ?? "").Replace(Sep.ToString(), "");
            return Esc(Left) + Sep + OperatorIndex + Sep + Esc(Right) + Sep + (Negate ? "1" : "0");
        }

        public void Deserialize(string payload)
        {
            Left = "";
            OperatorIndex = 0;
            Right = "";
            Negate = false;
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(Sep);
            if (p.Length >= 1) Left = p[0] ?? "";
            if (p.Length >= 2 && int.TryParse(p[1], out int op) && op >= 0 && op < OperatorSymbols.Length) OperatorIndex = op;
            if (p.Length >= 3) Right = p[2] ?? "";
            if (p.Length >= 4) Negate = p[3] == "1";
        }

        public void AppendEditFields(CommandEditBuilder b)
        {
            b.Toggle("negate", "Not", () => Negate, v => Negate = v);
            b.Text("left", "Left", () => Left ?? "", v => Left = v);
            b.Cycle("operator", "Op", OperatorSymbols, () => OperatorIndex, i => OperatorIndex = i);
            b.Text("right", "Right", () => Right ?? "", v => Right = v);
        }
    }
}
