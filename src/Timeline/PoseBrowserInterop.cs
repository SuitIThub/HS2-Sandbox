using System;
using System.Collections.Generic;
using System.Linq;
using System.Reflection;
using Studio;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Reflection bridge to the Pose Browser plugin's <c>PoseBrowserExternalApi</c> apply-by-path methods.
    /// Timeline ships as a separate plugin assembly, so it cannot reference the Pose Browser type directly.
    /// </summary>
    public static class PoseBrowserInterop
    {
        private const string ApiTypeName = "PoseBrowserExternalApi";

        private static bool _resolved;
        private static MethodInfo? _applyByPath;
        private static MethodInfo? _applyByPathChar;
        private static MethodInfo? _applyGroupByPath;
        private static MethodInfo? _applyGroupByPathChars;

        private static void EnsureResolved()
        {
            if (_resolved) return;
            _resolved = true;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                Type[] types;
                try
                {
                    types = asm.GetTypes();
                }
                catch (ReflectionTypeLoadException ex)
                {
                    types = ex.Types.Where(t => t != null).ToArray()!;
                }
                catch
                {
                    continue;
                }

                foreach (var t in types)
                {
                    if (t == null || t.Name != ApiTypeName) continue;

                    const BindingFlags flags = BindingFlags.Public | BindingFlags.Static;
                    _applyByPath = t.GetMethod("TryApplyPoseByPath", flags, null, new[] { typeof(string) }, null);
                    _applyByPathChar = t.GetMethod("TryApplyPoseByPath", flags, null, new[] { typeof(string), typeof(OCIChar) }, null);
                    _applyGroupByPath = t.GetMethod("TryApplyGroupPoseByPath", flags, null, new[] { typeof(string) }, null);
                    _applyGroupByPathChars = t.GetMethod("TryApplyGroupPoseByPath", flags, null, new[] { typeof(string), typeof(IList<OCIChar>) }, null);

                    if (_applyByPath != null)
                        return;
                }
            }
        }

        /// <summary>True when the Pose Browser plugin exposes the apply-by-path API.</summary>
        public static bool IsAvailable
        {
            get
            {
                EnsureResolved();
                return _applyByPath != null;
            }
        }

        /// <summary>Applies the pose at <paramref name="posePath"/> to the current workspace selection.</summary>
        public static bool TryApplyPoseByPath(string posePath)
        {
            EnsureResolved();
            return Invoke(_applyByPath, new object?[] { posePath ?? "" });
        }

        /// <summary>Applies the pose at <paramref name="posePath"/> to <paramref name="character"/> only.</summary>
        public static bool TryApplyPoseByPath(string posePath, OCIChar character)
        {
            EnsureResolved();
            return Invoke(_applyByPathChar, new object?[] { posePath ?? "", character });
        }

        /// <summary>Applies the pose group at <paramref name="groupPath"/> to the current workspace selection.</summary>
        public static bool TryApplyGroupPoseByPath(string groupPath)
        {
            EnsureResolved();
            return Invoke(_applyGroupByPath, new object?[] { groupPath ?? "" });
        }

        /// <summary>Applies the pose group at <paramref name="groupPath"/> to <paramref name="characters"/>.</summary>
        public static bool TryApplyGroupPoseByPath(string groupPath, IList<OCIChar> characters)
        {
            EnsureResolved();
            return Invoke(_applyGroupByPathChars, new object?[] { groupPath ?? "", characters });
        }

        private static bool Invoke(MethodInfo? method, object?[] args)
        {
            if (method == null) return false;
            try
            {
                object? r = method.Invoke(null, args);
                return r is bool ok && ok;
            }
            catch
            {
                return false;
            }
        }
    }
}
