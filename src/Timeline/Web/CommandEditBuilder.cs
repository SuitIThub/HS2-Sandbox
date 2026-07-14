using System;
using System.Collections.Generic;
using System.Text;

namespace HS2SandboxPlugin
{
    public enum CommandEditFieldKind
    {
        Text,
        TextArea,
        Cycle,
        Dropdown,
        Toggle,
        Button,
        Payload,
        ReadOnly,
    }

    public sealed class CommandEditField
    {
        public string Id = "";
        public string Label = "";
        public CommandEditFieldKind Kind;
        public string? Value;
        public string[]? Options;
        public string? Hint;
    }

    /// <summary>Builds a JSON-serializable schema for web inline-config editing.</summary>
    public sealed class CommandEditBuilder
    {
        private readonly List<CommandEditField> _fields = new();

        public IReadOnlyList<CommandEditField> Fields => _fields;

        public void Text(string id, string label, Func<string> get, Action<string> set, string? hint = null)
        {
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.Text,
                Value = get() ?? "",
                Hint = hint,
            });
            _callbacks[id] = v => set(v ?? "");
        }

        public void TextArea(string id, string label, Func<string> get, Action<string> set, string? hint = null)
        {
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.TextArea,
                Value = get() ?? "",
                Hint = hint,
            });
            _callbacks[id] = v => set(v ?? "");
        }

        public void Toggle(string id, string label, Func<bool> get, Action<bool> set)
        {
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.Toggle,
                Value = get() ? "true" : "false",
            });
            _callbacks[id] = v => set(string.Equals(v, "true", StringComparison.OrdinalIgnoreCase) || v == "1");
        }

        public void Cycle(string id, string label, string[] options, Func<int> getIndex, Action<int> setIndex)
        {
            int idx = getIndex();
            if (options.Length > 0) idx = ((idx % options.Length) + options.Length) % options.Length;
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.Cycle,
                Value = idx.ToString(),
                Options = options,
            });
            _callbacks[id] = v =>
            {
                if (int.TryParse(v, out int i)) setIndex(i);
            };
        }

        public void Dropdown(string id, string label, string[] options, Func<int> getIndex, Action<int> setIndex)
        {
            int idx = getIndex();
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.Dropdown,
                Value = idx.ToString(),
                Options = options,
            });
            _callbacks[id] = v =>
            {
                if (int.TryParse(v, out int i)) setIndex(i);
            };
        }

        public void ReadOnly(string id, string label, Func<string> get, string? hint = null)
        {
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.ReadOnly,
                Value = get() ?? "",
                Hint = hint,
            });
        }

        /// <summary>Studio-only action hint (not editable from web).</summary>
        public void Button(string id, string label, string hint)
        {
            _fields.Add(new CommandEditField
            {
                Id = id,
                Label = label,
                Kind = CommandEditFieldKind.Button,
                Value = hint,
                Hint = hint,
            });
        }

        public void Payload(Func<string> get, Action<string> set)
        {
            _fields.Add(new CommandEditField
            {
                Id = "__payload__",
                Label = "Payload",
                Kind = CommandEditFieldKind.Payload,
                Value = get() ?? "",
            });
            _callbacks["__payload__"] = v => set(v ?? "");
        }

        private readonly Dictionary<string, Action<string?>> _callbacks = new(StringComparer.Ordinal);

        public void ApplyField(string fieldId, string? value)
        {
            if (_callbacks.TryGetValue(fieldId, out Action<string?>? cb))
                cb(value);
        }

        public string BuildJson()
        {
            var sb = new StringBuilder();
            sb.Append('[');
            for (int i = 0; i < _fields.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var f = _fields[i];
                sb.Append("{\"id\":\"").Append(TimelineJsonHelper.EscapeJsonString(f.Id))
                  .Append("\",\"label\":\"").Append(TimelineJsonHelper.EscapeJsonString(f.Label))
                  .Append("\",\"kind\":\"").Append(f.Kind.ToString().ToLowerInvariant())
                  .Append("\",\"value\":\"").Append(TimelineJsonHelper.EscapeJsonString(f.Value ?? "")).Append('"');
                if (f.Hint != null)
                    sb.Append(",\"hint\":\"").Append(TimelineJsonHelper.EscapeJsonString(f.Hint)).Append('"');
                if (f.Options != null && f.Options.Length > 0)
                {
                    sb.Append(",\"options\":[");
                    for (int o = 0; o < f.Options.Length; o++)
                    {
                        if (o > 0) sb.Append(',');
                        sb.Append('"').Append(TimelineJsonHelper.EscapeJsonString(f.Options[o])).Append('"');
                    }
                    sb.Append(']');
                }
                sb.Append('}');
            }
            sb.Append(']');
            return sb.ToString();
        }
    }
}
