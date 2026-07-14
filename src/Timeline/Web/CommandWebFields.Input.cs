using System;

namespace HS2SandboxPlugin
{
    public partial class SimulateKeyCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("keyCombo", "Keys", () => _keyCombo ?? "", v => _keyCombo = v,
                "e.g. Ctrl+Shift+A; separate combos with ;");
        }
    }

    public partial class SimulateMouseCommand
    {
        private static readonly string[] ButtonLabels = { "Left", "Right", "Middle" };

        public override void AppendEditFields(CommandEditBuilder b)
        {
            string preview = _hasValue ? $"Btn {_button} @ ({_screenX}, {_screenY})" : "(not recorded)";
            b.ReadOnly("preview", "Position", () => preview);
            b.Dropdown("button", "Button", ButtonLabels, () => _button, i => _button = i);
            b.Text("x", "X", () => _screenX.ToString(), v =>
            {
                if (int.TryParse(v?.Trim(), out int x)) { _screenX = x; _hasValue = true; }
            });
            b.Text("y", "Y", () => _screenY.ToString(), v =>
            {
                if (int.TryParse(v?.Trim(), out int y)) { _screenY = y; _hasValue = true; }
            });
            b.Button("record", "Record", "Use Record in Studio to capture position");
        }
    }

    public partial class MoveMouseCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            string preview = _hasValue ? $"({_screenX}, {_screenY})" : "(not recorded)";
            b.ReadOnly("preview", "Position", () => preview);
            b.Text("x", "X", () => _screenX.ToString(), v =>
            {
                if (int.TryParse(v?.Trim(), out int x)) { _screenX = x; _hasValue = true; }
            });
            b.Text("y", "Y", () => _screenY.ToString(), v =>
            {
                if (int.TryParse(v?.Trim(), out int y)) { _screenY = y; _hasValue = true; }
            });
            b.Button("record", "Record", "Use Record in Studio to capture position");
        }
    }

    public partial class ScrollCommand
    {
        private static readonly string[] DirectionLabels = { "Up", "Down" };

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Cycle("direction", "Direction", DirectionLabels, () => _scrollUp ? 0 : 1, i => _scrollUp = i == 0);
        }
    }

    public partial class SoundCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Notification chime");
        }
    }

    public partial class ConfirmCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.ReadOnly("info", "Action", () => "Wait for user confirm");
            b.Toggle("refocus", "Refocus", () => _refocus, v => _refocus = v);
        }
    }
}
