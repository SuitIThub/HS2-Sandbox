using System;

namespace HS2SandboxPlugin
{
    public partial class GetVariableCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("sourceVariable", "From", () => _sourceVariable ?? "", v => _sourceVariable = v);
            b.Text("targetVariable", "To", () => _targetVariable ?? "", v => _targetVariable = v);
            b.Cycle("kind", "As", KindLabels, () => _targetKindIndex, i =>
            {
                _targetKindIndex = i;
                _targetKind = (VariableScalarKind)i;
            });
        }
    }

    public partial class CalcCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("leftOperand", "Left", () => _leftOperand ?? "", v => _leftOperand = v);
            b.Cycle("operator", "Op", OperatorSymbols, () => _operatorIndex, i => _operatorIndex = i);
            b.Text("rightOperand", "Right", () => _rightOperand ?? "", v => _rightOperand = v);
            b.Text("resultVariable", "Store in", () => _resultVariable ?? "", v => _resultVariable = v);
        }
    }

    public partial class StrReplaceCommand
    {
        private static readonly string[] ScopeLabels = { "All", "First" };

        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Text("find", "Find", () => _find ?? "", v => _find = v);
            b.Text("replace", "Replace", () => _replace ?? "", v => _replace = v);
            b.Cycle("scope", "Scope", ScopeLabels, () => _replaceAll ? 0 : 1, i => _replaceAll = i == 0);
        }
    }

    public partial class StrSplitCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("source", "Source", () => _source ?? "", v => _source = v);
            b.Text("separator", "Separator", () => _separator ?? "", v => _separator = v);
            b.Text("listVariableName", "List var", () => _listVariableName ?? "", v => _listVariableName = v);
        }
    }

    public partial class SetListCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            CommandWebFieldHelpers.ListText(b, "values", "Items", () => GetEntries(), SetEntries);
        }
    }

    public partial class RangeCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("variableName", "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Text("rangeText", "Range", () => _rangeText ?? "", v => _rangeText = v, "e.g. 1-10, 1,2,3");
            b.Cycle("mode", "Mode", ModeLabels, () => _modeIndex, i => _modeIndex = i);
        }
    }

    public partial class DictSetCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("dictName", "Dict", () => _dictName ?? "", v => _dictName = v);
            b.Text("key", "Key", () => _key ?? "", v => _key = v);
            b.Text("value", "Value", () => _value ?? "", v => _value = v);
        }
    }

    public partial class DictGetCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("dictName", "Dict", () => _dictName ?? "", v => _dictName = v);
            b.Text("key", "Key", () => _key ?? "", v => _key = v);
            b.Text("targetVariable", "Store in", () => _targetVariable ?? "", v => _targetVariable = v);
        }
    }

    public partial class ListApplyDictCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("sourceList", "Source", () => _sourceList ?? "", v => _sourceList = v);
            b.Text("dictName", "Dict", () => _dictName ?? "", v => _dictName = v);
            b.Text("targetList", "Target", () => _targetList ?? "", v => _targetList = v);
        }
    }

    public partial class ListInsertCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("listName", "List", () => _listName ?? "", v => _listName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _mode, i => _mode = i);
            if (_mode == 0)
                b.Text("index", "Index", () => _index ?? "", v => _index = v);
            b.Text("value", _mode == 3 ? "From" : "Value", () => _value ?? "", v => _value = v);
        }
    }

    public partial class ListRemoveCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            b.Text("listName", "List", () => _listName ?? "", v => _listName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _mode, i => _mode = i);
            if (_mode == 0)
                b.Text("operand", "Index", () => _operand ?? "", v => _operand = v);
            else if (_mode == 1)
                b.Text("operand", "Value", () => _operand ?? "", v => _operand = v);
        }
    }

    public partial class ListCommand
    {
        public override void AppendEditFields(CommandEditBuilder b)
        {
            bool mutate = _modeIndex >= 7;
            b.Text("variableName", mutate ? "List" : "Variable", () => _variableName ?? "", v => _variableName = v);
            b.Cycle("mode", "Mode", ModeLabels, () => _modeIndex, i => { _modeIndex = i; _subMode = 0; });

            if (_modeIndex == 4 || _modeIndex == 7)
            {
                b.Text("indexText", "Index", () => _indexText ?? "", v => _indexText = v);
                b.Toggle("oneBased", "1-based", () => _oneBased, v => _oneBased = v);
            }
            else if (_modeIndex == 6)
            {
                b.Text("valueText", "Find", () => _valueText ?? "", v => _valueText = v);
                b.Toggle("oneBased", "1-based", () => _oneBased, v => _oneBased = v);
            }
            else if (_modeIndex == 8)
            {
                b.Cycle("subMode", "Insert", InsertSubLabels, () => _subMode, i => _subMode = i);
                if (_subMode == 0)
                    b.Text("indexText", "Index", () => _indexText ?? "", v => _indexText = v);
                b.Text("valueText", _subMode == 3 ? "From list" : "Value", () => _valueText ?? "", v => _valueText = v);
            }
            else if (_modeIndex == 9)
            {
                b.Cycle("subMode", "Remove", RemoveSubLabels, () => _subMode, i => _subMode = i);
                if (_subMode == 0)
                    b.Text("indexText", "Index", () => _indexText ?? "", v => _indexText = v);
                else if (_subMode == 1)
                    b.Text("valueText", "Value", () => _valueText ?? "", v => _valueText = v);
            }

            if (_modeIndex == 7)
                b.Text("valueText", "Value", () => _valueText ?? "", v => _valueText = v);

            if (!mutate && _modeIndex != 6)
            {
                if (_modeIndex != 4)
                    b.Toggle("useListVariable", "List var", () => _useListVariable, v => _useListVariable = v);
                if (_useListVariable || _modeIndex == 4)
                    b.Text("listVariableName", "List name", () => _listVariableName ?? "", v => _listVariableName = v);
                else if (_modeIndex < 7)
                    CommandWebFieldHelpers.ListText(b, "values", "Items", () => GetEntries(), SetEntries);
            }
        }
    }
}
