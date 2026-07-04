using System;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Sets clothing / accessory state directly on a Studio character (<see cref="OCIChar"/>), without going
    /// through the Anim/Attitude manipulate panel UI. These are the exact calls the panel's buttons make
    /// (MPCharCtrl.OnClickCosState → SetClothesStateAll, OnClickClothingDetails → SetClothesState,
    /// OnClickAccessories → ShowAccessory), so behaviour matches the panel — but the panel need not be open.
    /// </summary>
    internal static class StudioCharStateBridge
    {
        /// <summary>Sets the whole outfit state (0 = On, 1 = Half, 2 = Off).</summary>
        public static bool TrySetOutfitState(OCIChar oci, int stateIndex)
        {
            if (oci == null) return false;
            try
            {
                oci.SetClothesStateAll(Mathf.Clamp(stateIndex, 0, 2));
                return true;
            }
            catch (Exception e)
            {
                SandboxServices.Log.LogWarning($"SetClothesStateAll failed: {e.Message}");
                return false;
            }
        }

        /// <summary>Sets one clothing kind's state. <paramref name="clothingId"/> is the ChaFileDefine.ClothesKind id; state 0 = On, 1 = Half, 2 = Off.</summary>
        public static bool TrySetClothingDetailState(OCIChar oci, int clothingId, int stateIndex)
        {
            if (oci == null || clothingId < 0) return false;
            try
            {
                oci.SetClothesState(clothingId, (byte)Mathf.Clamp(stateIndex, 0, 2));
                return true;
            }
            catch (Exception e)
            {
                SandboxServices.Log.LogWarning($"SetClothesState failed: {e.Message}");
                return false;
            }
        }

        /// <summary>Shows/hides one accessory slot (0..19).</summary>
        public static bool TrySetAccessoryState(OCIChar oci, int slotIndex, bool on)
        {
            if (oci == null || slotIndex < 0) return false;
            try
            {
                oci.ShowAccessory(slotIndex, on);
                return true;
            }
            catch (Exception e)
            {
                SandboxServices.Log.LogWarning($"ShowAccessory failed: {e.Message}");
                return false;
            }
        }
    }
}
