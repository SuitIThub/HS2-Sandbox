using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Compares two values (string or number, interpolatable). While the comparison is true, jumps to the named
    /// checkpoint. Combined with a checkpoint placed above it, this forms a do-while loop: the commands between the
    /// checkpoint and this command run at least once, then repeat as long as the condition holds.
    /// Operands can be a variable name (int or string), a literal number, or interpolated text. Comparison is numeric
    /// when both sides are valid int operands, otherwise string.
    /// (Keeps the legacy "if" type id for backwards compatibility with existing saved timelines.)
    /// </summary>
    public partial class WhileCommand : TimelineCommand
    {
        private const char PayloadSeparator = (char)1;

        public override string TypeId => "if";

        private readonly TimelineCondition _condition = new TimelineCondition();
        private string _checkpointName = "";

        public override string GetDisplayLabel() => "While";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            _condition.DrawInlineConfig();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Jump to", GUILayout.Width(48));
            _checkpointName = GUILayout.TextField(_checkpointName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string target = ctx.Variables.Interpolate(_checkpointName ?? "").Trim();
            if (string.IsNullOrEmpty(target))
            {
                onComplete();
                return;
            }

            var r = _condition.Evaluate(ctx);
            if (r == TimelineCondition.EvalResult.NeedsResolve)
            {
                ctx.PendingResolveCallback = () => Execute(ctx, onComplete);
                return;
            }

            if (r == TimelineCondition.EvalResult.True)
                ctx.SetJumpTarget(target);
            onComplete();
        }

        public override string SerializePayload()
        {
            string Escape(string s) => (s ?? "").Replace(PayloadSeparator.ToString(), "");
            return Escape(_condition.Left)
                + PayloadSeparator + _condition.OperatorIndex
                + PayloadSeparator + Escape(_condition.Right)
                + PayloadSeparator + Escape(_checkpointName)
                + PayloadSeparator + (_condition.Negate ? "1" : "0");
        }

        public override void DeserializePayload(string payload)
        {
            _condition.Left = "";
            _condition.OperatorIndex = 0;
            _condition.Right = "";
            _condition.Negate = false;
            _checkpointName = "";
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 1) _condition.Left = p[0] ?? "";
            if (p.Length >= 2 && int.TryParse(p[1], out int op) && op >= 0) _condition.OperatorIndex = op;
            if (p.Length >= 3) _condition.Right = p[2] ?? "";
            if (p.Length >= 4) _checkpointName = p[3] ?? "";
            if (p.Length >= 5) _condition.Negate = p[4] == "1";
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (vars == null) return null;
            string? condErr = _condition.GetValidationError(vars);
            if (condErr != null) return condErr;
            if (!vars.IsValidInterpolation(_checkpointName ?? ""))
                return "Unknown variable in jump target";
            string resolved = vars.Interpolate(_checkpointName ?? "").Trim();
            if (!string.IsNullOrEmpty(resolved) && !vars.HasCheckpoint(resolved))
                return $"Checkpoint \"{resolved}\" not found";
            return null;
        }
    }
}
