namespace HS2SandboxPlugin
{
    /// <summary>
    /// Token colors (hex strings for <c>&lt;color=...&gt;</c> tags) tuned for the dark Studio backdrop.
    /// </summary>
    internal sealed class SyntaxTheme
    {
        public string Default = "#D4D4D4";
        public string Keyword = "#569CD6";
        public string ControlKeyword = "#C586C0";
        public string Builtin = "#4EC9B0";
        public string StringLit = "#CE9178";
        public string Comment = "#6A9955";
        public string Number = "#B5CEA8";
        public string Decorator = "#DCDCAA";

        public static readonly SyntaxTheme Dark = new SyntaxTheme();
    }
}
