using System.IO;

namespace HS2SandboxPlugin
{
    /// <summary>One open tab: buffer, file binding, language, and a lazily rebuilt highlight cache.</summary>
    internal sealed class FileEditorDocument
    {
        /// <summary>Absolute file path, or empty for an untitled buffer.</summary>
        public string FilePath = string.Empty;

        /// <summary>Editor buffer, always normalized to <c>\n</c> line endings.</summary>
        public string Content = string.Empty;

        public bool Dirty;

        /// <summary>Line ending to re-apply on save ("\n" or "\r\n"), detected on load.</summary>
        public string Eol = "\n";

        public EditorLanguage Language = EditorLanguage.PlainText;

        /// <summary>True while the language follows the file extension; false once the user overrides it.</summary>
        public bool LanguageAuto = true;

        private string _highlightCache = string.Empty;
        private string? _highlightForContent;
        private EditorLanguage _highlightForLang = (EditorLanguage)(-1);

        public bool IsUntitled => string.IsNullOrEmpty(FilePath);

        public string DisplayName => IsUntitled ? "untitled" : Path.GetFileName(FilePath);

        /// <summary>
        /// The rich-text overlay is skipped for very large buffers — a single IMGUI text mesh caps at
        /// ~65k vertices (~16k glyphs). Above the threshold the editor falls back to a plain text area.
        /// </summary>
        public bool HighlightEnabled => Content.Length <= FileEditorIO.MaxHighlightChars;

        /// <summary>Cached rich-text for the highlight overlay; rebuilt only when content or language changes.</summary>
        public string Highlighted
        {
            get
            {
                if (!HighlightEnabled)
                    return string.Empty;

                // Content is immutable and only reassigned on edit, so a reference check is an O(1) fast path.
                if (!ReferenceEquals(_highlightForContent, Content) || _highlightForLang != Language)
                {
                    _highlightCache = HighlighterRegistry.Get(Language).Highlight(Content, SyntaxTheme.Dark);
                    _highlightForContent = Content;
                    _highlightForLang = Language;
                }

                return _highlightCache;
            }
        }

        public void SetLanguageAuto(EditorLanguage lang)
        {
            Language = lang;
            LanguageAuto = true;
        }

        public void SetLanguageManual(EditorLanguage lang)
        {
            Language = lang;
            LanguageAuto = false;
        }
    }
}
