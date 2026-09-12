using System.Text;
using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class FileEditorWindow
    {
        private GUIStyle? _labelStyle;      // rich-text overlay (colored glyphs, dark bg)
        private GUIStyle? _textStyleHidden; // editable, transparent glyphs + transparent bg (overlay mode)
        private GUIStyle? _textStylePlain;  // editable, visible glyphs + dark bg (large-file fallback)
        private GUIStyle? _gutterStyle;
        private int _stylesFontSize = -1;
        private Texture2D? _editorBg;
        private Texture2D? _gutterBg;

        private int _gutterLines = -1;
        private string _gutterText = string.Empty;

        private static Texture2D SolidTexture(Color c)
        {
            var tex = new Texture2D(1, 1, TextureFormat.ARGB32, false);
            tex.SetPixel(0, 0, c);
            tex.wrapMode = TextureWrapMode.Repeat;
            tex.Apply();
            return tex;
        }

        private void EnsureStyles()
        {
            if (_labelStyle != null && _stylesFontSize == _fontSize)
                return;

            _editorBg ??= SolidTexture(new Color(0.12f, 0.12f, 0.14f, 1f));
            _gutterBg ??= SolidTexture(new Color(0.09f, 0.09f, 0.11f, 1f));

            var font = FileEditorFonts.Monospace;

            // All editor styles are cloned from one base so their glyph metrics (font, size, padding)
            // are identical — this is what keeps the overlay label aligned with the editable text area.
            var baseStyle = new GUIStyle(GUI.skin.textArea)
            {
                richText = false,
                wordWrap = false,
                alignment = TextAnchor.UpperLeft,
                fontSize = _fontSize,
                stretchWidth = false,
                stretchHeight = false,
            };
            if (font != null)
                baseStyle.font = font;

            var defaultColor = HexColor(SyntaxTheme.Dark.Default, new Color(0.83f, 0.83f, 0.83f, 1f));
            var transparent = new Color(0f, 0f, 0f, 0f);

            _labelStyle = new GUIStyle(baseStyle) { richText = true };
            SetAllBackgrounds(_labelStyle, _editorBg);
            SetAllTextColors(_labelStyle, defaultColor);

            _textStyleHidden = new GUIStyle(baseStyle);
            SetAllBackgrounds(_textStyleHidden, null);
            SetAllTextColors(_textStyleHidden, transparent);

            _textStylePlain = new GUIStyle(baseStyle);
            SetAllBackgrounds(_textStylePlain, _editorBg);
            SetAllTextColors(_textStylePlain, defaultColor);

            _gutterStyle = new GUIStyle(baseStyle)
            {
                alignment = TextAnchor.UpperRight,
                padding = new RectOffset(4, 6, baseStyle.padding.top, baseStyle.padding.bottom),
            };
            SetAllBackgrounds(_gutterStyle, _gutterBg);
            SetAllTextColors(_gutterStyle, new Color(0.45f, 0.45f, 0.5f, 1f));

            _stylesFontSize = _fontSize;
            _gutterLines = -1; // force gutter rebuild after a font change
        }

        private static void SetAllBackgrounds(GUIStyle s, Texture2D? tex)
        {
            s.normal.background = tex;
            s.hover.background = tex;
            s.active.background = tex;
            s.focused.background = tex;
            s.onNormal.background = tex;
            s.onHover.background = tex;
            s.onActive.background = tex;
            s.onFocused.background = tex;
        }

        private static void SetAllTextColors(GUIStyle s, Color c)
        {
            s.normal.textColor = c;
            s.hover.textColor = c;
            s.active.textColor = c;
            s.focused.textColor = c;
            s.onNormal.textColor = c;
            s.onHover.textColor = c;
            s.onActive.textColor = c;
            s.onFocused.textColor = c;
        }

        private static Color HexColor(string hex, Color fallback)
            => ColorUtility.TryParseHtmlString(hex, out var c) ? c : fallback;

        private void HandleEditorHotkeys()
        {
            Event e = Event.current;
            if (e != null && e.type == EventType.KeyDown && (e.control || e.command) && e.keyCode == KeyCode.S)
            {
                SaveActive();
                e.Use();
            }
        }

        private void DrawToolbar()
        {
            GUILayout.BeginHorizontal();

            if (GUILayout.Button("New", GUILayout.Width(46f)))
                NewDocument();

            bool showBrowser = GUILayout.Toggle(_showBrowser, "Browse", "Button", GUILayout.Width(64f));
            if (showBrowser != _showBrowser)
            {
                _showBrowser = showBrowser;
                MarkSessionDirty();
            }

            var doc = ActiveDoc();
            GUI.enabled = doc != null && !doc.IsUntitled;
            if (GUILayout.Button("Save", GUILayout.Width(52f)))
                SaveActive();
            if (GUILayout.Button("Reload", GUILayout.Width(60f)))
                ReloadActive();
            GUI.enabled = true;

            GUILayout.FlexibleSpace();

            GUI.enabled = doc != null;
            string langName = doc != null ? HighlighterRegistry.DisplayName(doc.Language) : "-";
            if (GUILayout.Button("Lang: " + langName, GUILayout.Width(110f)) && doc != null)
                CycleLanguage(doc);
            GUI.enabled = true;

            if (GUILayout.Button("A-", GUILayout.Width(30f)))
                SetFontSize(_fontSize - 1);
            if (GUILayout.Button("A+", GUILayout.Width(30f)))
                SetFontSize(_fontSize + 1);

            bool showNums = GUILayout.Toggle(_showLineNumbers, "#", "Button", GUILayout.Width(28f));
            if (showNums != _showLineNumbers)
            {
                _showLineNumbers = showNums;
                MarkSessionDirty();
            }

            if (GUILayout.Button("Close", GUILayout.Width(52f)))
                CloseWindow();

            GUILayout.EndHorizontal();
        }

        private void SetFontSize(int size)
        {
            size = Mathf.Clamp(size, MinFontSize, MaxFontSize);
            if (size == _fontSize)
                return;
            _fontSize = size;
            MarkSessionDirty();
        }

        private void CycleLanguage(FileEditorDocument doc)
        {
            var all = HighlighterRegistry.All;
            int idx = 0;
            for (int i = 0; i < all.Length; i++)
            {
                if (all[i] == doc.Language)
                {
                    idx = i;
                    break;
                }
            }

            doc.SetLanguageManual(all[(idx + 1) % all.Length]);
            MarkSessionDirty();
        }

        private void CloseWindow()
        {
            if (_sessionDirty)
                SaveSession();

            var gui = FindObjectOfType<SandboxGUI>();
            if (gui != null)
                gui.SetFileEditorVisible(false);
            else
                SetVisible(false);
        }

        private void DrawBody()
        {
            GUILayout.BeginHorizontal(GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            if (_showBrowser)
                DrawBrowserPane();

            DrawEditor();

            GUILayout.EndHorizontal();
        }

        private void DrawEditor()
        {
            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            var doc = ActiveDoc();
            if (doc == null)
            {
                GUILayout.FlexibleSpace();
                GUILayout.Label("No file open. Use New or Browse to open a file.", GUILayout.ExpandWidth(true));
                GUILayout.FlexibleSpace();
                GUILayout.EndVertical();
                return;
            }

            var labelStyle = _labelStyle!;
            var hiddenStyle = _textStyleHidden!;
            var plainStyle = _textStylePlain!;
            var gutterStyle = _gutterStyle!;

            _editorScroll = GUILayout.BeginScrollView(_editorScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            GUILayout.BeginHorizontal();

            var content = new GUIContent(doc.Content.Length == 0 ? " " : doc.Content);
            Vector2 size = plainStyle.CalcSize(content);
            float lineH = plainStyle.lineHeight;
            float codeW = Mathf.Max(size.x + 24f, 400f);
            float codeH = Mathf.Max(size.y + lineH, 200f);

            if (_showLineNumbers)
            {
                int lines = CountLines(doc.Content);
                string gutter = GutterText(lines);
                float gw = gutterStyle.CalcSize(new GUIContent(lines.ToString())).x + 12f;
                GUILayout.Label(gutter, gutterStyle, GUILayout.Width(gw), GUILayout.Height(codeH));
            }

            Rect r = GUILayoutUtility.GetRect(codeW, codeH);

            bool overlay = doc.HighlightEnabled;
            if (overlay)
                GUI.Label(r, doc.Highlighted, labelStyle);

            GUIStyle editStyle = overlay ? hiddenStyle : plainStyle;
            string edited = GUI.TextArea(r, doc.Content, editStyle);
            if (edited != doc.Content)
            {
                doc.Content = edited;
                doc.Dirty = true;
                MarkSessionDirty();
            }

            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            if (!overlay)
            {
                GUILayout.Label($"Syntax highlighting off (file over {FileEditorIO.MaxHighlightChars} chars).",
                    GUILayout.ExpandWidth(true));
            }

            GUILayout.EndVertical();
        }

        private static int CountLines(string s)
        {
            int count = 1;
            for (int i = 0; i < s.Length; i++)
            {
                if (s[i] == '\n')
                    count++;
            }
            return count;
        }

        private string GutterText(int lines)
        {
            if (lines == _gutterLines)
                return _gutterText;

            var sb = new StringBuilder(lines * 4);
            for (int i = 1; i <= lines; i++)
            {
                if (i > 1)
                    sb.Append('\n');
                sb.Append(i);
            }

            _gutterText = sb.ToString();
            _gutterLines = lines;
            return _gutterText;
        }
    }
}
