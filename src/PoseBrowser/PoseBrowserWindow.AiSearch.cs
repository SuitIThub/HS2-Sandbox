using System;
using System.Collections.Generic;
using System.Linq;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// AI search allowlist + Options index controls (Stage 5b).
    /// Search bar + AI toggle: Enter runs Core FTS; active hits filter the grid by path
    /// (not by DisplayName literal match on the query).
    /// </summary>
    public partial class PoseBrowserWindow
    {
        private HashSet<string>? _aiSearchPaths;
        private bool _aiSearchActive;
        /// <summary>When true, Search bar queries also hit StudioAI Core FTS.</summary>
        private bool _aiSearchEnabled = true;

        /// <summary>Short, user-facing status for the main window (never raw HTTP dumps).</summary>
        private string _aiUiStatus = "";
        private bool _confirmClearIndex;
        private bool _aiWasIndexBusy;
        private bool _aiWasSearchBusy;
        private bool _aiWasDumpBusy;
        private bool _aiWasProbeBusy;

        /// <summary>True when an AI path allowlist is filtering the grid.</summary>
        public bool AiSearchActive => _aiSearchActive && _aiSearchPaths != null && _aiSearchPaths.Count > 0;

        public bool AiSearchEnabled => _aiSearchEnabled;

        /// <summary>
        /// Restrict the grid to poses whose relative path is in <paramref name="paths"/>
        /// (intersection with tag/favorite filters; search text is the AI query only).
        /// Empty/null clears the AI filter.
        /// </summary>
        public void SetAiSearchResults(IEnumerable<string>? paths)
        {
            if (!_aiSearchEnabled || paths == null)
            {
                ClearAiSearchResults();
                return;
            }

            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            foreach (var raw in paths)
            {
                if (string.IsNullOrWhiteSpace(raw)) continue;
                string key = PoseBrowserHostService.NormalizePoseKey(raw);
                if (string.IsNullOrEmpty(key) && _dataService != null)
                    key = PoseGroupDatabase.NormalizeMemberPath(raw.Replace('\\', '/'));
                if (!string.IsNullOrEmpty(key))
                    set.Add(key);
            }

            if (set.Count == 0)
            {
                ClearAiSearchResults();
                _aiUiStatus = "No matching poses";
                return;
            }

            _aiSearchPaths = set;
            _aiSearchActive = true;
            ApplyFilters();
            _aiUiStatus = $"{_displayEntries?.Count ?? 0} matching poses";
        }

        public void ClearAiSearchResults()
        {
            if (!_aiSearchActive && (_aiSearchPaths == null || _aiSearchPaths.Count == 0))
                return;
            InvalidateAiSearchAllowlist();
            ApplyFilters();
        }

        /// <summary>Drop AI path allowlist without rebuilding the grid (caller applies filters).</summary>
        private void InvalidateAiSearchAllowlist()
        {
            _aiSearchActive = false;
            _aiSearchPaths = null;
        }

        private void ApplyAiSearchIntersection()
        {
            if (!_aiSearchEnabled || !_aiSearchActive || _aiSearchPaths == null || _aiSearchPaths.Count == 0)
                return;
            if (_dataService == null)
                return;

            string root = _dataService.PoseRootPath;
            _displayEntries = _displayEntries
                .Where(e =>
                {
                    string rel = PoseGroupDatabase.NormalizeMemberPath(e.Item.RelativePath(root));
                    return !string.IsNullOrEmpty(rel) && _aiSearchPaths!.Contains(rel);
                })
                .ToList();
        }

        /// <summary>Called from the normal Search bar when AI toggle is on (Enter / toggle on).</summary>
        private void SubmitUnifiedAiSearch()
        {
            if (!_aiSearchEnabled)
                return;

            string q = _searchText?.Trim() ?? "";
            if (string.IsNullOrEmpty(q))
            {
                ClearAiSearchResults();
                StudioAiInterop.TryClearAiFilter();
                _aiUiStatus = "";
                return;
            }

            if (!StudioAiInterop.IsTypePresent)
            {
                _aiUiStatus = "StudioAI not available";
                SandboxServices.Log.LogError("[PoseBrowser/AI] StudioAI DLL not loaded");
                return;
            }

            if (StudioAiInterop.IsSearchBusy)
                return;

            _aiUiStatus = "Searching…";
            _aiWasSearchBusy = true;
            SandboxServices.Log.LogInfo("[PoseBrowser/AI] unified search: " + q);
            var err = StudioAiInterop.TryBeginSearch(q);
            if (!string.IsNullOrEmpty(err))
            {
                _aiUiStatus = "Search failed";
                SandboxServices.Log.LogError("[PoseBrowser/AI] TryBeginSearch: " + err);
            }
        }

        private void DrawAiToggleAndStatusInFilterBar()
        {
            bool aiOn = GUILayout.Toggle(
                _aiSearchEnabled,
                new GUIContent(
                    "AI",
                    "On: Enter searches StudioAI (semantic). Grid shows AI hits without filename filter."),
                PoseBrowserScale.W(36f));
            if (aiOn != _aiSearchEnabled)
            {
                _aiSearchEnabled = aiOn;
                if (!_aiSearchEnabled)
                {
                    ClearAiSearchResults();
                    StudioAiInterop.TryClearAiFilter();
                    _aiUiStatus = "";
                }
                else if (!string.IsNullOrWhiteSpace(_searchText))
                {
                    SubmitUnifiedAiSearch();
                }
            }

            if (StudioAiInterop.IsSearchBusy || StudioAiInterop.IsIndexBusy)
            {
                GUILayout.Label("…", PoseBrowserScale.W(16f));
            }
            else if (AiSearchActive)
            {
                var c = GUI.color;
                GUI.color = new Color(0.55f, 0.85f, 1f);
                GUILayout.Label($"{_displayEntries?.Count ?? 0}", PoseBrowserScale.W(40f));
                GUI.color = c;
            }
        }

        private void SyncAiUiFromPlugin()
        {
            if (!StudioAiInterop.IsTypePresent || !StudioAiInterop.IsPluginLoaded)
                return;

            bool indexBusy = StudioAiInterop.IsIndexBusy;
            bool searchBusy = StudioAiInterop.IsSearchBusy;
            bool dumpBusy = StudioAiInterop.IsDumpBusy;
            bool probeBusy = StudioAiInterop.IsProbeBusy;
            string plugin = StudioAiInterop.LastStatus ?? "";

            if (_aiWasIndexBusy && !indexBusy)
                _aiUiStatus = FinishMessage(plugin, "Index finished");
            if (_aiWasSearchBusy && !searchBusy)
                _aiUiStatus = FinishMessage(plugin, "Search done");
            if (_aiWasDumpBusy && !dumpBusy)
                _aiUiStatus = FinishMessage(plugin, "Dumped to log");
            if (_aiWasProbeBusy && !probeBusy)
                _aiUiStatus = FinishMessage(plugin, "Core connected");

            _aiWasIndexBusy = indexBusy;
            _aiWasSearchBusy = searchBusy;
            _aiWasDumpBusy = dumpBusy;
            _aiWasProbeBusy = probeBusy;
        }

        private static string FinishMessage(string pluginStatus, string fallback)
        {
            if (string.IsNullOrWhiteSpace(pluginStatus))
                return fallback;
            if (LooksInProgress(pluginStatus))
                return fallback;
            // Keep short plugin finish lines; drop long debug dumps
            return pluginStatus.Length <= 80 ? pluginStatus : fallback;
        }

        private static bool LooksInProgress(string s)
        {
            if (string.IsNullOrEmpty(s)) return false;
            if (s.EndsWith("…") || s.EndsWith("...")) return true;
            return s.StartsWith("Indexing", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Searching", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Clearing", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Loading", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Writing", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Checking", StringComparison.OrdinalIgnoreCase)
                   || s.StartsWith("Probing", StringComparison.OrdinalIgnoreCase);
        }

        private string BuildAiStatusLine()
        {
            SyncAiUiFromPlugin();

            if (!StudioAiInterop.IsTypePresent || !StudioAiInterop.IsPluginLoaded)
                return _aiSearchEnabled ? "StudioAI not available" : "";

            if (StudioAiInterop.IsIndexBusy)
                return string.IsNullOrEmpty(StudioAiInterop.LastStatus) || LooksInProgress(StudioAiInterop.LastStatus)
                    ? "Indexing…"
                    : StudioAiInterop.LastStatus;

            if (StudioAiInterop.IsDumpBusy)
                return "Writing index to log…";

            if (StudioAiInterop.IsSearchBusy)
                return "Searching…";

            if (StudioAiInterop.IsProbeBusy)
                return "Checking Core…";

            // Finish / idle messages always shown (also when AI toggle is off)
            if (!string.IsNullOrEmpty(_aiUiStatus))
                return _aiUiStatus;

            if (!_aiSearchEnabled)
                return "";

            if (AiSearchActive)
                return $"{_displayEntries.Count} matching poses";

            return "";
        }

        internal List<string> GetSelectedLibraryRelativePaths()
        {
            var list = new List<string>();
            if (_dataService == null || _filteredItems == null)
                return list;
            string root = _dataService.PoseRootPath;
            foreach (var it in _filteredItems)
            {
                if (!it.IsSelected || !string.IsNullOrEmpty(it.ImportPackEntryId))
                    continue;
                string rel = it.RelativePath(root);
                if (!string.IsNullOrEmpty(rel))
                    list.Add(rel);
            }
            return list;
        }

        internal List<string> GetSelectedLibraryAbsolutePaths()
        {
            var list = new List<string>();
            if (_filteredItems == null)
                return list;
            foreach (var it in _filteredItems)
            {
                if (!it.IsSelected || !string.IsNullOrEmpty(it.ImportPackEntryId))
                    continue;
                if (!string.IsNullOrEmpty(it.FilePath))
                    list.Add(it.FilePath);
            }
            return list;
        }

        private void DrawStudioAiDebugOptionsSection(GUIStyle wrap)
        {
            GUILayout.Space(14f);
            GUILayout.Label("<b>StudioAI</b>", wrap);
            GUILayout.Label(
                "Search with the AI toggle. Chat is F9. Details go to the BepInEx log.",
                wrap);

            if (!StudioAiInterop.IsTypePresent)
            {
                GUILayout.Label("StudioAI plugin not found.", wrap);
                return;
            }

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Probe Core", PoseBrowserScale.H(24f)))
            {
                SandboxServices.Log.LogInfo("[PoseBrowser/AI] Probe Core clicked");
                StudioAiInterop.TryProbeCore(out _);
                _aiUiStatus = "Checking Core…";
                _aiWasProbeBusy = true;
            }

            if (GUILayout.Button("Clear AI filter", PoseBrowserScale.H(24f)))
            {
                ClearAiSearchResults();
                StudioAiInterop.TryClearAiFilter();
                _aiUiStatus = "";
            }

            GUI.enabled = !StudioAiInterop.IsIndexBusy;
            if (GUILayout.Button(
                    StudioAiInterop.IsIndexBusy ? "Indexing…" : "Index all poses",
                    PoseBrowserScale.H(24f)))
            {
                TriggerIndexAll();
            }
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUI.enabled = !StudioAiInterop.IsIndexBusy;
            if (GUILayout.Button("Dump selected index → log", PoseBrowserScale.H(24f)))
                TriggerDumpSelectedIndex();
            GUI.enabled = true;
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            if (!_confirmClearIndex)
            {
                GUI.enabled = !StudioAiInterop.IsIndexBusy;
                if (GUILayout.Button("Clear pose index…", PoseBrowserScale.H(24f)))
                    _confirmClearIndex = true;
                GUI.enabled = true;
            }
            else
            {
                GUILayout.Label("Delete ALL indexed poses?", PoseBrowserScale.H(24f));
                GUI.enabled = !StudioAiInterop.IsIndexBusy;
                if (GUILayout.Button("Confirm clear", PoseBrowserScale.H(24f)))
                {
                    _confirmClearIndex = false;
                    TriggerClearIndex();
                }
                GUI.enabled = true;
                if (GUILayout.Button("Cancel", PoseBrowserScale.H(24f)))
                    _confirmClearIndex = false;
            }
            GUILayout.EndHorizontal();
        }

        private void TriggerDumpSelectedIndex()
        {
            var paths = GetSelectedLibraryAbsolutePaths();
            if (paths.Count == 0)
            {
                _aiUiStatus = "Select poses first";
                SandboxServices.Log.LogInfo("[PoseBrowser/AI] Dump index: nothing selected");
                return;
            }

            SandboxServices.Log.LogInfo("[PoseBrowser/AI] Dump index for " + paths.Count + " selected");
            var err = StudioAiInterop.TryDumpIndexEntries(paths);
            _aiUiStatus = string.IsNullOrEmpty(err) ? "Writing index to log…" : "Could not dump index";
            if (string.IsNullOrEmpty(err))
                _aiWasDumpBusy = true;
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogError("[PoseBrowser/AI] " + err);
        }

        private void TriggerClearIndex()
        {
            SandboxServices.Log.LogInfo("[PoseBrowser/AI] Clear pose index");
            var err = StudioAiInterop.TryClearIndex();
            _aiUiStatus = string.IsNullOrEmpty(err) ? "Clearing index…" : "Could not clear index";
            if (string.IsNullOrEmpty(err))
                _aiWasIndexBusy = true;
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogError("[PoseBrowser/AI] " + err);
        }

        private void TriggerIndexAll()
        {
            string? root = _dataService?.PoseRootPath ?? PoseBrowserHostService.PoseRoot;
            if (string.IsNullOrEmpty(root))
            {
                _aiUiStatus = "No pose library found";
                return;
            }

            SandboxServices.Log.LogInfo("[PoseBrowser/AI] Index all under " + root);
            var err = StudioAiInterop.TryBeginIndexRoot(root);
            _aiUiStatus = string.IsNullOrEmpty(err) ? "Indexing…" : "Could not start indexing";
            if (string.IsNullOrEmpty(err))
                _aiWasIndexBusy = true;
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogError("[PoseBrowser/AI] " + err);
        }

        private void TriggerIndexSelection(IList<PoseGridItem> selected)
        {
            if (selected == null || selected.Count == 0)
                return;
            // Opens Index dock prompt (extra context + NSFW) before starting.
            OpenIndexPromptForSelection();
        }
    }
}
