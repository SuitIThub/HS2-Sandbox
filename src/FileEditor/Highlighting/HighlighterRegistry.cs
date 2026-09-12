using System.IO;

namespace HS2SandboxPlugin
{
    internal enum EditorLanguage
    {
        PlainText = 0,
        Python = 1,
        RenPy = 2,
    }

    /// <summary>
    /// Maps file extensions / languages to highlighter singletons. Adding a language = one new
    /// <see cref="ISyntaxHighlighter"/> plus an entry here.
    /// </summary>
    internal static class HighlighterRegistry
    {
        private static readonly PlainHighlighter _plain = new PlainHighlighter();
        private static readonly PythonHighlighter _python = new PythonHighlighter();
        private static readonly RenpyHighlighter _renpy = new RenpyHighlighter();

        public static readonly EditorLanguage[] All =
        {
            EditorLanguage.PlainText,
            EditorLanguage.Python,
            EditorLanguage.RenPy,
        };

        public static EditorLanguage DetectFromPath(string? path)
        {
            if (string.IsNullOrEmpty(path))
                return EditorLanguage.PlainText;

            string ext = Path.GetExtension(path)!.ToLowerInvariant();
            switch (ext)
            {
                case ".py":
                case ".pyw":
                case ".pyi":
                    return EditorLanguage.Python;
                case ".rpy":
                case ".rpym":
                    return EditorLanguage.RenPy;
                default:
                    return EditorLanguage.PlainText;
            }
        }

        public static ISyntaxHighlighter Get(EditorLanguage lang)
        {
            switch (lang)
            {
                case EditorLanguage.Python:
                    return _python;
                case EditorLanguage.RenPy:
                    return _renpy;
                default:
                    return _plain;
            }
        }

        public static string DisplayName(EditorLanguage lang)
        {
            switch (lang)
            {
                case EditorLanguage.Python:
                    return "Python";
                case EditorLanguage.RenPy:
                    return "Ren'Py";
                default:
                    return "Plain";
            }
        }
    }
}
