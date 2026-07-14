using System;

namespace HS2SandboxPlugin
{
    public partial class CheckpointCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("name", "Name", () => _name ?? "", v => _name = v);
        }
    }

    public partial class JumpToCheckpointCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("checkpointName", "Target", () => _checkpointName ?? "", v => _checkpointName = v);
        }
    }

    public partial class LoopCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("checkpointName", "Target", () => _checkpointName ?? "", v => _checkpointName = v);
            b.Text("repeatCount", "Repeat", () => _repeatCountText ?? "", v =>
            {
                _repeatCountText = v ?? "";
                if (int.TryParse(_repeatCountText, out int n) && n >= 0) _repeatCount = n;
            });
        }
    }

    public partial class WhileCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            _condition.AppendEditFields(b);
            b.Text("checkpointName", "Jump to", () => _checkpointName ?? "", v => _checkpointName = v);
        }
    }

    public partial class LabelCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("labelText", "Label", () => _labelText ?? "", v => _labelText = v);
            b.Text("level", "Level", () => _levelFieldText ?? "0", v =>
            {
                _levelFieldText = v ?? "0";
                if (int.TryParse(_levelFieldText, out int parsed) && parsed >= 0) _level = parsed;
            }, "0 = darkest separator");
        }
    }

    public partial class ReturnCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Exit subtimeline or stop run");
        }
    }

    public partial class SubBlockIfCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) => Condition.AppendEditFields(b);
    }

    public partial class SubBlockElseIfCommand
    {
        public override void AppendEditFields(CommandEditBuilder b) => Condition.AppendEditFields(b);
    }

    public partial class SubBlockElseCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Branch", () => "Default (else)");
        }
    }

    public partial class SubBlockEndIfCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Branch", () => "End of if-block");
        }
    }
}
