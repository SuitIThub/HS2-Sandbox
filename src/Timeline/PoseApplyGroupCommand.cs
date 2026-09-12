using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Applies a Pose Browser pose group by path (the group name, as produced by the group "Copy path"
    /// button — the group id is also accepted) via the Pose Browser plugin's external API. By default the
    /// group is applied to the characters marked in the Studio workspace. When "Characters" is enabled, a
    /// character set is supplied either from a list variable (holding character names) or from an inline
    /// list edited directly in the command. Names are resolved to scene characters and handed to the Pose
    /// Browser, which applies the priority list in all cases. The group path is interpolatable.
    /// </summary>
    public partial class PoseApplyGroupCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';
        private const char ValuesSeparator = '\u0002';

        public override string TypeId => "pose_apply_group";
        public override string GetDisplayLabel() => "Apply Group Pose";

        private string _groupPath = "";
        private bool _useCharacters;
        /// <summary>True = read names from a list variable; false = use the inline list.</summary>
        private bool _fromVariable;
        private string _listVariableName = "";
        private readonly List<TimelineListEntry> _inlineNames = new List<TimelineListEntry>();

        private IReadOnlyList<TimelineListEntry> GetInlineEntries() => _inlineNames;

        private void SetInlineEntries(IReadOnlyList<TimelineListEntry> values)
        {
            TimelineListEntry.Replace(_inlineNames, values);
        }

        private string GetValuesPreview(int maxLength = 40)
        {
            return TimelineListEntry.Preview(_inlineNames, maxLength);
        }

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Group", GUILayout.Width(44));
            _groupPath = GUILayout.TextField(_groupPath ?? "", GUILayout.MinWidth(120), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            _useCharacters = GUILayout.Toggle(_useCharacters, " Characters", GUILayout.Width(96));
            if (_useCharacters)
            {
                if (GUILayout.Button(_fromVariable ? "From variable" : "Inline list", GUILayout.Width(100), GUILayout.Height(18)))
                    _fromVariable = !_fromVariable;

                if (_fromVariable)
                {
                    GUILayout.Label("List var", GUILayout.Width(52));
                    _listVariableName = GUILayout.TextField(_listVariableName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
                }
                else
                {
                    if (GUILayout.Button("Edit list...", GUILayout.Width(70), GUILayout.Height(18)))
                        ctx.OpenListEditor?.Invoke(() => _inlineNames, SetInlineEntries);
                    GUILayout.Label(GetValuesPreview(40), GUILayout.MinWidth(60), GUILayout.ExpandWidth(true), GUILayout.Height(18));
                }
            }
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string path = ctx.Variables.Interpolate(_groupPath ?? "");
            if (string.IsNullOrEmpty(path))
            {
                SandboxServices.Log.LogWarning("Apply Group Pose: group path is empty.");
                onComplete();
                return;
            }

            if (!PoseBrowserInterop.IsAvailable)
            {
                SandboxServices.Log.LogWarning("Apply Group Pose: Pose Browser plugin not found. Install/enable the Pose Browser.");
                onComplete();
                return;
            }

            if (!_useCharacters)
            {
                if (!PoseBrowserInterop.TryApplyGroupPoseByPath(path))
                    SandboxServices.Log.LogWarning(
                        $"Apply Group Pose: could not apply group '{path}' (group not found, or no character marked in the workspace).");
                onComplete();
                return;
            }

            List<string> names;
            if (_fromVariable)
            {
                names = ctx.Variables.GetList((_listVariableName ?? "").Trim());
            }
            else
            {
                names = new List<string>();
                foreach (var e in _inlineNames)
                {
                    if (!e.Enabled) continue;
                    names.Add(ctx.Variables.Interpolate(e.Value ?? ""));
                }
            }

            List<OCIChar> chars = TimelineCharacterLookup.FindByNames(names, out List<string> notFound);
            if (notFound.Count > 0)
                SandboxServices.Log.LogWarning(
                    $"Apply Group Pose: character(s) not found in the scene: {string.Join(", ", notFound.ToArray())}");

            if (chars.Count == 0)
            {
                SandboxServices.Log.LogWarning("Apply Group Pose: no matching characters resolved; nothing applied.");
                onComplete();
                return;
            }

            if (!PoseBrowserInterop.TryApplyGroupPoseByPath(path, chars))
                SandboxServices.Log.LogWarning($"Apply Group Pose: could not apply group '{path}'.");

            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (string.IsNullOrWhiteSpace(_groupPath))
                return "Group path is empty";
            if (vars != null && !vars.IsValidInterpolation(_groupPath ?? ""))
                return "Unknown variable in group path";
            if (_useCharacters && _fromVariable && string.IsNullOrWhiteSpace(_listVariableName))
                return "List variable name is empty";
            return null;
        }

        public override string SerializePayload()
        {
            string Esc(string s) => (s ?? "").Replace(PayloadSeparator.ToString(), "").Replace(ValuesSeparator.ToString(), "");
            string inline = TimelineListEntry.JoinPayload(_inlineNames, ValuesSeparator);
            return Esc(_groupPath) + PayloadSeparator +
                   (_useCharacters ? "1" : "0") + PayloadSeparator +
                   (_fromVariable ? "1" : "0") + PayloadSeparator +
                   Esc(_listVariableName) + PayloadSeparator +
                   inline;
        }

        public override void DeserializePayload(string payload)
        {
            _groupPath = "";
            _useCharacters = false;
            _fromVariable = false;
            _listVariableName = "";
            _inlineNames.Clear();
            if (string.IsNullOrEmpty(payload)) return;

            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 1) _groupPath = p[0] ?? "";
            if (p.Length >= 2) _useCharacters = p[1] == "1";
            if (p.Length >= 3) _fromVariable = p[2] == "1";
            if (p.Length >= 4) _listVariableName = p[3] ?? "";
            if (p.Length >= 5)
                TimelineListEntry.Replace(_inlineNames, TimelineListEntry.SplitPayload(p[4], ValuesSeparator));
        }
    }
}
