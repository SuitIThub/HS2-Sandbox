using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>Docked Index pane — view / reindex / delete StudioAI pose index entries.</summary>
    public partial class PoseBrowserWindow
    {
        private const int IndexWindowId = SandboxImguiWindowIds.PoseBrowser.Index;
        private const float IndexPaneDefaultWidthBase = 380f;
        private float IndexPaneDefaultWidth => PoseBrowserScale.Px(IndexPaneDefaultWidthBase);

        private bool _showIndexPane;
        private Rect _indexWindowRect;
        private Vector2 _indexScroll;

        private string _indexLookupKey = "";
        private float _indexLookupCooldown;
        private bool _indexAwaitingLookup;

        private bool _indexPromptOpen;
        private string _indexExtraPrompt = "";
        private bool _indexNsfw;
        private bool _indexConfirmDelete;

        private string _indexCaptureCacheKey = "";
        private readonly List<Texture2D> _indexCaptureTextures = new List<Texture2D>();
        private readonly List<string> _indexCaptureLabels = new List<string>();

        private void InitIndexPane()
        {
            _indexWindowRect = new Rect(
                windowRect.xMax + 6f,
                windowRect.y,
                IndexPaneDefaultWidth,
                windowRect.height);
        }

        private void DrawIndexTopBarButton()
        {
            if (!StudioAiInterop.IsTypePresent)
                return;
            if (GUILayout.Button(
                    _showIndexPane ? "Index ▶" : "Index",
                    PoseBrowserScale.W(64f),
                    PoseBrowserScale.H(24f)))
                _showIndexPane = !_showIndexPane;
        }

        private void DrawIndexWindowContent(int id)
        {
            TickIndexLookup();
            var wrap = new GUIStyle(GUI.skin.label) { wordWrap = true, richText = true };
            _indexScroll = GUILayout.BeginScrollView(_indexScroll);

            if (!StudioAiInterop.IsTypePresent)
            {
                GUILayout.Label("StudioAI plugin not loaded.", wrap);
                GUILayout.EndScrollView();
                GUI.DragWindow(new Rect(0, 0, 10000, 20));
                return;
            }

            if (StudioAiInterop.IsIndexBusy)
            {
                DrawIndexBusyView(wrap);
            }
            else if (_indexPromptOpen)
            {
                DrawIndexPromptPanel(wrap);
            }
            else
            {
                var selected = GetSelectedLibraryItems();
                if (selected.Count == 0)
                    GUILayout.Label("Select a pose to view its index entry.", wrap);
                else if (selected.Count == 1)
                    DrawIndexSingleView(selected[0], wrap);
                else
                    DrawIndexMultiView(selected, wrap);
            }

            GUILayout.EndScrollView();
            GUI.DragWindow(new Rect(0, 0, 10000, 20));
        }

        private List<PoseGridItem> GetSelectedLibraryItems()
        {
            var list = new List<PoseGridItem>();
            if (_filteredItems == null)
                return list;
            foreach (var item in _filteredItems)
            {
                if (item == null || !item.IsSelected)
                    continue;
                if (!string.IsNullOrEmpty(item.ImportPackEntryId))
                    continue;
                if (string.IsNullOrEmpty(item.FilePath))
                    continue;
                list.Add(item);
            }
            return list;
        }

        private void TickIndexLookup()
        {
            if (!_showIndexPane || StudioAiInterop.IsIndexBusy || _indexPromptOpen)
                return;

            var selected = GetSelectedLibraryItems();
            if (selected.Count != 1)
            {
                _indexLookupKey = "";
                return;
            }

            var path = selected[0].FilePath ?? "";
            if (path != _indexLookupKey)
            {
                _indexLookupKey = path;
                _indexLookupCooldown = 0.15f;
                _indexAwaitingLookup = true;
                _indexConfirmDelete = false;
            }

            if (!_indexAwaitingLookup)
                return;

            _indexLookupCooldown -= Time.unscaledDeltaTime;
            if (_indexLookupCooldown > 0f || StudioAiInterop.IsLookupBusy)
                return;

            _indexAwaitingLookup = false;
            var err = StudioAiInterop.TryBeginLookupIndex(new List<string> { path });
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogWarning("[PoseBrowser/Index] lookup: " + err);
        }

        private void DrawIndexBusyView(GUIStyle wrap)
        {
            GUILayout.Label("<b>Indexing…</b>", wrap);
            GUILayout.Label(StudioAiInterop.LastIndexStatus, wrap);
            GUILayout.Space(6f);
            DrawIndexPhaseProgress(wrap);
            GUILayout.Space(8f);

            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Cancel now", PoseBrowserScale.H(26f)))
            {
                var err = StudioAiInterop.TryCancelIndex(immediate: true);
                if (!string.IsNullOrEmpty(err))
                    Debug.LogWarning("[PoseBrowser] Cancel index: " + err);
            }
            if (GUILayout.Button("Stop after this pose", PoseBrowserScale.H(26f)))
            {
                var err = StudioAiInterop.TryCancelIndex(immediate: false);
                if (!string.IsNullOrEmpty(err))
                    Debug.LogWarning("[PoseBrowser] Stop after pose: " + err);
            }
            GUILayout.EndHorizontal();
            GUILayout.Label(
                "Cancel now stops as soon as possible. Stop after this pose finishes the current entry first.",
                wrap);
            GUILayout.Space(8f);

            if (string.IsNullOrEmpty(StudioAiInterop.LastIndexedDescription) &&
                string.IsNullOrEmpty(StudioAiInterop.LastIndexedPosePath))
            {
                GUILayout.Label("Waiting for first finished pose…", wrap);
                return;
            }

            GUILayout.Label("<b>Last indexed</b>", wrap);
            DrawFormattedIndexEntry(
                Path.GetFileNameWithoutExtension(StudioAiInterop.LastIndexedPosePath),
                StudioAiInterop.LastIndexedDescription,
                StudioAiInterop.LastIndexedTagsCsv,
                StudioAiInterop.LastIndexedSynonymsCsv,
                StudioAiInterop.LastIndexedUpdatedAt,
                StudioAiInterop.LastIndexedVersion,
                showCaptures: true,
                StudioAiInterop.LastIndexedCapturesPacked,
                wrap);
        }

        private static readonly (string Id, string Label)[] IndexPipelineSteps =
        {
            ("apply_pose", "1. Apply pose"),
            ("settle", "2. Settle mesh"),
            ("capture", "3. Capture views"),
            ("posecode", "4. Posecode"),
            ("joycaption_load", "5. Load JoyCaption"),
            ("joycaption", "6. Caption views"),
            ("merge", "7. Merge entry"),
            ("store", "8. Store"),
            ("clip", "9. CLIP embed"),
            ("lookup", "10. Load result"),
        };

        private void DrawIndexPhaseProgress(GUIStyle wrap)
        {
            var phase = (StudioAiInterop.LastIndexPhase ?? "").Trim().ToLowerInvariant();
            var detail = StudioAiInterop.LastIndexPhaseDetail ?? "";

            string headline = FormatIndexPhaseHeadline(phase, detail);
            GUILayout.Label("<b>Current step:</b> " + EscapeRich(headline), wrap);
            if (!string.IsNullOrEmpty(detail) &&
                !string.Equals(detail, headline, StringComparison.OrdinalIgnoreCase))
            {
                GUILayout.Label(EscapeRich(detail), wrap);
            }

            GUILayout.Space(4f);
            int activeIdx = IndexPhaseOrder(phase);
            for (int i = 0; i < IndexPipelineSteps.Length; i++)
            {
                var step = IndexPipelineSteps[i];
                string mark;
                if (phase == "failed")
                    mark = i <= activeIdx ? "×" : "·";
                else if (phase == "done" || phase == "cancelled")
                    mark = "✓";
                else if (i < activeIdx)
                    mark = "✓";
                else if (i == activeIdx)
                    mark = "►";
                else
                    mark = "·";

                bool isActive = i == activeIdx && phase != "done" && phase != "failed" && phase != "cancelled";
                string line = isActive
                    ? mark + " <b>" + step.Label + "</b>"
                    : mark + " " + step.Label;
                GUILayout.Label(line, wrap);
            }
        }

        private static int IndexPhaseOrder(string phase)
        {
            switch (phase)
            {
                case "connecting":
                case "core":
                    return 2; // about to capture / in core
                case "apply_pose":
                    return 0;
                case "settle":
                    return 1;
                case "capture":
                case "offline":
                    return 2;
                case "posecode":
                    return 3;
                case "joycaption_load":
                    return 4;
                case "joycaption":
                    return 5;
                case "merge":
                    return 6;
                case "store":
                    return 7;
                case "clip":
                    return 8;
                case "lookup":
                    return 9;
                case "done":
                case "cancelled":
                    return IndexPipelineSteps.Length;
                case "stopping":
                    return 5; // keep checklist mid-pipeline while finishing current pose
                case "failed":
                    return 0;
                default:
                    return 2;
            }
        }

        private static string FormatIndexPhaseHeadline(string phase, string detail)
        {
            switch (phase)
            {
                case "connecting":
                    return "Connecting to Core…";
                case "apply_pose":
                    return "Applying pose in Studio";
                case "settle":
                    return "Waiting for mesh to settle";
                case "core":
                    return "Core pipeline running…";
                case "capture":
                    return "Capturing camera views";
                case "posecode":
                    return "Deriving posecode";
                case "joycaption_load":
                    return "Loading JoyCaption";
                case "joycaption":
                    return string.IsNullOrEmpty(detail) ? "Captioning views" : "Captioning: " + detail;
                case "merge":
                    return "Merging index entry";
                case "store":
                    return "Writing to index";
                case "clip":
                    return "Computing CLIP embedding";
                case "lookup":
                    return "Loading finished entry";
                case "offline":
                    return "Offline folder index";
                case "stopping":
                    return "Finishing current pose, then stopping…";
                case "cancelled":
                    return "Cancelled";
                case "done":
                    return "Finished";
                case "failed":
                    return "Failed";
                default:
                    return string.IsNullOrEmpty(phase) ? "Working…" : phase;
            }
        }

        private void DrawIndexSingleView(PoseGridItem item, GUIStyle wrap)
        {
            var name = item.DisplayName ?? Path.GetFileNameWithoutExtension(item.FilePath) ?? "?";
            GUILayout.Label("<b>" + EscapeRich(name) + "</b>", wrap);

            if (StudioAiInterop.IsLookupBusy || _indexAwaitingLookup)
            {
                GUILayout.Label("Loading index…", wrap);
                DrawIndexActionButtons(new List<PoseGridItem> { item }, wrap);
                return;
            }

            if (!string.IsNullOrEmpty(StudioAiInterop.LastLookupError))
            {
                GUILayout.Label("Lookup error: " + StudioAiInterop.LastLookupError, wrap);
                DrawIndexActionButtons(new List<PoseGridItem> { item }, wrap);
                return;
            }

            if (!StudioAiInterop.LastLookupFound ||
                !string.Equals(StudioAiInterop.LastLookupPath, item.FilePath, StringComparison.OrdinalIgnoreCase))
            {
                // Path may normalize differently — still show if description present and only one selected
                if (!StudioAiInterop.LastLookupFound)
                {
                    GUILayout.Label("Not indexed yet.", wrap);
                    DrawIndexActionButtons(new List<PoseGridItem> { item }, wrap);
                    return;
                }
            }

            DrawFormattedIndexEntry(
                name,
                StudioAiInterop.LastLookupDescription,
                StudioAiInterop.LastLookupTagsCsv,
                StudioAiInterop.LastLookupSynonymsCsv,
                StudioAiInterop.LastLookupUpdatedAt,
                StudioAiInterop.LastLookupVersion,
                showCaptures: false,
                capturesPacked: "",
                wrap);

            DrawIndexActionButtons(new List<PoseGridItem> { item }, wrap);
        }

        private void DrawIndexMultiView(List<PoseGridItem> selected, GUIStyle wrap)
        {
            GUILayout.Label(selected.Count + " poses selected.", wrap);
            GUILayout.Label("Entries are not listed here — index or delete the whole selection.", wrap);
            GUILayout.Space(6f);
            DrawIndexActionButtons(selected, wrap);
        }

        private void DrawIndexActionButtons(List<PoseGridItem> selected, GUIStyle wrap)
        {
            bool busy = StudioAiInterop.IsIndexBusy || StudioAiInterop.IsDeleteBusy;
            GUI.enabled = !busy && selected.Count > 0;
            string indexLabel = selected.Count == 1
                ? (StudioAiInterop.LastLookupFound ? "Reindex…" : "Index…")
                : "Index " + selected.Count + "…";
            if (GUILayout.Button(indexLabel, PoseBrowserScale.H(26f)))
            {
                _indexPromptOpen = true;
                _indexConfirmDelete = false;
            }

            GUILayout.Space(4f);
            if (_indexConfirmDelete)
            {
                GUILayout.Label(
                    selected.Count == 1
                        ? "Delete this index entry?"
                        : "Delete " + selected.Count + " index entries?",
                    wrap);
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Confirm delete", PoseBrowserScale.H(24f)))
                {
                    _indexConfirmDelete = false;
                    TriggerDeleteIndexSelection(selected);
                }
                if (GUILayout.Button("Cancel", PoseBrowserScale.H(24f)))
                    _indexConfirmDelete = false;
                GUILayout.EndHorizontal();
            }
            else if (GUILayout.Button(
                         selected.Count == 1 ? "Delete entry…" : "Delete " + selected.Count + "…",
                         PoseBrowserScale.H(24f)))
            {
                _indexConfirmDelete = true;
            }

            GUI.enabled = true;
        }

        private void DrawIndexPromptPanel(GUIStyle wrap)
        {
            GUILayout.Label("<b>Index options</b>", wrap);
            GUILayout.Label(
                "Optional context for JoyCaption + merge. Leave empty to index as usual.",
                wrap);
            GUILayout.Space(4f);

            _indexNsfw = GUILayout.Toggle(
                _indexNsfw,
                new GUIContent(
                    "NSFW mode",
                    "When on, ask for denser explicit sexual-pose details. Off = normal (still uncensored)."));
            GUILayout.Space(4f);
            GUILayout.Label("Extra prompt", wrap);
            _indexExtraPrompt = GUILayout.TextArea(
                _indexExtraPrompt ?? "",
                GUILayout.MinHeight(PoseBrowserScale.Px(72f)));

            GUILayout.Space(8f);
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Confirm", PoseBrowserScale.H(26f)))
            {
                var selected = GetSelectedLibraryItems();
                _indexPromptOpen = false;
                TriggerIndexSelectionConfirmed(selected, _indexExtraPrompt, _indexNsfw);
            }
            if (GUILayout.Button("Cancel", PoseBrowserScale.H(26f)))
                _indexPromptOpen = false;
            GUILayout.EndHorizontal();
        }

        private void DrawFormattedIndexEntry(
            string title,
            string description,
            string tagsCsv,
            string synonymsCsv,
            string updatedAt,
            string entryVersion,
            bool showCaptures,
            string capturesPacked,
            GUIStyle wrap)
        {
            if (!string.IsNullOrEmpty(title))
                GUILayout.Label(EscapeRich(title), wrap);

            var coreVer = StudioAiInterop.CurrentIndexVersion ?? "";
            var verLine = "Index v" + (string.IsNullOrEmpty(entryVersion) ? "?" : entryVersion);
            if (!string.IsNullOrEmpty(coreVer) &&
                !string.IsNullOrEmpty(entryVersion) &&
                !string.Equals(entryVersion, coreVer, StringComparison.Ordinal))
            {
                verLine += "  ·  <color=#ff8866><b>Outdated</b></color> (current v" + EscapeRich(coreVer) + ")";
            }
            else if (!string.IsNullOrEmpty(coreVer))
            {
                verLine += "  ·  current v" + EscapeRich(coreVer);
            }

            GUILayout.Label(verLine, wrap);

            if (!string.IsNullOrEmpty(updatedAt))
                GUILayout.Label("Updated: " + FormatIndexTimestamp(updatedAt), wrap);

            GUILayout.Space(4f);
            if (!string.IsNullOrEmpty(description))
                GUILayout.Label(EscapeRich(description), wrap);
            else
                GUILayout.Label("(no description)", wrap);

            if (!string.IsNullOrEmpty(tagsCsv))
            {
                GUILayout.Space(4f);
                GUILayout.Label("<b>Tags</b>", wrap);
                GUILayout.Label(EscapeRich(tagsCsv), wrap);
            }

            if (!string.IsNullOrEmpty(synonymsCsv))
            {
                GUILayout.Space(2f);
                GUILayout.Label("<b>Synonyms</b>", wrap);
                GUILayout.Label(EscapeRich(synonymsCsv), wrap);
            }

            if (showCaptures)
                DrawIndexCaptures(capturesPacked, wrap);
        }

        private void DrawIndexCaptures(string packed, GUIStyle wrap)
        {
            EnsureIndexCaptureTextures(packed);
            if (_indexCaptureTextures.Count == 0)
            {
                if (!string.IsNullOrEmpty(packed))
                    GUILayout.Label("Captures (paths only — images not readable):", wrap);
                return;
            }

            GUILayout.Space(6f);
            GUILayout.Label("<b>Captures</b>", wrap);
            const int cols = 2;
            float cell = PoseBrowserScale.Px(140f);
            int i = 0;
            while (i < _indexCaptureTextures.Count)
            {
                GUILayout.BeginHorizontal();
                for (int c = 0; c < cols && i < _indexCaptureTextures.Count; c++, i++)
                {
                    GUILayout.BeginVertical(GUILayout.Width(cell));
                    var tex = _indexCaptureTextures[i];
                    var label = i < _indexCaptureLabels.Count ? _indexCaptureLabels[i] : "";
                    GUILayout.Label(label, wrap);
                    var r = GUILayoutUtility.GetRect(cell, cell, GUILayout.Width(cell), GUILayout.Height(cell));
                    if (tex != null)
                        GUI.DrawTexture(r, tex, ScaleMode.ScaleToFit);
                    GUILayout.EndVertical();
                }
                GUILayout.EndHorizontal();
            }
        }

        private void EnsureIndexCaptureTextures(string packed)
        {
            var key = packed ?? "";
            if (key == _indexCaptureCacheKey)
                return;
            ClearIndexCaptureTextures();
            _indexCaptureCacheKey = key;
            if (string.IsNullOrEmpty(key))
                return;

            foreach (var part in key.Split('|'))
            {
                var eq = part.IndexOf('=');
                if (eq <= 0)
                    continue;
                var view = part.Substring(0, eq).Trim();
                var path = part.Substring(eq + 1).Trim();
                if (string.IsNullOrEmpty(path) || !File.Exists(path))
                    continue;
                try
                {
                    var bytes = File.ReadAllBytes(path);
                    var tex = new Texture2D(2, 2, TextureFormat.ARGB32, false);
                    if (!tex.LoadImage(bytes))
                    {
                        UnityEngine.Object.Destroy(tex);
                        continue;
                    }
                    _indexCaptureTextures.Add(tex);
                    _indexCaptureLabels.Add(view);
                }
                catch (Exception ex)
                {
                    SandboxServices.Log.LogWarning(
                        "[PoseBrowser/Index] capture load failed: " + path + " — " + ex.Message);
                }
            }
        }

        private void ClearIndexCaptureTextures()
        {
            foreach (var t in _indexCaptureTextures)
            {
                if (t != null)
                    UnityEngine.Object.Destroy(t);
            }
            _indexCaptureTextures.Clear();
            _indexCaptureLabels.Clear();
            _indexCaptureCacheKey = "";
        }

        private void OpenIndexPromptForSelection()
        {
            _showIndexPane = true;
            _indexPromptOpen = true;
            _indexConfirmDelete = false;
        }

        private void TriggerIndexSelectionConfirmed(
            IList<PoseGridItem> selected,
            string? extraPrompt,
            bool nsfw)
        {
            if (selected == null || selected.Count == 0)
                return;
            var paths = new List<string>();
            var tagsCsv = new List<string>();
            foreach (var i in selected)
            {
                if (!string.IsNullOrEmpty(i.ImportPackEntryId))
                    continue;
                if (string.IsNullOrEmpty(i.FilePath))
                    continue;
                paths.Add(i.FilePath);
                tagsCsv.Add(
                    i.Tags == null || i.Tags.Count == 0
                        ? ""
                        : string.Join(",", i.Tags.OrderBy(t => t, StringComparer.OrdinalIgnoreCase).ToArray()));
            }
            if (paths.Count == 0)
            {
                _aiUiStatus = "No file paths in selection";
                return;
            }

            SandboxServices.Log.LogInfo(
                "[PoseBrowser/Index] Index selection count=" + paths.Count +
                " nsfw=" + nsfw +
                " extra=" + !string.IsNullOrEmpty(extraPrompt));
            var err = StudioAiInterop.TryBeginIndexPaths(paths, tagsCsv, extraPrompt, nsfw);
            _aiUiStatus = string.IsNullOrEmpty(err) ? "Indexing…" : "Could not start indexing";
            if (string.IsNullOrEmpty(err))
                _aiWasIndexBusy = true;
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogError("[PoseBrowser/Index] " + err);
        }

        private void TriggerDeleteIndexSelection(IList<PoseGridItem> selected)
        {
            var paths = selected
                .Where(i => string.IsNullOrEmpty(i.ImportPackEntryId) && !string.IsNullOrEmpty(i.FilePath))
                .Select(i => i.FilePath!)
                .Distinct(StringComparer.OrdinalIgnoreCase)
                .ToList();
            if (paths.Count == 0)
                return;
            SandboxServices.Log.LogInfo("[PoseBrowser/Index] Delete count=" + paths.Count);
            var err = StudioAiInterop.TryBeginDeleteIndexPaths(paths);
            _aiUiStatus = string.IsNullOrEmpty(err) ? "Deleting…" : "Could not delete";
            if (!string.IsNullOrEmpty(err))
                SandboxServices.Log.LogError("[PoseBrowser/Index] " + err);
            else
            {
                _indexLookupKey = "";
                _indexAwaitingLookup = true;
            }
        }

        private static string FormatIndexTimestamp(string iso)
        {
            if (DateTime.TryParse(iso, null, System.Globalization.DateTimeStyles.RoundtripKind, out var dt))
                return dt.ToLocalTime().ToString("yyyy-MM-dd HH:mm");
            return iso;
        }

        private static string EscapeRich(string s)
        {
            if (string.IsNullOrEmpty(s))
                return "";
            return s.Replace("&", "&amp;").Replace("<", "&lt;").Replace(">", "&gt;");
        }
    }
}
