using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Provides a stable mapping from clothing parts to Studio's clothing state API. Applies the state directly
    /// on the currently selected Studio characters (<see cref="OCIChar"/>) — no manipulate panel needs to be open.
    /// </summary>
    public static class ClothingStateCache
    {
        public const string PartKeyAllClothing = "All Clothing";

        private static bool _fetched;
        private static readonly List<ClothingPartEntry> Parts = new List<ClothingPartEntry>();
        private static string[] _partNames = Array.Empty<string>();

        public static bool IsFetched => _fetched;

        public static void EnsureFetched(MonoBehaviour runner)
        {
            if (_fetched) return;
            Fetch();
        }

        public static void ClearCache()
        {
            _fetched = false;
            Parts.Clear();
            _partNames = Array.Empty<string>();
        }

        private static void Fetch()
        {
            Parts.Clear();

            // All clothing toggle (uses OnClickCosState)
            Parts.Add(new ClothingPartEntry(PartKeyAllClothing, 3, -1));

            // Individual clothing detail types (uses OnClickClothingDetails)
            // Order and indices must match Studio's internal mapping:
            // 0 = Top, 1 = Bottom, 2 = Inner Top, 3 = Inner Bottom, 4 = Stockings,
            // 5 = Gloves, 6 = Socks, 7 = Shoes.
            AddDetail("Top", 0, 3);
            AddDetail("Bottom", 1, 3);
            AddDetail("Inner Layer (Top)", 2, 3);
            AddDetail("Inner Layer (Bottom)", 3, 3);
            AddDetail("Stockings", 4, 3);
            // Gloves, Socks, Shoes are 2-state only (On / Off)
            AddDetail("Gloves", 5, 2);
            AddDetail("Socks", 6, 2);
            AddDetail("Shoes", 7, 2);

            _partNames = new string[Parts.Count];
            for (int i = 0; i < Parts.Count; i++)
                _partNames[i] = Parts[i].DisplayName;
            _fetched = true;
        }

        private static void AddDetail(string displayName, int clothingTypeIndex, int stateCount)
        {
            Parts.Add(new ClothingPartEntry(displayName, stateCount, clothingTypeIndex));
        }

        public static IReadOnlyList<string> GetPartNames() => _partNames;

        public static int GetStateCount(string partKey)
        {
            var entry = FindPart(partKey);
            return entry != null ? entry.StateCount : 2;
        }

        public static bool PressState(string partKey, int stateIndex)
        {
            if (string.IsNullOrEmpty(partKey)) return false;
            if (!_fetched) Fetch();

            var entry = FindPart(partKey);
            if (entry == null)
                return false;

            int clampedState = Mathf.Clamp(stateIndex, 0, entry.StateCount - 1);

            var selected = new List<OCIChar>(StudioCharacterSelection.GetSelectedCharacters());
            if (selected.Count == 0)
            {
                SandboxServices.Log.LogWarning("Clothing state: no character selected.");
                return false;
            }

            bool isAll = string.Equals(entry.DisplayName, PartKeyAllClothing, StringComparison.OrdinalIgnoreCase);
            if (!isAll && entry.ClothingTypeIndex < 0)
                return false;

            bool any = false;
            foreach (var oci in selected)
            {
                if (oci == null) continue;
                // 0: On, 1: Half, 2: Off (Off=1 for 2-state parts, already mapped by the caller)
                bool ok = isAll
                    ? StudioCharStateBridge.TrySetOutfitState(oci, clampedState)
                    : StudioCharStateBridge.TrySetClothingDetailState(oci, entry.ClothingTypeIndex, clampedState);
                if (ok) any = true;
            }
            return any;
        }

        private static ClothingPartEntry? FindPart(string? partKey)
        {
            if (string.IsNullOrEmpty(partKey)) return null;
            for (int i = 0; i < Parts.Count; i++)
            {
                if (string.Equals(Parts[i].DisplayName, partKey, StringComparison.OrdinalIgnoreCase))
                    return Parts[i];
            }
            return null;
        }

        private sealed class ClothingPartEntry
        {
            public readonly string DisplayName;
            public readonly int StateCount;
            public readonly int ClothingTypeIndex;

            public ClothingPartEntry(string displayName, int stateCount, int clothingTypeIndex)
            {
                DisplayName = displayName;
                StateCount = stateCount;
                ClothingTypeIndex = clothingTypeIndex;
            }
        }
    }
}
