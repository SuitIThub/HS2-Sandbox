using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Operates on a list. Read modes (next/rev/first/last/get/length/find) read from an inline list or a
    /// list variable and write a result into the target variable. Mutate modes (set/insert/remove) modify a
    /// list variable in place. The legacy "list_insert" and "list_remove" commands are folded in here as the
    /// insert and remove modes (migrated automatically on load).
    /// </summary>
    public partial class ListCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';
        private const char ValuesSeparator = '\u0002';

        public override string TypeId => "list";

        // Read modes write a result into _variableName. Mutate modes (>= ModeSet) modify the list variable named by _variableName.
        private const int ModeNext = 0;
        private const int ModeRev = 1;
        private const int ModeFirst = 2;
        private const int ModeLast = 3;
        private const int ModeGet = 4;
        private const int ModeLength = 5;
        private const int ModeFind = 6;
        private const int ModeSet = 7;
        private const int ModeInsert = 8;
        private const int ModeRemove = 9;
        private static readonly string[] ModeLabels = { "next", "rev", "first", "last", "get", "length", "find", "set", "insert", "remove" };
        private static readonly string ModeTooltip =
            "next: advance through values (cycles)\nrev: advance from last to first\nfirst: always the first value\nlast: always the last value\nget: read the value at a specific index\nlength: store the number of items in the list\nfind: store the index of a value (-1 if absent)\nset: replace the element at an index with a new value\ninsert: add a value (at index / append / prepend / extend from another list)\nremove: remove an element (by index / by value / clear the whole list)";

        // Insert sub-mode: 0 at index, 1 append, 2 prepend, 3 extend (append contents of another list).
        private static readonly string[] InsertSubLabels = { "At index", "Append", "Prepend", "Extend" };
        // Remove sub-mode: 0 by index, 1 by value, 2 clear (empty the list).
        private static readonly string[] RemoveSubLabels = { "By Index", "By Value", "Clear" };

        private string _variableName = "";
        private readonly List<TimelineListEntry> _values = new List<TimelineListEntry>();
        private bool _useListVariable;
        private string _listVariableName = "";
        private int _modeIndex;
        private int _subMode;            // insert/remove sub-mode
        private string _indexText = "0"; // get/set/insert(at index)/remove(by index): index into the list (interpolatable)
        private string _valueText = "";  // find (search value) / set (new value) / insert (value or extend source list) / remove (by value)
        private bool _oneBased;          // get/set: treat the index as 1-based instead of 0-based

        private bool IsMutateMode => _modeIndex >= ModeSet;

        public override string GetDisplayLabel()
        {
            int m = Mathf.Clamp(_modeIndex, 0, ModeLabels.Length - 1);
            if (m == ModeInsert) return $"List (insert: {InsertSubLabels[Mathf.Clamp(_subMode, 0, InsertSubLabels.Length - 1)]})";
            if (m == ModeRemove) return $"List (remove: {RemoveSubLabels[Mathf.Clamp(_subMode, 0, RemoveSubLabels.Length - 1)]})";
            return $"List ({ModeLabels[m]})";
        }

        /// <summary>True when the value source is a list variable. The "get" mode always uses a list variable. Mutate modes never use this (they target the list named by the Variable field).</summary>
        private bool UsesListVariable => !IsMutateMode && (_useListVariable || _modeIndex == ModeGet);

        /// <summary>For the list editor window. Returns the stored entries including unchecked items.</summary>
        public IReadOnlyList<TimelineListEntry> GetEntries() => _values;

        /// <summary>For the list editor window. Replaces the list with the given entries.</summary>
        public void SetEntries(IReadOnlyList<TimelineListEntry> values)
        {
            TimelineListEntry.Replace(_values, values);
        }

        /// <summary>Preview string for the command row: enabled values joined with "; ", truncated.</summary>
        public string GetValuesPreview(int maxLength = 40)
        {
            return TimelineListEntry.Preview(_values, maxLength);
        }

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            bool mutate = IsMutateMode;

            GUILayout.BeginHorizontal();
            GUILayout.Label(mutate ? "List" : "Variable", GUILayout.Width(48));
            _variableName = GUILayout.TextField(_variableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(false));
            if (GUILayout.Button(new GUIContent(ModeLabels[_modeIndex], ModeTooltip), GUILayout.Width(52)))
            {
                _modeIndex = (_modeIndex + 1) % ModeLabels.Length;
                _subMode = 0;
            }

            if (_modeIndex == ModeGet || _modeIndex == ModeSet)
            {
                GUILayout.Label("Idx", GUILayout.Width(24));
                _indexText = GUILayout.TextField(_indexText ?? "", GUILayout.Width(44));
                _oneBased = GUILayout.Toggle(_oneBased, new GUIContent("1-based", "Off: index starts at 0\nOn: index starts at 1"), GUILayout.Width(60));
            }
            else if (_modeIndex == ModeFind)
            {
                GUILayout.Label("Find", GUILayout.Width(30));
                _valueText = GUILayout.TextField(_valueText ?? "", GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
                _oneBased = GUILayout.Toggle(_oneBased, new GUIContent("1-based", "Off: first index is 0\nOn: first index is 1"), GUILayout.Width(60));
            }
            else if (_modeIndex == ModeInsert)
            {
                if (GUILayout.Button(InsertSubLabels[Mathf.Clamp(_subMode, 0, InsertSubLabels.Length - 1)], GUILayout.Width(70)))
                    _subMode = (_subMode + 1) % InsertSubLabels.Length;
                if (_subMode == 0)
                {
                    GUILayout.Label("Idx", GUILayout.Width(24));
                    _indexText = GUILayout.TextField(_indexText ?? "", GUILayout.Width(44));
                }
            }
            else if (_modeIndex == ModeRemove)
            {
                if (GUILayout.Button(RemoveSubLabels[Mathf.Clamp(_subMode, 0, RemoveSubLabels.Length - 1)], GUILayout.Width(70)))
                    _subMode = (_subMode + 1) % RemoveSubLabels.Length;
                if (_subMode == 0)
                {
                    GUILayout.Label("Idx", GUILayout.Width(24));
                    _indexText = GUILayout.TextField(_indexText ?? "", GUILayout.Width(44));
                }
            }

            // Read modes choose a source (inline list or list variable). "get" always uses a list variable.
            if (!mutate)
            {
                if (_modeIndex != ModeGet)
                    _useListVariable = GUILayout.Toggle(_useListVariable, "List var", GUILayout.Width(56));
                if (UsesListVariable)
                {
                    GUILayout.Label("Var", GUILayout.Width(20));
                    _listVariableName = GUILayout.TextField(_listVariableName ?? "", GUILayout.Width(100));
                }
                else
                {
                    if (GUILayout.Button("Edit list...", GUILayout.Width(70)))
                        ctx.OpenListEditor?.Invoke(() => _values, SetEntries);
                    GUILayout.Label(GetValuesPreview(40), GUILayout.MinWidth(60), GUILayout.ExpandWidth(true));
                }
            }
            GUILayout.EndHorizontal();

            // Mutate modes that need a value get a dedicated second row.
            if (_modeIndex == ModeSet
                || (_modeIndex == ModeInsert)
                || (_modeIndex == ModeRemove && _subMode == 1))
            {
                GUILayout.BeginHorizontal();
                string valueLabel = (_modeIndex == ModeInsert && _subMode == 3) ? "From" : "Value";
                GUILayout.Label(valueLabel, GUILayout.Width(48));
                _valueText = GUILayout.TextField(_valueText ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
                GUILayout.EndHorizontal();
            }
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) { onComplete(); return; }

            if (IsMutateMode)
            {
                ExecuteMutate(ctx, onComplete);
                return;
            }

            var list = UsesListVariable
                ? ctx.Variables.GetList(ctx.Variables.Interpolate(_listVariableName ?? "").Trim())
                : TimelineListEntry.EnabledValues(_values);

            string key = _variableName.Trim();

            if (_modeIndex == ModeLength)
            {
                // Valid even for an empty list (length 0); stored as a number.
                ctx.Variables.SetIntExclusive(key, list.Count);
                onComplete();
                return;
            }

            if (_modeIndex == ModeFind)
            {
                string needle = ctx.Variables.Interpolate(_valueText ?? "");
                int found = list.IndexOf(needle);
                if (found >= 0 && _oneBased) found += 1;
                ctx.Variables.SetIntExclusive(key, found); // -1 when not found
                onComplete();
                return;
            }

            if (list.Count == 0) { onComplete(); return; }

            string value;
            switch (_modeIndex)
            {
                case ModeFirst:
                    value = list[0];
                    break;
                case ModeLast:
                    value = list[list.Count - 1];
                    break;
                case ModeGet: // read the value at an explicit index
                {
                    string idxRaw = ctx.Variables.Interpolate(_indexText ?? "").Trim();
                    if (!int.TryParse(idxRaw, out int gi))
                    {
                        SandboxServices.Log.LogWarning($"List (get): index \"{idxRaw}\" is not a number.");
                        onComplete();
                        return;
                    }
                    if (_oneBased) gi -= 1;
                    if (gi < 0 || gi >= list.Count)
                    {
                        SandboxServices.Log.LogWarning($"List (get): index {(_oneBased ? gi + 1 : gi)} is out of range (list has {list.Count} item(s)).");
                        onComplete();
                        return;
                    }
                    value = list[gi];
                    break;
                }
                default: // next / rev — advance a per-variable index (cycling)
                {
                    int index = ctx.ListIndices.TryGetValue(key, out int idx) ? idx : 0;
                    int pos = index % list.Count;
                    if (_modeIndex == ModeRev) pos = list.Count - 1 - pos; // rev: last → first
                    value = list[pos];
                    ctx.ListIndices[key] = index + 1;
                    break;
                }
            }
            ctx.Variables.SetString(key, value);
            onComplete();
        }

        private void ExecuteMutate(TimelineContext ctx, Action onComplete)
        {
            string listName = ctx.Variables.Interpolate(_variableName ?? "").Trim();
            if (string.IsNullOrEmpty(listName))
            {
                SandboxServices.Log.LogWarning("List (mutate): list name is empty.");
                onComplete();
                return;
            }

            List<TimelineListEntry> entries = ctx.Variables.GetListEntries(listName);

            switch (_modeIndex)
            {
                case ModeSet:
                {
                    if (!ctx.Variables.TryResolveIntOperand(_indexText ?? "0", out int idx))
                    {
                        ctx.PendingResolveCallback = () => ExecuteMutate(ctx, onComplete);
                        return;
                    }
                    if (_oneBased) idx -= 1;
                    int enabledCount = TimelineListEntry.EnabledCount(entries);
                    if (idx >= 0 && idx < enabledCount)
                        TimelineListEntry.SetEnabledAt(entries, idx, ctx.Variables.Interpolate(_valueText ?? ""));
                    else
                        SandboxServices.Log.LogWarning($"List (set): index {(_oneBased ? idx + 1 : idx)} out of range (list '{listName}' has {enabledCount} element(s)).");
                    break;
                }
                case ModeInsert:
                {
                    string value = ctx.Variables.Interpolate(_valueText ?? "");
                    switch (_subMode)
                    {
                        case 1: // append
                            TimelineListEntry.AppendEnabled(entries, value);
                            break;
                        case 2: // prepend
                            TimelineListEntry.PrependEnabled(entries, value);
                            break;
                        case 3: // extend (append contents of another list named by value)
                            string srcName = value.Trim();
                            if (string.IsNullOrEmpty(srcName))
                                SandboxServices.Log.LogWarning("List (insert/extend): source list name is empty.");
                            else
                                TimelineListEntry.ExtendEnabled(entries, ctx.Variables.GetList(srcName));
                            break;
                        default: // at index
                            if (!ctx.Variables.TryResolveIntOperand(_indexText ?? "0", out int ii))
                            {
                                ctx.PendingResolveCallback = () => ExecuteMutate(ctx, onComplete);
                                return;
                            }
                            int enabledCount = TimelineListEntry.EnabledCount(entries);
                            ii = Math.Max(0, Math.Min(ii, enabledCount));
                            TimelineListEntry.InsertEnabledAt(entries, ii, value);
                            break;
                    }
                    break;
                }
                case ModeRemove:
                {
                    switch (_subMode)
                    {
                        case 2: // clear
                            entries.Clear();
                            break;
                        case 1: // by value
                            string v = ctx.Variables.Interpolate(_valueText ?? "");
                            if (!TimelineListEntry.RemoveEnabledValue(entries, v))
                                SandboxServices.Log.LogWarning($"List (remove): value \"{v}\" not found in list '{listName}'.");
                            break;
                        default: // by index
                            if (!ctx.Variables.TryResolveIntOperand(_indexText ?? "0", out int ri))
                            {
                                ctx.PendingResolveCallback = () => ExecuteMutate(ctx, onComplete);
                                return;
                            }
                            int enabledCount = TimelineListEntry.EnabledCount(entries);
                            if (!TimelineListEntry.RemoveEnabledAt(entries, ri))
                                SandboxServices.Log.LogWarning($"List (remove): index {ri} out of range (list '{listName}' has {enabledCount} element(s)).");
                            break;
                    }
                    break;
                }
            }

            ctx.Variables.SetListEntries(listName, entries);
            onComplete();
        }

        public override void SimulateVariableEffects(TimelineVariableStore store)
        {
            if (string.IsNullOrWhiteSpace(_variableName)) return;

            if (IsMutateMode)
            {
                string listName = store.Interpolate(_variableName ?? "").Trim();
                if (string.IsNullOrEmpty(listName)) return;
                List<TimelineListEntry> list = store.GetListEntries(listName);
                switch (_modeIndex)
                {
                    case ModeSet:
                    {
                        int idx = store.ResolveIntOperand(_indexText ?? "0");
                        if (_oneBased) idx -= 1;
                        if (idx >= 0 && idx < TimelineListEntry.EnabledCount(list))
                            TimelineListEntry.SetEnabledAt(list, idx, store.Interpolate(_valueText ?? ""));
                        break;
                    }
                    case ModeInsert:
                    {
                        string value = store.Interpolate(_valueText ?? "");
                        switch (_subMode)
                        {
                            case 1: TimelineListEntry.AppendEnabled(list, value); break;
                            case 2: TimelineListEntry.PrependEnabled(list, value); break;
                            case 3:
                                string srcName = value.Trim();
                                if (!string.IsNullOrEmpty(srcName)) TimelineListEntry.ExtendEnabled(list, store.GetList(srcName));
                                break;
                            default:
                                int enabledCount = TimelineListEntry.EnabledCount(list);
                                int ii = Math.Max(0, Math.Min(store.ResolveIntOperand(_indexText ?? "0"), enabledCount));
                                TimelineListEntry.InsertEnabledAt(list, ii, value);
                                break;
                        }
                        break;
                    }
                    case ModeRemove:
                    {
                        switch (_subMode)
                        {
                            case 2: list.Clear(); break;
                            case 1: TimelineListEntry.RemoveEnabledValue(list, store.Interpolate(_valueText ?? "")); break;
                            default:
                                TimelineListEntry.RemoveEnabledAt(list, store.ResolveIntOperand(_indexText ?? "0"));
                                break;
                        }
                        break;
                    }
                }
                store.SetListEntries(listName, list);
                return;
            }

            var srcList = UsesListVariable
                ? store.GetList(store.Interpolate(_listVariableName ?? "").Trim())
                : TimelineListEntry.EnabledValues(_values);
            // Register the variable even when the list is empty (e.g. sourced from a design-time
            // placeholder list), so downstream commands don't falsely report it as unknown.
            if (_modeIndex == ModeLength)
            {
                store.SetIntExclusive(_variableName.Trim(), srcList.Count);
            }
            else if (_modeIndex == ModeFind)
            {
                string needle = store.Interpolate(_valueText ?? "");
                int found = srcList.IndexOf(needle);
                if (found >= 0 && _oneBased) found += 1;
                store.SetIntExclusive(_variableName.Trim(), found);
            }
            else
            {
                store.SetString(_variableName.Trim(), srcList.Count > 0 ? srcList[0] : "");
            }
        }

        public override string SerializePayload()
        {
            string Esc(string s) => (s ?? "").Replace("\u0001", "").Replace("\u0002", "");
            string name = Esc(_variableName);
            string valuesPayload = TimelineListEntry.JoinPayload(_values, ValuesSeparator);
            string useListVar = _useListVariable ? "1" : "0";
            string listVarName = Esc(_listVariableName);
            return name + PayloadSeparator + valuesPayload + PayloadSeparator + useListVar + PayloadSeparator + listVarName + PayloadSeparator + _modeIndex
                + PayloadSeparator + (_indexText ?? "0") + PayloadSeparator + (_oneBased ? "1" : "0")
                + PayloadSeparator + _subMode + PayloadSeparator + Esc(_valueText);
        }

        public override void DeserializePayload(string payload)
        {
            _variableName = "";
            _values.Clear();
            _useListVariable = false;
            _listVariableName = "";
            _modeIndex = 0;
            _subMode = 0;
            _indexText = "0";
            _valueText = "";
            _oneBased = false;
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 1) _variableName = p[0] ?? "";
            if (p.Length >= 2)
                TimelineListEntry.Replace(_values, TimelineListEntry.SplitPayload(p[1], ValuesSeparator));
            if (p.Length >= 3) _useListVariable = (p[2] ?? "") == "1";
            if (p.Length >= 4) _listVariableName = p[3] ?? "";
            if (p.Length >= 5 && int.TryParse(p[4], out int m) && m >= 0 && m < ModeLabels.Length) _modeIndex = m;
            if (p.Length >= 6) _indexText = p[5] ?? "0";
            if (p.Length >= 7) _oneBased = (p[6] ?? "") == "1";
            if (p.Length >= 8 && int.TryParse(p[7], out int sm) && sm >= 0) _subMode = sm;
            if (p.Length >= 9) _valueText = p[8] ?? "";
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_variableName))
                return IsMutateMode ? "List name is empty" : "Variable name is empty";

            if (IsMutateMode)
            {
                if (_modeIndex == ModeSet)
                {
                    if (vars != null && !string.IsNullOrWhiteSpace(_indexText) && !vars.IsValidIntOperand(_indexText)) return "Invalid index";
                }
                else if (_modeIndex == ModeInsert)
                {
                    if (_subMode == 0 && vars != null && !string.IsNullOrWhiteSpace(_indexText) && !vars.IsValidIntOperand(_indexText)) return "Invalid index";
                    if (_subMode == 3 && string.IsNullOrWhiteSpace(_valueText)) return "Source list name is empty";
                }
                else if (_modeIndex == ModeRemove)
                {
                    if (_subMode == 0 && vars != null && !string.IsNullOrWhiteSpace(_indexText) && !vars.IsValidIntOperand(_indexText)) return "Invalid index";
                }
                return null;
            }

            if (UsesListVariable)
            {
                string listVar = (vars?.Interpolate(_listVariableName ?? "") ?? "").Trim();
                if (string.IsNullOrEmpty(listVar)) return "List variable name is empty";
                if (vars != null && !vars.HasList(listVar)) return $"List variable \"{listVar}\" not found";
            }
            else if (_modeIndex != ModeLength && _modeIndex != ModeFind && TimelineListEntry.EnabledCount(_values) == 0)
            {
                return "Values list is empty";
            }
            if (_modeIndex == ModeGet)
            {
                if (string.IsNullOrWhiteSpace(_indexText)) return "Index is empty";
                if (vars != null && !vars.IsValidInterpolation(_indexText ?? "")) return "Unknown variable in index";
            }
            return null;
        }

        // ── Legacy migration ──────────────────────────────────────────────────────
        // The old "list_insert" and "list_remove" commands are now the insert/remove modes here.
        // These helpers translate their saved payloads into a "list" payload so old timelines load unchanged.

        /// <summary>Builds a "list" payload that mutates the given list variable. Used by legacy migration.</summary>
        private static string BuildMutatePayload(string targetListVar, int modeIndex, int subMode, string indexText, string valueText)
        {
            string Esc(string s) => (s ?? "").Replace("\u0001", "").Replace("\u0002", "");
            // name | values | useListVar | listVarName | modeIndex | indexText | oneBased | subMode | valueText
            return Esc(targetListVar) + PayloadSeparator + "" + PayloadSeparator + "0" + PayloadSeparator + "" + PayloadSeparator + modeIndex
                + PayloadSeparator + (indexText ?? "0") + PayloadSeparator + "0" + PayloadSeparator + subMode + PayloadSeparator + Esc(valueText);
        }

        /// <summary>Converts a legacy "list_insert" payload (listName | value | mode | index) into a "list" payload.</summary>
        public static string MigrateInsertPayload(string oldPayload)
        {
            string[] p = (oldPayload ?? "").Split(PayloadSeparator);
            string listName = p.Length >= 1 ? p[0] : "";
            string value    = p.Length >= 2 ? p[1] : "";
            int subMode     = (p.Length >= 3 && int.TryParse(p[2], out int m)) ? m : 0; // 0 at index, 1 append, 2 prepend, 3 extend
            string index    = p.Length >= 4 ? p[3] : "0";
            return BuildMutatePayload(listName, ModeInsert, subMode, index, value);
        }

        /// <summary>Converts a legacy "list_remove" payload (listName | mode | operand) into a "list" payload.</summary>
        public static string MigrateRemovePayload(string oldPayload)
        {
            string[] p = (oldPayload ?? "").Split(PayloadSeparator);
            string listName = p.Length >= 1 ? p[0] : "";
            int subMode     = (p.Length >= 2 && int.TryParse(p[1], out int m)) ? m : 0; // 0 by index, 1 by value, 2 clear
            string operand  = p.Length >= 3 ? p[2] : "";
            string index = subMode == 0 ? operand : "0";
            string value = subMode == 1 ? operand : "";
            return BuildMutatePayload(listName, ModeRemove, subMode, index, value);
        }
    }
}
