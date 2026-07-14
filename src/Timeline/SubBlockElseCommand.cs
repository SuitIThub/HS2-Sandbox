using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// The default branch of an if-block. Taken when no preceding If/Else If matched.
    /// Has no condition; the runner performs all routing. At most one per if-block.
    /// </summary>
    public partial class SubBlockElseCommand : TimelineCommand
    {
        public override string TypeId => "sub_else";

        public override string GetDisplayLabel() => "Else";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            var style = new GUIStyle(GuiSkinHelper.SafeLabelStyle()) { fontStyle = FontStyle.Italic };
            GUILayout.Label("(default branch)", style, GUILayout.ExpandWidth(true));
        }

        public override void Execute(TimelineContext ctx, Action onComplete) => onComplete();

        public override string SerializePayload() => "";

        public override void DeserializePayload(string payload) { }
    }
}
