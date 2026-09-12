using System;
using System.Collections;
using System.Collections.Generic;
using System.Globalization;
using System.IO;
using System.Text;
using BepInEx;
using KKAPI.Utilities;
using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class ActionTimeline : SubWindow, IOverlayDrawable
    {
        private readonly List<TimelineCommand> _commands = new();
        // View stack for subtimeline navigation — _activeCommands is what the UI shows
        private List<TimelineCommand> _activeCommands = null!; // bound in Awake to root list; sub-view replaces with SubCommands
        private readonly Stack<(List<TimelineCommand> cmds, string title, SubTimelineCommand? owningSub)> _viewStack = new();
        /// <summary>Subtimeline row whose inner list is currently shown (null at root). Synced when opening/closing sub views.</summary>
        private SubTimelineCommand? _currentSubTimelineOwner;
        /// <summary>Definition id → marked as reusable template (name-based instance linking).</summary>
        private readonly Dictionary<string, bool> _subTimelineTemplateFlags = new Dictionary<string, bool>(StringComparer.Ordinal);
        private string _activeTitle = "";
        /// <summary>Queued from IMGUI during row draw — applied at end of DrawWindowContent so _activeCommands/_frameValidationErrors are not swapped mid-loop.</summary>
        private SubTimelineCommand? _pendingOpenSubTimeline;
        private bool _pendingCloseSubTimeline;
        // Running stack: each level pushed during RunCommandList (cmds=list, idx=current index in that list).
        // Uses a class so the index can be mutated in-place without popping/repushing.
        // IfSearchStack mirrors the open If-blocks on the execution path through this list (one entry per
        // currently-open If..End If, innermost last). Each entry is true while that chain is still looking for a
        // branch to take, false once a branch was taken (so later same-level markers act as terminators).
        private sealed class RunFrame { public List<TimelineCommand> Cmds = null!; public int Idx; public readonly List<bool> IfSearchStack = new(); }
        private readonly List<RunFrame> _runningStack = new();
        private Vector2 _scrollPosition;
        private bool _isRunning;
        private bool _stopRequested;
        private bool _isPaused;
        private TimelineContext? _runContext;
        private bool _showMousePositions;
        private bool _showVariablesWindow;
        private bool _autoscrollDuringRun = true;
        // Debug mode: when on, the run auto-pauses after every executed command. Can be toggled live during a run.
        private bool _debugMode;
        /// <summary>When true, Display windows keep drawing after the Timeline window is closed (until the run ends).</summary>
        private bool _keepDisplaysWhenHidden;
        private Rect _variablesWindowRect;
        private Vector2 _variablesWinResizeDelta;
        private bool _variablesWinResizing;
        // Whether the merged-in global variables are shown (at the bottom of the Variables window). Hidden by default.
        private bool _showGlobalsInVarWindow;
        private const int VariablesWindowID = SandboxImguiWindowIds.Timeline.Variables;
        /// <summary>Persistent variables when timeline is not running. Seeded into run when timeline starts.</summary>
        private readonly TimelineVariableStore _designTimeVariables = new TimelineVariableStore();
        private int _newVarType; // 0=string, 1=int, 2=bool, 3=list, 4=dict
        private string _newVarName = "";
        private string _newVarValue = "";
        private bool _newVarBool;
        private readonly List<TimelineListEntry> _newVarList = new List<TimelineListEntry>();
        private readonly List<TimelineDictEntry> _newVarDict = new List<TimelineDictEntry>();
        private bool _listEditorOpen;
        private readonly List<TimelineListEntry> _listEditorItems = new List<TimelineListEntry>();
        private Action<List<TimelineListEntry>>? _listEditorOnApply;
        private Rect _listEditorWindowRect;
        private const int ListEditorWindowID = SandboxImguiWindowIds.Timeline.ListEditor;
        /// <summary>Max height of the text viewport (scroll area), not the whole window. GUILayout.MaxHeight on GUILayout.Window does not cap expanding TextAreas.</summary>
        private const float ListOrDictEditorMaxHeightPx = 1400f;
        private Vector2 _listEditorScrollPosition;
        private Vector2 _dictEditorScrollPosition;
        private bool _dictEditorOpen;
        private readonly List<TimelineDictEntry> _dictEditorItems = new List<TimelineDictEntry>();
        private Action<List<TimelineDictEntry>>? _dictEditorOnApply;
        private Rect _dictEditorWindowRect;
        private const int DictEditorWindowID = SandboxImguiWindowIds.Timeline.DictEditor;
        // ── Persistent variables ─────────────────────────────────────────────
        private string _persistVarsPath = "";
        private readonly TimelineVariableStore _persistentVariables = new TimelineVariableStore();
        private bool _showPersistentVarsWindow;
        private Rect _persistentVarsWindowRect;
        private Vector2 _persistentVarsWinResizeDelta;
        private bool _persistentVarsWinResizing;
        private Vector2 _persistentVarsScrollPosition;
        private const int PersistentVarsWindowID = SandboxImguiWindowIds.Timeline.PersistentVars;
        private int _newPVarType; // 0=string, 1=int, 2=bool, 3=list, 4=dict
        private string _newPVarName = "";
        private string _newPVarValue = "";
        private bool _newPVarBool;
        private readonly List<TimelineListEntry> _newPVarList = new List<TimelineListEntry>();
        private readonly List<TimelineDictEntry> _newPVarDict = new List<TimelineDictEntry>();
        private bool _persistentVarsDirty;
        private float _persistentVarsDirtyTime;
        private const float PersistentVarsSaveDelay = 3f;
        private TimelineCommand? _recordingMouseFor;
        private CopyScriptApiClient? _apiClient;
        private float _timelineStartTime; // realtimeSinceStartup when timeline started
        private float _totalPausedDuration; // accumulated seconds paused this run
        private float _pauseStartTime; // realtimeSinceStartup when current pause started (0 if not paused)
        private float _lastRunElapsedSeconds = -1f; // last run duration to show after stop (-1 = none)
        private int _startFromIndex; // when starting, begin at this command index
        private static readonly string[] CategoryNames = { "CopyScript Controls", "CopyScript Checks", "CopyScript Config", "Input", "VNGE", "Studio", "Screenshot", "Simple Variables", "Advanced Variables", "Nav", "Misc", "Video", "FashionLine", "Pose", "Subtimeline" };
        private int _selectedCategory;
        private bool _categoryWindowVisible;
        private Rect _categoryWindowRect;
        private const int CategoryWindowID = SandboxImguiWindowIds.Timeline.Category;

        /// <summary>One floating window opened by a Display command, showing a variable's live value. Cleared when the run ends.</summary>
        private sealed class DisplayWindowState
        {
            public int WindowId;
            public string VariableName = "";
            public Rect Rect;
            public bool Resizing;
            public Vector2 PendingResizeDelta;
            public bool PendingClose;
            public bool Pinned; // when true, Rect is persisted per variable name across runs/sessions
            /// <summary>When true, <see cref="CustomValue"/> is shown instead of the live variable / override token.</summary>
            public bool UseCustomValue;
            public string CustomValue = "";
        }

        private readonly List<DisplayWindowState> _displayWindows = new();
        private const float DisplayWindowMinWidth = 160f;
        private const float DisplayWindowMinHeight = 110f;

        // Pinned display-window rects, keyed by variable name. Persisted to disk so pinned windows reopen
        // at the same place/size across timeline runs and sessions.
        private readonly Dictionary<string, Rect> _pinnedDisplayRects = new(StringComparer.Ordinal);
        private string _pinnedDisplayPath = "";
        private bool _pinnedDisplayDirty;
        private float _pinnedDisplayDirtyTime;

        /// <summary>Unique color per command type; same category = similar hue.</summary>
        private static readonly Dictionary<string, Color> CommandColors = new()
        {
            // CopyScript Controls (green family)
            ["start_tracking"] = new Color(0.25f, 0.75f, 0.35f),
            ["stop_tracking"] = new Color(0.2f, 0.65f, 0.4f),
            ["copy_rename"] = new Color(0.35f, 0.85f, 0.4f),
            ["clear_tracked"] = new Color(0.3f, 0.6f, 0.45f),
            // CopyScript Checks (yellow/amber)
            ["wait_empty_screenshots"] = new Color(0.9f, 0.7f, 0.35f),
            ["resolve_on_issue"] = new Color(0.92f, 0.8f, 0.3f),
            ["resolve_on_count"] = new Color(0.88f, 0.65f, 0.4f),
            // CopyScript Config (blue family)
            ["set_source_path"] = new Color(0.35f, 0.55f, 0.95f),
            ["set_destination_path"] = new Color(0.4f, 0.6f, 0.9f),
            ["set_name_pattern"] = new Color(0.3f, 0.5f, 1f),
            ["set_rule_counter"] = new Color(0.45f, 0.65f, 0.85f),
            ["set_rule_list"] = new Color(0.5f, 0.7f, 0.9f),
            ["set_rule_batch"] = new Color(0.4f, 0.58f, 0.92f),
            // Input (red/orange)
            ["simulate_key"] = new Color(0.95f, 0.4f, 0.35f),
            ["simulate_mouse"] = new Color(0.9f, 0.35f, 0.4f),
            ["move_mouse"] = new Color(0.92f, 0.45f, 0.38f),
            ["scroll"] = new Color(0.88f, 0.5f, 0.42f),
            ["confirm"] = new Color(0.93f, 0.38f, 0.32f),
            // VNGE (purple/magenta)
            ["vnge_scene_next"] = new Color(0.75f, 0.4f, 0.9f),
            ["vnge_scene_prev"] = new Color(0.7f, 0.35f, 0.85f),
            ["vnge_next_scene"] = new Color(0.8f, 0.45f, 0.88f),
            ["vnge_prev_scene"] = new Color(0.72f, 0.38f, 0.82f),
            ["vnge_load_scene"] = new Color(0.76f, 0.42f, 0.9f),
            // Studio (teal/cyan)
            ["pose_library"] = new Color(0.35f, 0.8f, 0.75f),
            ["clothing_state"] = new Color(0.4f, 0.75f, 0.7f),
            ["line_of_sight"] = new Color(0.38f, 0.82f, 0.78f),
            ["accessory_state"] = new Color(0.45f, 0.78f, 0.72f),
            ["gdc_wardrobe_state"] = new Color(0.5f, 0.8f, 0.74f),
            ["screenshot"] = new Color(0.42f, 0.7f, 0.72f),
            ["screenshot_alpha"] = new Color(0.4f, 0.68f, 0.74f),
            ["screenshot_resolution"] = new Color(0.4f, 0.68f, 0.74f),
            ["screenshot_save_path"] = new Color(0.4f, 0.68f, 0.74f),
            ["screenshot_alt_path_var"] = new Color(0.4f, 0.68f, 0.74f),
            ["set_camera_by_name"] = new Color(0.3f, 0.88f, 0.9f),
            ["select_object_by_name"] = new Color(0.32f, 0.84f, 0.88f),
            ["set_object_visible_by_name"] = new Color(0.28f, 0.8f, 0.92f),
            ["replace_chara_card"] = new Color(0.34f, 0.82f, 0.86f),
            ["load_coordinate_card"] = new Color(0.36f, 0.8f, 0.84f),
            // FashionLine (mint/spring green)
            ["outfit_rotate"] = new Color(0.3f, 0.9f, 0.55f),
            ["outfit_by_name"] = new Color(0.28f, 0.86f, 0.52f),
            ["get_fashion"] = new Color(0.25f, 0.92f, 0.6f),
            // Variables (slate / blue-gray)
            ["set"] = new Color(0.5f, 0.6f, 0.85f),
            ["set_string"] = new Color(0.5f, 0.6f, 0.85f),
            ["str_replace"] = new Color(0.52f, 0.63f, 0.87f),
            ["set_integer"] = new Color(0.45f, 0.58f, 0.88f),
            ["get"] = new Color(0.42f, 0.55f, 0.8f),
            ["set_list"] = new Color(0.48f, 0.58f, 0.82f),
            ["calc"] = new Color(0.55f, 0.62f, 0.9f),
            ["if"] = new Color(0.52f, 0.58f, 0.88f),
            ["list"] = new Color(0.48f, 0.6f, 0.86f),
            ["range"] = new Color(0.44f, 0.62f, 0.8f),
            ["dict_set"] = new Color(0.42f, 0.55f, 0.78f),
            ["dict_get"] = new Color(0.38f, 0.52f, 0.75f),
            ["list_apply_dict"] = new Color(0.44f, 0.57f, 0.80f),
            ["list_insert"] = new Color(0.46f, 0.62f, 0.84f),
            ["list_remove"] = new Color(0.50f, 0.58f, 0.80f),
            // Misc (warm orange/brown)
            ["checkpoint"] = new Color(0.85f, 0.55f, 0.3f),
            ["jump"] = new Color(0.82f, 0.5f, 0.35f),
            ["loop"] = new Color(0.88f, 0.6f, 0.38f),
            ["pause"] = new Color(0.9f, 0.58f, 0.32f),
            ["sound"] = new Color(0.86f, 0.52f, 0.4f),
            ["label"] = Color.black,
            ["display"] = new Color(0.55f, 0.45f, 0.7f),
            ["sub_timeline"] = new Color(0.25f, 0.38f, 0.65f),
            ["sub_timeline_param"] = new Color(0.22f, 0.42f, 0.68f),
            ["sub_if"] = new Color(0.40f, 0.52f, 0.80f),
            ["sub_elseif"] = new Color(0.42f, 0.55f, 0.82f),
            ["sub_else"] = new Color(0.45f, 0.50f, 0.72f),
            ["sub_endif"] = new Color(0.35f, 0.42f, 0.60f),
            ["return"] = new Color(0.75f, 0.35f, 0.25f),
            // Video (cinematic red/burgundy)
            ["video_record"] = new Color(0.8f, 0.2f, 0.3f),
            // Pose (warm teal — distinct from Studio's pose_library)
            ["pose_apply"] = new Color(0.2f, 0.7f, 0.65f),
            ["pose_apply_group"] = new Color(0.22f, 0.62f, 0.6f),
        };

        private static Color GetCommandColor(string typeId)
        {
            return CommandColors.TryGetValue(typeId, out var c) ? c : new Color(0.5f, 0.5f, 0.55f);
        }

        /// <summary>Representative typeId per category for category color (same order as CategoryNames).</summary>
        private static readonly string[] CategoryRepresentativeTypeIds = { "start_tracking", "wait_empty_screenshots", "set_source_path", "simulate_key", "vnge_scene_next", "pose_library", "screenshot", "set", "set_list", "checkpoint", "pause", "video_record", "outfit_rotate", "pose_apply", "sub_timeline" };
        private static readonly GUIContent DebugToggleContent = new GUIContent("Debug", "Auto-pause after every command (step through the run). Can be toggled while running.");
        private static readonly GUIContent KeepDisplaysToggleContent = new GUIContent("Keep DSP", "Keep display windows visible when the Timeline window is closed");

        private static Color GetCategoryColor(int categoryIndex)
        {
            if (categoryIndex >= 0 && categoryIndex < CategoryRepresentativeTypeIds.Length)
                return GetCommandColor(CategoryRepresentativeTypeIds[categoryIndex]);
            return new Color(0.5f, 0.5f, 0.55f);
        }

        private void DrawAddButton(string label, string typeId, float width, float height)
        {
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = GetCommandColor(typeId);
            if (GUILayout.Button(label, GUILayout.Width(width), GUILayout.Height(height)))
                AddCommand(typeId);
            GUI.backgroundColor = prevBg;
        }

        private static readonly Color[] CrossColors =
        [
            new(1f, 0.3f, 0.3f),
            new(0.3f, 0.8f, 0.3f),
            new(0.3f, 0.5f, 1f),
            new(1f, 0.85f, 0.2f),
            new(0.2f, 0.9f, 0.9f),
            new(1f, 0.4f, 0.8f),
            new(1f, 0.6f, 0.2f),
            new(0.7f, 0.4f, 1f),
            new(0.9f, 0.2f, 0.5f),
            new(0.4f, 1f, 0.5f),
            new(0.2f, 0.6f, 1f),
            new(1f, 0.7f, 0.4f),
            new(0.3f, 0.95f, 0.95f),
            new(1f, 0.5f, 0.9f),
            new(0.95f, 0.5f, 0.2f),
            new(0.6f, 0.3f, 1f),
            new(1f, 0.25f, 0.25f),
            new(0.25f, 0.9f, 0.35f),
            new(0.35f, 0.4f, 1f),
            new(1f, 0.9f, 0.3f),
            new(0.25f, 0.85f, 0.85f),
            new(0.95f, 0.35f, 0.75f),
            new(1f, 0.55f, 0.15f),
            new(0.65f, 0.35f, 0.95f),
            new(0.85f, 0.2f, 0.4f),
            new(0.45f, 1f, 0.4f),
            new(0.2f, 0.5f, 0.95f),
            new(1f, 0.75f, 0.35f),
            new(0.35f, 0.9f, 0.9f),
            new(0.9f, 0.45f, 0.85f)
        ];
        private string _persistPath = "";

        private void Awake()
        {
            // Must run before Start: if Start throws (e.g. API client), we still need a valid list for DrawWindow/Update.
            _activeCommands = _commands;
            InitInlineDrawCallbacks();
            WebOnEnable();
        }

        private void OnDestroy() => WebOnDisable();

        protected override void Start()
        {
            base.Start();
            windowID = SandboxImguiWindowIds.Timeline.Main;
            windowTitle = "Action Timeline";
            windowRect = new Rect(400, 50, 876, 420);
            _persistPath = Path.Combine(Paths.ConfigPath, "com.hs2.sandbox", "timeline.json");
            _persistVarsPath = Path.Combine(Paths.ConfigPath, "com.hs2.sandbox", "persistent_vars.json");
            _pinnedDisplayPath = Path.Combine(Paths.ConfigPath, "com.hs2.sandbox", "display_pins.txt");
            _apiClient = new CopyScriptApiClient();
            _activeCommands ??= _commands;
            LoadTimeline();
            LoadPersistentVars();
            LoadPinnedDisplayRects();
            InitInlineDrawCallbacks();
        }

        private void InitInlineDrawCallbacks()
        {
            _inlineDrawCtx.OpenListEditor = (getValues, setValues) =>
            {
                OpenListEditorAt(
                    new Rect(windowRect.xMin + 20f, windowRect.yMin + 40f, 360f, 320f),
                    getValues(),
                    items =>
                    {
                        setValues(items);
                        SaveTimeline();
                    });
            };
            _inlineDrawCtx.OpenSubTimeline = sub => { if (sub != null) _pendingOpenSubTimeline = sub; };
            _inlineDrawCtx.OnSubTimelineTitleCommitted = TryResolveSubTimelineTemplateByTitle;
            _inlineDrawCtx.RecordMouse = () =>
            {
                if (_recordMouseTarget != null)
                    StartRecordMouse(_recordMouseTarget);
            };
        }

        private const float WindowMinWidth = 676f;
        private const float WindowMaxWidth = 876f;
        private const float WindowMinHeight = 280f;
        private const float WindowMaxHeight = 1300f;

        // Layout heights (must match DrawWindowContent order: toolbar → space → control row → space → checkbox row → space → scroll → space → close)
        /// <summary>Toolbar row: matches <c>btnH</c> (28) — horizontal row height is max of children.</summary>
        private const float ToolbarRowHeight = 28f;
        private const float SpaceAfterToolbar = 6f;
        private const float ControlRowHeight = 26f;
        private const float SpaceAfterControlRow = 6f;
        private const float CheckboxRowHeight = 26f;
        private const float SpaceAfterCheckboxRow = 6f;
        private const float SpaceBeforeClose = 6f;
        /// <summary>Must match <c>GUILayout.Button("Close", GUILayout.Height(24))</c>.</summary>
        private const float CloseButtonHeight = 24f;
        /// <summary>Extra px added to auto-sized outer height so IMGUI/scroll rounding doesn’t clip the last row.</summary>
        private const float LayoutHeightSafetyMargin = 8f;
        /// <summary>Height of everything except the scroll list (toolbar…close + gaps). Not window title/border.</summary>
        private const float LayoutFixedHeight = ToolbarRowHeight + SpaceAfterToolbar + ControlRowHeight + SpaceAfterControlRow + CheckboxRowHeight + SpaceAfterCheckboxRow + SpaceBeforeClose + CloseButtonHeight;
        /// <summary>Cached window chrome (read in DrawWindow). <c>windowRect.height</c> is outer; client = outer − top − bottom.</summary>
        private float _windowTopInsetCached = 20f;
        private float _windowBottomInsetCached = 8f;
        private float _verticalGroupPadCached;

        /// <summary>Top + bottom insets from <c>GUI.skin.window</c> only (title bar + bottom border/padding).</summary>
        private static void GetWindowVerticalChrome(out float top, out float bottom)
        {
            top = 20f;
            bottom = 8f;
            try
            {
                GUIStyle? s = GUI.skin?.window;
                if (s != null)
                {
                    top = Mathf.Clamp(s.border.top + s.padding.top, 14f, 40f);
                    bottom = Mathf.Clamp(s.border.bottom + s.padding.bottom, 4f, 28f);
                }
            }
            catch { /* ignored */ }
        }

        /// <summary><c>GUILayout.BeginVertical</c> skin padding (top+bottom). Older Unity has no <c>GUISkin.verticalGroup</c>.</summary>
        private static float GetVerticalGroupVerticalPadding()
        {
            try
            {
                GUIStyle? vg = GUI.skin?.FindStyle("VerticalGroup");
                if (vg != null)
                    return vg.padding.top + vg.padding.bottom;
            }
            catch { /* ignored */ }
            return 0f;
        }

        /// <summary>
        /// IMGUI inserts this much space between each vertical child. HS2’s Unity build does not expose
        /// <c>GUISkin.verticalSpacing</c> on the referenced assemblies; default skin is ~3–4px — must match real layout.
        /// </summary>
        private const float ImGuiVerticalChildSpacing = 4f;

        private static float GetVerticalGroupSpacing() => ImGuiVerticalChildSpacing;

        /// <summary>Extra vertical padding inside the scroll view client (skin-dependent).</summary>
        private static float GetScrollViewPaddingVertical()
        {
            try
            {
                GUIStyle? st = GUI.skin?.FindStyle("scrollView");
                if (st != null)
                    return st.padding.top + st.padding.bottom;
            }
            catch { /* ignored */ }
            return 0f;
        }

        /// <summary>
        /// Total height of the scrollable command list content. Each row uses a 0-height placeholder <c>Box</c>
        /// plus a <see cref="ListRowHeight"/> row — IMGUI inserts <see cref="ImGuiVerticalChildSpacing"/> between <b>every</b> child,
        /// so we need (2·rows − 1) gaps, not (rows − 1).
        /// </summary>
        private static float ScrollListContentHeight(int commandCount, int extraBackRows)
        {
            int rows = commandCount + extraBackRows;
            float pad = GetScrollViewPaddingVertical();
            if (rows <= 0)
                return pad;
            float sp = GetVerticalGroupSpacing();
            int childCount = rows * 2; // placeholder box + row vertical per command/back row
            return rows * ListRowHeight + (childCount - 1) * sp + pad;
        }

        /// <summary>Vertical center of row <paramref name="rowIndex"/> (0 = first row in scroll content) for autoscroll.</summary>
        private static float ScrollListRowCenterY(int rowIndex)
        {
            if (rowIndex < 0)
                return 0f;
            float sp = GetVerticalGroupSpacing();
            float h = ListRowHeight;
            float rowTopY = rowIndex * (h + 2f * sp) + sp;
            return rowTopY + h * 0.5f;
        }

        /// <summary>
        /// Height of N skipped command rows when replaced by a single <c>GUILayout.Space</c>.
        /// Matches <see cref="ScrollListContentHeight"/>: each row is a 0-height box plus a
        /// <see cref="ListRowHeight"/> vertical, with spacing between every child.
        /// </summary>
        private static float SkippedRowsSpacerHeight(int skippedRowCount)
        {
            if (skippedRowCount <= 0) return 0f;
            float sp = GetVerticalGroupSpacing();
            return skippedRowCount * ListRowHeight + (2 * skippedRowCount - 1) * sp;
        }

        private static void GetVisibleRowRange(int totalRows, float scrollY, float viewportH, out int first, out int last)
        {
            first = 0;
            last = totalRows - 1;
            if (totalRows <= 0) return;
            float stride = ListRowHeight + 2f * GetVerticalGroupSpacing();
            if (stride < 1f) stride = 1f;
            float viewH = Mathf.Max(1f, viewportH);
            first = Mathf.Clamp(Mathf.FloorToInt(scrollY / stride), 0, totalRows - 1);
            last = Mathf.Clamp(Mathf.FloorToInt((scrollY + viewH) / stride), 0, totalRows - 1);
            first = Mathf.Max(0, first - 1);
            last = Mathf.Min(totalRows - 1, last + 1);
        }

        private static string GetRowNumberLabel(int oneBased)
        {
            while (RowNumberLabels.Count < oneBased)
                RowNumberLabels.Add((RowNumberLabels.Count + 1).ToString() + ".");
            return RowNumberLabels[oneBased - 1];
        }

        private static GUIStyle GetBackTitleStyle()
        {
            if (_backTitleStyle != null) return _backTitleStyle;
            _backTitleStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
            {
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleLeft,
                fontSize = 13
            };
            return _backTitleStyle;
        }

        private void OnDisable()
        {
            SaveTimeline();
            SavePersistentVars();
        }

        protected override void OnVisibilityChanged(bool visible)
        {
            if (visible)
            {
                ClothingStateCache.EnsureFetched(this);
                AccessoryStateCache.EnsureFetched(this);
            }
        }

        /// <summary>
        /// Keep IMGUI drawing alive after Close so Display windows can stay on screen (and appear
        /// mid-run) while the Timeline window itself is hidden.
        /// </summary>
        public override bool ShouldDrawWhileHidden =>
            _keepDisplaysWhenHidden && (_isRunning || _displayWindows.Count > 0);

        public override void DrawWindow()
        {
            const float margin = 8f;
            if (isVisible)
            {
                _activeCommands ??= _commands;
                // +1 row when in sub-view for the Back row at the top of the list
                int extraRows = _viewStack.Count > 0 ? 1 : 0;
                GetWindowVerticalChrome(out float winTop, out float winBottom);
                _windowTopInsetCached = winTop;
                _windowBottomInsetCached = winBottom;
                _verticalGroupPadCached = GetVerticalGroupVerticalPadding();
                // Inner column = fixed rows + scroll rows + GUILayout verticalGroup padding; outer adds window chrome + small safety margin
                float innerStackHeight = LayoutFixedHeight + ScrollListContentHeight(_activeCommands.Count, extraRows) + _verticalGroupPadCached;
                float desiredHeight = Mathf.Clamp(
                    innerStackHeight + _windowTopInsetCached + _windowBottomInsetCached + LayoutHeightSafetyMargin,
                    WindowMinHeight, WindowMaxHeight);
                windowRect.height = desiredHeight;
                // Do not pass Min/MaxHeight on the window — they fight fixed scroll sizing and cause flicker
                windowRect = GUILayout.Window(windowID, windowRect, DrawWindowContent, windowTitle);
                windowRect.width = Mathf.Clamp(windowRect.width, WindowMinWidth, WindowMaxWidth);
                // Snap to computed height so GUILayout return value can't oscillate frame-to-frame
                windowRect.height = desiredHeight;
                windowRect.x = Mathf.Clamp(windowRect.x, margin, Mathf.Max(margin, Screen.width - windowRect.width - margin));
                windowRect.y = Mathf.Clamp(windowRect.y, margin, Mathf.Max(margin, Screen.height - windowRect.height - margin));

                if (_showVariablesWindow)
                {
                    // Fixed (user-controlled) size: content fills it via ExpandWidth instead of growing the window.
                    _variablesWindowRect = GUILayout.Window(VariablesWindowID, _variablesWindowRect, DrawVariablesWindowContent, "Variables",
                        GUILayout.Width(_variablesWindowRect.width), GUILayout.Height(_variablesWindowRect.height));
                    ApplyWindowResize(ref _variablesWindowRect, ref _variablesWinResizeDelta, margin);
                    _variablesWindowRect.x = Mathf.Clamp(_variablesWindowRect.x, margin, Mathf.Max(margin, Screen.width - _variablesWindowRect.width - margin));
                    _variablesWindowRect.y = Mathf.Clamp(_variablesWindowRect.y, margin, Mathf.Max(margin, Screen.height - _variablesWindowRect.height - margin));
                }

                if (_listEditorOpen)
                {
                    _listEditorWindowRect = GUILayout.Window(ListEditorWindowID, _listEditorWindowRect, DrawListEditorWindowContent, "Edit list",
                    GUILayout.MinWidth(360f), GUILayout.MinHeight(200f), GUILayout.MaxHeight(ListOrDictEditorMaxHeightPx));
                    _listEditorWindowRect.x = Mathf.Clamp(_listEditorWindowRect.x, margin, Mathf.Max(margin, Screen.width - _listEditorWindowRect.width - margin));
                    _listEditorWindowRect.y = Mathf.Clamp(_listEditorWindowRect.y, margin, Mathf.Max(margin, Screen.height - _listEditorWindowRect.height - margin));
                }

                if (_dictEditorOpen)
                {
                    _dictEditorWindowRect = GUILayout.Window(DictEditorWindowID, _dictEditorWindowRect, DrawDictEditorWindowContent, "Edit dict",
                    GUILayout.MinWidth(400f), GUILayout.MinHeight(200f), GUILayout.MaxHeight(ListOrDictEditorMaxHeightPx));
                    _dictEditorWindowRect.x = Mathf.Clamp(_dictEditorWindowRect.x, margin, Mathf.Max(margin, Screen.width - _dictEditorWindowRect.width - margin));
                    _dictEditorWindowRect.y = Mathf.Clamp(_dictEditorWindowRect.y, margin, Mathf.Max(margin, Screen.height - _dictEditorWindowRect.height - margin));
                }

                if (_showPersistentVarsWindow)
                {
                    _persistentVarsWindowRect = GUILayout.Window(PersistentVarsWindowID, _persistentVarsWindowRect, DrawPersistentVarsWindowContent, "Global Variables",
                        GUILayout.Width(_persistentVarsWindowRect.width), GUILayout.Height(_persistentVarsWindowRect.height));
                    ApplyWindowResize(ref _persistentVarsWindowRect, ref _persistentVarsWinResizeDelta, margin);
                    _persistentVarsWindowRect.x = Mathf.Clamp(_persistentVarsWindowRect.x, margin, Mathf.Max(margin, Screen.width - _persistentVarsWindowRect.width - margin));
                    _persistentVarsWindowRect.y = Mathf.Clamp(_persistentVarsWindowRect.y, margin, Mathf.Max(margin, Screen.height - _persistentVarsWindowRect.height - margin));
                }

                if (_categoryWindowVisible)
                {
                    _categoryWindowRect = GUILayout.Window(CategoryWindowID, _categoryWindowRect, DrawCategoryWindowContent, "Category",
                        GUILayout.MinWidth(160f), GUILayout.MinHeight(180f));
                    // Anchor left and top of main timeline window
                    _categoryWindowRect.x = windowRect.xMin + 10f;
                    _categoryWindowRect.y = windowRect.yMin + 40f;
                }
            }

            if (isVisible || _keepDisplaysWhenHidden)
                DrawDisplayWindows(margin);
        }

        private void DrawCategoryWindowContent(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            for (int i = 0; i < CategoryNames.Length; i++)
            {
                Color prevBg = GUI.backgroundColor;
                GUI.backgroundColor = GetCategoryColor(i);
                if (GUILayout.Button(CategoryNames[i], GUILayout.ExpandWidth(true)))
                {
                    _selectedCategory = i;
                    _categoryWindowVisible = false;
                }
                GUI.backgroundColor = prevBg;
            }
            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, _categoryWindowRect.width, 20));
        }

        // ── Display windows (variable value popups opened by Display commands) ──

        /// <summary>
        /// Opens a value window for the given variable, or updates an existing one.
        /// <paramref name="customValue"/> non-null freezes that text in the window;
        /// <c>null</c> shows the live variable (and clears a previous custom override).
        /// </summary>
        private void OpenDisplayWindow(string variableName, string? customValue)
        {
            string name = (variableName ?? "").Trim();
            if (string.IsNullOrEmpty(name)) return;
            foreach (var existing in _displayWindows)
            {
                if (!string.Equals(existing.VariableName, name, StringComparison.Ordinal))
                    continue;
                existing.UseCustomValue = customValue != null;
                existing.CustomValue = customValue ?? "";
                return;
            }

            // Pinned windows reopen at their saved position/size; others cascade from a default spot.
            bool pinned = _pinnedDisplayRects.TryGetValue(name, out Rect savedRect);
            Rect rect;
            if (pinned)
            {
                rect = savedRect;
            }
            else
            {
                int count = _displayWindows.Count;
                float x = Mathf.Clamp(120f + (count % 6) * 40f, 20f, Mathf.Max(20f, Screen.width - 300f));
                float y = Mathf.Clamp(120f + (count % 6) * 40f, 20f, Mathf.Max(20f, Screen.height - 220f));
                rect = new Rect(x, y, 260f, 150f);
            }
            _displayWindows.Add(new DisplayWindowState
            {
                WindowId = AllocDisplayWindowId(),
                VariableName = name,
                Rect = rect,
                Pinned = pinned,
                UseCustomValue = customValue != null,
                CustomValue = customValue ?? ""
            });
        }

        private void CloseAllDisplayWindows() => _displayWindows.Clear();

        /// <summary>Closes the display window for the given variable name, if one is open (used by Display "close" mode).</summary>
        private void CloseDisplayWindow(string variableName)
        {
            string name = (variableName ?? "").Trim();
            if (string.IsNullOrEmpty(name)) return;
            for (int i = _displayWindows.Count - 1; i >= 0; i--)
                if (string.Equals(_displayWindows[i].VariableName, name, StringComparison.Ordinal))
                    _displayWindows.RemoveAt(i);
        }

        private int AllocDisplayWindowId()
        {
            for (int id = SandboxImguiWindowIds.Timeline.DisplayBase;
                 id < SandboxImguiWindowIds.Timeline.DisplayBase + SandboxImguiWindowIds.Timeline.DisplayBandSize; id++)
            {
                bool used = false;
                foreach (var w in _displayWindows)
                    if (w.WindowId == id) { used = true; break; }
                if (!used) return id;
            }
            return SandboxImguiWindowIds.Timeline.DisplayBase; // fallback (band exhausted — practically unreachable)
        }

        /// <summary>
        /// Resolves what a Display window shows: a custom override from a Display command, else an override
        /// token (e.g. <c>%TIME</c>), else the variable name and its live value from the run.
        /// </summary>
        private void ResolveDisplay(DisplayWindowState w, out string label, out string value)
        {
            string key = (w.VariableName ?? "").Trim();
            var ov = DisplayOverrides.Get(key);
            label = ov != null ? ov.Label : key;
            if (w.UseCustomValue)
            {
                value = w.CustomValue ?? "";
                return;
            }
            if (ov != null)
            {
                value = ov.GetValue(new DisplayOverrideContext { ElapsedSeconds = GetCurrentRunElapsedSeconds() });
                return;
            }
            value = ReadDisplayValue(key);
        }

        /// <summary>Reads the live value of a variable as text, trying string, int, then bool. Null run = no value.</summary>
        private string ReadDisplayValue(string name)
        {
            var vars = _runContext?.Variables;
            if (vars == null) return "—";
            if (vars.HasString(name)) return vars.GetString(name) ?? "";
            if (vars.HasInt(name)) return vars.GetInt(name).ToString();
            if (vars.HasBool(name)) return vars.GetBool(name) ? "True" : "False";
            return "(undefined)";
        }

        /// <summary>Seconds the current run has been executing (excluding paused time); last run's duration when idle.</summary>
        private float GetCurrentRunElapsedSeconds()
        {
            if (!_isRunning) return Mathf.Max(0f, _lastRunElapsedSeconds);
            float totalPaused = _totalPausedDuration + (_isPaused ? (Time.realtimeSinceStartup - _pauseStartTime) : 0f);
            return Mathf.Max(0f, (Time.realtimeSinceStartup - _timelineStartTime) - totalPaused);
        }

        private const float ResizableVarWindowMinWidth = 280f;
        private const float ResizableVarWindowMinHeight = 180f;

        /// <summary>
        /// Pixel width for a variable-row value control so it fills the row but never stretches the scroll content.
        /// Using a fixed width (instead of ExpandWidth) keeps long text from forcing the scroll content wider than
        /// the window. Derived from the window width so it adapts when the window is resized.
        /// </summary>
        private static float VarRowValueWidth(float windowWidth, bool hasEditButton)
        {
            const float fixedCols = 72f + 36f + 24f; // name + type + delete button
            const float chrome = 56f;                // vertical scrollbar + box/area padding + inter-control spacing
            float editBtn = hasEditButton ? 40f : 0f;
            return Mathf.Max(40f, windowWidth - fixedCols - chrome - editBtn);
        }

        /// <summary>Applies a pending resize delta (from a window's resize grip) to its rect, clamped to a sane range.</summary>
        private static void ApplyWindowResize(ref Rect rect, ref Vector2 pendingDelta, float margin)
        {
            if (pendingDelta == Vector2.zero) return;
            rect.width = Mathf.Clamp(rect.width + pendingDelta.x, ResizableVarWindowMinWidth, Mathf.Max(ResizableVarWindowMinWidth, Screen.width - 2f * margin));
            rect.height = Mathf.Clamp(rect.height + pendingDelta.y, ResizableVarWindowMinHeight, Mathf.Max(ResizableVarWindowMinHeight, Screen.height - 2f * margin));
            pendingDelta = Vector2.zero;
        }

        /// <summary>Draws a bottom-right resize grip inside a GUILayout window and accumulates drag delta (applied after the window returns).</summary>
        private static void DrawWindowResizeGrip(Rect winRect, ref Vector2 pendingDelta, ref bool resizing)
        {
            var grip = new Rect(winRect.width - 18f, winRect.height - 18f, 16f, 16f);
            GUI.Box(grip, "◢");
            Event e = Event.current;
            if (e.type == EventType.MouseDown && grip.Contains(e.mousePosition)) { resizing = true; e.Use(); }
            else if (e.type == EventType.MouseUp && resizing) { resizing = false; }
            else if (e.type == EventType.MouseDrag && resizing) { pendingDelta += e.delta; e.Use(); }
        }

        private void DrawDisplayWindows(float margin)
        {
            if (_displayWindows.Count == 0) return;
            for (int i = 0; i < _displayWindows.Count; i++)
            {
                var w = _displayWindows[i];
                w.Rect = GUI.Window(w.WindowId, w.Rect, DrawDisplayWindowContent, "");
                if (w.PendingResizeDelta != Vector2.zero)
                {
                    w.Rect.width = Mathf.Max(DisplayWindowMinWidth, w.Rect.width + w.PendingResizeDelta.x);
                    w.Rect.height = Mathf.Max(DisplayWindowMinHeight, w.Rect.height + w.PendingResizeDelta.y);
                    w.PendingResizeDelta = Vector2.zero;
                }
                w.Rect.x = Mathf.Clamp(w.Rect.x, margin, Mathf.Max(margin, Screen.width - w.Rect.width - margin));
                w.Rect.y = Mathf.Clamp(w.Rect.y, margin, Mathf.Max(margin, Screen.height - w.Rect.height - margin));
                IMGUIUtils.EatInputInRect(w.Rect);
                // Persist the rect of a pinned window whenever it was moved or resized.
                if (w.Pinned && (!_pinnedDisplayRects.TryGetValue(w.VariableName, out Rect stored) || stored != w.Rect))
                {
                    _pinnedDisplayRects[w.VariableName] = w.Rect;
                    MarkPinnedDisplayDirty();
                }
            }
            // Remove windows closed via their X button (after drawing, to keep indices stable during the loop)
            for (int i = _displayWindows.Count - 1; i >= 0; i--)
                if (_displayWindows[i].PendingClose)
                    _displayWindows.RemoveAt(i);
        }

        private static GUIStyle? _displayNameStyle;
        private static GUIStyle? _displayValueStyle;

        private static GUIStyle GetDisplayNameStyle()
        {
            if (_displayNameStyle != null) return _displayNameStyle;
            _displayNameStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
            {
                fontSize = 16,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = new Color(0.8f, 0.85f, 1f) }
            };
            return _displayNameStyle;
        }

        private static GUIStyle GetDisplayValueStyle()
        {
            if (_displayValueStyle != null) return _displayValueStyle;
            _displayValueStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
            {
                fontSize = 40,
                fontStyle = FontStyle.Bold,
                alignment = TextAnchor.MiddleCenter,
                wordWrap = true,
                normal = { textColor = Color.white }
            };
            return _displayValueStyle;
        }

        private void DrawDisplayWindowContent(int id)
        {
            DisplayWindowState? w = null;
            foreach (var ws in _displayWindows)
                if (ws.WindowId == id) { w = ws; break; }
            if (w == null) return;

            // Manual close button, top-right corner
            if (GUI.Button(new Rect(w.Rect.width - 22f, 4f, 18f, 18f), "x"))
                w.PendingClose = true;

            // Pin toggle, left of the close button. Pinned = persist this window's position/size for this variable.
            if (GUI.Button(new Rect(w.Rect.width - 44f, 4f, 18f, 18f),
                    new GUIContent(w.Pinned ? "◉" : "○", "Pin: remember this window's position and size for this variable across runs and sessions")))
            {
                w.Pinned = !w.Pinned;
                if (w.Pinned)
                    _pinnedDisplayRects[w.VariableName] = w.Rect;
                else
                    _pinnedDisplayRects.Remove(w.VariableName);
                MarkPinnedDisplayDirty();
            }

            ResolveDisplay(w, out string dispLabel, out string dispValue);
            GUILayout.BeginArea(new Rect(8f, 24f, Mathf.Max(1f, w.Rect.width - 16f), Mathf.Max(1f, w.Rect.height - 48f)));
            GUILayout.Label(dispLabel, GetDisplayNameStyle(), GUILayout.ExpandWidth(true));
            GUILayout.FlexibleSpace();
            GUILayout.Label(dispValue, GetDisplayValueStyle(), GUILayout.ExpandWidth(true));
            GUILayout.FlexibleSpace();
            GUILayout.EndArea();

            // Resize grip, bottom-right corner. Delta is applied in DrawDisplayWindows after GUI.Window returns.
            var grip = new Rect(w.Rect.width - 18f, w.Rect.height - 18f, 16f, 16f);
            GUI.Box(grip, "◢");
            Event e = Event.current;
            if (e.type == EventType.MouseDown && grip.Contains(e.mousePosition)) { w.Resizing = true; e.Use(); }
            else if (e.type == EventType.MouseUp && w.Resizing) { w.Resizing = false; }
            else if (e.type == EventType.MouseDrag && w.Resizing) { w.PendingResizeDelta += e.delta; e.Use(); }

            // Drag the window by its top bar (kept clear of the pin + close buttons)
            GUI.DragWindow(new Rect(0, 0, Mathf.Max(1f, w.Rect.width - 48f), 22f));
        }

        /// <summary>Height of the scroll view that contains the multiline editor; enforces <see cref="ListOrDictEditorMaxHeightPx"/>.</summary>
        private float GetListDictEditorTextScrollHeight()
        {
            const float reservedForLabelButtonsAndPadding = 140f;
            float maxScroll = Mathf.Min(ListOrDictEditorMaxHeightPx, Screen.height - 48f) - reservedForLabelButtonsAndPadding;
            return Mathf.Max(120f, maxScroll);
        }

        private void OpenListEditorAt(Rect rect, IEnumerable<TimelineListEntry> items, Action<List<TimelineListEntry>> onApply)
        {
            _listEditorItems.Clear();
            if (items != null)
            {
                foreach (var e in items)
                    _listEditorItems.Add(e);
            }
            _listEditorOnApply = onApply;
            _listEditorWindowRect = rect;
            _listEditorOpen = true;
        }

        private void OpenDictEditorAt(Rect rect, IEnumerable<TimelineDictEntry> items, Action<List<TimelineDictEntry>> onApply)
        {
            _dictEditorItems.Clear();
            if (items != null)
            {
                foreach (var e in items)
                    _dictEditorItems.Add(e);
            }
            _dictEditorOnApply = onApply;
            _dictEditorWindowRect = rect;
            _dictEditorOpen = true;
        }

        private void DrawListEditorWindowContent(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Label("Unchecked items stay in the list but are ignored by the timeline.", GUILayout.ExpandWidth(true));
            _listEditorScrollPosition = GUILayout.BeginScrollView(_listEditorScrollPosition, GUILayout.ExpandWidth(true), GUILayout.Height(GetListDictEditorTextScrollHeight()));
            if (_listEditorItems.Count == 0)
                GUILayout.Label("(empty)", GUILayout.ExpandWidth(false));
            int removeAt = -1;
            for (int i = 0; i < _listEditorItems.Count; i++)
            {
                GUILayout.BeginHorizontal();
                bool enabled = GUILayout.Toggle(_listEditorItems[i].Enabled, GUIContent.none, GUILayout.Width(18));
                Color prev = GUI.color;
                if (!enabled) GUI.color = new Color(1f, 1f, 1f, 0.55f);
                string text = GUILayout.TextField(_listEditorItems[i].Value ?? "", GUILayout.ExpandWidth(true));
                GUI.color = prev;
                if (enabled != _listEditorItems[i].Enabled || text != (_listEditorItems[i].Value ?? ""))
                    _listEditorItems[i] = new TimelineListEntry(text, enabled);
                if (GUILayout.Button("X", GUILayout.Width(22)))
                    removeAt = i;
                GUILayout.EndHorizontal();
            }
            if (removeAt >= 0)
                _listEditorItems.RemoveAt(removeAt);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Add", GUILayout.Width(50)))
                _listEditorItems.Add(new TimelineListEntry("", true));
            if (GUILayout.Button("All", GUILayout.Width(40)))
                SetListEditorEnabled(true);
            if (GUILayout.Button("None", GUILayout.Width(44)))
                SetListEditorEnabled(false);
            if (GUILayout.Button("Paste", GUILayout.Width(50)))
                PasteLinesIntoListEditor();
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Done", GUILayout.Width(80)))
            {
                var result = new List<TimelineListEntry>();
                TimelineListEntry.Replace(result, _listEditorItems);
                _listEditorOnApply?.Invoke(result);
                _listEditorOpen = false;
            }
            if (GUILayout.Button("Cancel", GUILayout.Width(80)))
                _listEditorOpen = false;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, _listEditorWindowRect.width, 20));
            IMGUIUtils.EatInputInRect(_listEditorWindowRect);
        }

        private void SetListEditorEnabled(bool enabled)
        {
            for (int i = 0; i < _listEditorItems.Count; i++)
                _listEditorItems[i] = new TimelineListEntry(_listEditorItems[i].Value, enabled);
        }

        private void PasteLinesIntoListEditor()
        {
            string clip = GUIUtility.systemCopyBuffer ?? "";
            if (clip.Length == 0) return;
            var parsed = TimelineListEntry.ParseEditText(clip);
            if (parsed.Count == 0)
            {
                foreach (string line in clip.Split(new[] { '\r', '\n' }, StringSplitOptions.None))
                {
                    string t = line.Trim();
                    if (t.Length > 0)
                        parsed.Add(new TimelineListEntry(t, true));
                }
            }
            if (_listEditorItems.Count == 1 && string.IsNullOrWhiteSpace(_listEditorItems[0].Value))
                _listEditorItems.Clear();
            _listEditorItems.AddRange(parsed);
        }

        private void DrawDictEditorWindowContent(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.Label("Unchecked keys stay stored but are ignored by the timeline.", GUILayout.ExpandWidth(true));
            _dictEditorScrollPosition = GUILayout.BeginScrollView(_dictEditorScrollPosition, GUILayout.ExpandWidth(true), GUILayout.Height(GetListDictEditorTextScrollHeight()));
            if (_dictEditorItems.Count == 0)
                GUILayout.Label("(empty)", GUILayout.ExpandWidth(false));
            int removeAt = -1;
            for (int i = 0; i < _dictEditorItems.Count; i++)
            {
                GUILayout.BeginHorizontal();
                bool enabled = GUILayout.Toggle(_dictEditorItems[i].Enabled, GUIContent.none, GUILayout.Width(18));
                Color prev = GUI.color;
                if (!enabled) GUI.color = new Color(1f, 1f, 1f, 0.55f);
                string key = GUILayout.TextField(_dictEditorItems[i].Key ?? "", GUILayout.Width(100));
                GUILayout.Label("=", GUILayout.Width(12));
                string val = GUILayout.TextField(_dictEditorItems[i].Value ?? "", GUILayout.ExpandWidth(true));
                GUI.color = prev;
                if (enabled != _dictEditorItems[i].Enabled || key != (_dictEditorItems[i].Key ?? "") || val != (_dictEditorItems[i].Value ?? ""))
                    _dictEditorItems[i] = new TimelineDictEntry(key, val, enabled);
                if (GUILayout.Button("X", GUILayout.Width(22)))
                    removeAt = i;
                GUILayout.EndHorizontal();
            }
            if (removeAt >= 0)
                _dictEditorItems.RemoveAt(removeAt);
            GUILayout.EndScrollView();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Add", GUILayout.Width(50)))
                _dictEditorItems.Add(new TimelineDictEntry("", "", true));
            if (GUILayout.Button("All", GUILayout.Width(40)))
                SetDictEditorEnabled(true);
            if (GUILayout.Button("None", GUILayout.Width(44)))
                SetDictEditorEnabled(false);
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Done", GUILayout.Width(80)))
            {
                _dictEditorOnApply?.Invoke(CompactDictEditorItems(_dictEditorItems));
                _dictEditorOpen = false;
            }
            if (GUILayout.Button("Cancel", GUILayout.Width(80)))
                _dictEditorOpen = false;
            GUILayout.EndHorizontal();
            GUILayout.EndVertical();
            GUI.DragWindow(new Rect(0, 0, _dictEditorWindowRect.width, 20));
            IMGUIUtils.EatInputInRect(_dictEditorWindowRect);
        }

        private void SetDictEditorEnabled(bool enabled)
        {
            for (int i = 0; i < _dictEditorItems.Count; i++)
                _dictEditorItems[i] = new TimelineDictEntry(_dictEditorItems[i].Key, _dictEditorItems[i].Value, enabled);
        }

        private static List<TimelineDictEntry> CompactDictEditorItems(List<TimelineDictEntry> items)
        {
            var result = new List<TimelineDictEntry>();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (items == null) return result;
            for (int i = 0; i < items.Count; i++)
            {
                string k = (items[i].Key ?? "").Trim();
                if (k.Length == 0 || !seen.Add(k)) continue;
                result.Add(new TimelineDictEntry(k, items[i].Value ?? "", items[i].Enabled));
            }
            return result;
        }

        private Vector2 _variablesScrollPosition;

        private void DrawVariablesWindowContent(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));

            TimelineVariableStore store = _isRunning && _runContext != null ? _runContext.Variables : _designTimeVariables;
            string storeLabel = _isRunning ? "Run (cleared when timeline ends)" : "Design-time (persistent)";
            GUILayout.Label(storeLabel, GUILayout.ExpandWidth(false));

            var snapshot = store.GetSnapshotForDisplay();

            // While running, the run store also holds the globals merged in at start. List those separately,
            // at the bottom, behind a collapsible separator (hidden by default).
            var globalNames = new HashSet<string>(StringComparer.Ordinal);
            if (_isRunning)
                foreach (var (gname, _, _) in _persistentVariables.GetSnapshotForDisplay())
                    if (!string.IsNullOrEmpty(gname)) globalNames.Add(gname);

            void DrawVarRow(string n, string type, string value)
            {
                // Fixed value width derived from the window width so the field fills the row but never grows the
                // scroll content (ExpandWidth would stretch the content to fit long text). Reserves the fixed
                // columns, the scrollbar/padding, and the per-type Edit button.
                bool hasEditBtn = type == "list" || type == "dict";
                float valueWidth = VarRowValueWidth(_variablesWindowRect.width, hasEditBtn);
                GUILayout.BeginHorizontal();
                GUILayout.Label(n, GUILayout.Width(72));
                GUILayout.Label(type ?? "", GUILayout.Width(36));
                if (type == "string")
                {
                    string current = store.GetString(n);
                    string newVal = GUILayout.TextField(current ?? "", GUILayout.Width(valueWidth));
                    if (newVal != current)
                    {
                        store.SetString(n, newVal);
                        WebScheduleVariablesBroadcast();
                    }
                }
                else if (type == "int")
                {
                    int current = store.GetInt(n);
                    string s = GUILayout.TextField(current.ToString(), GUILayout.Width(valueWidth));
                    if (int.TryParse(s, out int nVal) && nVal != current)
                    {
                        store.SetInt(n, nVal);
                        WebScheduleVariablesBroadcast();
                    }
                }
                else if (type == "bool")
                {
                    bool current = store.GetBool(n);
                    bool next = GUILayout.Toggle(current, current ? "True" : "False", GUILayout.Width(valueWidth));
                    if (next != current)
                    {
                        store.SetBoolExclusive(n, next);
                        WebScheduleVariablesBroadcast();
                    }
                }
                else if (type == "list")
                {
                    string displayValue = value.Length > 60 ? value.Substring(0, 57) + "..." : value;
                    GUILayout.Label(displayValue ?? "", GUILayout.Width(valueWidth));
                    if (GUILayout.Button("Edit", GUILayout.Width(36)))
                    {
                        string captureName = n;
                        TimelineVariableStore captureStore = store;
                        OpenListEditorAt(
                            new Rect(_variablesWindowRect.xMax + 8f, _variablesWindowRect.yMin, 360f, 320f),
                            captureStore.GetListEntries(captureName),
                            items =>
                            {
                                captureStore.SetListEntries(captureName, items);
                                WebScheduleVariablesBroadcast();
                            });
                    }
                }
                else if (type == "dict")
                {
                    string displayValue = value.Length > 60 ? value.Substring(0, 57) + "..." : value;
                    GUILayout.Label(displayValue ?? "", GUILayout.Width(valueWidth));
                    if (GUILayout.Button("Edit", GUILayout.Width(36)))
                    {
                        string captureName = n;
                        TimelineVariableStore captureStore = store;
                        OpenDictEditorAt(
                            new Rect(_variablesWindowRect.xMax + 8f, _variablesWindowRect.yMin, 400f, 320f),
                            captureStore.GetDictEntries(captureName),
                            items =>
                            {
                                captureStore.SetDictEntries(captureName, items);
                                WebScheduleVariablesBroadcast();
                            });
                    }
                }
                if (GUILayout.Button("X", GUILayout.Width(24)))
                {
                    store.Remove(n);
                    WebScheduleVariablesBroadcast();
                }
                GUILayout.EndHorizontal();
            }

            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(72));
            GUILayout.Label("Type", GUILayout.Width(36));
            GUILayout.Label("Value", GUILayout.ExpandWidth(true));
            GUILayout.Space(4);
            GUILayout.Label("", GUILayout.Width(24)); // Del column
            GUILayout.EndHorizontal();
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _variablesScrollPosition = GUILayout.BeginScrollView(_variablesScrollPosition, GUILayout.ExpandWidth(true));
            int globalCount = 0;
            foreach (var (name, type, value) in snapshot)
            {
                string n = name ?? "";
                if (string.IsNullOrEmpty(n)) continue;
                if (globalNames.Contains(n)) { globalCount++; continue; }
                DrawVarRow(n, type, value);
            }
            if (globalCount > 0)
            {
                GUILayout.Space(4);
                if (GUILayout.Button((_showGlobalsInVarWindow ? "▼ " : "▶ ") + $"Global variables ({globalCount})", GUILayout.ExpandWidth(true)))
                    _showGlobalsInVarWindow = !_showGlobalsInVarWindow;
                if (_showGlobalsInVarWindow)
                    foreach (var (name, type, value) in snapshot)
                    {
                        string n = name ?? "";
                        if (string.IsNullOrEmpty(n)) continue;
                        if (!globalNames.Contains(n)) continue;
                        DrawVarRow(n, type, value);
                    }
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(6);
            GUILayout.Label("Add variable:", GUILayout.ExpandWidth(false));
            GUILayout.BeginHorizontal();
            _newVarType = GUILayout.Toolbar(_newVarType, new[] { "String", "Int", "Bool", "List", "Dict" }, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(36));
            _newVarName = GUILayout.TextField(_newVarName ?? "", GUILayout.Width(100));
            if (_newVarType == 0)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newVarValue = GUILayout.TextField(_newVarValue ?? "", GUILayout.ExpandWidth(true));
            }
            else if (_newVarType == 1)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newVarValue = GUILayout.TextField(_newVarValue ?? "", GUILayout.ExpandWidth(true));
            }
            else if (_newVarType == 2)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newVarBool = GUILayout.Toggle(_newVarBool, _newVarBool ? "True" : "False", GUILayout.ExpandWidth(true));
            }
            else if (_newVarType == 3)
            {
                if (GUILayout.Button("Edit list...", GUILayout.Width(72)))
                {
                    OpenListEditorAt(
                        new Rect(_variablesWindowRect.xMax + 8f, _variablesWindowRect.yMin, 360f, 320f),
                        _newVarList,
                        items => TimelineListEntry.Replace(_newVarList, items));
                }
                GUILayout.Label(TimelineListEntry.Preview(_newVarList, 40), GUILayout.MinWidth(50));
            }
            else
            {
                if (GUILayout.Button("Edit dict...", GUILayout.Width(72)))
                {
                    OpenDictEditorAt(
                        new Rect(_variablesWindowRect.xMax + 8f, _variablesWindowRect.yMin, 400f, 320f),
                        _newVarDict,
                        items =>
                        {
                            _newVarDict.Clear();
                            if (items != null) _newVarDict.AddRange(items);
                        });
                }
                GUILayout.Label(TimelineDictEntry.Preview(_newVarDict), GUILayout.MinWidth(50));
            }
            if (GUILayout.Button("Add", GUILayout.Width(40)))
            {
                string name = (_newVarName ?? "").Trim();
                if (name.Length > 0)
                {
                    if (_newVarType == 0)
                        store.SetString(name, _newVarValue ?? "");
                    else if (_newVarType == 1)
                        store.SetInt(name, int.TryParse(_newVarValue, out int n) ? n : 0);
                    else if (_newVarType == 2)
                        store.SetBoolExclusive(name, _newVarBool);
                    else if (_newVarType == 3)
                        store.SetListEntries(name, _newVarList);
                    else
                        store.SetDictEntries(name, _newVarDict);
                    _newVarName = "";
                    _newVarValue = "";
                    _newVarList.Clear();
                    _newVarDict.Clear();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(10);
            GUILayout.EndVertical();
            DrawWindowResizeGrip(_variablesWindowRect, ref _variablesWinResizeDelta, ref _variablesWinResizing);
            GUI.DragWindow(new Rect(0, 0, _variablesWindowRect.width, 20));
            IMGUIUtils.EatInputInRect(_variablesWindowRect);
        }

        /// <summary>Must match row <c>GUILayout.Height</c> and background textures; IMGUI rows often need ~30–32px with default skin.</summary>
        private const float ListRowHeight = 32f;

        private void MarkPersistentVarsDirty()
        {
            _persistentVarsDirty = true;
            _persistentVarsDirtyTime = Time.realtimeSinceStartup;
            WebScheduleVariablesBroadcast();
        }

        private void MarkPinnedDisplayDirty()
        {
            _pinnedDisplayDirty = true;
            _pinnedDisplayDirtyTime = Time.realtimeSinceStartup;
        }

        private void Update()
        {
            WebUpdate();
            _activeCommands ??= _commands;
            if (_persistentVarsDirty && Time.realtimeSinceStartup - _persistentVarsDirtyTime >= PersistentVarsSaveDelay)
            {
                _persistentVarsDirty = false;
                SavePersistentVars();
            }
            if (_pinnedDisplayDirty && Time.realtimeSinceStartup - _pinnedDisplayDirtyTime >= PersistentVarsSaveDelay)
            {
                _pinnedDisplayDirty = false;
                SavePinnedDisplayRects();
            }
            // Autoscroll: find which index in _activeCommands is currently executing
            int autoscrollIdx = GetRunningIndexInActiveView();
            if (_isRunning && _autoscrollDuringRun && autoscrollIdx >= 0 && autoscrollIdx < _activeCommands.Count)
            {
                // Same formula as DrawWindowContent: scroll view height = window - overhead
                int backRowOffset = _viewStack.Count > 0 ? 1 : 0; // Back row at top adds one slot
                float listViewHeight = Mathf.Max(100f,
                    windowRect.height - LayoutFixedHeight - _windowTopInsetCached - _windowBottomInsetCached
                    - _verticalGroupPadCached + LayoutHeightSafetyMargin);
                float totalListHeight = ScrollListContentHeight(_activeCommands.Count, backRowOffset);
                float maxScrollY = Mathf.Max(0, totalListHeight - listViewHeight);
                // +backRowOffset shifts the executing row down by one slot to account for the Back row
                float rowCenterY = ScrollListRowCenterY(autoscrollIdx + backRowOffset);
                float scrollY = rowCenterY - listViewHeight * 0.5f;
                _scrollPosition.y = Mathf.Clamp(scrollY, 0, maxScrollY);
            }
            if (_recordingMouseFor != null)
            {
                int btn = -1;
                if (Input.GetMouseButtonDown(0)) btn = 0;
                else if (Input.GetMouseButtonDown(1)) btn = 1;
                else if (Input.GetMouseButtonDown(2)) btn = 2;
                if (btn >= 0 && _recordingMouseFor is SimulateMouseCommand mouseCmd)
                {
                    float x = Input.mousePosition.x;
                    float y = Input.mousePosition.y;
                    int screenY = Screen.height - (int)y;
                    mouseCmd.SetRecorded(btn, (int)x, screenY);
                    _recordingMouseFor = null;
                }
                else if (btn >= 0 && _recordingMouseFor is MoveMouseCommand moveCmd)
                {
                    float x = Input.mousePosition.x;
                    float y = Input.mousePosition.y;
                    int screenY = Screen.height - (int)y;
                    moveCmd.SetRecordedPosition((int)x, screenY);
                    _recordingMouseFor = null;
                }
            }
        }

        protected override void DrawWindowContent(int windowID)
        {
            _activeCommands ??= _commands;

            EnsureFrameValidation();

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));

            bool inSubView = _viewStack.Count > 0;

            // Add command toolbar — always visible; adds to _activeCommands (which is the subtimeline list when in sub-view)
            float btnW = 74f;
            float btnH = 28f;
            GUILayout.BeginHorizontal();
            GUILayout.Space(4);
            Color prevBg = GUI.backgroundColor;
            GUI.backgroundColor = GetCategoryColor(_selectedCategory);
            if (GUILayout.Button(CategoryNames[_selectedCategory] + " \u25bc", GUILayout.Width(100), GUILayout.Height(btnH)))
            {
                _categoryWindowVisible = !_categoryWindowVisible;
                if (_categoryWindowVisible)
                    _categoryWindowRect = new Rect(windowRect.xMin + 10f, windowRect.yMin + 40f, 180f, 260f);
            }
            GUI.backgroundColor = prevBg;
            GUILayout.Space(8);
            switch (_selectedCategory)
            {
                case 0: // CopyScript Controls
                    DrawAddButton("Start", "start_tracking", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Stop", "stop_tracking", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Copy", "copy_rename", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Clean", "clear_tracked", btnW, btnH);
                    break;
                case 1: // CopyScript Checks
                    DrawAddButton("Wait 0", "wait_empty_screenshots", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Resolve", "resolve_on_issue", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Resolve #", "resolve_on_count", btnW, btnH);
                    break;
                case 2: // CopyScript Config
                    DrawAddButton("Source", "set_source_path", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Dest", "set_destination_path", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Pattern", "set_name_pattern", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Rule C", "set_rule_counter", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Rule L", "set_rule_list", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Rule B", "set_rule_batch", btnW, btnH);
                    break;
                case 3: // Input
                    DrawAddButton("Key", "simulate_key", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Mouse", "simulate_mouse", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Move", "move_mouse", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Scroll", "scroll", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Confirm", "confirm", btnW, btnH);
                    break;
                case 4: // VNGE
                    DrawAddButton("Load", "vnge_load_scene", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Next", "vnge_scene_next", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Prev", "vnge_scene_prev", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("NextSc", "vnge_next_scene", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("PrevSc", "vnge_prev_scene", btnW, btnH);
                    break;
                case 5: // Studio
                    DrawAddButton("Pose", "pose_library", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Clothing", "clothing_state", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Sight", "line_of_sight", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Accessory", "accessory_state", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("GDC Wardrobe", "gdc_wardrobe_state", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Camera", "set_camera_by_name", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Sel Object", "select_object_by_name", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Obj Vis", "set_object_visible_by_name", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Repl Chara", "replace_chara_card", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Load coord", "load_coordinate_card", btnW, btnH);
                    break;
                case 6: // Screenshot
                    DrawAddButton("Screenshot", "screenshot", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("SS alpha", "screenshot_alpha", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("SS size", "screenshot_resolution", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("SS path", "screenshot_save_path", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("SS alt var", "screenshot_alt_path_var", btnW, btnH);
                    break;
                case 7: // Simple Variables
                    DrawAddButton("Set", "set", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Get", "get", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Str Repl", "str_replace", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Str Split", "str_split", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Calc", "calc", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("While", "if", btnW, btnH);
                    break;
                case 8: // Advanced Variables
                    DrawAddButton("Set List", "set_list", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("List", "list", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Range", "range", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Dict Set", "dict_set", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Dict Get", "dict_get", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("List+Dict", "list_apply_dict", btnW, btnH);
                    break;
                case 9: // Nav
                    DrawAddButton("Check", "checkpoint", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Jump", "jump", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Loop", "loop", btnW, btnH);
                    break;
                case 10: // Misc
                    DrawAddButton("Pause", "pause", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Sound", "sound", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Label", "label", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Display", "display", btnW, btnH);
                    break;
                case 11: // Video
                    DrawAddButton("Record", "video_record", btnW, btnH);
                    break;
                case 12: // FashionLine
                    DrawAddButton("Outfit", "outfit_rotate", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Outfit name", "outfit_by_name", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Get Fashion", "get_fashion", btnW, btnH);
                    break;
                case 13: // Pose
                    DrawAddButton("Apply", "pose_apply", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Group", "pose_apply_group", btnW, btnH);
                    break;
                case 14: // Subtimeline
                    DrawAddButton("Sub", "sub_timeline", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Return", "return", btnW, btnH);
                    if (inSubView)
                    {
                        GUILayout.Space(2);
                        DrawAddButton("Param", "sub_timeline_param", btnW, btnH);
                    }
                    // Block-if markers work on the main timeline and inside subtimelines, repeated and nested.
                    GUILayout.Space(8);
                    DrawAddButton("If", "sub_if", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Else If", "sub_elseif", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("Else", "sub_else", btnW, btnH);
                    GUILayout.Space(2);
                    DrawAddButton("End If", "sub_endif", btnW, btnH);
                    break;
            }
            
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
            GUILayout.Space(6);

            // Control buttons (Clear, Save, Load, Import, Start/Stop)
            GUILayout.BeginHorizontal();
            GUILayout.Space(4);
            bool prevEnabledCtrl = GUI.enabled;
            if (inSubView) GUI.enabled = false; // Clear/Save/Load/Import disabled in subtimeline view
            if (GUILayout.Button("Clear", GUILayout.Width(58), GUILayout.Height(26)))
            {
                _activeCommands.Clear();
                SaveTimeline();
            }
            GUILayout.Space(4);
            if (GUILayout.Button("Save", GUILayout.Width(58), GUILayout.Height(26)))
                SaveTimelineToFile();
            GUILayout.Space(4);
            if (GUILayout.Button("Load", GUILayout.Width(58), GUILayout.Height(26)))
                LoadTimelineFromFile();
            GUILayout.Space(4);
            if (GUILayout.Button("Import", GUILayout.Width(58), GUILayout.Height(26)))
                ImportTimeline();
            GUI.enabled = prevEnabledCtrl;
            DrawWebServerControls();
            GUILayout.Space(8);
            if (_isRunning)
            {
                if (GUILayout.Button("Stop", GUILayout.Width(58), GUILayout.Height(26)))
                    _stopRequested = true;
                GUILayout.Space(4);
                if (_isPaused)
                {
                    bool hadInvalid = _frameAnyInvalidEnabled;
                    bool prevEnabled = GUI.enabled;
                    GUI.enabled = !hadInvalid;
                    if (GUILayout.Button("Resume", GUILayout.Width(58), GUILayout.Height(26)))
                    {
                        _totalPausedDuration += Time.realtimeSinceStartup - _pauseStartTime;
                        _pauseStartTime = 0f;
                        _isPaused = false;
                    }
                    GUI.enabled = prevEnabled;
                    _startButtonHoverTooltip = "";
                    if (hadInvalid && Event.current != null && Event.current.type == EventType.Repaint)
                    {
                        Rect btnRect = GUILayoutUtility.GetLastRect();
                        if (btnRect.Contains(Event.current.mousePosition))
                            _startButtonHoverTooltip = CollectValidationErrors();
                    }
                }
                else if (GUILayout.Button("Pause", GUILayout.Width(58), GUILayout.Height(26)))
                {
                    _pauseStartTime = Time.realtimeSinceStartup;
                    _isPaused = true;
                }
            }
            else
            {
                bool hadInvalid = _frameAnyInvalidEnabled || inSubView;
                bool prevEnabled = GUI.enabled;
                GUI.enabled = !hadInvalid;
                if (GUILayout.Button("Start", GUILayout.Width(58), GUILayout.Height(26)))
                    StartTimeline(0);
                GUI.enabled = prevEnabled;
                _startButtonHoverTooltip = "";
                if (hadInvalid && !inSubView && Event.current != null && Event.current.type == EventType.Repaint)
                {
                    Rect btnRect = GUILayoutUtility.GetLastRect();
                    if (btnRect.Contains(Event.current.mousePosition))
                        _startButtonHoverTooltip = CollectValidationErrors();
                }
            }
            float displayElapsed = GetDisplayElapsedSeconds();
            if (displayElapsed >= 0f)
            {
                int mins = (int)(displayElapsed / 60f);
                float secs = displayElapsed - mins * 60f;
                string timeStr = $"{mins:00}:{secs:00}";
                GUILayout.Space(8);
                GUILayout.Label(timeStr, GUILayout.Width(48), GUILayout.Height(26));
            }
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            GUILayout.BeginHorizontal();
            GUILayout.Space(4);
            bool showCrosses = GUILayout.Toggle(_showMousePositions, "Crosses", GUILayout.Width(62), GUILayout.Height(26));
            if (showCrosses != _showMousePositions)
                _showMousePositions = showCrosses;
            GUILayout.Space(4);
            bool showVars = GUILayout.Toggle(_showVariablesWindow, "Variables", GUILayout.Width(68), GUILayout.Height(26));
            if (showVars != _showVariablesWindow)
            {
                _showVariablesWindow = showVars;
                if (_showVariablesWindow)
                    _variablesWindowRect = new Rect(windowRect.xMax + 10f, windowRect.yMin, 320f, 420f);
            }
            GUILayout.Space(4);
            bool showPersist = GUILayout.Toggle(_showPersistentVarsWindow, "Globals", GUILayout.Width(60), GUILayout.Height(26));
            if (showPersist != _showPersistentVarsWindow)
            {
                _showPersistentVarsWindow = showPersist;
                if (_showPersistentVarsWindow)
                    _persistentVarsWindowRect = new Rect(windowRect.xMax + 10f, windowRect.yMin + 440f, 320f, 420f);
            }
            GUILayout.Space(4);
            bool autoscroll = GUILayout.Toggle(_autoscrollDuringRun, "Autoscroll", GUILayout.Width(72), GUILayout.Height(26));
            if (autoscroll != _autoscrollDuringRun)
                _autoscrollDuringRun = autoscroll;
            GUILayout.Space(4);
            bool debug = GUILayout.Toggle(_debugMode, DebugToggleContent, GUILayout.Width(60), GUILayout.Height(26));
            if (debug != _debugMode)
                _debugMode = debug;
            GUILayout.Space(4);
            bool keepDsp = GUILayout.Toggle(_keepDisplaysWhenHidden, KeepDisplaysToggleContent, GUILayout.Width(76), GUILayout.Height(26));
            if (keepDsp != _keepDisplaysWhenHidden)
                _keepDisplaysWhenHidden = keepDsp;
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();

            GUILayout.Space(6);

            // List — use fixed height so scroll math in Update matches the actual visible area
            // Outer − window chrome − verticalGroup padding − fixed chrome = scroll (must match DrawWindow / Update)
            float listViewHeight = Mathf.Max(100f,
                windowRect.height - LayoutFixedHeight - _windowTopInsetCached - _windowBottomInsetCached
                - _verticalGroupPadCached + LayoutHeightSafetyMargin);
            _scrollPosition = GUILayout.BeginScrollView(_scrollPosition, GUILayout.ExpandWidth(true), GUILayout.Height(listViewHeight));
            _inlineDrawCtx.IsInSubTimeline = inSubView;
            int mouseCommandColorIndex = 0;
            float savedRowW = 2000f; // first row uses large width; updated from actual layout after each row
            int currentRunningIdx = GetRunningIndexInActiveView();

            int extraBackRows = inSubView ? 1 : 0;
            int totalRows = _activeCommands.Count + extraBackRows;
            float viewportH = Mathf.Min(listViewHeight, Mathf.Max(100f, windowRect.height));
            GetVisibleRowRange(totalRows, _scrollPosition.y, viewportH, out int firstVis, out int lastVis);
            float spaceAbove = SkippedRowsSpacerHeight(firstVis);
            if (spaceAbove > 0f)
                GUILayout.Space(spaceAbove);

            // Back row — first item in the list when inside a subtimeline view
            if (inSubView && firstVis == 0)
            {
                GUILayout.Box("", GUIStyle.none, GUILayout.Width(0), GUILayout.Height(0));
                Rect backRowStartRect = GUILayoutUtility.GetLastRect();
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    GUI.color = new Color(0.15f, 0.22f, 0.38f);
                    GUI.DrawTexture(new Rect(backRowStartRect.xMin, backRowStartRect.yMin, savedRowW, ListRowHeight), GetCrossTexture());
                    GUI.color = Color.white;
                }
                GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.Height(ListRowHeight));
                GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true));
                GUI.contentColor = Color.white;
                if (GUILayout.Button("\u2190 Back", GUILayout.Width(58), GUILayout.Height(22)))
                    _pendingCloseSubTimeline = true;
                GUILayout.Label(BuildActivePathLabel(), GetBackTitleStyle(), GUILayout.ExpandWidth(true));
                GUILayout.FlexibleSpace();
                if (_currentSubTimelineOwner != null)
                {
                    bool isTpl = _subTimelineTemplateFlags.TryGetValue(_currentSubTimelineOwner.Id, out bool tpl) && tpl;
                    bool newTpl = GUILayout.Toggle(isTpl, "Template", GUILayout.Width(78), GUILayout.Height(22));
                    if (newTpl != isTpl)
                    {
                        _subTimelineTemplateFlags[_currentSubTimelineOwner.Id] = newTpl;
                        // Turning the flag off leaves any reference rows sharing this now-non-template id,
                        // which is the invalid "fused but not a template" state. Split them into
                        // independent definitions so each instance can be edited separately.
                        if (!newTpl)
                            NormalizeSubTimelineBodySharing();
                        SaveTimeline();
                    }
                }
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                Rect backRowEndRect = GUILayoutUtility.GetLastRect();
                savedRowW = backRowEndRect.xMax - backRowStartRect.xMin;
            }

            // Toolbar buttons above may have added commands; keep the error array sized.
            if (_frameValidationErrors == null || _frameValidationErrors.Length != _activeCommands.Count)
                _frameValidationErrors = new string?[_activeCommands.Count];

            int firstCmd = Mathf.Max(0, firstVis - extraBackRows);
            int lastCmd = Mathf.Min(_activeCommands.Count - 1, lastVis - extraBackRows);
            for (int skip = 0; skip < firstCmd; skip++)
            {
                var skipped = _activeCommands[skip];
                if (skipped is SimulateMouseCommand sm && sm.HasValue) mouseCommandColorIndex++;
                else if (skipped is MoveMouseCommand mm && mm.HasValue) mouseCommandColorIndex++;
            }

            for (int i = firstCmd; i <= lastCmd && i < _activeCommands.Count; i++)
            {
                TimelineCommand cmd = _activeCommands[i];
                if (cmd == null)
                {
                    GUILayout.BeginHorizontal();
                    GUILayout.Label(GetRowNumberLabel(i + 1), GUILayout.Width(30));
                    GUILayout.Label("(null row)", GUILayout.ExpandWidth(true));
                    if (!_isRunning && GUILayout.Button("X", GUILayout.Width(22)))
                    {
                        _activeCommands.RemoveAt(i);
                        SaveTimeline();
                        i--;
                    }
                    GUILayout.EndHorizontal();
                    continue;
                }
                bool isCurrent = _isRunning && i == currentRunningIdx;
                int? mouseColorIndex = null;
                if (cmd is SimulateMouseCommand mouseCmd && mouseCmd.HasValue)
                {
                    mouseColorIndex = mouseCommandColorIndex++;
                }
                else if (cmd is MoveMouseCommand moveCmd && moveCmd.HasValue)
                {
                    mouseColorIndex = mouseCommandColorIndex++;
                }
                // Placeholder to get row start position in scroll content space
                GUILayout.Box("", GUIStyle.none, GUILayout.Width(0), GUILayout.Height(0));
                Rect rowStartRect = GUILayoutUtility.GetLastRect();
                float rowStartX = rowStartRect.xMin;
                bool isLabelLike = cmd is LabelCommand || cmd is SubTimelineCommand;
                if (Event.current != null && Event.current.type == EventType.Repaint)
                {
                    Color cmdColor = GetCommandColor(cmd.TypeId);
                    var rowRect = new Rect(rowStartX, rowStartRect.yMin, savedRowW, ListRowHeight);
                    if (cmd is LabelCommand lc)
                    {
                        float gray = Mathf.Min(0.70f, lc.Level * 0.12f);
                        GUI.color = new Color(gray, gray, gray);
                        GUI.DrawTexture(rowRect, GetCrossTexture());
                        GUI.DrawTexture(new Rect(rowStartX, rowStartRect.yMin, 5, ListRowHeight), GetCrossTexture());
                        GUI.color = Color.white;
                    }
                    else if (cmd is SubTimelineCommand)
                    {
                        // Solid dark blue-gray fill — similar to label but distinct
                        GUI.color = new Color(0.15f, 0.22f, 0.38f);
                        GUI.DrawTexture(rowRect, GetCrossTexture());
                        GUI.color = Color.white;
                    }
                    else
                    {
                        Color tint = new Color(cmdColor.r, cmdColor.g, cmdColor.b, 0.14f);
                        GUI.color = tint;
                        GUI.DrawTexture(rowRect, GetCrossTexture());
                        GUI.color = cmdColor;
                        GUI.DrawTexture(new Rect(rowStartX, rowStartRect.yMin, 5, ListRowHeight), GetCrossTexture());
                        GUI.color = Color.white;
                    }
                }
                string? validationError = (_frameValidationErrors != null && i < _frameValidationErrors.Length)
                    ? _frameValidationErrors[i]
                    : null;
                bool isInvalid = validationError != null;
                GUIStyle rowStyle = GUIStyle.none;
                if (isCurrent)
                    rowStyle = GetCurrentRowHighlightStyle();
                else if (isInvalid)
                    rowStyle = GetInvalidRowHighlightStyle();
                GUILayout.BeginVertical(rowStyle, GUILayout.ExpandWidth(true), GUILayout.Height(ListRowHeight));
                GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true));
                int rowIndent = (i < _ifChainIndents.Length) ? _ifChainIndents[i] : 0;
                if (rowIndent > 0)
                    GUILayout.Space(rowIndent * IfBlockIndentWidth);
                Color? labelRowContentColor = isLabelLike ? (Color?)GUI.contentColor : null;
                if (isLabelLike)
                    GUI.contentColor = Color.white;
                bool newEnabled = GUILayout.Toggle(cmd.Enabled, "", GUILayout.Width(18));
                if (newEnabled != cmd.Enabled)
                {
                    cmd.Enabled = newEnabled;
                    SaveTimeline();
                }
                GUILayout.Label(GetRowNumberLabel(i + 1), GUILayout.Width(30));
                if (!_isRunning && !inSubView && GUILayout.Button("\u25b6", GUILayout.Width(20)))
                {
                    StartTimeline(i);
                }
                if (!_isRunning)
                {
                    bool prevEnabled = GUI.enabled;
                    GUI.enabled = i > 0;
                    if (GUILayout.Button("\u25b2", GUILayout.Width(20)))
                    {
                        int step = GetMoveStepFromEvent();
                        int newIndex = Mathf.Max(0, i - step);
                        if (newIndex != i)
                        {
                            var moved = _activeCommands[i];
                            _activeCommands.RemoveAt(i);
                            _activeCommands.Insert(newIndex, moved);
                            SaveTimeline();
                        }
                    }
                    GUI.enabled = i < _activeCommands.Count - 1;
                    if (GUILayout.Button("\u25bc", GUILayout.Width(20)))
                    {
                        int step = GetMoveStepFromEvent();
                        int newIndex = Mathf.Min(_activeCommands.Count - 1, i + step);
                        if (newIndex != i)
                        {
                            var moved = _activeCommands[i];
                            _activeCommands.RemoveAt(i);
                            _activeCommands.Insert(newIndex, moved);
                            SaveTimeline();
                        }
                    }
                    GUI.enabled = prevEnabled;
                }
                string label = cmd.GetDisplayLabel(_runContext);
                _rowLabelContent.text = label ?? "";
                _rowLabelContent.tooltip = isInvalid ? (validationError ?? "Invalid configuration") : "";
                if (_showMousePositions && mouseColorIndex.HasValue && mouseColorIndex.Value < CrossColors.Length)
                {
                    Color prevContent = GUI.contentColor;
                    GUI.contentColor = CrossColors[mouseColorIndex.Value];
                    GUILayout.Label(_rowLabelContent, GUILayout.Width(120));
                    GUI.contentColor = prevContent;
                }
                else
                {
                    Color prevContent = GUI.contentColor;
                    GUI.contentColor = Color.white;
                    GUILayout.Label(_rowLabelContent, GUILayout.Width(120));
                    GUI.contentColor = prevContent;
                }
                if (cmd is SubTimelineCommand stBadges)
                    DrawSubTimelineSharingBadges(stBadges);
                if (cmd is SubTimelineCommand stParam)
                    DrawSubTimelineParamStrip(stParam);

                var rtc = _runContext;
                bool pendingOnAncestorSub = cmd is SubTimelineCommand stPending && RunningLeafIsInsideSubTimeline(stPending);

                if (_isRunning && rtc?.PendingConfirmCallback != null)
                {
                    bool showConfirm = (isCurrent && cmd is ConfirmCommand) || pendingOnAncestorSub;
                    if (showConfirm && GUILayout.Button("Confirm", GUILayout.Width(60)))
                    {
                        var cb = rtc.PendingConfirmCallback;
                        rtc.PendingConfirmCallback = null;
                        cb?.Invoke();
                    }
                }
                if (_isRunning && rtc?.PendingScreenshotAdvanceCallback != null)
                {
                    bool showScreenshotContinue = (isCurrent && cmd is ScreenshotCommand) || pendingOnAncestorSub;
                    if (showScreenshotContinue && GUILayout.Button("Continue", GUILayout.Width(60)))
                    {
                        var cb = rtc.PendingScreenshotAdvanceCallback;
                        rtc.PendingScreenshotAdvanceCallback = null;
                        cb?.Invoke();
                    }
                }
                if (_isRunning && rtc?.PendingResolveCallback != null)
                {
                    bool showResolve = isCurrent || pendingOnAncestorSub;
                    if (showResolve && GUILayout.Button("Resolve", GUILayout.Width(60)))
                    {
                        var cb = rtc.PendingResolveCallback;
                        rtc.PendingResolveCallback = null;
                        cb?.Invoke();
                    }
                }
                if (_isRunning && rtc?.PendingRetryCallback != null)
                {
                    bool showRetry = isCurrent || pendingOnAncestorSub;
                    if (showRetry && GUILayout.Button("Retry", GUILayout.Width(50)))
                    {
                        var cb = rtc.PendingRetryCallback;
                        rtc.PendingRetryCallback = null;
                        cb?.Invoke();
                    }
                }
                _recordMouseTarget = cmd;
                cmd.DrawInlineConfig(_inlineDrawCtx);
                if (!_isRunning && GUILayout.Button(DupButtonContent, GUILayout.Width(34)))
                {
                    var clone = CloneCommandDeep(cmd);
                    if (clone != null)
                    {
                        _activeCommands.Insert(i + 1, clone);
                        SaveTimeline();
                    }
                }
                if (!_isRunning && GUILayout.Button("X", GUILayout.Width(22)))
                {
                    _activeCommands.RemoveAt(i);
                    SaveTimeline();
                    if (_recordingMouseFor == cmd) _recordingMouseFor = null;
                    i--;
                }
                if (labelRowContentColor.HasValue)
                    GUI.contentColor = labelRowContentColor.Value;
                GUILayout.EndHorizontal();
                GUILayout.EndVertical();
                Rect rowEndRect = GUILayoutUtility.GetLastRect();
                savedRowW = rowEndRect.xMax - rowStartX;
            }

            int rowsAfter = totalRows - 1 - lastVis;
            float spaceBelow = SkippedRowsSpacerHeight(rowsAfter);
            if (spaceBelow > 0f)
                GUILayout.Space(spaceBelow);
            GUILayout.EndScrollView();

            string activeTooltip = GUI.tooltip != "" ? GUI.tooltip : _startButtonHoverTooltip;
            if (activeTooltip != "")
                DrawValidationTooltip(activeTooltip, windowRect);

            GUILayout.Space(6);
            if (GUILayout.Button("Close", GUILayout.Height(24)))
            {
                var sandboxGUI = FindObjectOfType<SandboxGUI>();
                if (sandboxGUI != null)
                    sandboxGUI.SetWindowVisible(SandboxWindowKeys.Timeline, false);
                else
                    SetVisible(false);
            }

            GUILayout.EndVertical();

            FlushPendingSubTimelineNavigation();

            GUI.DragWindow(new Rect(0, 0, windowRect.width, windowRect.height));
            IMGUIUtils.EatInputInRect(windowRect);
        }

        private static Texture2D? _crossTexture;
        private static Texture2D? _currentRowHighlightTexture;
        private static GUIStyle? _currentRowHighlightStyle;
        private static GUIStyle? _invalidRowHighlightStyle;
        private static GUIStyle? _subTimelineParamLabelStyle;

        private static GUIStyle GetSubTimelineParamLabelStyle()
        {
            if (_subTimelineParamLabelStyle != null) return _subTimelineParamLabelStyle;
            _subTimelineParamLabelStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
            {
                fontSize = 11,
                alignment = TextAnchor.MiddleLeft
            };
            return _subTimelineParamLabelStyle;
        }

        private static Texture2D GetCurrentRowHighlightTexture()
        {
            if (_currentRowHighlightTexture != null) return _currentRowHighlightTexture;
            _currentRowHighlightTexture = new Texture2D(1, 1);
            _currentRowHighlightTexture.SetPixel(0, 0, new Color(0.2f, 0.7f, 0.2f, 0.45f));
            _currentRowHighlightTexture.Apply();
            return _currentRowHighlightTexture;
        }

        private static GUIStyle GetCurrentRowHighlightStyle()
        {
            if (_currentRowHighlightStyle != null) return _currentRowHighlightStyle;
            var tex = GetCurrentRowHighlightTexture();
            _currentRowHighlightStyle = new GUIStyle(GUIStyle.none)
            {
                fixedHeight = ListRowHeight,
                normal = { background = tex },
                hover = { background = tex },
                active = { background = tex }
            };
            return _currentRowHighlightStyle;
        }

        private static GUIStyle GetInvalidRowHighlightStyle()
        {
            if (_invalidRowHighlightStyle != null) return _invalidRowHighlightStyle;
            var tex = new Texture2D(1, 1);
            tex.SetPixel(0, 0, new Color(0.7f, 0.2f, 0.2f, 0.45f));
            tex.Apply();
            _invalidRowHighlightStyle = new GUIStyle(GUIStyle.none)
            {
                fixedHeight = ListRowHeight,
                normal = { background = tex },
                hover = { background = tex },
                active = { background = tex }
            };
            return _invalidRowHighlightStyle;
        }

        private static GUIStyle? _tooltipStyle;

        private static int GetMoveStepFromEvent()
        {
            Event? e = Event.current;
            if (e == null) return 1;
            if (e.shift) return 5;
            if (e.control) return 10;
            return 1;
        }

        /// <summary>GUI.skin can be null on some frames / early IMGUI; avoid NRE in window chrome.</summary>
        private static void DrawValidationTooltip(string text, Rect windowRect)
        {
            if (_tooltipStyle == null)
            {
                var bg = new Texture2D(1, 1);
                bg.SetPixel(0, 0, new Color(0.12f, 0.12f, 0.12f, 0.95f));
                bg.Apply();
                _tooltipStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
                {
                    normal = { background = bg, textColor = new Color(1f, 0.82f, 0.82f) },
                    padding = new RectOffset(6, 6, 4, 4),
                    wordWrap = true,
                    fontSize = 11,
                    richText = false
                };
            }

            // CalcSize gives single-line width; CalcHeight correctly handles wrapped multi-line text.
            float boxW = Mathf.Min(_tooltipStyle.CalcSize(new GUIContent(text)).x + 12f, 300f);
            float boxH = _tooltipStyle.CalcHeight(new GUIContent(text), boxW) + 8f;

            // Position just above the cursor, clamped inside the window
            Vector2 mouse = Event.current != null ? Event.current.mousePosition : Vector2.zero;
            float x = Mathf.Clamp(mouse.x, 0f, windowRect.width - boxW);
            float y = Mathf.Clamp(mouse.y - boxH - 4f, 0f, windowRect.height - boxH);
            GUI.Label(new Rect(x, y, boxW, boxH), text, _tooltipStyle);
        }

        private static Texture2D GetCrossTexture()
        {
            if (_crossTexture == null)
            {
                _crossTexture = new Texture2D(1, 1);
                _crossTexture.SetPixel(0, 0, Color.white);
                _crossTexture.Apply();
            }
            return _crossTexture;
        }

        /// <summary>
        /// Called from SandboxGUI.OnGUI after all windows so crosses draw on top. Draws crosses at each mouse command position.
        /// </summary>
        public void DrawCrossesOverlay()
        {
            if (!_showMousePositions) return;
            Texture2D tex = GetCrossTexture();
            int colorIndex = 0;
            const int crossHalf = 6;
            const int crossThick = 2;
            Color prevColor = GUI.color;
            foreach (TimelineCommand cmd in _commands)
            {
                int x, y;
                if (cmd is SimulateMouseCommand mouseCmd && mouseCmd.HasValue)
                { x = mouseCmd.ScreenX; y = mouseCmd.ScreenY; }
                else if (cmd is MoveMouseCommand moveCmd && moveCmd.HasValue)
                { x = moveCmd.ScreenX; y = moveCmd.ScreenY; }
                else continue;
                if (colorIndex >= CrossColors.Length) break;
                GUI.color = CrossColors[colorIndex];
                GUI.DrawTexture(new Rect(x - crossHalf, y - crossThick / 2, crossHalf * 2, crossThick), tex);
                GUI.DrawTexture(new Rect(x - crossThick / 2, y - crossHalf, crossThick, crossHalf * 2), tex);
                colorIndex++;
            }
            GUI.color = prevColor;
        }

        void IOverlayDrawable.DrawOverlay() => DrawCrossesOverlay();

        /// <summary>Simulated variable store after executing commands 0..index-1. Used for interpolation validation.</summary>
        private TimelineVariableStore GetVariablesAtIndex(int index)
        {
            var store = new TimelineVariableStore();
            store.CopyFrom(_persistentVariables);
            store.CopyFrom(_designTimeVariables);
            CollectCheckpointNames(_commands, store);
            for (int j = 0; j < index && j < _commands.Count; j++)
                _commands[j].SimulateVariableEffects(store);
            return store;
        }

        /// <summary>
        /// Returns true if any enabled command is currently marked as invalid
        /// (based on simulated variables at each index).
        /// </summary>
        private bool HasAnyInvalidCommands()
        {
            var savedCmds = _activeCommands;
            var savedErrors = _frameValidationErrors;
            bool savedAny = _frameAnyInvalidEnabled;
            var savedList = _validationList;
            int savedFrame = _validationFrame;
            int[] savedIndents = _ifChainIndents;
            _activeCommands = _commands;
            _validationFrame = -1;
            EnsureFrameValidation();
            bool invalid = _frameAnyInvalidEnabled;
            _activeCommands = savedCmds;
            _frameValidationErrors = savedErrors;
            _frameAnyInvalidEnabled = savedAny;
            _validationList = savedList;
            _validationFrame = savedFrame;
            _ifChainIndents = savedIndents;
            return invalid;
        }

        /// <summary>
        /// Builds a multi-line summary of every enabled invalid command from the frame cache,
        /// in the form "Row N (Label): message". Used as the tooltip on the disabled Start/Resume button.
        /// </summary>
        private string CollectValidationErrors()
        {
            if (_frameValidationErrors == null || _activeCommands == null) return "";
            var sb = new System.Text.StringBuilder();
            for (int i = 0; i < _activeCommands.Count && i < _frameValidationErrors.Length; i++)
            {
                var rowCmd = _activeCommands[i];
                if (rowCmd == null) continue;
                if (!rowCmd.Enabled) continue;
                string? error = _frameValidationErrors[i];
                if (error != null)
                    sb.AppendLine($"Row {i + 1} ({rowCmd.GetDisplayLabel()}): {error}");
            }
            return sb.ToString().TrimEnd();
        }

        /// <summary>Per-frame validation error per command index (null = valid). Rebuilt at most once per Unity frame.</summary>
        private string?[]? _frameValidationErrors;
        private bool _frameAnyInvalidEnabled;
        private string _startButtonHoverTooltip = "";
        private readonly TimelineVariableStore _validationScratch = new TimelineVariableStore();
        private int _validationFrame = -1;
        private List<TimelineCommand>? _validationList;
        private readonly Dictionary<string, SubTimelineCommand> _subTlFirstByDefId =
            new Dictionary<string, SubTimelineCommand>(StringComparer.Ordinal);
        private readonly Dictionary<string, int> _subTlCountByDefId = new Dictionary<string, int>(StringComparer.Ordinal);
        private readonly List<SubTimelineCommand> _subTlCollectScratch = new List<SubTimelineCommand>();
        private int[] _ifChainIndents = Array.Empty<int>();
        private readonly InlineDrawContext _inlineDrawCtx = new InlineDrawContext();
        private TimelineCommand? _recordMouseTarget;
        private readonly GUIContent _rowLabelContent = new GUIContent();
        private static readonly List<string> RowNumberLabels = new List<string>(64);
        private static readonly GUIContent DupButtonContent = new GUIContent("Dup", "Duplicate this command (clones subtimeline contents)");
        private static readonly GUIContent TplBadgeContent = new GUIContent("Tpl", "This definition is marked as a reusable template (link other rows by matching name).");
        private static readonly GUIContent RefBadgeContent = new GUIContent("Ref", "This row shares the same subtimeline body as another row (template instance).");
        private static GUIStyle? _backTitleStyle;
        private static GUIStyle? _subTlBadgeStyle;
        private static GUIStyle? _subTlTplBadgeStyle;
        private static GUIStyle? _subTlRefBadgeStyle;

        private void StartRecordMouse(TimelineCommand cmd)
        {
            _recordingMouseFor = cmd;
        }

        private void DrawSubTimelineParamStrip(SubTimelineCommand sub)
        {
            SubTimelineParamCommand? pcmd = SubTimelineParamCommand.FindFirst(sub);
            if (pcmd == null) return;
            SubTimelineParamInputs inp = sub.ParamInputs;
            GUILayout.BeginHorizontal();
            string paramLabel = string.IsNullOrWhiteSpace(pcmd.VariableName) ? "In" : pcmd.VariableName.Trim();
            GUILayout.Label(paramLabel, GetSubTimelineParamLabelStyle(), GUILayout.Width(56), GUILayout.ExpandWidth(false));
            int uid = sub.ParamRowInstanceId;
            switch (pcmd.Kind)
            {
                case SubTimelineParamKind.String:
                {
                    GUI.SetNextControlName($"stparam_{uid}_s");
                    string ns = GUILayout.TextField(inp.StringText ?? "", GUILayout.MinWidth(70), GUILayout.ExpandWidth(true));
                    if (ns != inp.StringText) { inp.StringText = ns; SaveTimeline(); }
                    break;
                }
                case SubTimelineParamKind.Int:
                {
                    GUI.SetNextControlName($"stparam_{uid}_i");
                    string ni = GUILayout.TextField(inp.IntText ?? "0", GUILayout.Width(56));
                    if (ni != inp.IntText) { inp.IntText = ni; SaveTimeline(); }
                    break;
                }
                case SubTimelineParamKind.Bool:
                {
                    GUI.SetNextControlName($"stparam_{uid}_b");
                    bool nb = GUILayout.Toggle(inp.BoolValue, "");
                    if (nb != inp.BoolValue) { inp.BoolValue = nb; SaveTimeline(); }
                    break;
                }
                case SubTimelineParamKind.List:
                {
                    GUI.SetNextControlName($"stparam_{uid}_listbtn");
                    if (GUILayout.Button("List…", GUILayout.Width(40), GUILayout.Height(18)))
                        OpenSubTimelineParamListEditor(sub);
                    GUILayout.Label(TimelineListEntry.Preview(inp.ListItems, 36), GUILayout.MinWidth(48), GUILayout.ExpandWidth(true));
                    break;
                }
                case SubTimelineParamKind.Dict:
                {
                    GUI.SetNextControlName($"stparam_{uid}_dictbtn");
                    if (GUILayout.Button("Dict…", GUILayout.Width(40), GUILayout.Height(18)))
                        OpenSubTimelineParamDictEditor(sub);
                    GUILayout.Label(TimelineDictEntry.Preview(inp.DictEntries), GUILayout.MinWidth(48), GUILayout.ExpandWidth(true));
                    break;
                }
            }
            GUILayout.EndHorizontal();
        }

        private void OpenSubTimelineParamListEditor(SubTimelineCommand sub)
        {
            SubTimelineParamInputs inp = sub.ParamInputs;
            OpenListEditorAt(
                new Rect(windowRect.xMin + 24f, windowRect.yMin + 120f, 360f, 320f),
                inp.ListItems,
                items =>
                {
                    TimelineListEntry.Replace(inp.ListItems, items);
                    SaveTimeline();
                });
        }

        private void OpenSubTimelineParamDictEditor(SubTimelineCommand sub)
        {
            SubTimelineParamInputs inp = sub.ParamInputs;
            OpenDictEditorAt(
                new Rect(windowRect.xMin + 24f, windowRect.yMin + 120f, 400f, 320f),
                inp.DictEntries,
                items =>
                {
                    inp.DictEntries.Clear();
                    if (items != null) inp.DictEntries.AddRange(items);
                    SaveTimeline();
                });
        }

        private static bool ListContainsCommand<T>(List<TimelineCommand> list) where T : TimelineCommand
        {
            foreach (var c in list)
                if (c is T) return true;
            return false;
        }

        private const float IfBlockIndentWidth = 16f;

        /// <summary>
        /// Per-row indent depth so the contents between If/Else If/Else and End If are visually nested.
        /// Markers sit at the outer level, the commands inside each branch one level deeper. Clamped at 0
        /// so malformed constructs never produce negative indent.
        /// </summary>
        private static void ComputeIfChainIndents(List<TimelineCommand> cmds, int[] indents)
        {
            int depth = 0;
            int n = cmds.Count;
            for (int i = 0; i < n; i++)
            {
                var c = cmds[i];
                if (c is SubBlockIfCommand)
                {
                    indents[i] = depth;
                    depth++;
                }
                else if (c is SubBlockElseIfCommand || c is SubBlockElseCommand)
                {
                    depth = Mathf.Max(0, depth - 1);
                    indents[i] = depth;
                    depth++;
                }
                else if (c is SubBlockEndIfCommand)
                {
                    depth = Mathf.Max(0, depth - 1);
                    indents[i] = depth;
                }
                else
                {
                    indents[i] = depth;
                }
            }
        }

        private void AddCommand(string typeId)
        {
            try
            {
                // The Param command is subtimeline-only; the block-if markers (sub_if/elseif/else/endif) are now
                // allowed on the main timeline too and may be repeated / nested freely (validated structurally).
                if (typeId == "sub_timeline_param" && _viewStack.Count == 0)
                {
                    SandboxServices.Log.LogWarning($"'{typeId}' can only be added inside a subtimeline.");
                    return;
                }
                if (typeId == "sub_timeline_param" && ListContainsCommand<SubTimelineParamCommand>(_activeCommands))
                {
                    SandboxServices.Log.LogWarning("This subtimeline already has a Param command.");
                    return;
                }
                _activeCommands.Add(TimelineCommandFactory.Create(typeId));
                SaveTimeline();
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Add command failed: {ex.Message}");
            }
        }

        /// <summary>Elapsed seconds to show in the timer (excludes paused time when running). Returns -1 if nothing to display.</summary>
        private float GetDisplayElapsedSeconds()
        {
            if (_isRunning)
            {
                float totalPaused = _totalPausedDuration + (_isPaused ? (Time.realtimeSinceStartup - _pauseStartTime) : 0f);
                return (Time.realtimeSinceStartup - _timelineStartTime) - totalPaused;
            }
            return _lastRunElapsedSeconds;
        }

        // ── SubTimeline view navigation ──────────────────────────────────────

        private void FlushPendingSubTimelineNavigation()
        {
            if (_pendingCloseSubTimeline)
            {
                _pendingCloseSubTimeline = false;
                CloseSubTimelineView();
            }
            if (_pendingOpenSubTimeline != null)
            {
                var sub = _pendingOpenSubTimeline;
                _pendingOpenSubTimeline = null;
                OpenSubTimelineView(sub);
            }
        }

        private void OpenSubTimelineView(SubTimelineCommand sub)
        {
            _viewStack.Push((_activeCommands, _activeTitle, _currentSubTimelineOwner));
            _activeCommands = sub.SubCommands;
            _activeTitle = sub.Title;
            _currentSubTimelineOwner = sub;
            _scrollPosition = Vector2.zero;
            _frameValidationErrors = null; // force rebuild for new view
            WebScheduleTimelineBroadcast();
        }

        private void CloseSubTimelineView()
        {
            if (_viewStack.Count == 0) return;
            var (parentCmds, parentTitle, parentOwner) = _viewStack.Pop();
            _activeCommands = parentCmds;
            _activeTitle = parentTitle;
            _currentSubTimelineOwner = parentOwner;
            _scrollPosition = Vector2.zero;
            _frameValidationErrors = null;
            WebScheduleTimelineBroadcast();
        }

        /// <summary>
        /// Builds the breadcrumb path shown in the back row, e.g. "Sub1 › Sub2 › Sub3".
        /// Parent titles come from the view stack (bottom = closest to root, top = direct parent).
        /// </summary>
        private string BuildActivePathLabel()
        {
            var parts = new System.Collections.Generic.List<string>();
            // Stack enumerates top→bottom; reverse to get root→current order
            var stackItems = _viewStack.ToArray();
            for (int i = stackItems.Length - 1; i >= 0; i--)
            {
                string t = stackItems[i].title;
                if (!string.IsNullOrEmpty(t))
                    parts.Add(t);
            }
            if (!string.IsNullOrEmpty(_activeTitle))
                parts.Add(_activeTitle);
            return string.Join(" \u203a ", parts); // › separator
        }

        private static void CollectSubTimelineCommandsRecursive(List<TimelineCommand> list, List<SubTimelineCommand> acc)
        {
            foreach (var c in list)
            {
                if (c is SubTimelineCommand st)
                {
                    acc.Add(st);
                    CollectSubTimelineCommandsRecursive(st.SubCommands, acc);
                }
            }
        }

        private void DrawSubTimelineSharingBadges(SubTimelineCommand st)
        {
            if (!_subTlFirstByDefId.TryGetValue(st.Id, out SubTimelineCommand? first))
                return;
            int n = _subTlCountByDefId.TryGetValue(st.Id, out int c) ? c : 0;
            bool isFirst = ReferenceEquals(first, st);
            bool showTpl = isFirst && _subTimelineTemplateFlags.TryGetValue(st.Id, out bool isTpl) && isTpl;
            bool showRef = n > 1 && !isFirst;
            if (!showTpl && !showRef) return;

            if (_subTlBadgeStyle == null)
            {
                _subTlBadgeStyle = new GUIStyle(GuiSkinHelper.SafeLabelStyle())
                {
                    fontSize = 10,
                    fontStyle = FontStyle.Bold,
                    alignment = TextAnchor.MiddleCenter
                };
            }
            if (showTpl)
            {
                if (_subTlTplBadgeStyle == null)
                {
                    _subTlTplBadgeStyle = new GUIStyle(_subTlBadgeStyle)
                    {
                        normal = { textColor = new Color(0.55f, 0.9f, 0.6f) }
                    };
                }
                GUILayout.Label(TplBadgeContent, _subTlTplBadgeStyle, GUILayout.Width(30));
            }
            if (showRef)
            {
                if (_subTlRefBadgeStyle == null)
                {
                    _subTlRefBadgeStyle = new GUIStyle(_subTlBadgeStyle)
                    {
                        normal = { textColor = new Color(0.55f, 0.78f, 0.95f) }
                    };
                }
                GUILayout.Label(RefBadgeContent, _subTlRefBadgeStyle, GUILayout.Width(30));
            }
        }

        private void TryResolveSubTimelineTemplateByTitle(SubTimelineCommand sub)
        {
            string title = sub.Title?.Trim() ?? "";
            if (string.IsNullOrEmpty(title)) return;
            SubTimelineCommand? match = null;
            foreach (var st in EnumerateAllSubTimelineCommands())
            {
                if (ReferenceEquals(st, sub)) continue;
                if (!_subTimelineTemplateFlags.TryGetValue(st.Id, out bool isT) || !isT) continue;
                if (!string.Equals(st.Title?.Trim(), title, StringComparison.OrdinalIgnoreCase)) continue;
                match = st;
                break;
            }
            if (match == null || match.Id == sub.Id) return;
            sub.RebindToSharedDefinition(match.Id, match.SubCommands);
            SaveTimeline();
        }

        private IEnumerable<SubTimelineCommand> EnumerateAllSubTimelineCommands()
        {
            var acc = new List<SubTimelineCommand>();
            CollectSubTimelineCommandsRecursive(_commands, acc);
            return acc;
        }

        /// <summary>
        /// Repairs the invalid state where multiple subtimeline rows share the same definition id
        /// without that definition being a template. Body sharing is keyed purely on id, so any two
        /// rows that end up with the same id (resolved template references, merged/imported timelines
        /// derived from a common ancestor) get silently fused and edited together. This walks the tree
        /// top-down: the first row keeps the id, every further row that shares a non-template id is split
        /// off into an independent definition (fresh id + deep-copied body, recursively re-id'ing nested
        /// subtimelines). Genuine template definitions keep their intended sharing.
        /// </summary>
        private void NormalizeSubTimelineBodySharing()
        {
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var st in EnumerateAllSubTimelineCommands())
                usedIds.Add(st.Id);
            var ownerById = new Dictionary<string, List<TimelineCommand>>(StringComparer.Ordinal);
            NormalizeSubTimelineList(_commands, ownerById, usedIds);
        }

        private void NormalizeSubTimelineList(
            List<TimelineCommand> list,
            Dictionary<string, List<TimelineCommand>> ownerById,
            HashSet<string> usedIds)
        {
            foreach (var cmd in list)
            {
                if (!(cmd is SubTimelineCommand st)) continue;
                bool isTemplate = _subTimelineTemplateFlags.TryGetValue(st.Id, out bool t) && t;
                if (ownerById.TryGetValue(st.Id, out var owner))
                {
                    // This id is already owned by an earlier row.
                    if (isTemplate && ReferenceEquals(owner, st.SubCommands))
                    {
                        // Legit shared template reference; owner body already normalized — do not recurse again.
                        continue;
                    }
                    // Accidental fusion: split this row into an independent definition.
                    string newId = NewUniqueSubTimelineId(usedIds);
                    var clone = CloneSubTimelineBodyDeep(st.SubCommands, usedIds);
                    st.RebindToSharedDefinition(newId, clone);
                    ownerById[newId] = clone;
                    NormalizeSubTimelineList(clone, ownerById, usedIds);
                }
                else
                {
                    ownerById[st.Id] = st.SubCommands;
                    usedIds.Add(st.Id);
                    NormalizeSubTimelineList(st.SubCommands, ownerById, usedIds);
                }
            }
        }

        /// <summary>Deep-copies a subtimeline body into a fully independent list, assigning fresh unique ids to nested subtimelines.</summary>
        private static List<TimelineCommand> CloneSubTimelineBodyDeep(List<TimelineCommand> body, HashSet<string> usedIds)
        {
            var result = new List<TimelineCommand>(body.Count);
            foreach (var src in body)
            {
                if (src == null) continue;
                TimelineCommand c;
                try
                {
                    c = TimelineCommandFactory.Create(src.TypeId);
                    c.DeserializePayload(src.SerializePayload());
                    c.Enabled = src.Enabled;
                }
                catch (Exception ex)
                {
                    SandboxServices.Log.LogWarning($"SubTimeline split: clone command {src.TypeId} failed: {ex.Message}");
                    continue;
                }
                if (src is SubTimelineCommand srcSub && c is SubTimelineCommand dstSub)
                {
                    string newId = NewUniqueSubTimelineId(usedIds);
                    dstSub.RebindToSharedDefinition(newId, CloneSubTimelineBodyDeep(srcSub.SubCommands, usedIds));
                }
                result.Add(c);
            }
            return result;
        }

        private static string NewUniqueSubTimelineId(HashSet<string> usedIds)
        {
            string id;
            do { id = Guid.NewGuid().ToString("N"); } while (!usedIds.Add(id));
            return id;
        }

        /// <summary>
        /// Produces an independent deep clone of a single command. For a <see cref="SubTimelineCommand"/>
        /// the nested body is cloned too and every subtimeline (the row itself and any nested ones) gets a
        /// fresh unique id, so the duplicate is a standalone definition rather than a shared reference.
        /// Returns <c>null</c> if cloning failed.
        /// </summary>
        private TimelineCommand? CloneCommandDeep(TimelineCommand src)
        {
            var usedIds = new HashSet<string>(StringComparer.Ordinal);
            foreach (var st in EnumerateAllSubTimelineCommands())
                usedIds.Add(st.Id);
            var cloned = CloneSubTimelineBodyDeep(new List<TimelineCommand> { src }, usedIds);
            return cloned.Count > 0 ? cloned[0] : null;
        }

        private List<SavedSubTimelineDefinition> BuildSubTimelineDefinitionsForSave()
        {
            var acc = new List<SubTimelineCommand>();
            CollectSubTimelineCommandsRecursive(_commands, acc);
            var seen = new HashSet<string>(StringComparer.Ordinal);
            var defs = new List<SavedSubTimelineDefinition>();
            foreach (var st in acc)
            {
                if (!seen.Add(st.Id)) continue;
                var entries = new SavedTimelineEntry[st.SubCommands.Count];
                for (int i = 0; i < st.SubCommands.Count; i++)
                {
                    var c = st.SubCommands[i];
                    entries[i] = new SavedTimelineEntry { typeId = c.TypeId, payload = c.SerializePayload(), enabled = c.Enabled };
                }
                defs.Add(new SavedSubTimelineDefinition
                {
                    id = st.Id,
                    title = st.Title ?? "",
                    template = _subTimelineTemplateFlags.TryGetValue(st.Id, out bool t) && t,
                    entries = entries
                });
            }
            return defs;
        }

        private void PruneSubTimelineTemplateFlags(HashSet<string> liveDefinitionIds)
        {
            var keys = new List<string>(_subTimelineTemplateFlags.Keys);
            foreach (string k in keys)
            {
                if (!liveDefinitionIds.Contains(k))
                    _subTimelineTemplateFlags.Remove(k);
            }
        }

        private static void FillSubTimelineDefinitionList(Dictionary<string, List<TimelineCommand>> bodies, string id, SavedTimelineEntry[] rawEntries)
        {
            if (!bodies.TryGetValue(id, out var list)) return;
            list.Clear();
            foreach (var e in rawEntries)
            {
                if (string.IsNullOrEmpty(e.typeId)) continue;
                try
                {
                    string typeId = e.typeId;
                    string payload = e.payload ?? "";
                    if (!TryPrepareCommandForLoad(ref typeId, ref payload))
                    {
                        s_droppedRemovedCommandsOnLoad++;
                        continue;
                    }
                    var cmd = TimelineCommandFactory.Create(typeId);
                    cmd.DeserializePayload(payload);
                    cmd.Enabled = e.enabled;
                    if (cmd is SubTimelineCommand st && bodies.TryGetValue(st.Id, out var childList))
                        st.SubCommands = childList;
                    list.Add(cmd);
                }
                catch (Exception ex)
                {
                    SandboxServices.Log.LogWarning($"SubTimeline definition {id}: load command {e.typeId} failed: {ex.Message}");
                }
            }
        }

        private void LoadCommandListFromEntries(List<SavedTimelineEntry> entries, Dictionary<string, List<TimelineCommand>>? bodies, List<TimelineCommand> target)
        {
            foreach (var e in entries)
            {
                if (string.IsNullOrEmpty(e.typeId)) continue;
                try
                {
                    string typeId = e.typeId;
                    string payload = e.payload ?? "";
                    if (!TryPrepareCommandForLoad(ref typeId, ref payload))
                    {
                        s_droppedRemovedCommandsOnLoad++;
                        continue;
                    }
                    var cmd = TimelineCommandFactory.Create(typeId);
                    cmd.DeserializePayload(payload);
                    cmd.Enabled = e.enabled;
                    if (cmd is SubTimelineCommand st && bodies != null && bodies.TryGetValue(st.Id, out var subList))
                        st.SubCommands = subList;
                    target.Add(cmd);
                }
                catch (Exception ex)
                {
                    SandboxServices.Log.LogWarning($"Load command {e.typeId} failed: {ex.Message}");
                }
            }
        }

        /// <summary>
        /// Returns the currently-executing index within _activeCommands by scanning _runningStack,
        /// or -1 if execution is not on the currently-viewed list.
        /// </summary>
        private int GetRunningIndexInActiveView()
        {
            foreach (var frame in _runningStack)
            {
                if (frame.Cmds == _activeCommands)
                    return frame.Idx;
            }
            return -1;
        }

        /// <summary>
        /// True if the innermost running command list is this sub's body or any nested subtimeline under it.
        /// Used to show Confirm/Resolve/Retry on ancestor Sub rows while execution waits inside.
        /// </summary>
        private bool RunningLeafIsInsideSubTimeline(SubTimelineCommand sub)
        {
            if (_runningStack.Count == 0 || sub == null) return false;
            var leaf = _runningStack[_runningStack.Count - 1];
            return IsCommandListUnderSubTimeline(leaf.Cmds, sub);
        }

        private static bool IsCommandListUnderSubTimeline(List<TimelineCommand>? list, SubTimelineCommand sub)
        {
            if (list == null || sub.SubCommands == null) return false;
            if (ReferenceEquals(list, sub.SubCommands)) return true;
            foreach (var c in sub.SubCommands)
            {
                if (c is SubTimelineCommand nested && IsCommandListUnderSubTimeline(list, nested))
                    return true;
            }
            return false;
        }

        private void StartTimeline(int startFrom = 0)
        {
            if (_commands.Count == 0) return;
            // Do not allow starting when any enabled command is invalid.
            if (HasAnyInvalidCommands())
            {
                SandboxServices.Log.LogWarning("Cannot start timeline: at least one command is marked as invalid.");
                return;
            }
            _startFromIndex = Mathf.Clamp(startFrom, 0, _commands.Count - 1);
            _isRunning = true;
            _timelineStartTime = Time.realtimeSinceStartup;
            _totalPausedDuration = 0f;
            _pauseStartTime = 0f;
            _lastRunElapsedSeconds = -1f;
            _stopRequested = false;
            _isPaused = false;
            StartCoroutine(RunTimeline());
            // Workaround: click at (0,0) so the host program reliably loses focus from this window
            WindowsInput.SimulateMouseClickAt(0, 0, 0);
        }

        private IEnumerator RunTimeline()
        {
            _runContext = new TimelineContext
            {
                ApiClient = _apiClient,
                Runner = this,
                IsStopRequested = () => _stopRequested
            };
            var ctx = _runContext;
            ctx.OpenDisplay = OpenDisplayWindow;
            ctx.CloseDisplay = CloseDisplayWindow;
            ctx.Variables.CopyFrom(_persistentVariables);
            ctx.Variables.CopyFrom(_designTimeVariables);

            // Pre-register all checkpoints so forward jumps (to a checkpoint later in the list)
            // work even before execution reaches them. Dynamic re-registration during execution
            // handles checkpoints whose names depend on runtime variables.
            PreScanCheckpoints(_commands, ctx);
            // Also populate ctx.Variables with checkpoint names so HasInvalidConfiguration
            // checks on Jump/Loop/If during execution don't false-positive as invalid.
            CollectCheckpointNames(_commands, ctx.Variables);

            _runningStack.Clear();
            yield return StartCoroutine(RunCommandList(_commands, ctx, _startFromIndex));
            _runningStack.Clear();

            // Store last run duration so it stays visible after stop
            float totalPaused = _totalPausedDuration + (_isPaused ? (Time.realtimeSinceStartup - _pauseStartTime) : 0f);
            _lastRunElapsedSeconds = (Time.realtimeSinceStartup - _timelineStartTime) - totalPaused;
            _isRunning = false;
            _stopRequested = false;
            _isPaused = false;
            // Close all Display windows when the timeline ends.
            CloseAllDisplayWindows();
            if (_runContext != null)
            {
                _runContext.PendingConfirmCallback = null;
                _runContext.PendingScreenshotAdvanceCallback = null;
                _runContext.PendingResolveCallback = null;
                _runContext.PendingRetryCallback = null;
                _runContext.SubTimelineParamRuntime = null;
                _runContext.OpenDisplay = null;
                _runContext.CloseDisplay = null;
                _runContext = null;
            }
            // If execution was inside a subtimeline view, close it so root is shown again
            while (_viewStack.Count > 0) CloseSubTimelineView();
        }

        /// <summary>
        /// Executes a flat list of commands sequentially. Called recursively for subtimelines.
        /// Checkpoints are registered at every nesting level. Cross-level jumps bubble up through
        /// ancestor coroutines, and can also dive into a direct-child subtimeline via PendingSubEntry.
        /// </summary>
        private IEnumerator RunCommandList(List<TimelineCommand> cmds, TimelineContext ctx, int startIndex)
        {
            var frame = new RunFrame { Cmds = cmds, Idx = startIndex };
            _runningStack.Add(frame);
            ctx.CommandListScope.Add(cmds);

            int index = startIndex;
            while (index >= 0 && index < cmds.Count && !_stopRequested)
            {
                TimelineCommand cmd = cmds[index];
                if (!cmd.Enabled)
                {
                    index++;
                    frame.Idx = index;
                    continue;
                }

                // If the current command is (now) invalid, pause and wait until fixed.
                if (cmd.HasInvalidConfiguration(ctx.Variables))
                {
                    if (!_isPaused)
                    {
                        _pauseStartTime = Time.realtimeSinceStartup;
                        _isPaused = true;
                        SandboxServices.Log.LogWarning($"Timeline paused: command at index {index + 1} is marked invalid.");
                    }
                    while (!_stopRequested && cmd.HasInvalidConfiguration(ctx.Variables))
                        yield return null;
                    if (_stopRequested) break;
                }

                frame.Idx = index;
                ctx.JumpTarget = null; // Clear stale target before executing this command

                bool isIfChainCmd = cmd is SubBlockIfCommand || cmd is SubBlockElseIfCommand
                    || cmd is SubBlockElseCommand || cmd is SubBlockEndIfCommand;

                if (cmd is SubTimelineCommand sub)
                {
                    // If a cross-level jump is targeting this subtimeline, start from that index
                    int subStart = ctx.PendingSubEntry ?? 0;
                    ctx.PendingSubEntry = null;
                    ctx.SubTimelineParamRuntime = SubTimelineParamRuntime.FromCommand(
                        SubTimelineParamCommand.FindFirstEnabled(sub), sub.ParamInputs);
                    if (_autoscrollDuringRun) OpenSubTimelineView(sub);
                    yield return StartCoroutine(RunCommandList(sub.SubCommands, ctx, subStart));
                    ctx.SubTimelineParamRuntime = null;
                    if (_autoscrollDuringRun) CloseSubTimelineView();
                }
                else if (isIfChainCmd)
                {
                    // Only evaluate a block-if condition when this marker is an active branch candidate:
                    // the If always, an Else If only while its chain is still searching for a matching branch. As a
                    // fall-through terminator (after a taken block) it must NOT evaluate (and never block on Resolve).
                    bool chainSearching = frame.IfSearchStack.Count > 0 && frame.IfSearchStack[frame.IfSearchStack.Count - 1];
                    bool needEval = cmd is SubBlockIfCommand || (cmd is SubBlockElseIfCommand && chainSearching);
                    if (needEval)
                    {
                        bool done = false;
                        cmd.Execute(ctx, () => done = true);
                        while (!done && !_stopRequested)
                            yield return null;
                        if (_stopRequested) break;
                    }
                }
                else
                {
                    bool done = false;
                    cmd.Execute(ctx, () => done = true);
                    while (!done && !_stopRequested)
                        yield return null;
                    if (_stopRequested) break;
                }

                // Register checkpoint from any nesting level so cross-level jumps can reach it
                if (cmd is CheckpointCommand cp)
                {
                    string name = cp.GetCheckpointName(ctx);
                    ctx.RegisterCheckpoint(name, cmds, index);
                }

                // Debug mode: auto-pause after each executed command so the user can step through the run.
                // Read live each iteration, so the toggle takes effect immediately when turned on/off.
                if (_debugMode && !_stopRequested && !_isPaused)
                {
                    _pauseStartTime = Time.realtimeSinceStartup;
                    _isPaused = true;
                }

                while (_isPaused && !_stopRequested)
                    yield return null;
                if (_stopRequested) break;

                if (ctx.ReturnRequested)
                {
                    ctx.ReturnRequested = false;
                    break; // Exit this command list; parent continues after the SubTimelineCommand, or RunTimeline ends the run
                }

                // Subtimeline block-if routing (If / Else If / Else / End If). When a condition was evaluated
                // above, its result is in ctx.IfChainConditionResult; here we navigate the block accordingly.
                if (isIfChainCmd)
                {
                    int nav = ResolveIfChainNavigation(cmds, index, cmd, frame, ctx);
                    if (nav == IfChainExit)
                        break; // No End If: a completed/false branch exits the subtimeline (parent continues)
                    index = nav;
                    frame.Idx = index;
                    continue;
                }

                if (ctx.JumpTarget.HasValue)
                {
                    var target = ctx.JumpTarget.Value;
                    if (target.List == cmds)
                    {
                        // Same-level jump: a checkpoint jump is a goto that breaks structured block nesting,
                        // so drop any open if-chain state to avoid leaking stack entries across loop iterations.
                        frame.IfSearchStack.Clear();
                        index = target.Idx;
                        ctx.JumpTarget = null;
                        frame.Idx = index;
                        continue;
                    }

                    // Different level: check if the target lives inside a direct-child subtimeline
                    bool resolved = false;
                    for (int j = 0; j < cmds.Count; j++)
                    {
                        if (cmds[j] is SubTimelineCommand subCmd && subCmd.SubCommands == target.List)
                        {
                            ctx.PendingSubEntry = target.Idx;
                            ctx.JumpTarget = null;
                            index = j;
                            frame.Idx = index;
                            resolved = true;
                            break;
                        }
                    }

                    if (!resolved)
                        break; // Target not in this level — bubble up to parent coroutine
                }
                else
                {
                    index++;
                    frame.Idx = index;
                }
            }

            ctx.CommandListScope.RemoveAt(ctx.CommandListScope.Count - 1);
            _runningStack.Remove(frame);
        }

        /// <summary>Sentinel returned by <see cref="ResolveIfChainNavigation"/> meaning "exit the current command list".</summary>
        private const int IfChainExit = int.MinValue;

        /// <summary>
        /// Computes the next index for a block-if marker, supporting nested and repeated blocks. The per-frame
        /// <c>IfSearchStack</c> tracks one entry per open If..End If on the execution path (innermost last):
        /// an If pushes, an End If pops, and the top entry's flag says whether that chain is still searching
        /// for a branch (so a marker reached by fall-through after a taken branch terminates instead of being
        /// evaluated). All scans are depth-aware so inner blocks are skipped as opaque units.
        /// Returns <see cref="IfChainExit"/> only on a malformed (unbalanced) construct, which validation prevents.
        /// </summary>
        private int ResolveIfChainNavigation(List<TimelineCommand> cmds, int index, TimelineCommand cmd, RunFrame frame, TimelineContext ctx)
        {
            var stack = frame.IfSearchStack;
            if (cmd is SubBlockIfCommand)
            {
                bool matched = ctx.IfChainConditionResult;
                stack.Add(!matched); // searching = no branch taken yet
                if (matched)
                    return index + 1; // condition true → run the block below
                return NextSameDepthMarker(cmds, index); // route to the next branch at this depth
            }
            if (cmd is SubBlockElseIfCommand)
            {
                bool searching = stack.Count > 0 && stack[stack.Count - 1];
                if (searching)
                {
                    if (ctx.IfChainConditionResult)
                    {
                        stack[stack.Count - 1] = false;
                        return index + 1; // this branch matched → run its block
                    }
                    return NextSameDepthMarker(cmds, index); // keep searching
                }
                return MatchingEndIf(cmds, index); // fall-through after a taken block → skip to End If
            }
            if (cmd is SubBlockElseCommand)
            {
                bool searching = stack.Count > 0 && stack[stack.Count - 1];
                if (searching)
                {
                    stack[stack.Count - 1] = false;
                    return index + 1; // no earlier branch matched → run else block
                }
                return MatchingEndIf(cmds, index); // fall-through after a taken block → skip to End If
            }
            if (cmd is SubBlockEndIfCommand)
            {
                if (stack.Count > 0) stack.RemoveAt(stack.Count - 1);
                return index + 1;
            }
            return index + 1;
        }

        /// <summary>
        /// From an If/Else If marker at <paramref name="fromIndex"/>, the index of the next branch marker
        /// (Else If / Else / End If) at the SAME nesting depth, skipping fully-nested If..End If blocks.
        /// Returns <see cref="IfChainExit"/> when the list is unbalanced.
        /// </summary>
        private static int NextSameDepthMarker(List<TimelineCommand> cmds, int fromIndex)
        {
            int depth = 0;
            for (int j = fromIndex + 1; j < cmds.Count; j++)
            {
                var c = cmds[j];
                if (c == null || !c.Enabled) continue;
                if (c is SubBlockIfCommand) { depth++; continue; }
                if (c is SubBlockEndIfCommand)
                {
                    if (depth == 0) return j; // our matching End If
                    depth--;
                    continue;
                }
                if (depth == 0 && (c is SubBlockElseIfCommand || c is SubBlockElseCommand))
                    return j;
            }
            return IfChainExit;
        }

        /// <summary>
        /// From a branch marker at <paramref name="fromIndex"/>, the index of the matching End If at the same
        /// nesting depth (skipping nested blocks). Returns <see cref="IfChainExit"/> when the list is unbalanced.
        /// </summary>
        private static int MatchingEndIf(List<TimelineCommand> cmds, int fromIndex)
        {
            int depth = 0;
            for (int j = fromIndex + 1; j < cmds.Count; j++)
            {
                var c = cmds[j];
                if (c == null || !c.Enabled) continue;
                if (c is SubBlockIfCommand) { depth++; continue; }
                if (c is SubBlockEndIfCommand)
                {
                    if (depth == 0) return j;
                    depth--;
                }
            }
            return IfChainExit;
        }

        /// <summary>
        /// Recursively registers all checkpoints (including inside subtimelines) into
        /// ctx.CheckpointRegistry before execution starts, enabling forward jumps.
        /// Uses the variable state at call time for name interpolation.
        /// </summary>
        private static void PreScanCheckpoints(List<TimelineCommand> cmds, TimelineContext ctx)
        {
            for (int i = 0; i < cmds.Count; i++)
            {
                if (cmds[i] == null || !cmds[i].Enabled) continue;
                if (cmds[i] is CheckpointCommand cp)
                {
                    string name = cp.GetCheckpointName(ctx);
                    ctx.RegisterCheckpoint(name, cmds, i);
                }
                else if (cmds[i] is SubTimelineCommand sub)
                    PreScanCheckpoints(sub.SubCommands, ctx);
            }
        }

        /// <summary>
        /// Recursively collects all enabled checkpoint names into vs.CheckpointNames for
        /// design-time validation (allows jump/loop/if to flag unknown checkpoint targets).
        /// </summary>
        private static void CollectCheckpointNames(List<TimelineCommand> cmds, TimelineVariableStore vs)
        {
            foreach (var cmd in cmds)
            {
                if (cmd == null || !cmd.Enabled) continue;
                if (cmd is CheckpointCommand cp)
                {
                    string name = vs.Interpolate(cp.Name ?? "").Trim();
                    if (!string.IsNullOrEmpty(name))
                        vs.RegisterCheckpoint(name);
                }
                else if (cmd is SubTimelineCommand sub)
                    CollectCheckpointNames(sub.SubCommands, vs);
            }
        }

        // ── Persistent variable window ────────────────────────────────────────

        private void DrawPersistentVarsWindowContent(int id)
        {
            GUILayout.BeginVertical(GUILayout.ExpandWidth(true));
            GUILayout.Label("Saved to disk — visible to all timelines as read-only seeds.", GUILayout.ExpandWidth(false));

            var snapshot = _persistentVariables.GetSnapshotForDisplay();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(72));
            GUILayout.Label("Type", GUILayout.Width(36));
            GUILayout.Label("Value", GUILayout.ExpandWidth(true));
            GUILayout.Space(4);
            GUILayout.Label("", GUILayout.Width(24));
            GUILayout.EndHorizontal();
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            _persistentVarsScrollPosition = GUILayout.BeginScrollView(_persistentVarsScrollPosition, GUILayout.ExpandWidth(true));
            foreach (var (name, type, value) in snapshot)
            {
                string n = name ?? "";
                if (string.IsNullOrEmpty(n)) continue;
                bool hasEditBtn = type == "list" || type == "dict";
                float valueWidth = VarRowValueWidth(_persistentVarsWindowRect.width, hasEditBtn);
                GUILayout.BeginHorizontal();
                GUILayout.Label(n, GUILayout.Width(72));
                GUILayout.Label(type ?? "", GUILayout.Width(36));
                if (type == "string")
                {
                    string current = _persistentVariables.GetString(n);
                    string newVal = GUILayout.TextField(current ?? "", GUILayout.Width(valueWidth));
                    if (newVal != current) { _persistentVariables.SetString(n, newVal); MarkPersistentVarsDirty(); }
                }
                else if (type == "int")
                {
                    int current = _persistentVariables.GetInt(n);
                    string s = GUILayout.TextField(current.ToString(), GUILayout.Width(valueWidth));
                    if (int.TryParse(s, out int nVal) && nVal != current) { _persistentVariables.SetInt(n, nVal); MarkPersistentVarsDirty(); }
                }
                else if (type == "bool")
                {
                    bool current = _persistentVariables.GetBool(n);
                    bool next = GUILayout.Toggle(current, current ? "True" : "False", GUILayout.Width(valueWidth));
                    if (next != current) { _persistentVariables.SetBoolExclusive(n, next); MarkPersistentVarsDirty(); }
                }
                else if (type == "list")
                {
                    string displayValue = value.Length > 60 ? value.Substring(0, 57) + "..." : value;
                    GUILayout.Label(displayValue ?? "", GUILayout.Width(valueWidth));
                    if (GUILayout.Button("Edit", GUILayout.Width(36)))
                    {
                        string captureName = n;
                        OpenListEditorAt(
                            new Rect(_persistentVarsWindowRect.xMax + 8f, _persistentVarsWindowRect.yMin, 360f, 320f),
                            _persistentVariables.GetListEntries(captureName),
                            items =>
                            {
                                _persistentVariables.SetListEntries(captureName, items);
                                MarkPersistentVarsDirty();
                            });
                    }
                }
                else if (type == "dict")
                {
                    string displayValue = value.Length > 60 ? value.Substring(0, 57) + "..." : value;
                    GUILayout.Label(displayValue ?? "", GUILayout.Width(valueWidth));
                    if (GUILayout.Button("Edit", GUILayout.Width(36)))
                    {
                        string captureName = n;
                        OpenDictEditorAt(
                            new Rect(_persistentVarsWindowRect.xMax + 8f, _persistentVarsWindowRect.yMin, 400f, 320f),
                            _persistentVariables.GetDictEntries(captureName),
                            items =>
                            {
                                _persistentVariables.SetDictEntries(captureName, items);
                                MarkPersistentVarsDirty();
                            });
                    }
                }
                if (GUILayout.Button("X", GUILayout.Width(24))) { _persistentVariables.Remove(n); MarkPersistentVarsDirty(); }
                GUILayout.EndHorizontal();
            }
            GUILayout.EndScrollView();
            GUILayout.EndVertical();

            GUILayout.Space(6);
            GUILayout.Label("Add global variable:", GUILayout.ExpandWidth(false));
            GUILayout.BeginHorizontal();
            _newPVarType = GUILayout.Toolbar(_newPVarType, new[] { "String", "Int", "Bool", "List", "Dict" }, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
            GUILayout.BeginHorizontal();
            GUILayout.Label("Name", GUILayout.Width(36));
            _newPVarName = GUILayout.TextField(_newPVarName ?? "", GUILayout.Width(100));
            if (_newPVarType == 0)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newPVarValue = GUILayout.TextField(_newPVarValue ?? "", GUILayout.ExpandWidth(true));
            }
            else if (_newPVarType == 1)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newPVarValue = GUILayout.TextField(_newPVarValue ?? "", GUILayout.ExpandWidth(true));
            }
            else if (_newPVarType == 2)
            {
                GUILayout.Label("Value", GUILayout.Width(32));
                _newPVarBool = GUILayout.Toggle(_newPVarBool, _newPVarBool ? "True" : "False", GUILayout.ExpandWidth(true));
            }
            else if (_newPVarType == 3)
            {
                if (GUILayout.Button("Edit list...", GUILayout.Width(72)))
                {
                    OpenListEditorAt(
                        new Rect(_persistentVarsWindowRect.xMax + 8f, _persistentVarsWindowRect.yMin, 360f, 320f),
                        _newPVarList,
                        items => TimelineListEntry.Replace(_newPVarList, items));
                }
                GUILayout.Label(TimelineListEntry.Preview(_newPVarList, 40), GUILayout.MinWidth(50));
            }
            else
            {
                if (GUILayout.Button("Edit dict...", GUILayout.Width(72)))
                {
                    OpenDictEditorAt(
                        new Rect(_persistentVarsWindowRect.xMax + 8f, _persistentVarsWindowRect.yMin, 400f, 320f),
                        _newPVarDict,
                        items =>
                        {
                            _newPVarDict.Clear();
                            if (items != null) _newPVarDict.AddRange(items);
                        });
                }
                GUILayout.Label(TimelineDictEntry.Preview(_newPVarDict), GUILayout.MinWidth(50));
            }
            if (GUILayout.Button("Add", GUILayout.Width(40)))
            {
                string pname = (_newPVarName ?? "").Trim();
                if (pname.Length > 0)
                {
                    if (_newPVarType == 0)        _persistentVariables.SetString(pname, _newPVarValue ?? "");
                    else if (_newPVarType == 1)   _persistentVariables.SetInt(pname, int.TryParse(_newPVarValue, out int nv) ? nv : 0);
                    else if (_newPVarType == 2)   _persistentVariables.SetBoolExclusive(pname, _newPVarBool);
                    else if (_newPVarType == 3)   _persistentVariables.SetListEntries(pname, _newPVarList);
                    else                          _persistentVariables.SetDictEntries(pname, _newPVarDict);
                    MarkPersistentVarsDirty();
                    _newPVarName = "";
                    _newPVarValue = "";
                    _newPVarList.Clear();
                    _newPVarDict.Clear();
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.Space(10);
            GUILayout.EndVertical();
            DrawWindowResizeGrip(_persistentVarsWindowRect, ref _persistentVarsWinResizeDelta, ref _persistentVarsWinResizing);
            GUI.DragWindow(new Rect(0, 0, _persistentVarsWindowRect.width, 20));
            IMGUIUtils.EatInputInRect(_persistentVarsWindowRect);
        }

        private void SavePersistentVars()
        {
            try
            {
                string dir = Path.GetDirectoryName(_persistVarsPath) ?? "";
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var variables = BuildVariablesList(_persistentVariables);
                string json = BuildTimelineJson(Array.Empty<SavedTimelineEntry>(), variables);
                File.WriteAllText(_persistVarsPath, json);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Save persistent vars failed: {ex.Message}");
            }
        }

        private void LoadPersistentVars()
        {
            try
            {
                if (!File.Exists(_persistVarsPath)) return;
                string json = File.ReadAllText(_persistVarsPath);
                _persistentVariables.Clear();
                ApplySavedVariables(json, replace: true, target: _persistentVariables);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Load persistent vars failed: {ex.Message}");
            }
        }

        private const char PinnedDisplaySeparator = (char)1;

        private void SavePinnedDisplayRects()
        {
            try
            {
                string dir = Path.GetDirectoryName(_pinnedDisplayPath) ?? "";
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var sb = new StringBuilder();
                foreach (var kv in _pinnedDisplayRects)
                {
                    string name = kv.Key ?? "";
                    if (name.Length == 0 || name.IndexOf(PinnedDisplaySeparator) >= 0 || name.IndexOf('\n') >= 0 || name.IndexOf('\r') >= 0)
                        continue; // names with separators/newlines can't round-trip in this line format
                    Rect r = kv.Value;
                    sb.Append(name).Append(PinnedDisplaySeparator)
                      .Append(r.x.ToString(CultureInfo.InvariantCulture)).Append(PinnedDisplaySeparator)
                      .Append(r.y.ToString(CultureInfo.InvariantCulture)).Append(PinnedDisplaySeparator)
                      .Append(r.width.ToString(CultureInfo.InvariantCulture)).Append(PinnedDisplaySeparator)
                      .Append(r.height.ToString(CultureInfo.InvariantCulture)).Append('\n');
                }
                File.WriteAllText(_pinnedDisplayPath, sb.ToString());
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Save display pins failed: {ex.Message}");
            }
        }

        private void LoadPinnedDisplayRects()
        {
            try
            {
                _pinnedDisplayRects.Clear();
                if (!File.Exists(_pinnedDisplayPath)) return;
                foreach (string rawLine in File.ReadAllLines(_pinnedDisplayPath))
                {
                    string line = rawLine ?? "";
                    if (line.Length == 0) continue;
                    string[] p = line.Split(PinnedDisplaySeparator);
                    if (p.Length < 5) continue;
                    string name = p[0] ?? "";
                    if (string.IsNullOrEmpty(name)) continue;
                    if (float.TryParse(p[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float x)
                        && float.TryParse(p[2], NumberStyles.Float, CultureInfo.InvariantCulture, out float y)
                        && float.TryParse(p[3], NumberStyles.Float, CultureInfo.InvariantCulture, out float w)
                        && float.TryParse(p[4], NumberStyles.Float, CultureInfo.InvariantCulture, out float h))
                    {
                        _pinnedDisplayRects[name] = new Rect(x, y, Mathf.Max(DisplayWindowMinWidth, w), Mathf.Max(DisplayWindowMinHeight, h));
                    }
                }
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Load display pins failed: {ex.Message}");
            }
        }

        // ── Timeline save / load ─────────────────────────────────────────────

        private void SaveTimeline()
        {
            try
            {
                string dir = Path.GetDirectoryName(_persistPath) ?? "";
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);
                var entries = new SavedTimelineEntry[_commands.Count];
                for (int i = 0; i < _commands.Count; i++)
                    entries[i] = new SavedTimelineEntry { typeId = _commands[i].TypeId, payload = _commands[i].SerializePayload(), enabled = _commands[i].Enabled };
                var variables = BuildVariablesList(_designTimeVariables);
                var subDefs = BuildSubTimelineDefinitionsForSave();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var d in subDefs)
                    seen.Add(d.id);
                PruneSubTimelineTemplateFlags(seen);
                string json = BuildTimelineJson(entries, variables, subDefs.Count > 0 ? subDefs : null);
                File.WriteAllText(_persistPath, json);
                WebScheduleTimelineBroadcast();
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Save timeline failed: {ex.Message}");
            }
        }

        private static string EscapeJsonString(string? s) => TimelineJsonHelper.EscapeJsonString(s);

        private const char SavedVariablesListSeparator = '\u0002';
        private const char SavedVariablesDictKvSeparator = '\u0003';

        private static string BuildTimelineJson(SavedTimelineEntry[] entries, List<(string name, string type, string value)>? variables = null, List<SavedSubTimelineDefinition>? subtimelines = null)
        {
            var sb = new StringBuilder();
            sb.Append("{\"entries\":");
            TimelineJsonHelper.AppendSavedEntriesArray(sb, entries);
            if (variables != null && variables.Count > 0)
            {
                sb.Append(",\"variables\":[");
                for (int i = 0; i < variables.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    var v = variables[i];
                    sb.Append("{\"name\":\"").Append(EscapeJsonString(v.name))
                        .Append("\",\"type\":\"").Append(EscapeJsonString(v.type))
                        .Append("\",\"value\":\"").Append(EscapeJsonString(v.value)).Append("\"}");
                }
                sb.Append("]");
            }
            if (subtimelines != null && subtimelines.Count > 0)
            {
                sb.Append(",\"subtimelines\":[");
                for (int i = 0; i < subtimelines.Count; i++)
                {
                    if (i > 0) sb.Append(',');
                    TimelineJsonHelper.AppendSubTimelineDefinitionObject(sb, subtimelines[i]);
                }
                sb.Append(']');
            }
            sb.Append("}");
            return sb.ToString();
        }

        private static List<(string name, string type, string value)> BuildVariablesList(TimelineVariableStore store)
        {
            var list = new List<(string name, string type, string value)>();
            foreach (var (n, v) in store.GetAllStrings())
                list.Add((n, "string", v ?? ""));
            foreach (var (n, v) in store.GetAllInts())
                list.Add((n, "int", v.ToString()));
            foreach (var (n, v) in store.GetAllBools())
                list.Add((n, "bool", v ? "True" : "False"));
            foreach (var (n, listVal) in store.GetAllListEntries())
                list.Add((n, "list", TimelineListEntry.JoinPayload(listVal, SavedVariablesListSeparator)));
            foreach (var (n, dict) in store.GetAllDictEntries())
                list.Add((n, "dict", TimelineDictEntry.JoinPayload(dict, SavedVariablesListSeparator, SavedVariablesDictKvSeparator)));
            return list;
        }

        private void LoadTimeline()
        {
            try
            {
                if (!File.Exists(_persistPath)) return;
                string json = File.ReadAllText(_persistPath);
                LoadTimelineFromJson(json, replace: true);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Load timeline failed: {ex.Message}");
            }
        }

        private static int s_droppedRemovedCommandsOnLoad;

        /// <summary>Obsolete commands stripped on load (e.g. removed <c>wait_screenshot</c>).</summary>
        internal static bool ShouldDropRemovedCommandOnLoad(string typeId) =>
            string.Equals(typeId, "wait_screenshot", StringComparison.Ordinal);

        internal static void NotifyDroppedRemovedCommandOnLoad() => s_droppedRemovedCommandsOnLoad++;

        internal static bool TryPrepareCommandForLoad(ref string typeId, ref string payload)
        {
            MigrateLegacyCommand(ref typeId, ref payload);
            if (ShouldDropRemovedCommandOnLoad(typeId))
                return false;
            return true;
        }

        /// <summary>Maps legacy command type ids to current equivalents (e.g. vnge_first -> vnge_load_scene with payload 1).</summary>
        internal static void MigrateLegacyCommand(ref string typeId, ref string payload)
        {
            if (typeId == "vnge_first")
            {
                typeId = "vnge_load_scene";
                payload = "1";
            }
            else if (typeId == "list_insert")
            {
                payload = ListCommand.MigrateInsertPayload(payload);
                typeId = "list";
            }
            else if (typeId == "list_remove")
            {
                payload = ListCommand.MigrateRemovePayload(payload);
                typeId = "list";
            }
        }

        private void LoadTimelineFromJson(string json, bool replace = true)
        {
            if (string.IsNullOrWhiteSpace(json)) return;
            s_droppedRemovedCommandsOnLoad = 0;
            if (replace)
            {
                _commands.Clear();
                ClearDesignTimeVariables();
                _subTimelineTemplateFlags.Clear();
                _viewStack.Clear();
                _activeCommands = _commands;
                _activeTitle = "";
                _currentSubTimelineOwner = null;
            }
            if (TimelineJsonHelper.TryParseSubTimelinesArray(json, out List<SavedSubTimelineDefinition>? subDefs) && subDefs != null && subDefs.Count > 0)
            {
                var bodies = new Dictionary<string, List<TimelineCommand>>(StringComparer.Ordinal);
                foreach (var d in subDefs)
                {
                    if (string.IsNullOrEmpty(d.id)) continue;
                    bodies[d.id] = new List<TimelineCommand>();
                    _subTimelineTemplateFlags[d.id] = d.template;
                }
                foreach (var d in subDefs)
                {
                    if (string.IsNullOrEmpty(d.id) || !bodies.ContainsKey(d.id)) continue;
                    FillSubTimelineDefinitionList(bodies, d.id, d.entries ?? Array.Empty<SavedTimelineEntry>());
                }
                if (TryParseTimelineJson(json, out List<SavedTimelineEntry>? entries) && entries != null)
                    LoadCommandListFromEntries(entries, bodies, _commands);
                ApplySavedVariables(json, replace);
                NormalizeSubTimelineBodySharing();
                FinalizeRemovedCommandMigration(replace);
                return;
            }
            List<SavedTimelineEntry>? entriesLegacy = null;
            if (TryParseTimelineJson(json, out entriesLegacy) && entriesLegacy != null && entriesLegacy.Count > 0)
            {
                LoadCommandListFromEntries(entriesLegacy, bodies: null, _commands);
                ApplySavedVariables(json, replace);
                NormalizeSubTimelineBodySharing();
                FinalizeRemovedCommandMigration(replace);
                return;
            }
            var wrapper = JsonUtility.FromJson<SavedTimelineWrapper>(json);
            if (wrapper?.entries != null && wrapper.entries.Length > 0)
                LoadCommandListFromEntries(new List<SavedTimelineEntry>(wrapper.entries), bodies: null, _commands);
            ApplySavedVariables(json, replace);
            NormalizeSubTimelineBodySharing();
            FinalizeRemovedCommandMigration(replace);
        }

        private void FinalizeRemovedCommandMigration(bool replace)
        {
            int dropped = s_droppedRemovedCommandsOnLoad;
            s_droppedRemovedCommandsOnLoad = 0;
            if (dropped <= 0) return;
            SandboxServices.Log.LogInfo($"Timeline load: removed {dropped} obsolete wait_screenshot command(s).");
            if (replace)
                SaveTimeline();
        }

        private void ApplySavedVariables(string json, bool replace, TimelineVariableStore? target = null)
        {
            target ??= _designTimeVariables;
            if (!TryParseVariablesJson(json, out List<(string name, string type, string value)>? variables) || variables == null || variables.Count == 0)
                return;
            foreach (var (name, type, value) in variables)
            {
                if (string.IsNullOrWhiteSpace(name)) continue;
                string n = name.Trim();
                if (!replace)
                {
                    if (target.HasString(n) || target.HasInt(n) || target.HasBool(n) || target.HasList(n) || target.HasDict(n))
                        continue;
                }
                if (type == "string")
                    target.SetString(n, value ?? "");
                else if (type == "int")
                    target.SetInt(n, int.TryParse(value, out int iv) ? iv : 0);
                else if (type == "bool")
                    target.SetBool(n, TimelineVariableStore.TryParseBoolText(value ?? "", out bool bv) ? bv : false);
                else if (type == "list")
                {
                    target.SetListEntries(n, TimelineListEntry.SplitPayload(value, SavedVariablesListSeparator));
                }
                else if (type == "dict")
                {
                    target.SetDictEntries(n, TimelineDictEntry.SplitPayload(value, SavedVariablesListSeparator, SavedVariablesDictKvSeparator));
                }
            }
        }

        private void ClearDesignTimeVariables()
        {
            _designTimeVariables.Clear();
        }

        private static bool TryParseVariablesJson(string json, out List<(string name, string type, string value)>? variables)
        {
            variables = null;
            int i = json.IndexOf("\"variables\"", StringComparison.OrdinalIgnoreCase);
            if (i < 0) return false;
            i = json.IndexOf('[', i);
            if (i < 0) return false;
            variables = new List<(string name, string type, string value)>();
            i++;
            while (i < json.Length)
            {
                int objStart = json.IndexOf('{', i);
                if (objStart < 0) break;
                int objEnd = TimelineJsonHelper.IndexOfMatchingBrace(json, objStart);
                if (objEnd < 0) break;
                string obj = json.Substring(objStart, objEnd - objStart + 1);
                if (TryParseVariableEntry(obj, out string? name, out string? type, out string? value))
                    variables.Add((name ?? "", type ?? "string", value ?? ""));
                i = objEnd + 1;
                int next = json.IndexOf('{', i);
                if (next < 0) break;
                i = next;
            }
            return variables.Count >= 0;
        }

        private static bool TryParseVariableEntry(string obj, out string? name, out string? type, out string? value)
        {
            name = null;
            type = null;
            value = null;
            if (!TimelineJsonHelper.TryParseJsonStringValue(obj, "name", out name)) return false;
            if (!TimelineJsonHelper.TryParseJsonStringValue(obj, "type", out type)) type = "string";
            if (!TimelineJsonHelper.TryParseJsonStringValue(obj, "value", out value)) value = "";
            return true;
        }

        private static bool TryParseTimelineJson(string json, out List<SavedTimelineEntry>? entries)
            => TimelineJsonHelper.TryParseTimelineJson(json, out entries);

        private void SaveTimelineToFile()
        {
            if (_isRunning) return;
            string? path = NativeFileDialog.SaveFile("Save Timeline", "json", "JSON files (*.json)\0*.json\0All files (*.*)\0*.*\0");
            if (string.IsNullOrEmpty(path)) return;
            string savePath = path!;
            try
            {
                var entries = new SavedTimelineEntry[_commands.Count];
                for (int i = 0; i < _commands.Count; i++)
                    entries[i] = new SavedTimelineEntry { typeId = _commands[i].TypeId, payload = _commands[i].SerializePayload(), enabled = _commands[i].Enabled };
                var variables = BuildVariablesList(_designTimeVariables);
                var subDefs = BuildSubTimelineDefinitionsForSave();
                var seen = new HashSet<string>(StringComparer.Ordinal);
                foreach (var d in subDefs)
                    seen.Add(d.id);
                PruneSubTimelineTemplateFlags(seen);
                string json = BuildTimelineJson(entries, variables, subDefs.Count > 0 ? subDefs : null);
                if (!savePath.EndsWith(".json", StringComparison.OrdinalIgnoreCase))
                    savePath += ".json";
                File.WriteAllText(savePath, json);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Save timeline failed: {ex.Message}");
            }
        }

        private void LoadTimelineFromFile()
        {
            if (_isRunning) return;
            string? path = NativeFileDialog.OpenFile("Load Timeline", "JSON files (*.json)\0*.json\0All files (*.*)\0*.*\0");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                string json = File.ReadAllText(path!);
                LoadTimelineFromJson(json, replace: true);
                SaveTimeline();
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Load timeline failed: {ex.Message}");
            }
        }

        private void ImportTimeline()
        {
            if (_isRunning) return;
            string? path = NativeFileDialog.OpenFile("Import Timeline", "JSON files (*.json)\0*.json\0All files (*.*)\0*.*\0");
            if (string.IsNullOrEmpty(path) || !File.Exists(path)) return;
            try
            {
                string json = File.ReadAllText(path!);
                LoadTimelineFromJson(json, replace: false);
                SaveTimeline();
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"Import timeline failed: {ex.Message}");
            }
        }
    }
}

