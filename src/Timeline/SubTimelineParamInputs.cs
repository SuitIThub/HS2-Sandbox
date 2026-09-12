using System;
using System.Collections.Generic;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>User-edited values for a subtimeline param (shown on the parent Sub row and persisted in the subtimeline JSON).</summary>
    public class SubTimelineParamInputs
    {
        public string StringText = "";
        public string IntText = "0";
        public bool BoolValue;
        public List<TimelineListEntry> ListItems { get; } = new List<TimelineListEntry>();
        public List<TimelineDictEntry> DictEntries { get; } = new List<TimelineDictEntry>();

        public void ClearList() => ListItems.Clear();

        public void SetListFromEntries(IEnumerable<TimelineListEntry>? values)
        {
            TimelineListEntry.Replace(ListItems, values);
        }

        public static string SerializeDictLines(IReadOnlyList<TimelineDictEntry> entries)
            => TimelineDictEntry.ToEditText(entries);

        public static List<TimelineDictEntry> ParseDictLines(string text)
            => TimelineDictEntry.ParseEditText(text);

        /// <summary>Legacy newline <c>key=value</c> form used by older subtimeline JSON.</summary>
        public static string SerializeDictPayload(IReadOnlyList<TimelineDictEntry> entries)
        {
            if (entries == null || entries.Count == 0) return "";
            var sb = new StringBuilder();
            for (int i = 0; i < entries.Count; i++)
            {
                string k = (entries[i].Key ?? "").Trim();
                if (k.Length == 0) continue;
                if (sb.Length > 0) sb.Append('\n');
                if (!entries[i].Enabled) sb.Append(TimelineListEntry.DisabledPrefix);
                sb.Append(k).Append('=').Append(entries[i].Value ?? "");
            }
            return sb.ToString();
        }

        public static List<TimelineDictEntry> ParseDictPayload(string text)
        {
            if (string.IsNullOrEmpty(text)) return new List<TimelineDictEntry>();
            if (text.IndexOf('\u0002') >= 0 || text.IndexOf('\u0003') >= 0)
                return TimelineDictEntry.SplitPayload(text, '\u0002', '\u0003');
            return TimelineDictEntry.SplitPayload(text, '\n', '=');
        }
    }
}
