using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Marks the end of an if-block. Execution always continues with the next command after it.
    /// When a taken branch completes, the runner jumps here (skipping the remaining branches).
    /// Required: every If must be balanced by a matching End If (enforced by validation).
    /// </summary>
    public partial class SubBlockEndIfCommand : TimelineCommand
    {
        public override string TypeId => "sub_endif";

        public override string GetDisplayLabel() => "End If";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            var style = new GUIStyle(GuiSkinHelper.SafeLabelStyle()) { fontStyle = FontStyle.Italic };
            GUILayout.Label("(end of if-block)", style, GUILayout.ExpandWidth(true));
        }

        public override void Execute(TimelineContext ctx, Action onComplete) => onComplete();

        public override string SerializePayload() => "";

        public override void DeserializePayload(string payload) { }
    }
}
