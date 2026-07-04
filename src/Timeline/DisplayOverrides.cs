using System;
using System.Collections.Generic;

namespace HS2SandboxPlugin
{
    /// <summary>Runtime data available to a <see cref="DisplayOverride"/> when computing its value.</summary>
    public struct DisplayOverrideContext
    {
        /// <summary>Seconds the current timeline run has been executing (excluding paused time).</summary>
        public float ElapsedSeconds;
    }

    /// <summary>
    /// A special Display token (e.g. <c>%TIME</c>) that computes its value live instead of reading a variable.
    /// <see cref="Label"/> is shown as the window's title; <see cref="GetValue"/> produces the large value text.
    /// </summary>
    public sealed class DisplayOverride
    {
        public readonly string Label;
        public readonly Func<DisplayOverrideContext, string> GetValue;

        public DisplayOverride(string label, Func<DisplayOverrideContext, string> getValue)
        {
            Label = label;
            GetValue = getValue;
        }
    }

    /// <summary>
    /// Registry of Display value overrides. To add a new override, add one entry to <see cref="Overrides"/>
    /// — the key is the token the user types into the Display command's variable field (matched case-insensitively).
    /// </summary>
    public static class DisplayOverrides
    {
        private static readonly Dictionary<string, DisplayOverride> Overrides =
            new Dictionary<string, DisplayOverride>(StringComparer.OrdinalIgnoreCase)
            {
                ["%TIME"] = new DisplayOverride("Time", ctx => FormatHms(ctx.ElapsedSeconds)),
            };

        /// <summary>Returns the override for the given token, or null when the token is not an override.</summary>
        public static DisplayOverride? Get(string token)
            => Overrides.TryGetValue((token ?? "").Trim(), out var ov) ? ov : null;

        /// <summary>Formats a duration in seconds as HH:MM:SS (hours are not capped).</summary>
        public static string FormatHms(float seconds)
        {
            if (seconds < 0f) seconds = 0f;
            int total = (int)seconds;
            int h = total / 3600;
            int m = (total % 3600) / 60;
            int s = total % 60;
            return h.ToString("00") + ":" + m.ToString("00") + ":" + s.ToString("00");
        }
    }
}
