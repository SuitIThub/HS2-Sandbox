using System;

namespace HS2SandboxPlugin
{
    public partial class VngeSceneNextCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) =>
            b.ReadOnly("info", "Action", () => "VNGE next scene");
    }

    public partial class VngeScenePrevCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) =>
            b.ReadOnly("info", "Action", () => "VNGE previous scene");
    }

    public partial class VngeNextSceneCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) =>
            b.ReadOnly("info", "Action", () => "VNGE next scene");
    }

    public partial class VngePrevSceneCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) =>
            b.ReadOnly("info", "Action", () => "VNGE previous scene");
    }

    public partial class VngeLoadSceneByIndexCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("index", "Index", () => _indexText ?? "", v => _indexText = v, "1-based scene index");
        }
    }

    public partial class SubTimelineCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("title", "Title", () => _title ?? "", v => _title = v);
            b.ReadOnly("subCount", "Commands", () => SubCommands.Count.ToString());
            b.Button("open", "Open", "Use Sub button to edit nested timeline in Studio");
        }
    }

    public partial class SubTimelineParamCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Cycle("kind", "Type", KindLabels, () => _kindIndex, i =>
            {
                _kindIndex = i;
                _kind = (SubTimelineParamKind)i;
            });
        }
    }

    public partial class VideoRecordCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Video record (plugin toolbar)");
        }
    }
}
