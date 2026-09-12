namespace HS2SandboxPlugin
{
    /// <summary>Fallback highlighter: escapes rich-text metacharacters, no coloring.</summary>
    internal sealed class PlainHighlighter : ISyntaxHighlighter
    {
        public string Highlight(string text, SyntaxTheme theme) => RichText.Escape(text);
    }
}
