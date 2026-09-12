using System.Collections.Generic;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Shared single-pass lexer for C-family / Python-family languages: line comments, single and
    /// (optionally) triple-quoted strings, numbers, decorators, and keyword/builtin classification.
    /// Subclasses supply the word sets and comment/quote rules.
    /// </summary>
    internal abstract class TokenHighlighterBase : ISyntaxHighlighter
    {
        protected abstract HashSet<string> Keywords { get; }
        protected abstract HashSet<string> ControlKeywords { get; }
        protected abstract HashSet<string> Builtins { get; }

        protected virtual char CommentChar => '#';
        protected virtual bool SupportsTripleQuotes => true;
        /// <summary>When non-zero, <c>@name</c> sequences are colored as decorators.</summary>
        protected virtual char DecoratorChar => '\0';

        public string Highlight(string text, SyntaxTheme theme)
        {
            if (string.IsNullOrEmpty(text))
                return string.Empty;

            var sb = new StringBuilder(text.Length + text.Length / 4 + 16);
            int n = text.Length;
            int i = 0;

            while (i < n)
            {
                char c = text[i];

                if (c == CommentChar)
                {
                    int start = i;
                    while (i < n && text[i] != '\n')
                        i++;
                    RichText.AppendColored(sb, theme.Comment, text, start, i - start);
                    continue;
                }

                if (c == '"' || c == '\'')
                {
                    int start = i;
                    i = ScanString(text, i);
                    RichText.AppendColored(sb, theme.StringLit, text, start, i - start);
                    continue;
                }

                if (DecoratorChar != '\0' && c == DecoratorChar && i + 1 < n && IsIdentStart(text[i + 1]))
                {
                    int start = i;
                    i++;
                    while (i < n && IsIdentChar(text[i]))
                        i++;
                    RichText.AppendColored(sb, theme.Decorator, text, start, i - start);
                    continue;
                }

                if (IsDigit(c) && !IsIdentChar(PrevChar(text, i)))
                {
                    int start = i;
                    i = ScanNumber(text, i);
                    RichText.AppendColored(sb, theme.Number, text, start, i - start);
                    continue;
                }

                if (IsIdentStart(c))
                {
                    int start = i;
                    while (i < n && IsIdentChar(text[i]))
                        i++;
                    int len = i - start;
                    string word = text.Substring(start, len);
                    string? color = ClassifyWord(word, theme);
                    if (color != null)
                        RichText.AppendColored(sb, color, text, start, len);
                    else
                        RichText.AppendEscaped(sb, text, start, len);
                    continue;
                }

                RichText.AppendEscapedChar(sb, c);
                i++;
            }

            return sb.ToString();
        }

        private string? ClassifyWord(string word, SyntaxTheme theme)
        {
            if (ControlKeywords.Contains(word))
                return theme.ControlKeyword;
            if (Keywords.Contains(word))
                return theme.Keyword;
            if (Builtins.Contains(word))
                return theme.Builtin;
            return null;
        }

        private int ScanString(string text, int i)
        {
            int n = text.Length;
            char q = text[i];
            bool triple = SupportsTripleQuotes && i + 2 < n && text[i + 1] == q && text[i + 2] == q;

            if (triple)
            {
                i += 3;
                while (i < n)
                {
                    char ch = text[i];
                    if (ch == '\\')
                    {
                        i += 2;
                        continue;
                    }

                    if (ch == q && i + 2 < n && text[i + 1] == q && text[i + 2] == q)
                        return i + 3;

                    i++;
                }

                return n;
            }

            i++; // opening quote
            while (i < n)
            {
                char ch = text[i];
                if (ch == '\\')
                {
                    i += 2;
                    continue;
                }

                if (ch == '\n')
                    return i; // unterminated single-line string stops at newline
                if (ch == q)
                    return i + 1;

                i++;
            }

            return n;
        }

        private static int ScanNumber(string text, int i)
        {
            int n = text.Length;
            while (i < n)
            {
                char c = text[i];
                if (IsDigit(c) || c == '.' || c == '_'
                    || c == 'x' || c == 'X' || c == 'b' || c == 'B' || c == 'o' || c == 'O'
                    || c == 'e' || c == 'E' || c == 'j' || c == 'J'
                    || c == 'l' || c == 'L' || c == 'u' || c == 'U' || c == 'f' || c == 'F'
                    || (c >= 'a' && c <= 'f') || (c >= 'A' && c <= 'F'))
                {
                    i++;
                    continue;
                }

                // exponent sign, e.g. 1e-10
                if ((c == '+' || c == '-') && i > 0 && (text[i - 1] == 'e' || text[i - 1] == 'E'))
                {
                    i++;
                    continue;
                }

                break;
            }

            return i;
        }

        private static char PrevChar(string text, int i) => i > 0 ? text[i - 1] : '\0';

        private static bool IsDigit(char c) => c >= '0' && c <= '9';

        private static bool IsIdentStart(char c) =>
            (c >= 'a' && c <= 'z') || (c >= 'A' && c <= 'Z') || c == '_';

        private static bool IsIdentChar(char c) => IsIdentStart(c) || IsDigit(c);
    }
}
