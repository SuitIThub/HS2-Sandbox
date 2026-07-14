using System;
using System.Collections.Generic;
using System.Linq;

namespace HS2SandboxPlugin
{
    internal static class CommandWebFieldHelpers
    {
        public static void ListText(CommandEditBuilder b, string id, string label, Func<string[]> get, Action<string[]> set, string? hint = "One item per line")
        {
            b.TextArea(id, label, () => string.Join("\n", get()), v =>
            {
                var items = (v ?? "").Split(new[] { '\r', '\n' }, StringSplitOptions.RemoveEmptyEntries)
                    .Select(s => s.Trim())
                    .Where(s => s.Length > 0)
                    .ToArray();
                set(items);
            }, hint);
        }

        public static void ParseIntText(string text, Action<int> set)
        {
            if (int.TryParse(text?.Trim(), out int v)) set(v);
        }

        public static string[] BuildAccessorySlotOptions()
        {
            var real = AccessoryStateCache.GetSlotNames();
            var list = new List<string>();
            if (real != null && real.Count > 0)
            {
                if (real.Any(s => string.Equals(s, AccessoryStateCache.SlotNameAllSlots, StringComparison.OrdinalIgnoreCase)))
                    list.Add(AccessoryStateCache.SlotNameAllSlots);
                foreach (string name in real)
                {
                    if (!string.Equals(name, AccessoryStateCache.SlotNameAllSlots, StringComparison.OrdinalIgnoreCase))
                        list.Add(name);
                }
            }
            if (list.Count == 0)
                list.Add(AccessoryStateCache.SlotNameAllSlots);
            return list.ToArray();
        }

        public static int IndexOfOption(string[] options, string? key)
        {
            if (options.Length == 0) return 0;
            if (string.IsNullOrEmpty(key)) return 0;
            for (int i = 0; i < options.Length; i++)
            {
                if (string.Equals(options[i], key, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return 0;
        }
    }
}
