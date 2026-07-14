using System;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Start of an if-block (on the main timeline or inside a subtimeline). If the condition is true, execution
    /// falls through into the block below; otherwise the runner routes to the next same-depth Else If / Else /
    /// End If marker. Block routing is performed by the runner (see RunCommandList); this command only evaluates
    /// the condition and stores the result in <see cref="TimelineContext.IfChainConditionResult"/>.
    /// Blocks may be repeated and nested; each If must be closed by a matching End If.
    /// </summary>
    public partial class SubBlockIfCommand : TimelineCommand
    {
        public override string TypeId => "sub_if";

        public TimelineCondition Condition { get; } = new TimelineCondition();

        public override string GetDisplayLabel() => "If";

        public override void DrawInlineConfig(InlineDrawContext ctx) => Condition.DrawInlineConfig();

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            var r = Condition.Evaluate(ctx);
            if (r == TimelineCondition.EvalResult.NeedsResolve)
            {
                ctx.PendingResolveCallback = () => Execute(ctx, onComplete);
                return;
            }
            ctx.IfChainConditionResult = r == TimelineCondition.EvalResult.True;
            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars) => Condition.GetValidationError(vars);

        public override string SerializePayload() => Condition.Serialize();

        public override void DeserializePayload(string payload) => Condition.Deserialize(payload);
    }
}
