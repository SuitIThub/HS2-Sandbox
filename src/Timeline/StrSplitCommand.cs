using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Splits a source string into parts using a separator, and stores the parts in a list variable.
    /// Source and separator both support variable interpolation (e.g. <c>{myVar}</c>). When the separator is
    /// empty, the whole source becomes a single list element.
    /// </summary>
    public partial class StrSplitCommand : TimelineCommand
    {
        private const char Sep = (char)1;

        public override string TypeId => "str_split";
        public override string GetDisplayLabel() => "Str Split";

        private string _source = "";
        private string _separator = "";
        private string _listVariableName = "";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Source", GUILayout.Width(60));
            _source = GUILayout.TextField(_source ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("Separator", GUILayout.Width(60));
            _separator = GUILayout.TextField(_separator ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label("List var", GUILayout.Width(60));
            _listVariableName = GUILayout.TextField(_listVariableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string listName = (_listVariableName ?? "").Trim();
            if (string.IsNullOrEmpty(listName))
            {
                SandboxServices.Log.LogWarning("StrSplit: list variable name is empty.");
                onComplete();
                return;
            }

            string source = ctx.Variables.Interpolate(_source ?? "");
            string separator = ctx.Variables.Interpolate(_separator ?? "");
            ctx.Variables.SetList(listName, SplitBy(source, separator));
            onComplete();
        }

        public override void SimulateVariableEffects(TimelineVariableStore store)
        {
            string listName = (_listVariableName ?? "").Trim();
            if (string.IsNullOrEmpty(listName)) return;
            string source = store.Interpolate(_source ?? "");
            string separator = store.Interpolate(_separator ?? "");
            store.SetList(listName, SplitBy(source, separator));
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_listVariableName)) return "List variable name is empty";
            if (vars != null)
            {
                if (!vars.IsValidInterpolation(_source ?? "")) return "Unknown variable in source";
                if (!vars.IsValidInterpolation(_separator ?? "")) return "Unknown variable in separator";
            }
            return null;
        }

        public override string SerializePayload()
        {
            string Esc(string s) => (s ?? "").Replace(Sep.ToString(), "");
            return Esc(_source) + Sep + Esc(_separator) + Sep + Esc(_listVariableName);
        }

        public override void DeserializePayload(string payload)
        {
            _source = "";
            _separator = "";
            _listVariableName = "";
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(Sep);
            if (p.Length >= 1) _source = p[0] ?? "";
            if (p.Length >= 2) _separator = p[1] ?? "";
            if (p.Length >= 3) _listVariableName = p[2] ?? "";
        }

        private static List<string> SplitBy(string source, string separator)
        {
            source = source ?? "";
            if (string.IsNullOrEmpty(separator))
                return new List<string> { source };
            return new List<string>(source.Split(new[] { separator }, StringSplitOptions.None));
        }
    }
}
