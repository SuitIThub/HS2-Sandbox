using System;
using System.Reflection;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Soft reflection bridge to StudioAi.Plugin (no hard assembly reference).
    /// </summary>
    internal static class StudioAiInterop
    {
        private const string PluginTypeName = "StudioAi.Plugin.StudioAiPlugin";
        private static Type? _pluginType;
        private static int _resolveAttempts;

        public static bool IsPluginLoaded
        {
            get
            {
                EnsureType();
                return _pluginType != null && GetInstance() != null;
            }
        }

        public static bool IsTypePresent
        {
            get
            {
                EnsureType();
                return _pluginType != null;
            }
        }

        public static bool IsSearchBusy => GetStaticBool("IsSearchBusy");

        public static bool IsIndexBusy => GetStaticBool("IsIndexBusy");

        public static bool IsDumpBusy => GetStaticBool("IsDumpBusy");

        public static bool IsProbeBusy => GetStaticBool("IsProbeBusy");

        public static bool IsLookupBusy => GetStaticBool("IsLookupBusy");

        public static bool IsDeleteBusy => GetStaticBool("IsDeleteBusy");

        public static string LastStatus => GetStaticString("LastStatus") ?? "";

        public static string LastIndexStatus => GetStaticString("LastIndexStatus") ?? "";

        public static string LastIndexPhase => GetStaticString("LastIndexPhase") ?? "";

        public static string LastIndexPhaseDetail => GetStaticString("LastIndexPhaseDetail") ?? "";

        public static string LastCoreUrl => GetStaticString("LastCoreUrl") ?? "";

        public static int LastHitCount => GetStaticInt("LastHitCount");

        public static string LastQuery => GetStaticString("LastQuery") ?? "";

        public static string CurrentIndexVersion => GetStaticString("CurrentIndexVersion") ?? "";

        public static string LastIndexedPosePath => GetStaticString("LastIndexedPosePath") ?? "";
        public static string LastIndexedDescription => GetStaticString("LastIndexedDescription") ?? "";
        public static string LastIndexedTagsCsv => GetStaticString("LastIndexedTagsCsv") ?? "";
        public static string LastIndexedSynonymsCsv => GetStaticString("LastIndexedSynonymsCsv") ?? "";
        public static string LastIndexedUpdatedAt => GetStaticString("LastIndexedUpdatedAt") ?? "";
        public static string LastIndexedVersion => GetStaticString("LastIndexedVersion") ?? "";
        public static string LastIndexedCapturesPacked => GetStaticString("LastIndexedCapturesPacked") ?? "";

        public static bool LastLookupFound => GetStaticBool("LastLookupFound");
        public static string LastLookupPath => GetStaticString("LastLookupPath") ?? "";
        public static string LastLookupDescription => GetStaticString("LastLookupDescription") ?? "";
        public static string LastLookupTagsCsv => GetStaticString("LastLookupTagsCsv") ?? "";
        public static string LastLookupSynonymsCsv => GetStaticString("LastLookupSynonymsCsv") ?? "";
        public static string LastLookupUpdatedAt => GetStaticString("LastLookupUpdatedAt") ?? "";
        public static string LastLookupVersion => GetStaticString("LastLookupVersion") ?? "";
        public static string LastLookupCapturesPacked => GetStaticString("LastLookupCapturesPacked") ?? "";
        public static string LastLookupError => GetStaticString("LastLookupError") ?? "";

        /// <summary>Starts a search. Returns null/empty on success, otherwise an error reason.</summary>
        public static string? TryBeginSearch(string query)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found (DLL not loaded)";
            if (GetInstance() == null)
                return "StudioAI Instance is null (plugin disabled or Awake failed)";
            if (string.IsNullOrWhiteSpace(query))
                return "Empty query";

            try
            {
                var m = _pluginType.GetMethod("TryBeginSearch", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryBeginSearch missing – update StudioAi.Plugin.dll";

                var result = m.Invoke(null, new object[] { query.Trim() });
                if (result is string s)
                    return string.IsNullOrEmpty(s) ? null : s;
                if (result is true)
                    return null;
                if (result is false)
                    return "TryBeginSearch returned false";
                return "Unexpected TryBeginSearch return: " + (result?.GetType().Name ?? "null");
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static bool TryClearAiFilter()
        {
            EnsureType();
            if (_pluginType == null)
                return PoseBrowserExternalApi.TryClearAiSearchResults();
            try
            {
                var m = _pluginType.GetMethod("TryClearAiFilterStatic", BindingFlags.Public | BindingFlags.Static);
                if (m != null && m.Invoke(null, null) is true)
                    return true;
            }
            catch
            {
                // fall through
            }

            return PoseBrowserExternalApi.TryClearAiSearchResults();
        }

        public static bool TryProbeCore(out string detail)
        {
            detail = "StudioAI plugin not loaded";
            EnsureType();
            if (_pluginType == null)
                return false;
            if (GetInstance() == null)
            {
                detail = "StudioAI Instance is null (plugin disabled or Awake failed)";
                return false;
            }

            try
            {
                // Prefer string ProbeCore() — no `out` (Unity Mono reflection-friendly)
                var m = _pluginType.GetMethod("ProbeCore", BindingFlags.Public | BindingFlags.Static);
                if (m != null && m.GetParameters().Length == 0)
                {
                    detail = m.Invoke(null, null) as string ?? "null";
                    return detail.StartsWith("OK", StringComparison.Ordinal);
                }

                // Legacy: TryProbeCore(out string)
                m = _pluginType.GetMethod("TryProbeCore", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                {
                    detail = "ProbeCore missing – update StudioAi.Plugin.dll";
                    return false;
                }

                var args = new object?[] { null };
                var ok = m.Invoke(null, args) is true;
                detail = args[0] as string ?? (ok ? "ok" : "failed");
                return ok;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                detail = inner.GetType().Name + ": " + inner.Message;
                return false;
            }
            catch (Exception ex)
            {
                detail = ex.GetType().Name + ": " + ex.Message;
                return false;
            }
        }

        /// <summary>Index entire pose root via StudioAI plugin.</summary>
        public static string? TryBeginIndexRoot(string poseRoot)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod("TryBeginIndexRoot", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryBeginIndexRoot missing – update StudioAi.Plugin.dll";
                var result = m.Invoke(null, new object[] { poseRoot });
                return result as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static string? TryBeginIndexPaths(System.Collections.Generic.IList<string> absolutePaths)
        {
            return TryBeginIndexPaths(absolutePaths, null, null, false);
        }

        public static string? TryBeginIndexPaths(
            System.Collections.Generic.IList<string> absolutePaths,
            System.Collections.Generic.IList<string>? tagsCsvPerPath)
        {
            return TryBeginIndexPaths(absolutePaths, tagsCsvPerPath, null, false);
        }

        public static string? TryBeginIndexPaths(
            System.Collections.Generic.IList<string> absolutePaths,
            System.Collections.Generic.IList<string>? tagsCsvPerPath,
            string? extraPrompt,
            bool nsfw)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var mFull = _pluginType.GetMethod(
                    "TryBeginIndexPaths",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[]
                    {
                        typeof(System.Collections.Generic.IList<string>),
                        typeof(System.Collections.Generic.IList<string>),
                        typeof(string),
                        typeof(bool)
                    },
                    null);
                if (mFull != null)
                {
                    var result = mFull.Invoke(
                        null,
                        new object?[] { absolutePaths, tagsCsvPerPath, extraPrompt, nsfw });
                    return result as string;
                }

                if (tagsCsvPerPath != null)
                {
                    var mTagged = _pluginType.GetMethod(
                        "TryBeginIndexPaths",
                        BindingFlags.Public | BindingFlags.Static,
                        null,
                        new[]
                        {
                            typeof(System.Collections.Generic.IList<string>),
                            typeof(System.Collections.Generic.IList<string>)
                        },
                        null);
                    if (mTagged != null)
                    {
                        var result = mTagged.Invoke(null, new object[] { absolutePaths, tagsCsvPerPath });
                        return result as string;
                    }
                }

                var m = _pluginType.GetMethod(
                    "TryBeginIndexPaths",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(System.Collections.Generic.IList<string>) },
                    null);
                if (m == null)
                    return "TryBeginIndexPaths missing – update StudioAi.Plugin.dll";
                var result2 = m.Invoke(null, new object[] { absolutePaths });
                return result2 as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static string? TryBeginLookupIndex(System.Collections.Generic.IList<string> absolutePaths)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod("TryBeginLookupIndex", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryBeginLookupIndex missing – update StudioAi.Plugin.dll";
                return m.Invoke(null, new object[] { absolutePaths }) as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static string? TryBeginDeleteIndexPaths(System.Collections.Generic.IList<string> absolutePaths)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod("TryBeginDeleteIndexPaths", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryBeginDeleteIndexPaths missing – update StudioAi.Plugin.dll";
                return m.Invoke(null, new object[] { absolutePaths }) as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        /// <summary>
        /// Cancel indexing. immediate=true aborts ASAP; false finishes the current pose first.
        /// </summary>
        public static string? TryCancelIndex(bool immediate)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod(
                    "TryCancelIndex",
                    BindingFlags.Public | BindingFlags.Static,
                    null,
                    new[] { typeof(bool) },
                    null);
                if (m == null)
                    return "TryCancelIndex missing – update StudioAi.Plugin.dll";
                return m.Invoke(null, new object[] { immediate }) as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static string? TryClearIndex()
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod("TryClearIndex", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryClearIndex missing – update StudioAi.Plugin.dll";
                return m.Invoke(null, null) as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        public static string? TryDumpIndexEntries(System.Collections.Generic.IList<string> absolutePaths)
        {
            EnsureType();
            if (_pluginType == null)
                return "StudioAI type not found";
            if (GetInstance() == null)
                return "StudioAI Instance is null";
            try
            {
                var m = _pluginType.GetMethod("TryDumpIndexEntries", BindingFlags.Public | BindingFlags.Static);
                if (m == null)
                    return "TryDumpIndexEntries missing – update StudioAi.Plugin.dll";
                return m.Invoke(null, new object[] { absolutePaths }) as string;
            }
            catch (TargetInvocationException tex)
            {
                var inner = tex.InnerException ?? tex;
                return inner.GetType().Name + ": " + inner.Message;
            }
            catch (Exception ex)
            {
                return ex.GetType().Name + ": " + ex.Message;
            }
        }

        private static object? GetInstance()
        {
            EnsureType();
            if (_pluginType == null) return null;
            try
            {
                var p = _pluginType.GetProperty("Instance", BindingFlags.Public | BindingFlags.Static);
                if (p != null)
                    return p.GetValue(null, null);

                // Plugin 0.5.2+ exposes Instance as a public static field (Unity Mono–friendly).
                var f = _pluginType.GetField("Instance", BindingFlags.Public | BindingFlags.Static);
                return f?.GetValue(null);
            }
            catch
            {
                return null;
            }
        }

        private static void EnsureType()
        {
            if (_pluginType != null) return;
            // Retry a few times — StudioAI may load after PoseBrowser first paints.
            if (_resolveAttempts > 30) return;
            _resolveAttempts++;

            foreach (var asm in AppDomain.CurrentDomain.GetAssemblies())
            {
                try
                {
                    var t = asm.GetType(PluginTypeName);
                    if (t != null)
                    {
                        _pluginType = t;
                        return;
                    }
                }
                catch
                {
                    // ignore
                }
            }
        }

        private static string? GetStaticString(string name)
        {
            EnsureType();
            if (_pluginType == null) return null;
            try
            {
                var p = _pluginType.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                return p?.GetValue(null, null) as string;
            }
            catch
            {
                return null;
            }
        }

        private static bool GetStaticBool(string name)
        {
            EnsureType();
            if (_pluginType == null) return false;
            try
            {
                var p = _pluginType.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                return p?.GetValue(null, null) is true;
            }
            catch
            {
                return false;
            }
        }

        private static int GetStaticInt(string name)
        {
            EnsureType();
            if (_pluginType == null) return 0;
            try
            {
                var p = _pluginType.GetProperty(name, BindingFlags.Public | BindingFlags.Static);
                var v = p?.GetValue(null, null);
                return v is int i ? i : 0;
            }
            catch
            {
                return 0;
            }
        }
    }
}
