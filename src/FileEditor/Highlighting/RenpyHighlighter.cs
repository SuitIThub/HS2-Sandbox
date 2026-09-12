using System.Collections.Generic;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Ren'Py highlighter. Ren'Py scripts freely mix Python, so this recognizes Ren'Py statement
    /// keywords plus the common Python keyword/builtin sets. Deep <c>python:</c>-block scoping is a
    /// later refinement; line-level coloring is good enough for v1.
    /// </summary>
    internal sealed class RenpyHighlighter : TokenHighlighterBase
    {
        // Ren'Py statement / flow keywords -> control color (most visible).
        private static readonly HashSet<string> _control = new HashSet<string>
        {
            "label", "jump", "call", "return", "menu", "scene", "show", "hide",
            "with", "play", "stop", "queue", "pause", "if", "elif", "else",
            "while", "for", "in", "pass", "break", "continue",
        };

        // Ren'Py declaration / block keywords + Python declarations -> keyword color.
        private static readonly HashSet<string> _keywords = new HashSet<string>
        {
            "python", "init", "image", "transform", "screen", "define", "default",
            "character", "nvl", "window", "voice", "style", "layeredimage", "camera",
            "at", "as", "behind", "onlayer", "zorder", "expression", "animation",
            "def", "class", "import", "from", "global", "not", "and", "or", "is",
            "None", "True", "False",
        };

        private static readonly HashSet<string> _builtins = new HashSet<string>
        {
            "Character", "Show", "Hide", "Play", "Stop", "renpy", "config", "store",
            "persistent", "Function", "Return", "Jump", "Call", "Style", "Text",
            "True", "False", "None", "print", "len", "range", "int", "str", "float",
            "bool", "list", "dict", "set", "isinstance", "enumerate",
        };

        protected override HashSet<string> Keywords => _keywords;
        protected override HashSet<string> ControlKeywords => _control;
        protected override HashSet<string> Builtins => _builtins;
    }
}
