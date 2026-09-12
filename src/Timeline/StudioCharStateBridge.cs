using System;
using System.Reflection;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Sets clothing / accessory state directly on a Studio character (<see cref="OCIChar"/>), without going
    /// through the Anim/Attitude manipulate panel UI. These are the exact calls the panel's buttons make
    /// (MPCharCtrl.OnClickCosState → SetClothesStateAll, OnClickClothingDetails → SetClothesState,
    /// OnClickAccessories → ShowAccessory, LookAtInfo.OnClick → ChangeLookEyesPtn), so behaviour matches
    /// the panel — but the panel need not be open.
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

        /// <summary>
        /// Sets Line of Sight the same way Studio's Look At buttons do:
        /// <c>MPCharCtrl.LookAtInfo.OnClick</c> → <see cref="OCIChar.ChangeLookEyesPtn"/>.
        /// 0 = Front, 1 = Follow, 2 = Avert, 3 = Fixed, 4 = Adjust.
        /// Eyes only — neck is not touched.
        /// </summary>
        public static bool TrySetLookEyesPtn(OCIChar oci, int ptn)
        {
            if (oci == null) return false;
            try
            {
                oci.ChangeLookEyesPtn(Mathf.Clamp(ptn, 0, 4));
                return true;
            }
            catch (Exception e)
            {
                SandboxServices.Log.LogWarning($"ChangeLookEyesPtn failed: {e.Message}");
                return false;
            }
        }

        /// <summary>
        /// Character currently shown in Manipulate → Character (the Line of Sight panel), or null.
        /// </summary>
        public static OCIChar? TryGetManipulatePanelCharacter()
        {
            try
            {
                EnsureLookAtPanel();
                if (_mpOciCharProp == null)
                    return null;
                object? mp = GetMpCharCtrl();
                if (mp == null) return null;
                return _mpOciCharProp.GetValue(mp, null) as OCIChar;
            }
            catch
            {
                return null;
            }
        }

        /// <summary>
        /// Refreshes the Line of Sight button highlight on the manipulate panel after a programmatic
        /// <see cref="OCIChar.ChangeLookEyesPtn"/> (same as <c>LookAtInfo.UpdateInfo</c>).
        /// </summary>
        public static void TryRefreshLookAtPanel()
        {
            try
            {
                EnsureLookAtPanel();
                if (_lookAtUpdateInfoMethod == null || _lookAtInfoField == null)
                    return;

                object? mp = GetMpCharCtrl();
                if (mp == null)
                    return;

                object? lookAt = _lookAtInfoField.GetValue(mp);
                OCIChar? panelChar = TryGetManipulatePanelCharacter();
                if (lookAt == null || panelChar == null)
                    return;

                _lookAtUpdateInfoMethod.Invoke(lookAt, new object[] { panelChar });
            }
            catch (Exception e)
            {
                SandboxServices.Log.LogWarning($"Line of Sight: could not refresh Studio panel. {e.Message}");
            }
        }

        private const string CharaRootPath = "StudioScene/Canvas Main Menu/02_Manipulate/00_Chara";
        private static bool _lookAtPanelInit;
        private static Type? _mpCharCtrlType;
        private static FieldInfo? _lookAtInfoField;
        private static MethodInfo? _lookAtUpdateInfoMethod;
        private static PropertyInfo? _mpOciCharProp;

        private static void EnsureLookAtPanel()
        {
            if (_lookAtPanelInit) return;
            _lookAtPanelInit = true;

            _mpCharCtrlType = FindType("Studio.MPCharCtrl");
            if (_mpCharCtrlType == null) return;

            _mpOciCharProp = _mpCharCtrlType.GetProperty("ociChar", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            _lookAtInfoField = _mpCharCtrlType.GetField("lookAtInfo", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic);
            if (_lookAtInfoField == null) return;

            _lookAtUpdateInfoMethod = _lookAtInfoField.FieldType.GetMethod(
                "UpdateInfo",
                BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic,
                null,
                new[] { typeof(OCIChar) },
                null);
        }

        private static object? GetMpCharCtrl()
        {
            if (_mpCharCtrlType == null) return null;
            GameObject root = GameObject.Find(CharaRootPath);
            if (root == null) return null;
            return root.GetComponent(_mpCharCtrlType);
        }

        private static Type? FindType(string fullName)
        {
            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    Type? t = asm.GetType(fullName, throwOnError: false);
                    if (t != null) return t;
                }
                catch
                {
                    // ignored
                }
            }
            return null;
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
