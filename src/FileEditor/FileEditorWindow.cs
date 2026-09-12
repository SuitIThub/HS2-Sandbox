using System.Collections.Generic;
using KKAPI.Utilities;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Tabbed, syntax-highlighted file editor for StudioNeoV2. Built on Unity IMGUI: the highlight
    /// is a colored rich-text <see cref="GUI.Label"/> drawn under a glyph-transparent
    /// <see cref="GUI.TextArea"/> at the same rect (see <c>FileEditorWindow.Editor.cs</c>).
    /// </summary>
    public partial class FileEditorWindow : SubWindow
    {
        private const float MinWidth = 560f;
        private const float MinHeight = 380f;
        private const float MaxWidth = 2400f;
        private const float MaxHeight = 1600f;
        private const float ResizeHandleSize = 18f;
        private const float BrowserPaneWidth = 240f;
        private const int MinFontSize = 9;
        private const int MaxFontSize = 28;

        private readonly List<FileEditorDocument> _docs = new List<FileEditorDocument>();
        private int _active;

        private Vector2 _tabScroll;
        private Vector2 _editorScroll;

        private bool _isResizing;
        private bool _sessionDirty;
        private float _nextSessionSaveAt;
        private string _savePath = string.Empty;

        private int _fontSize = 14;
        private bool _showLineNumbers = true;
        private bool _showBrowser = true;
        private string _status = string.Empty;

        /// <summary>Index of a dirty tab pending a discard confirmation, or -1.</summary>
        private int _confirmCloseIndex = -1;

        protected override void Start()
        {
            base.Start();
            windowID = SandboxImguiWindowIds.FileEditor.Main;
            windowTitle = "File Editor";
            windowRect = new Rect(360f, 90f, 900f, 620f);
            _savePath = FileEditorPersistence.GetDefaultPath();
            LoadSession();
        }

        private void Update()
        {
            if (_sessionDirty && Time.unscaledTime >= _nextSessionSaveAt)
                SaveSession();
        }

        private void OnApplicationQuit()
        {
            if (_sessionDirty)
                SaveSession();
        }

        private void OnDestroy()
        {
            if (_sessionDirty)
                SaveSession();
        }

        public override void DrawWindow()
        {
            base.DrawWindow();
            if (!isVisible)
                return;

            HandleResize();
            windowRect.width = Mathf.Clamp(windowRect.width, MinWidth, MaxWidth);
            windowRect.height = Mathf.Clamp(windowRect.height, MinHeight, MaxHeight);
            windowRect.x = Mathf.Clamp(windowRect.x, 4f, Mathf.Max(4f, Screen.width - windowRect.width - 4f));
            windowRect.y = Mathf.Clamp(windowRect.y, 4f, Mathf.Max(4f, Screen.height - windowRect.height - 4f));
        }

        protected override void DrawWindowContent(int id)
        {
            EnsureStyles();
            HandleEditorHotkeys();

            GUILayout.BeginVertical(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            DrawToolbar();
            DrawTabBar();

            if (_confirmCloseIndex >= 0)
                DrawConfirmBar();

            DrawBody();
            DrawStatusBar();

            GUILayout.EndVertical();

            var resizeHandle = new Rect(windowRect.width - ResizeHandleSize, windowRect.height - ResizeHandleSize, ResizeHandleSize, ResizeHandleSize);
            GUI.Box(resizeHandle, "◢");

            GUI.DragWindow(new Rect(0f, 0f, windowRect.width - ResizeHandleSize, 20f));
            IMGUIUtils.EatInputInRect(windowRect);
        }

        private void DrawStatusBar()
        {
            var doc = ActiveDoc();
            GUILayout.BeginHorizontal();
            string left = doc == null
                ? "No file open."
                : (doc.IsUntitled ? "untitled" : doc.FilePath) + (doc.Dirty ? "  ● modified" : string.Empty);
            GUILayout.Label(left, GUILayout.ExpandWidth(true));
            if (!string.IsNullOrEmpty(_status))
                GUILayout.Label(_status, GUILayout.ExpandWidth(false));
            GUILayout.EndHorizontal();
        }

        // ---- document operations -------------------------------------------------------------

        private FileEditorDocument? ActiveDoc()
        {
            if (_docs.Count == 0)
                return null;
            _active = Mathf.Clamp(_active, 0, _docs.Count - 1);
            return _docs[_active];
        }

        private void NewDocument()
        {
            _docs.Add(new FileEditorDocument());
            _active = _docs.Count - 1;
            _status = "New buffer.";
            MarkSessionDirty();
        }

        private void OpenFile(string path)
        {
            for (int i = 0; i < _docs.Count; i++)
            {
                if (!_docs[i].IsUntitled && string.Equals(_docs[i].FilePath, path, System.StringComparison.OrdinalIgnoreCase))
                {
                    _active = i;
                    _status = "Already open.";
                    return;
                }
            }

            if (!FileEditorIO.TryRead(path, out FileEditorDocument? doc, out string error) || doc == null)
            {
                _status = "Open failed: " + error;
                return;
            }

            _docs.Add(doc);
            _active = _docs.Count - 1;
            _status = "Opened " + doc.DisplayName;
            MarkSessionDirty();
        }

        private void SaveActive()
        {
            var doc = ActiveDoc();
            if (doc == null)
                return;

            if (doc.IsUntitled)
            {
                _status = "Untitled buffer — open a file first, or set a path via the browser (Save As not yet supported).";
                return;
            }

            if (FileEditorIO.TryWrite(doc, doc.FilePath, out string error))
            {
                doc.Dirty = false;
                _status = "Saved " + doc.DisplayName;
            }
            else
            {
                _status = "Save failed: " + error;
            }
        }

        private void ReloadActive()
        {
            var doc = ActiveDoc();
            if (doc == null || doc.IsUntitled)
                return;

            if (FileEditorIO.TryRead(doc.FilePath, out FileEditorDocument? fresh, out string error) && fresh != null)
            {
                _docs[_active] = fresh;
                _status = "Reloaded " + fresh.DisplayName;
            }
            else
            {
                _status = "Reload failed: " + error;
            }
        }

        private void RequestCloseTab(int index)
        {
            if (index < 0 || index >= _docs.Count)
                return;

            if (_docs[index].Dirty)
            {
                _confirmCloseIndex = index;
                return;
            }

            CloseTab(index);
        }

        private void CloseTab(int index)
        {
            if (index < 0 || index >= _docs.Count)
                return;

            _docs.RemoveAt(index);
            if (_active >= _docs.Count)
                _active = _docs.Count - 1;
            _confirmCloseIndex = -1;
            MarkSessionDirty();
        }

        private void HandleResize()
        {
            Event e = Event.current;
            if (e == null)
                return;

            var handleRect = new Rect(
                windowRect.x + windowRect.width - ResizeHandleSize,
                windowRect.y + windowRect.height - ResizeHandleSize,
                ResizeHandleSize,
                ResizeHandleSize);

            if (e.type == EventType.MouseDown && handleRect.Contains(e.mousePosition))
            {
                _isResizing = true;
                e.Use();
            }
            else if (_isResizing && e.type == EventType.MouseDrag)
            {
                windowRect.width = Mathf.Clamp(e.mousePosition.x - windowRect.x, MinWidth, MaxWidth);
                windowRect.height = Mathf.Clamp(e.mousePosition.y - windowRect.y, MinHeight, MaxHeight);
                e.Use();
            }
            else if (_isResizing && (e.type == EventType.MouseUp || e.rawType == EventType.MouseUp))
            {
                _isResizing = false;
                MarkSessionDirty();
                e.Use();
            }
        }
    }
}
