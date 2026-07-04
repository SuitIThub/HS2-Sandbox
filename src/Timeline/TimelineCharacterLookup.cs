using System;
using System.Collections.Generic;
using Studio;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Resolves Studio characters by their display name (as shown in the workspace tree) for timeline
    /// commands. Uses the shared <see cref="StudioCharacterSelection"/> helpers so names match what the
    /// Pose Browser and the rest of the suite display.
    /// </summary>
    internal static class TimelineCharacterLookup
    {
        /// <summary>First scene character whose display name equals <paramref name="name"/> (case-insensitive), or null.</summary>
        public static OCIChar? FindByName(string name)
        {
            if (string.IsNullOrEmpty(name)) return null;
            string target = name.Trim();
            if (target.Length == 0) return null;

            foreach (var oci in StudioCharacterSelection.GetAllSceneCharacters())
            {
                if (oci == null) continue;
                if (string.Equals(StudioCharacterSelection.GetDisplayName(oci), target, StringComparison.OrdinalIgnoreCase))
                    return oci;
            }

            return null;
        }

        /// <summary>
        /// Resolves a set of character names to <see cref="OCIChar"/> in order, skipping blanks. Names with
        /// no scene match are collected in <paramref name="notFound"/>. The returned list preserves the order
        /// of <paramref name="names"/> and contains no duplicates.
        /// </summary>
        public static List<OCIChar> FindByNames(IEnumerable<string> names, out List<string> notFound)
        {
            var result = new List<OCIChar>();
            notFound = new List<string>();
            if (names == null) return result;

            foreach (var raw in names)
            {
                string n = (raw ?? "").Trim();
                if (n.Length == 0) continue;

                OCIChar? oci = FindByName(n);
                if (oci == null)
                {
                    notFound.Add(n);
                    continue;
                }

                if (!result.Contains(oci))
                    result.Add(oci);
            }

            return result;
        }
    }
}
