using System;
using System.Linq;

namespace HS2SandboxPlugin
{
    public partial class StartTrackingCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Start CopyScript tracking");
        }
    }

    public partial class StopTrackingCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Stop CopyScript tracking");
        }
    }

    public partial class CopyRenameCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Toggle("overwriteExisting", "Overwrite", () => _overwriteExisting, v => _overwriteExisting = v);
        }
    }

    public partial class ClearTrackedFilesCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Clear tracked files");
        }
    }

    public partial class SetSourcePathCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("path", "Path", () => _path ?? "", v => _path = v);
        }
    }

    public partial class SetDestinationPathCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("path", "Path", () => _path ?? "", v => _path = v);
        }
    }

    public partial class SetNamePatternCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("pattern", "Pattern", () => _pattern ?? "", v => _pattern = v);
        }
    }

    public partial class SetCounterRuleCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("tagName", "Tag", () => _tagName ?? "", v => _tagName = v);
            b.Text("start", "Start", () => _startText ?? "", v =>
            {
                _startText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_startText, n => _startValue = n);
            });
            b.Text("increment", "Inc", () => _incrementText ?? "", v =>
            {
                _incrementText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_incrementText, n => _increment = n);
            });
            b.Text("step", "Step", () => _stepText ?? "", v =>
            {
                _stepText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_stepText, n => _step = n);
            });
            b.Toggle("useMax", "Max", () => _useMaxValue, v => _useMaxValue = v);
            if (_useMaxValue)
            {
                b.Text("max", "Max val", () => _maxText ?? "", v =>
                {
                    _maxText = v ?? "";
                    CommandWebFieldHelpers.ParseIntText(_maxText, n => _maxValue = n);
                });
            }
        }
    }

    public partial class SetBatchRuleCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("tagName", "Tag", () => _tagName ?? "", v => _tagName = v);
            b.Text("start", "Start", () => _startText ?? "", v =>
            {
                _startText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_startText, n => _startValue = n);
            });
            b.Text("increment", "Inc", () => _incrementText ?? "", v =>
            {
                _incrementText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_incrementText, n => _increment = n);
            });
            b.Text("step", "Step", () => _stepText ?? "", v =>
            {
                _stepText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_stepText, n => _step = n);
            });
            b.Toggle("useMax", "Max", () => _useMaxValue, v => _useMaxValue = v);
            if (_useMaxValue)
            {
                b.Text("max", "Max val", () => _maxText ?? "", v =>
                {
                    _maxText = v ?? "";
                    CommandWebFieldHelpers.ParseIntText(_maxText, n => _maxValue = n);
                });
            }
        }
    }

    public partial class SetListRuleCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("tagName", "Tag", () => _tagName ?? "", v => _tagName = v);
            b.Toggle("useListVariable", "From var", () => _useListVariable, v => _useListVariable = v);
            if (_useListVariable)
                b.Text("listVariableName", "List var", () => _listVariableName ?? "", v => _listVariableName = v);
            else
            {
                CommandWebFieldHelpers.ListText(b, "values", "Values",
                    () => GetEntries(),
                    SetEntries,
                    "One item per line. Uncheck with a [ ] prefix; [x] (or no prefix) is used by the timeline.");
            }
            b.Text("step", "Step", () => _stepText ?? "", v =>
            {
                _stepText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_stepText, n => _step = n);
            });
        }
    }

    public partial class WaitForEmptyScreenshotsCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Wait until screenshot queue is empty");
        }
    }

    public partial class ResolveOnIssueCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Resolve on CopyScript issue");
        }
    }

    public partial class ResolveOnCountCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("expectedCount", "Expected", () => _expectedCountText ?? "", v =>
            {
                _expectedCountText = v ?? "";
                CommandWebFieldHelpers.ParseIntText(_expectedCountText, n => _expectedCount = n);
            });
        }
    }
}
