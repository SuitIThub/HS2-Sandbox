using System;
using System.Collections.Generic;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Parses and queries an integer sequence described by a comma-separated text of single numbers and
    /// inclusive ranges, e.g. <c>"1-10"</c>, <c>"1,2,3,5"</c>, <c>"1-3,6"</c>, <c>"1-10,12,14-20"</c>.
    /// A descending range like <c>"5-1"</c> counts down. Sequences are kept as segments (no materialization).
    /// Shared by <see cref="RangeCommand"/> and <see cref="TimelineCondition"/>.
    /// </summary>
    public static class NumberRange
    {
        private const int MaxExpandedCount = 1_000_000; // safety cap against typos like "1-2000000000"

        /// <summary>
        /// Parses the text into inclusive (start, end) segments. Returns false on any malformed token.
        /// <paramref name="total"/> is the expanded element count.
        /// </summary>
        public static bool TryParse(string text, out List<(int start, int end)> segments, out int total)
        {
            segments = new List<(int start, int end)>();
            total = 0;
            if (string.IsNullOrWhiteSpace(text)) return false;
            foreach (string rawToken in text.Split(','))
            {
                string token = rawToken.Trim();
                if (token.Length == 0) continue; // tolerate stray/extra commas

                int dash = token.IndexOf('-');
                if (dash > 0) // range "A-B" (dash at index 0 would be a negative number, which we don't support)
                {
                    string aStr = token.Substring(0, dash).Trim();
                    string bStr = token.Substring(dash + 1).Trim();
                    if (!int.TryParse(aStr, out int a) || !int.TryParse(bStr, out int b)) return false;
                    long count = Math.Abs((long)b - a) + 1;
                    total += (int)count;
                    if (total < 0 || total > MaxExpandedCount) return false;
                    segments.Add((a, b));
                }
                else
                {
                    if (!int.TryParse(token, out int n)) return false;
                    total += 1;
                    if (total > MaxExpandedCount) return false;
                    segments.Add((n, n));
                }
            }
            return total > 0;
        }

        /// <summary>Returns the value at the given 0-based position within the expanded sequence.</summary>
        public static int ValueAt(List<(int start, int end)> segments, int position)
        {
            int g = position;
            foreach (var (start, end) in segments)
            {
                int count = Math.Abs(end - start) + 1;
                if (g < count)
                {
                    int step = end >= start ? 1 : -1;
                    return start + g * step;
                }
                g -= count;
            }
            return segments.Count > 0 ? segments[0].start : 0; // unreachable when position < total
        }

        /// <summary>Materializes the full sequence in order. Use sparingly — bounded by the parse cap.</summary>
        public static List<int> Expand(List<(int start, int end)> segments)
        {
            var result = new List<int>();
            foreach (var (start, end) in segments)
            {
                int step = end >= start ? 1 : -1;
                for (int v = start; ; v += step)
                {
                    result.Add(v);
                    if (v == end) break;
                }
            }
            return result;
        }

        /// <summary>True when <paramref name="value"/> falls within any segment's inclusive interval.</summary>
        public static bool Contains(List<(int start, int end)> segments, int value)
        {
            foreach (var (start, end) in segments)
            {
                int lo = Math.Min(start, end);
                int hi = Math.Max(start, end);
                if (value >= lo && value <= hi) return true;
            }
            return false;
        }
    }
}
