using System;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Applies a pose from the Pose Browser by path (relative to <c>studio/pose</c>, or absolute) via the
    /// Pose Browser plugin's external API. By default the pose is applied to the characters marked in the
    /// Studio workspace; when "Character" is enabled, the command looks up a single character by name
    /// (interpolatable) and applies the pose to that character only. The path field is interpolatable.
    /// Use the "Copy path" button in the Pose Browser to obtain a pose's path.
    /// </summary>
    public partial class PoseApplyCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';

        public override string TypeId => "pose_apply";
        public override string GetDisplayLabel() => "Apply Pose";

        private string _path = "";
        private bool _useCharacter;
        private string _characterName = "";

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            GUILayout.Label("Path", GUILayout.Width(36));
            _path = GUILayout.TextField(_path ?? "", GUILayout.MinWidth(120), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            _useCharacter = GUILayout.Toggle(_useCharacter, " Character", GUILayout.Width(90));
            if (_useCharacter)
            {
                GUILayout.Label("Name", GUILayout.Width(40));
                _characterName = GUILayout.TextField(_characterName ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            }
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            string path = ctx.Variables.Interpolate(_path ?? "");
            if (string.IsNullOrEmpty(path))
            {
                SandboxServices.Log.LogWarning("Apply Pose: path is empty.");
                onComplete();
                return;
            }

            if (!PoseBrowserInterop.IsAvailable)
            {
                SandboxServices.Log.LogWarning("Apply Pose: Pose Browser plugin not found. Install/enable the Pose Browser.");
                onComplete();
                return;
            }

            if (_useCharacter)
            {
                string name = ctx.Variables.Interpolate(_characterName ?? "").Trim();
                if (name.Length == 0)
                {
                    SandboxServices.Log.LogWarning("Apply Pose: character name is empty.");
                    onComplete();
                    return;
                }

                OCIChar? oci = TimelineCharacterLookup.FindByName(name);
                if (oci == null)
                {
                    SandboxServices.Log.LogWarning($"Apply Pose: no character named '{name}' found in the scene.");
                    onComplete();
                    return;
                }

                if (!PoseBrowserInterop.TryApplyPoseByPath(path, oci))
                    SandboxServices.Log.LogWarning($"Apply Pose: could not apply pose '{path}' to character '{name}'.");
            }
            else if (!PoseBrowserInterop.TryApplyPoseByPath(path))
            {
                SandboxServices.Log.LogWarning(
                    $"Apply Pose: could not apply pose '{path}' (pose not found, or no character marked in the workspace).");
            }

            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (vars != null && !vars.IsValidInterpolation(_path ?? ""))
                return "Unknown variable in path";
            if (_useCharacter && vars != null && !vars.IsValidInterpolation(_characterName ?? ""))
                return "Unknown variable in character name";
            return null;
        }

        public override string SerializePayload()
        {
            string Esc(string s) => (s ?? "").Replace(PayloadSeparator.ToString(), "");
            return Esc(_path) + PayloadSeparator + (_useCharacter ? "1" : "0") + PayloadSeparator + Esc(_characterName);
        }

        public override void DeserializePayload(string payload)
        {
            _path = "";
            _useCharacter = false;
            _characterName = "";
            if (string.IsNullOrEmpty(payload)) return;
            string[] p = payload.Split(PayloadSeparator);
            if (p.Length >= 1) _path = p[0] ?? "";
            if (p.Length >= 2) _useCharacter = p[1] == "1";
            if (p.Length >= 3) _characterName = p[2] ?? "";
        }
    }
}
