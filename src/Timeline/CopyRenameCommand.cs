using System;
using System.Collections;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Calls Copy Script API to trigger copy and rename (POST /api/copy_rename).
    /// </summary>
    public partial class CopyRenameCommand : TimelineCommand
    {
        private bool _overwriteExisting;

        public override string TypeId => "copy_rename";

        public override string GetDisplayLabel() => "Copy";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            _overwriteExisting = GUILayout.Toggle(_overwriteExisting, "Overwrite", GUILayout.Width(80), GUILayout.Height(18));
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            if (ctx.ApiClient == null)
            {
                onComplete();
                return;
            }
            ctx.Runner.StartCoroutine(Run(ctx, onComplete));
        }

        private IEnumerator Run(TimelineContext ctx, Action onComplete)
        {
            bool? success = null;
            yield return ctx.ApiClient!.CopyAndRenameAsync(_overwriteExisting, b => success = b);
            if (success == true)
                onComplete();
            else
                ctx.PendingResolveCallback = () => ctx.Runner.StartCoroutine(Run(ctx, onComplete));
        }

        public override string SerializePayload() => _overwriteExisting ? "1" : "0";

        public override void DeserializePayload(string payload)
        {
            _overwriteExisting = false;
            if (string.IsNullOrEmpty(payload)) return;
            _overwriteExisting = payload.Trim() == "1";
        }
    }
}
