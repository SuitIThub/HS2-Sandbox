using System;
using System.Collections.Generic;
using System.Globalization;
using System.Text;
using System.Text.RegularExpressions;

namespace HS2SandboxPlugin
{
    /// <summary>Scalar kinds used by set/get and conversions (string, int, bool).</summary>
    public enum VariableScalarKind
    {
        String,
        Int,
        Bool
    }

    /// <summary>
    /// Central store for timeline variables (string, integer, bool, list, dictionary). One instance per timeline run.
    /// Variable names are case-insensitive. Variables are created on first set.
    /// String fields support interpolation: [varName] is replaced by the variable's value (string or int).
    /// Dictionary values are stored as strings internally; cast to int on read where requested.
    /// </summary>
    public class TimelineVariableStore
    {
        /// <summary>Matches [varName] for interpolation. Variable name is group 1.</summary>
        private static readonly Regex InterpolationPattern = new Regex(@"\[([^\]]*)\]", RegexOptions.Compiled);
        private readonly Dictionary<string, string> _strings = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, int> _ints = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, bool> _bools = new Dictionary<string, bool>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<TimelineListEntry>> _lists = new Dictionary<string, List<TimelineListEntry>>(StringComparer.OrdinalIgnoreCase);
        private readonly Dictionary<string, List<TimelineDictEntry>> _dicts = new Dictionary<string, List<TimelineDictEntry>>(StringComparer.OrdinalIgnoreCase);

        public void SetString(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) return;
            _strings[name.Trim()] = value ?? "";
        }

        public string GetString(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            return _strings.TryGetValue(name.Trim(), out var v) ? v : "";
        }

        public bool HasString(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _strings.ContainsKey(name.Trim());
        }

        public void SetInt(string name, int value)
        {
            if (string.IsNullOrEmpty(name)) return;
            _ints[name.Trim()] = value;
        }

        public int GetInt(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            return _ints.TryGetValue(name.Trim(), out var v) ? v : 0;
        }

        public bool HasInt(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _ints.ContainsKey(name.Trim());
        }

        public void SetBool(string name, bool value)
        {
            if (string.IsNullOrEmpty(name)) return;
            _bools[name.Trim()] = value;
        }

        public bool GetBool(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _bools.TryGetValue(name.Trim(), out var v) && v;
        }

        public bool HasBool(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _bools.ContainsKey(name.Trim());
        }

