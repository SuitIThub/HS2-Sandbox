using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Provides a stable mapping from accessory slots to Studio's accessory state API. Applies the state directly
    /// on the currently selected Studio characters (<see cref="OCIChar"/>) — no manipulate panel needs to be open.
    /// </summary>
    public static class AccessoryStateCache
    {
        /// <summary>Virtual name for the control that toggles all accessory slots at once.</summary>
        public const string SlotNameAllSlots = "All Slots";

        private static bool _fetched;
        private static readonly List<AccessorySlotEntry> Slots = new List<AccessorySlotEntry>();
        private static string[] _slotNames = Array.Empty<string>();

        public static bool IsFetched => _fetched;

        public static void EnsureFetched(MonoBehaviour runner)
        {
            if (_fetched) return;
            Fetch();
        }

        public static void ClearCache()
        {
            _fetched = false;
            Slots.Clear();
            _slotNames = Array.Empty<string>();
        }

        private static void Fetch()
        {
            Slots.Clear();

            // First, a synthetic "All Slots" entry that we display specially in the UI.
            Slots.Add(new AccessorySlotEntry(SlotNameAllSlots, 2, -1));

            // Then 20 concrete slots, with indices 0..19.
            for (int i = 0; i < 20; i++)
            {
                string name = $"Slot {i + 1:00}";
                Slots.Add(new AccessorySlotEntry(name, 2, i));
            }

            _slotNames = new string[Slots.Count];
            for (int i = 0; i < Slots.Count; i++)
                _slotNames[i] = Slots[i].DisplayName;
            _fetched = true;
        }

        public static IReadOnlyList<string> GetSlotNames() => _slotNames;

        public static int GetStateCount(string slotKey)
        {
            var entry = FindSlot(slotKey);
            return entry != null ? entry.StateCount : 2;
        }

        public static bool PressState(string slotKey, int stateIndex)
        {
            if (string.IsNullOrEmpty(slotKey)) return false;
            if (!_fetched) Fetch();

            var entry = FindSlot(slotKey);
            if (entry == null)
                return false;

            int clampedState = Mathf.Clamp(stateIndex, 0, entry.StateCount - 1);
            bool turnOn = clampedState == 0;

            var selected = new List<OCIChar>(StudioCharacterSelection.GetSelectedCharacters());
            if (selected.Count == 0)
            {
                SandboxServices.Log.LogWarning("Accessory state: no character selected.");
                return false;
            }

            bool isAll = string.Equals(entry.DisplayName, SlotNameAllSlots, StringComparison.OrdinalIgnoreCase);
            if (!isAll && entry.SlotIndex < 0)
                return false;

            bool any = false;
            foreach (var oci in selected)
            {
                if (oci == null) continue;
                if (isAll)
                {
                    foreach (var s in Slots)
                    {
                        if (s.SlotIndex < 0) continue;
                        if (StudioCharStateBridge.TrySetAccessoryState(oci, s.SlotIndex, turnOn))
                            any = true;
                    }
                }
                else
                {
                    if (StudioCharStateBridge.TrySetAccessoryState(oci, entry.SlotIndex, turnOn))
                        any = true;
                }
            }
            return any;
        }

        private static AccessorySlotEntry? FindSlot(string? slotKey)
        {
            if (string.IsNullOrEmpty(slotKey)) return null;
            for (int i = 0; i < Slots.Count; i++)
            {
                if (string.Equals(Slots[i].DisplayName, slotKey, StringComparison.OrdinalIgnoreCase))
                    return Slots[i];
            }
            return null;
        }

        private sealed class AccessorySlotEntry
        {
            public readonly string DisplayName;
            public readonly int StateCount;
            public readonly int SlotIndex;

            public AccessorySlotEntry(string displayName, int stateCount, int slotIndex)
            {
                DisplayName = displayName;
                StateCount = stateCount;
                SlotIndex = slotIndex;
            }
        }
    }
}
