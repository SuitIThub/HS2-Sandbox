namespace HS2SandboxPlugin
{
    /// <summary>
    /// Turns source text into Unity IMGUI rich-text (with <c>&lt;color=#RRGGBB&gt;</c> spans) for the
    /// syntax-highlight overlay. Implementations MUST escape <c>&amp; &lt; &gt;</c> in the source before
    /// emitting so user code such as <c>List&lt;int&gt;</c> or <c>a &lt; b</c> is not parsed as markup.
    /// </summary>
    internal interface ISyntaxHighlighter
    {
        string Highlight(string text, SyntaxTheme theme);
    }
}