        /// <summary>Clears other scalar slots for this name so only one of string/int/bool exists.</summary>
        public void SetStringExclusive(string name, string value)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _ints.Remove(k);
            _bools.Remove(k);
            _strings[k] = value ?? "";
        }

        public void SetIntExclusive(string name, int value)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _bools.Remove(k);
            _ints[k] = value;
        }

        public void SetBoolExclusive(string name, bool value)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _ints.Remove(k);
            _bools[k] = value;
        }

        public void SetList(string name, IReadOnlyList<string> values)
        {
            SetListEntries(name, TimelineListEntry.FromStrings(values, enabled: true));
        }

        /// <summary>Replaces the list including per-item enabled flags (unchecked items stay stored but are hidden from <see cref="GetList"/>).</summary>
        public void SetListEntries(string name, IReadOnlyList<TimelineListEntry> entries)
        {
            if (string.IsNullOrEmpty(name)) return;
            var list = new List<TimelineListEntry>();
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                    list.Add(new TimelineListEntry(entries[i].Value ?? "", entries[i].Enabled));
            }
            _lists[name.Trim()] = list;
        }

        /// <summary>Clears string/int/bool/dict for this name, then sets the list variable.</summary>
        public void SetListExclusive(string name, IReadOnlyList<string> values)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _ints.Remove(k);
            _bools.Remove(k);
            _dicts.Remove(k);
            SetList(k, values);
        }

        public void SetListEntriesExclusive(string name, IReadOnlyList<TimelineListEntry> entries)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _ints.Remove(k);
            _bools.Remove(k);
            _dicts.Remove(k);
            SetListEntries(k, entries);
        }

        /// <summary>Enabled items only — what timeline commands iterate. Unchecked entries are omitted.</summary>
        public List<string> GetList(string name)
        {
            return TimelineListEntry.EnabledValues(GetListEntries(name));
        }

        /// <summary>Full list including unchecked items, for editors.</summary>
        public List<TimelineListEntry> GetListEntries(string name)
        {
            if (string.IsNullOrEmpty(name)) return new List<TimelineListEntry>();
            return _lists.TryGetValue(name.Trim(), out var list)
                ? new List<TimelineListEntry>(list)
                : new List<TimelineListEntry>();
        }

        public bool HasList(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _lists.ContainsKey(name.Trim());
        }

        // ── Dict ────────────────────────────────────────────────────────────────

        /// <summary>Replaces the entire dictionary variable with the given contents (all keys enabled). Creates it if absent.</summary>
        public void SetDict(string name, Dictionary<string, string> value)
        {
            var entries = new List<TimelineDictEntry>();
            if (value != null)
            {
                foreach (var kv in value)
                {
                    string k = (kv.Key ?? "").Trim();
                    if (k.Length > 0)
                        entries.Add(new TimelineDictEntry(k, kv.Value ?? "", true));
                }
            }
            SetDictEntries(name, entries);
        }

        /// <summary>Replaces the dictionary including per-key enabled flags.</summary>
        public void SetDictEntries(string name, IReadOnlyList<TimelineDictEntry> entries)
        {
            if (string.IsNullOrEmpty(name)) return;
            var list = new List<TimelineDictEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    string k = (entries[i].Key ?? "").Trim();
                    if (k.Length == 0 || !seen.Add(k)) continue;
                    list.Add(new TimelineDictEntry(k, entries[i].Value ?? "", entries[i].Enabled));
                }
            }
            _dicts[name.Trim()] = list;
        }

        /// <summary>Clears string/int/bool/list for this name, then sets the dict variable.</summary>
        public void SetDictExclusive(string name, Dictionary<string, string> value)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _ints.Remove(k);
            _bools.Remove(k);
            _lists.Remove(k);
            SetDict(k, value);
        }

        public void SetDictEntriesExclusive(string name, IReadOnlyList<TimelineDictEntry> entries)
        {
            if (string.IsNullOrEmpty(name)) return;
            string k = name.Trim();
            _strings.Remove(k);
            _ints.Remove(k);
            _bools.Remove(k);
            _lists.Remove(k);
            SetDictEntries(k, entries);
        }

        /// <summary>Sets a single key inside a dictionary variable. The dictionary is created if it does not exist. The key is enabled.</summary>
        public void SetDictValue(string name, string key, string value)
        {
            if (string.IsNullOrEmpty(name)) return;
            string trimmedName = name.Trim();
            string k = (key ?? "").Trim();
            if (!_dicts.TryGetValue(trimmedName, out var list))
            {
                list = new List<TimelineDictEntry>();
                _dicts[trimmedName] = list;
            }
            for (int i = 0; i < list.Count; i++)
            {
                if (string.Equals(list[i].Key, k, StringComparison.OrdinalIgnoreCase))
                {
                    list[i] = new TimelineDictEntry(k, value ?? "", true);
                    return;
                }
            }
            list.Add(new TimelineDictEntry(k, value ?? "", true));
        }

        /// <summary>Returns the raw string value for the given key, or empty string if the dict or key is absent (or unchecked).</summary>
        public string GetDictValue(string name, string key)
        {
            TryGetDictValue(name, key, out string v);
            return v ?? "";
        }

        /// <summary>
        /// Tries to read a key from a dictionary variable. Unchecked keys are treated as absent.
        /// When the dict variable itself is missing, <paramref name="value"/> is "" (same as before).
        /// When the dict exists but the key is absent or unchecked, <paramref name="value"/> is null
        /// so <c>value ?? key</c> in List Apply Dict keeps the original key.
        /// </summary>
        public bool TryGetDictValue(string name, string key, out string value)
        {
            value = "";
            if (string.IsNullOrEmpty(name)) return false;
            if (!_dicts.TryGetValue(name.Trim(), out var list)) return false;
            string k = key ?? "";
            for (int i = 0; i < list.Count; i++)
            {
                if (!string.Equals(list[i].Key, k, StringComparison.OrdinalIgnoreCase)) continue;
                if (!list[i].Enabled)
                {
                    value = null!;
                    return false;
                }
                value = list[i].Value ?? "";
                return true;
            }
            value = null!;
            return false;
        }

        /// <summary>Enabled entries only — what timeline commands see.</summary>
        public Dictionary<string, string> GetDict(string name)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            foreach (var e in GetDictEntries(name))
            {
                if (e.Enabled && !string.IsNullOrEmpty(e.Key))
                    dict[e.Key] = e.Value ?? "";
            }
            return dict;
        }

        /// <summary>Full dictionary including unchecked keys, for editors.</summary>
        public List<TimelineDictEntry> GetDictEntries(string name)
        {
            if (string.IsNullOrEmpty(name)) return new List<TimelineDictEntry>();
            return _dicts.TryGetValue(name.Trim(), out var list)
                ? new List<TimelineDictEntry>(list)
                : new List<TimelineDictEntry>();
        }

        public bool HasDict(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            return _dicts.ContainsKey(name.Trim());
        }

        public IEnumerable<(string name, Dictionary<string, string> value)> GetAllDicts()
        {
            foreach (var kv in _dicts)
                yield return (kv.Key, GetDict(kv.Key));
        }

        public IEnumerable<(string name, List<TimelineDictEntry> value)> GetAllDictEntries()
        {
            foreach (var kv in _dicts)
                yield return (kv.Key, new List<TimelineDictEntry>(kv.Value));
        }

        // ── Checkpoints ──────────────────────────────────────────────────────────

        private readonly HashSet<string> _checkpointNames = new HashSet<string>(StringComparer.OrdinalIgnoreCase);

        /// <summary>Registers a checkpoint name (design-time or pre-scan). Case-insensitive.</summary>
        public void RegisterCheckpoint(string name)
        {
            if (!string.IsNullOrWhiteSpace(name))
                _checkpointNames.Add(name.Trim());
        }

        /// <summary>Returns true if a checkpoint with the given name has been registered.</summary>
        public bool HasCheckpoint(string name)
        {
            if (string.IsNullOrWhiteSpace(name)) return false;
            return _checkpointNames.Contains(name.Trim());
        }

        // ── Lifecycle ────────────────────────────────────────────────────────────

        /// <summary>Removes a variable from all types (string, int, bool, list, dict). No-op if name is empty.</summary>
        public void Remove(string name)
        {
            if (string.IsNullOrEmpty(name)) return;
            var key = name.Trim();
            _strings.Remove(key);
            _ints.Remove(key);
            _bools.Remove(key);
            _lists.Remove(key);
            _dicts.Remove(key);
        }

        /// <summary>Removes all variables (strings, ints, bools, lists, dicts).</summary>
        public void Clear()
        {
            _strings.Clear();
            _ints.Clear();
            _bools.Clear();
            _lists.Clear();
            _dicts.Clear();
            _checkpointNames.Clear();
        }

        /// <summary>
        /// Copies all variables from another store into this one (overwrites same names).
        /// Merges registered checkpoint names so nested validation (e.g. subtimeline rows) still sees
        /// forward jumps and full-tree checkpoints after copying.
        /// </summary>
        public void CopyFrom(TimelineVariableStore other)
        {
            if (other == null) return;
            foreach (var (n, v) in other.GetAllStrings())
                SetString(n, v);
            foreach (var (n, v) in other.GetAllInts())
                SetInt(n, v);
            foreach (var (n, v) in other.GetAllBools())
                SetBool(n, v);
            foreach (var (n, list) in other.GetAllListEntries())
                SetListEntries(n, list);
            foreach (var (n, dict) in other.GetAllDictEntries())
                SetDictEntries(n, dict);
            foreach (string name in other._checkpointNames)
                RegisterCheckpoint(name);
        }

        public IEnumerable<(string name, string value)> GetAllStrings()
        {
            foreach (var kv in _strings)
                yield return (kv.Key, kv.Value ?? "");
        }

        public IEnumerable<(string name, int value)> GetAllInts()
        {
            foreach (var kv in _ints)
                yield return (kv.Key, kv.Value);
        }

        public IEnumerable<(string name, bool value)> GetAllBools()
        {
            foreach (var kv in _bools)
                yield return (kv.Key, kv.Value);
        }

        public IEnumerable<(string name, List<string> value)> GetAllLists()
        {
            foreach (var kv in _lists)
                yield return (kv.Key, TimelineListEntry.EnabledValues(kv.Value));
        }

        public IEnumerable<(string name, List<TimelineListEntry> value)> GetAllListEntries()
        {
            foreach (var kv in _lists)
                yield return (kv.Key, kv.Value != null ? new List<TimelineListEntry>(kv.Value) : new List<TimelineListEntry>());
        }

        /// <summary>
        /// Resolves an operand: int variable by name, literal number, or interpolated text (e.g. [varName]) parsed as number. Returns 0 if invalid.
        /// </summary>
        public int ResolveIntOperand(string nameOrLiteral)
        {
            return TryResolveIntOperand(nameOrLiteral, out int v) ? v : 0;
        }

        /// <summary>
        /// Tries to resolve an operand to an int: int variable by name, literal number, or interpolated text (e.g. [stringVar] or [intVar]) parsed as number.
        /// Bool variables and bool-like strings ("True"/"False") convert to 1/0.
        /// Use when the operand might be a string variable whose value is not yet numeric; on failure the command can show a Resolve button and retry.
        /// </summary>
        public bool TryResolveIntOperand(string nameOrLiteral, out int value)
        {
            value = 0;
            if (string.IsNullOrWhiteSpace(nameOrLiteral)) return false;
            var key = nameOrLiteral.Trim();
            if (_ints.TryGetValue(key, out int v)) { value = v; return true; }
            if (_bools.TryGetValue(key, out bool b)) { value = b ? 1 : 0; return true; }
            if (int.TryParse(key, out int n)) { value = n; return true; }
            if (TryParseBoolText(key, out bool litBool)) { value = litBool ? 1 : 0; return true; }
            string resolved = Interpolate(key).Trim();
            if (int.TryParse(resolved, out value)) return true;
            if (TryParseBoolText(resolved, out bool rb)) { value = rb ? 1 : 0; return true; }
            return false;
        }

        /// <summary>
        /// Tries to resolve an operand to bool: bool variable, int variable (nonzero = true), or literals / interpolated text ("True"/"False", 1/0, etc.).
        /// </summary>
        public bool TryResolveBoolOperand(string nameOrLiteral, out bool value)
        {
            value = false;
            if (string.IsNullOrWhiteSpace(nameOrLiteral)) return false;
            var key = nameOrLiteral.Trim();
            if (_bools.TryGetValue(key, out value)) return true;
            if (_ints.TryGetValue(key, out int iv)) { value = iv != 0; return true; }
            if (TryParseBoolText(key, out value)) return true;
            if (int.TryParse(key, out int lit)) { value = lit != 0; return true; }
            string resolved = Interpolate(key).Trim();
            if (TryParseBoolText(resolved, out value)) return true;
            if (int.TryParse(resolved, out int r)) { value = r != 0; return true; }
            return false;
        }

        /// <summary>Parses "True"/"False" (exact), standard bool strings, or integer 0/1 in a string.</summary>
        public static bool TryParseBoolText(string? text, out bool value)
        {
            value = false;
            if (text == null) return false;
            string t = text.Trim();
            if (t.Length == 0) return false;
            if (string.Equals(t, "True", StringComparison.Ordinal)) { value = true; return true; }
            if (string.Equals(t, "False", StringComparison.Ordinal)) { value = false; return true; }
            if (bool.TryParse(t, out value)) return true;
            if (int.TryParse(t, out int n)) { value = n != 0; return true; }
            return false;
        }

        /// <summary>
        /// Replaces all [varName] in text with the variable value (string as-is, int as digits, bool as "True"/"False"). Missing vars become "".
        /// </summary>
        public string Interpolate(string text)
        {
            if (string.IsNullOrEmpty(text)) return text ?? "";
            return InterpolationPattern.Replace(text, m =>
            {
                string name = m.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(name)) return "";
                if (_strings.TryGetValue(name, out string s)) return s ?? "";
                if (_bools.TryGetValue(name, out bool b)) return b ? "True" : "False";
                if (_ints.TryGetValue(name, out int n)) return n.ToString();
                return "";
            });
        }

        /// <summary>
        /// Resolves a condition/text operand: bare string/int/bool variable name, <c>[interpolation]</c>, or a literal.
        /// Trims, strips wrapping quotes, and drops invisible format/control characters so list values compare cleanly.
        /// </summary>
        public string ResolveStringOperand(string? operand)
        {
            string key = (operand ?? "").Trim();
            if (key.Length == 0) return "";

            string resolved;
            if (key.IndexOf('[') < 0 && (HasString(key) || HasBool(key) || HasInt(key)))
                resolved = ConvertScalarToString(key) ?? "";
            else
                resolved = Interpolate(key) ?? "";

            return StripWrappingQuotes(StripInvisibleChars(resolved.Trim()));
        }

        /// <summary>True when the resolved text is an int or bool-like value (for choosing numeric vs string comparison).</summary>
        public static bool TryParseNumericOperand(string? text, out int value)
        {
            value = 0;
            string t = StripWrappingQuotes(StripInvisibleChars((text ?? "").Trim()));
            if (t.Length == 0) return false;
            if (int.TryParse(t, NumberStyles.Integer, CultureInfo.InvariantCulture, out value)) return true;
            if (TryParseBoolText(t, out bool b))
            {
                value = b ? 1 : 0;
                return true;
            }
            return false;
        }

        /// <summary>Removes a matching pair of <c>"</c> or <c>'</c> around a value.</summary>
        public static string StripWrappingQuotes(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            s = s.Trim();
            if (s.Length >= 2 &&
                ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\'')))
                return s.Substring(1, s.Length - 2).Trim();
            return s;
        }

        /// <summary>Drops control and Unicode format chars (BOM, zero-width, list disabled-prefix leftovers) that Unity TextFields hide.</summary>
        public static string StripInvisibleChars(string s)
        {
            if (string.IsNullOrEmpty(s)) return s ?? "";
            bool any = false;
            for (int i = 0; i < s.Length; i++)
            {
                if (IsInvisibleChar(s[i])) { any = true; break; }
            }
            if (!any) return s;
            var sb = new StringBuilder(s.Length);
            for (int i = 0; i < s.Length; i++)
            {
                if (!IsInvisibleChar(s[i])) sb.Append(s[i]);
            }
            return sb.ToString();
        }

        private static bool IsInvisibleChar(char c)
        {
            if (char.IsControl(c)) return true;
            UnicodeCategory cat = char.GetUnicodeCategory(c);
            return cat == UnicodeCategory.Format || cat == UnicodeCategory.NonSpacingMark;
        }

        /// <summary>
        /// True if every [varName] in text refers to an existing variable (string, bool, or int). Used for validation.
        /// </summary>
        public bool IsValidInterpolation(string text)
        {
            if (string.IsNullOrEmpty(text)) return true;
            foreach (Match m in InterpolationPattern.Matches(text))
            {
                string name = m.Groups[1].Value.Trim();
                if (string.IsNullOrEmpty(name)) continue;
                if (!_strings.ContainsKey(name) && !_ints.ContainsKey(name) && !_bools.ContainsKey(name))
                    return false;
            }
            return true;
        }

        /// <summary>
        /// True if the value is a valid integer literal, the name of an existing integer or bool variable, or valid interpolation (e.g. [varName]).
        /// String variables are allowed in number fields; at runtime parsing may fail and the command can show a Resolve button.
        /// </summary>
        public bool IsValidIntOperand(string nameOrLiteral)
        {
            if (string.IsNullOrWhiteSpace(nameOrLiteral)) return false;
            var key = nameOrLiteral.Trim();
            if (int.TryParse(key, out _)) return true;
            if (_ints.ContainsKey(key)) return true;
            if (_bools.ContainsKey(key)) return true;
            if (TryParseBoolText(key, out _)) return true;
            if (key.IndexOf('[') >= 0 && IsValidInterpolation(key)) return true;
            return false;
        }

        /// <summary>
        /// True if the operand can resolve to a bool (literal, bool/int variable, or interpolatable text).
        /// </summary>
        public bool IsValidBoolOperand(string nameOrLiteral)
        {
            if (string.IsNullOrWhiteSpace(nameOrLiteral)) return false;
            var key = nameOrLiteral.Trim();
            if (_bools.ContainsKey(key)) return true;
            if (_ints.ContainsKey(key)) return true;
            if (TryParseBoolText(key, out _)) return true;
            if (int.TryParse(key, out _)) return true;
            if (key.IndexOf('[') >= 0 && IsValidInterpolation(key)) return true;
            return false;
        }

        /// <summary>
        /// Reads a scalar variable (string, bool, or int — same precedence as <see cref="Interpolate"/>) and converts to the requested kind.
        /// </summary>
        public bool TryCopyScalar(string sourceName, string targetName, VariableScalarKind targetKind)
        {
            string s = sourceName.Trim();
            string t = targetName.Trim();
            if (string.IsNullOrEmpty(s) || string.IsNullOrEmpty(t)) return false;
            if (!HasString(s) && !HasBool(s) && !HasInt(s)) return false;
            switch (targetKind)
            {
                case VariableScalarKind.String:
                    SetStringExclusive(t, ConvertScalarToString(s));
                    return true;
                case VariableScalarKind.Int:
                    SetIntExclusive(t, ConvertScalarToInt(s));
                    return true;
                case VariableScalarKind.Bool:
                    SetBoolExclusive(t, ConvertScalarToBool(s));
                    return true;
                default:
                    return false;
            }
        }

        /// <summary>String form of a scalar for storage in string vars: same order as <see cref="Interpolate"/> — string wins, then bool, then int.</summary>
        public string ConvertScalarToString(string name)
        {
            if (string.IsNullOrEmpty(name)) return "";
            string k = name.Trim();
            if (HasString(k)) return GetString(k) ?? "";
            if (HasBool(k)) return GetBool(k) ? "True" : "False";
            if (HasInt(k)) return GetInt(k).ToString();
            return "";
        }

        public int ConvertScalarToInt(string name)
        {
            if (string.IsNullOrEmpty(name)) return 0;
            string k = name.Trim();
            if (HasString(k))
            {
                string raw = (GetString(k) ?? "").Trim();
                if (TryParseBoolText(raw, out bool b)) return b ? 1 : 0;
                return int.TryParse(raw, out int n) ? n : 0;
            }
            if (HasBool(k)) return GetBool(k) ? 1 : 0;
            if (HasInt(k)) return GetInt(k);
            return 0;
        }

        public bool ConvertScalarToBool(string name)
        {
            if (string.IsNullOrEmpty(name)) return false;
            string k = name.Trim();
            if (HasString(k))
            {
                string raw = (GetString(k) ?? "").Trim();
                if (TryParseBoolText(raw, out bool b)) return b;
                if (int.TryParse(raw, out int n)) return n != 0;
                return false;
            }
            if (HasBool(k)) return GetBool(k);
            if (HasInt(k)) return GetInt(k) != 0;
            return false;
        }

        /// <summary>
        /// Returns all variables for display: (name, type label, value summary). Order: strings, ints, lists, dicts — sorted by name within each group.
        /// </summary>
        public List<(string name, string type, string value)> GetSnapshotForDisplay()
        {
            var list = new List<(string, string, string)>();
            foreach (var kv in _strings)
                list.Add((kv.Key, "string", kv.Value ?? ""));
            foreach (var kv in _ints)
                list.Add((kv.Key, "int", kv.Value.ToString()));
            foreach (var kv in _bools)
                list.Add((kv.Key, "bool", kv.Value ? "True" : "False"));
            foreach (var kv in _lists)
            {
                string value = TimelineListEntry.Preview(kv.Value, 80);
                list.Add((kv.Key, "list", value));
            }
            foreach (var kv in _dicts)
            {
                string value = TimelineDictEntry.Preview(kv.Value);
                list.Add((kv.Key, "dict", value));
            }
            list.Sort((a, b) => string.Compare(a.Item1, b.Item1, StringComparison.OrdinalIgnoreCase));
            return list;
        }
    }
}
