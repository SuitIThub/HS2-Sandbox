using System;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// An additional conditional branch of an if-block, between the If and the Else.
    /// When reached while the chain is still searching for a branch, its condition is evaluated;
    /// when reached as fall-through from a taken block above, the runner treats it as the block
    /// terminator and routes to the matching End If. Any number allowed per block.
    /// </summary>
    public partial class SubBlockElseIfCommand : TimelineCommand
    {
        public override string TypeId => "sub_elseif";

        public TimelineCondition Condition { get; } = new TimelineCondition();

        public override string GetDisplayLabel() => "Else If";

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
