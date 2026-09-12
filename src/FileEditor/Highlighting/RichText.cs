using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Helpers for emitting Unity IMGUI rich-text. Escaping matches the rest of the repo
    /// (Pose Browser tag labels): <c>&amp; &lt; &gt;</c> become HTML entities so raw
    /// source is never interpreted as a markup tag. An entity-decoded glyph is still one glyph wide,
    /// which keeps the highlight overlay aligned with the editable text area underneath it.
    /// </summary>
    internal static class RichText
    {
        public static string Escape(string? s)
        {
            if (string.IsNullOrEmpty(s))
                return s ?? string.Empty;

            bool needs = false;
            for (int i = 0; i < s!.Length; i++)
            {
                char c = s[i];
                if (c == '&' || c == '<' || c == '>')
                {
                    needs = true;
                    break;
                }
            }

            if (!needs)
                return s;

            var sb = new StringBuilder(s.Length + 16);
            AppendEscaped(sb, s, 0, s.Length);
            return sb.ToString();
        }

        public static void AppendEscaped(StringBuilder sb, string src, int start, int len)
        {
            int end = start + len;
            for (int i = start; i < end; i++)
                AppendEscapedChar(sb, src[i]);
        }

        public static void AppendEscapedChar(StringBuilder sb, char c)
        {
            switch (c)
            {
                case '&': sb.Append("&amp;"); break;
                case '<': sb.Append("&lt;"); break;
                case '>': sb.Append("&gt;"); break;
                default: sb.Append(c); break;
            }
        }

        public static void AppendColored(StringBuilder sb, string colorHex, string src, int start, int len)
        {
            sb.Append("<color=").Append(colorHex).Append('>');
            AppendEscaped(sb, src, start, len);
            sb.Append("</color>");
        }
    }
}
