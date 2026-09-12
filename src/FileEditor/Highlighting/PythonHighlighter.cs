using System.Collections.Generic;

namespace HS2SandboxPlugin
{
    internal sealed class PythonHighlighter : TokenHighlighterBase
    {
        protected override char DecoratorChar => '@';

        private static readonly HashSet<string> _control = new HashSet<string>
        {
            "if", "elif", "else", "for", "while", "try", "except", "finally", "with",
            "return", "yield", "break", "continue", "pass", "raise", "assert",
            "async", "await", "match", "case",
        };

        private static readonly HashSet<string> _keywords = new HashSet<string>
        {
            "def", "class", "lambda", "import", "from", "as", "global", "nonlocal",
            "del", "in", "is", "not", "and", "or", "None", "True", "False",
        };

        private static readonly HashSet<string> _builtins = new HashSet<string>
        {
            "print", "len", "range", "int", "str", "float", "bool", "list", "dict",
            "set", "tuple", "type", "object", "bytes", "bytearray", "frozenset",
            "input", "open", "isinstance", "issubclass", "hasattr", "getattr", "setattr",
            "enumerate", "zip", "map", "filter", "sum", "min", "max", "abs", "round",
            "sorted", "reversed", "any", "all", "repr", "format", "hex", "oct", "bin",
            "super", "self", "cls", "iter", "next", "vars", "dir", "id", "hash",
            "callable", "staticmethod", "classmethod", "property", "Exception",
        };

        protected override HashSet<string> Keywords => _keywords;
        protected override HashSet<string> ControlKeywords => _control;
        protected override HashSet<string> Builtins => _builtins;
    }
}
