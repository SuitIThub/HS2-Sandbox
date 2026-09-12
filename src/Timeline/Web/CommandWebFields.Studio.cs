using System;

namespace HS2SandboxPlugin
{
    public partial class ScreenshotAlphaModeCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("modeName", "Mode", () => _modeName ?? "", v => _modeName = v);
        }
    }

    public partial class ScreenshotResolutionCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("width", "Width", () => _widthText ?? "", v => _widthText = v);
            b.Text("height", "Height", () => _heightText ?? "", v => _heightText = v);
        }
    }

    public partial class ScreenshotSavePathCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("relativePath", "Rel path", () => _relativePath ?? "", v => _relativePath = v);
        }
    }

    public partial class ScreenshotAltPathVarCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("relativePath", "Rel path", () => _relativePath ?? "", v => _relativePath = v);
            b.ReadOnly("hint", "Note", () => "Used when Screenshot Alt path is enabled");
        }
    }

    public partial class ScreenshotCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Toggle("useAltPath", "Alt path", () => _useAltPath, v => _useAltPath = v);
            b.Toggle("copyScriptCheck", "CopyScript Check", () => _copyScriptCheck, v => _copyScriptCheck = v);
        }
    }

    public partial class PoseLibraryCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("name", "Name", () => _name ?? "", v => _name = v);
            b.Text("grp", "Group", () => _grp ?? "", v => _grp = v);
            b.Text("target", "Target", () => _target ?? "", v => _target = v);
        }
    }

    public partial class PoseApplyCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("path", "Path", () => _path ?? "", v => _path = v);
            b.Toggle("useCharacter", "Character", () => _useCharacter, v => _useCharacter = v);
            if (_useCharacter)
                b.Text("characterName", "Name", () => _characterName ?? "", v => _characterName = v);
        }
    }

    public partial class PoseApplyGroupCommand
    {
        private static readonly string[] SourceLabels = { "Inline list", "From variable" };

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("groupPath", "Group", () => _groupPath ?? "", v => _groupPath = v);
            b.Toggle("useCharacters", "Characters", () => _useCharacters, v => _useCharacters = v);
            if (_useCharacters)
            {
                b.Cycle("source", "Source", SourceLabels, () => _fromVariable ? 1 : 0, i => _fromVariable = i == 1);
                if (_fromVariable)
                    b.Text("listVariableName", "List var", () => _listVariableName ?? "", v => _listVariableName = v);
                else
                    CommandWebFieldHelpers.ListText(b, "inlineNames", "Names", () => GetInlineEntries(), SetInlineEntries);
            }
        }
    }

    public partial class LineOfSightCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Dropdown("mode", "Mode", WebModeOptions,
                () =>
                {
                    int idx = IndexOfModeKey(_modeKey);
                    return idx >= 0 ? idx + 1 : 0;
                },
                i =>
                {
                    if (i >= 1 && i <= ModeKeys.Length)
                        _modeKey = ModeKeys[i - 1];
                });
            b.Text("modeKey", "Key / var", () => _modeKey ?? "", v => _modeKey = v,
                "Front, Follow, Avert, Fixed, Adjust, 0–4, [var], or a string variable name");
        }
    }

    public partial class AccessoryStateCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            string[] opts = CommandWebFieldHelpers.BuildAccessorySlotOptions();
            b.Dropdown("slot", "Slot", opts,
                () => CommandWebFieldHelpers.IndexOfOption(opts, _slotKey),
                i => { if (i >= 0 && i < opts.Length) _slotKey = opts[i]; });
            b.Cycle("state", "State", StateLabels, () => _stateIndex, i => _stateIndex = i);
        }
    }

    public partial class GdcWardrobeStateCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Cycle("state", "All layers", StateLabels, () => _stateIndex, i => _stateIndex = i);
        }
    }

    public partial class OutfitRotateCommand
    {
        private static readonly string[] DirectionLabels = { "Previous", "Next" };

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Cycle("direction", "Outfit", DirectionLabels, () => _usePrev ? 0 : 1, i => _usePrev = i == 0);
        }
    }

    public partial class OutfitByNameCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("name", "Name", () => _name ?? "", v => _name = v);
            b.Toggle("isFile", "File", () => _isFile, v => _isFile = v);
            b.Toggle("reload", "Reload", () => _reload, v => _reload = v);
        }
    }

    public partial class GetFashionCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Store in", () => _variableName ?? "", v => _variableName = v);
        }
    }

    public partial class SetCameraByNameCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("cameraName", "Name", () => _cameraName ?? "", v => _cameraName = v);
        }
    }

    public partial class SelectObjectByNameCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("objectName", "Object", () => _objectName ?? "", v => _objectName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _mode, i => _mode = i);
        }
    }

    public partial class SetObjectVisibleByNameCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("objectName", "Object", () => _objectName ?? "", v => _objectName = v);
            b.Text("visibleText", "Visible", () => _visibleText ?? "", v => _visibleText = v, "true/false or variable");
        }
    }

    public partial class ReplaceCharaCardCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("cardPath", "Card PNG", () => _cardPath ?? "", v => _cardPath = v);
            b.Button("browse", "Browse", "Use Browse in Studio for file picker");
        }
    }

    public partial class LoadCoordinateCardCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("coordinatePath", "Coord PNG", () => _coordinatePath ?? "", v => _coordinatePath = v);
            b.Button("browse", "Browse", "Use Browse in Studio for file picker");
        }
    }
}
