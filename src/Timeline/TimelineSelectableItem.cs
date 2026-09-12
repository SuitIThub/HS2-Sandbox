using System;
using System.Collections.Generic;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// One item in a list variable or command-owned list. Unchecked items stay stored so they can be
    /// re-enabled later, but <see cref="TimelineVariableStore.GetList"/> and command execution treat the
    /// list as if it contained only the enabled items.
    /// </summary>
    public readonly struct TimelineListEntry
    {
        /// <summary>Prefix on payload tokens and saved-variable parts for an unchecked item.</summary>
        public const char DisabledPrefix = '\u0004';

        public readonly string Value;
        public readonly bool Enabled;

        public TimelineListEntry(string value, bool enabled = true)
        {
            Value = value ?? "";
            Enabled = enabled;
        }

        public static List<string> EnabledValues(IReadOnlyList<TimelineListEntry>? entries)
        {
            var list = new List<string>();
            if (entries == null) return list;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Enabled)
                    list.Add(entries[i].Value ?? "");
            }
            return list;
        }

        public static int EnabledCount(IReadOnlyList<TimelineListEntry>? entries)
        {
            if (entries == null) return 0;
            int n = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (entries[i].Enabled) n++;
            }
            return n;
        }

        public static List<TimelineListEntry> FromStrings(IEnumerable<string>? values, bool enabled = true)
        {
            var list = new List<TimelineListEntry>();
            if (values == null) return list;
            foreach (string v in values)
                list.Add(new TimelineListEntry(v ?? "", enabled));
            return list;
        }

        public static void Replace(List<TimelineListEntry> target, IEnumerable<TimelineListEntry>? source)
        {
            target.Clear();
            if (source == null) return;
            foreach (var e in source)
            {
                string t = (e.Value ?? "").Trim();
                if (t.Length > 0)
                    target.Add(new TimelineListEntry(t, e.Enabled));
            }
        }

        public static string ToPayloadToken(TimelineListEntry entry)
        {
            string v = (entry.Value ?? "").Replace(DisabledPrefix.ToString(), "");
            return entry.Enabled ? v : DisabledPrefix + v;
        }

        public static TimelineListEntry FromPayloadToken(string? token)
        {
            string raw = token ?? "";
            if (raw.Length > 0 && raw[0] == DisabledPrefix)
                return new TimelineListEntry(raw.Substring(1), false);
            return new TimelineListEntry(raw, true);
        }

        public static string JoinPayload(IReadOnlyList<TimelineListEntry>? entries, char separator)
        {
            if (entries == null || entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                if (sb.Length > 0) sb.Append(separator);
                sb.Append(ToPayloadToken(entries[i]));
            }
            return sb.ToString();
        }

        public static List<TimelineListEntry> SplitPayload(string? payload, char separator)
        {
            var list = new List<TimelineListEntry>();
            if (string.IsNullOrEmpty(payload)) return list;
            foreach (string part in payload.Split(separator))
                list.Add(FromPayloadToken(part));
            return list;
        }

        public static string ToEditText(IReadOnlyList<TimelineListEntry>? entries)
        {
            if (entries == null || entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                string t = (entries[i].Value ?? "").Trim();
                if (t.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(entries[i].Enabled ? "[x] " : "[ ] ").Append(t);
            }
            return sb.ToString();
        }

        public static List<TimelineListEntry> ParseEditText(string? text)
        {
            var list = new List<TimelineListEntry>();
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.None))
            {
                string raw = line ?? "";
                if (raw.IndexOf("\\n", StringComparison.Ordinal) >= 0)
                {
                    foreach (string part in raw.Split(new[] { "\\n" }, StringSplitOptions.RemoveEmptyEntries))
                        AddParsedLine(list, part);
                    continue;
                }
                AddParsedLine(list, raw);
            }
            return list;
        }

        private static void AddParsedLine(List<TimelineListEntry> list, string line)
        {
            if (!TryParseEditLine(line, out bool enabled, out string value))
                return;
            if (value.Length > 0)
                list.Add(new TimelineListEntry(value, enabled));
        }

        internal static bool TryParseEditLine(string? line, out bool enabled, out string value)
        {
            enabled = true;
            value = "";
            if (line == null) return false;
            string t = line.Trim();
            if (t.Length == 0) return false;
            if (t.StartsWith("[x]", StringComparison.OrdinalIgnoreCase))
            {
                enabled = true;
                value = t.Length > 3 ? t.Substring(3).Trim() : "";
                return value.Length > 0;
            }
            if (t.StartsWith("[ ]", StringComparison.Ordinal) || t.StartsWith("[]", StringComparison.Ordinal))
            {
                enabled = false;
                int skip = t.StartsWith("[ ]", StringComparison.Ordinal) ? 3 : 2;
                value = t.Length > skip ? t.Substring(skip).Trim() : "";
                return value.Length > 0;
            }
            value = t;
            return true;
        }

        public static string Preview(IReadOnlyList<TimelineListEntry>? entries, int maxLength = 40)
        {
            var enabled = EnabledValues(entries);
            int total = 0;
            if (entries != null)
            {
                for (int i = 0; i < entries.Count; i++)
                {
                    if ((entries[i].Value ?? "").Trim().Length > 0) total++;
                }
            }
            if (enabled.Count == 0) return total == 0 ? "(empty)" : $"(none of {total} checked)";
            string joined = string.Join("; ", enabled.ToArray());
            if (enabled.Count < total)
            {
                string suffix = $" ({enabled.Count}/{total})";
                int room = Math.Max(8, maxLength - suffix.Length);
                if (joined.Length > room)
                    joined = joined.Substring(0, room - 3) + "...";
                return joined + suffix;
            }
            if (joined.Length <= maxLength) return joined;
            return joined.Substring(0, maxLength - 3) + "...";
        }

        /// <summary>Index in <paramref name="entries"/> of the enabled item at <paramref name="enabledIndex"/>, or -1.</summary>
        public static int FullIndexOfEnabled(IReadOnlyList<TimelineListEntry>? entries, int enabledIndex)
        {
            if (entries == null || enabledIndex < 0) return -1;
            int n = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].Enabled) continue;
                if (n == enabledIndex) return i;
                n++;
            }
            return -1;
        }

        public static void SetEnabledAt(List<TimelineListEntry> entries, int enabledIndex, string value)
        {
            int i = FullIndexOfEnabled(entries, enabledIndex);
            if (i >= 0)
                entries[i] = new TimelineListEntry(value ?? "", true);
        }

        public static void InsertEnabledAt(List<TimelineListEntry> entries, int enabledIndex, string value)
        {
            var item = new TimelineListEntry(value ?? "", true);
            int enabled = EnabledCount(entries);
            if (enabledIndex >= enabled)
            {
                entries.Add(item);
                return;
            }
            if (enabledIndex <= 0)
            {
                entries.Insert(0, item);
                return;
            }
            int i = FullIndexOfEnabled(entries, enabledIndex);
            if (i < 0) entries.Add(item);
            else entries.Insert(i, item);
        }

        public static void PrependEnabled(List<TimelineListEntry> entries, string value)
            => entries.Insert(0, new TimelineListEntry(value ?? "", true));

        public static void AppendEnabled(List<TimelineListEntry> entries, string value)
            => entries.Add(new TimelineListEntry(value ?? "", true));

        public static void ExtendEnabled(List<TimelineListEntry> entries, IEnumerable<string>? values)
        {
            if (values == null) return;
            foreach (string v in values)
                entries.Add(new TimelineListEntry(v ?? "", true));
        }

        public static bool RemoveEnabledAt(List<TimelineListEntry> entries, int enabledIndex)
        {
            int i = FullIndexOfEnabled(entries, enabledIndex);
            if (i < 0) return false;
            entries.RemoveAt(i);
            return true;
        }

        public static bool RemoveEnabledValue(List<TimelineListEntry> entries, string value)
        {
            for (int i = 0; i < entries.Count; i++)
            {
                if (!entries[i].Enabled) continue;
                if (string.Equals(entries[i].Value, value, StringComparison.Ordinal))
                {
                    entries.RemoveAt(i);
                    return true;
                }
            }
            return false;
        }
    }

    /// <summary>
    /// One dictionary entry with an independent enabled flag. Unchecked keys are invisible to
    /// <see cref="TimelineVariableStore.GetDict"/> and <see cref="TimelineVariableStore.TryGetDictValue"/>.
    /// </summary>
    public readonly struct TimelineDictEntry
    {
        public readonly string Key;
        public readonly string Value;
        public readonly bool Enabled;

        public TimelineDictEntry(string key, string value, bool enabled = true)
        {
            Key = key ?? "";
            Value = value ?? "";
            Enabled = enabled;
        }

        public static string ToEditText(IReadOnlyList<TimelineDictEntry>? entries)
        {
            if (entries == null || entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                string k = (entries[i].Key ?? "").Trim();
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(entries[i].Enabled ? "[x] " : "[ ] ").Append(k).Append('=').Append(entries[i].Value ?? "");
            }
            return sb.ToString();
        }

        public static List<TimelineDictEntry> ParseEditText(string? text)
        {
            var list = new List<TimelineDictEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return list;
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.None))
            {
                if (!TimelineListEntry.TryParseEditLine(line, out bool enabled, out string rest))
                    continue;
                int eq = rest.IndexOf('=');
                if (eq < 0) continue;
                string k = rest.Substring(0, eq).Trim();
                if (k.Length == 0 || !seen.Add(k)) continue;
                list.Add(new TimelineDictEntry(k, rest.Substring(eq + 1), enabled));
            }
            return list;
        }

        public static string JoinPayload(IReadOnlyList<TimelineDictEntry>? entries, char itemSep, char kvSep)
        {
            if (entries == null || entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                string k = (entries[i].Key ?? "").Trim().Replace(TimelineListEntry.DisabledPrefix.ToString(), "").Replace(kvSep.ToString(), "");
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append(itemSep);
                if (!entries[i].Enabled) sb.Append(TimelineListEntry.DisabledPrefix);
                sb.Append(k).Append(kvSep).Append(entries[i].Value ?? "");
            }
            return sb.ToString();
        }

        public static List<TimelineDictEntry> SplitPayload(string? payload, char itemSep, char kvSep)
        {
            var list = new List<TimelineDictEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(payload)) return list;
            foreach (string entry in payload.Split(itemSep))
            {
                string raw = entry ?? "";
                bool enabled = true;
                if (raw.Length > 0 && raw[0] == TimelineListEntry.DisabledPrefix)
                {
                    enabled = false;
                    raw = raw.Substring(1);
                }
                int sep = raw.IndexOf(kvSep);
                if (sep < 0)
                {
                    // Legacy newline key=value form (subtimeline params).
                    int eq = raw.IndexOf('=');
                    if (eq < 0) continue;
                    string lk = raw.Substring(0, eq).Trim();
                    if (lk.Length == 0 || !seen.Add(lk)) continue;
                    list.Add(new TimelineDictEntry(lk, raw.Substring(eq + 1), enabled));
                    continue;
                }
                string k = raw.Substring(0, sep).Trim();
                if (k.Length == 0 || !seen.Add(k)) continue;
                list.Add(new TimelineDictEntry(k, raw.Substring(sep + 1), enabled));
            }
            return list;
        }

        public static string Preview(IReadOnlyList<TimelineDictEntry>? entries)
        {
            if (entries == null || entries.Count == 0) return "(empty)";
            int total = 0;
            int enabled = 0;
            for (int i = 0; i < entries.Count; i++)
            {
                if ((entries[i].Key ?? "").Trim().Length == 0) continue;
                total++;
                if (entries[i].Enabled) enabled++;
            }
            if (total == 0) return "(empty)";
            if (enabled == total) return $"{total} entries";
            if (enabled == 0) return $"(none of {total} checked)";
            return $"{enabled}/{total} entries";
        }
    }
}
