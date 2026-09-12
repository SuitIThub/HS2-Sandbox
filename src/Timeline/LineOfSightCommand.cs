using System;
using System.Collections.Generic;
using Studio;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Sets Studio Line of Sight (eyes look pattern) on the currently selected character(s).
    /// Mode is a key: Front, Follow, Avert, Fixed, Adjust — or an interpolatable string that resolves to one.
    /// </summary>
    public partial class LineOfSightCommand : TimelineCommand
    {
        private const char PayloadSeparator = '\u0001';

        public static readonly string[] ModeKeys = { "Front", "Follow", "Avert", "Fixed", "Adjust" };
        public static readonly string[] WebModeOptions = { "(key / var)", "Front", "Follow", "Avert", "Fixed", "Adjust" };

        private static readonly GUIContent KeyFieldLabel = new GUIContent(
            "Key", "Front, Follow, Avert, Fixed, Adjust, [var], or a string/int variable name");

        public override string TypeId => "line_of_sight";
        public override string GetDisplayLabel() => "Line of Sight";

        private string _modeKey = ModeKeys[0];

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            int selected = IndexOfModeKey(_modeKey);
            if (selected >= 0)
            {
                int next = GUILayout.SelectionGrid(selected, ModeKeys, 5, GUILayout.MinWidth(250));
                if (next != selected && next >= 0 && next < ModeKeys.Length)
                    _modeKey = ModeKeys[next];
            }
            else
            {
                for (int i = 0; i < ModeKeys.Length; i++)
                {
                    if (GUILayout.Button(ModeKeys[i], GUILayout.MinWidth(48)))
                        _modeKey = ModeKeys[i];
                }
            }
            GUILayout.EndHorizontal();

            GUILayout.BeginHorizontal();
            GUILayout.Label(KeyFieldLabel, GUILayout.Width(28));
            _modeKey = GUILayout.TextField(_modeKey ?? "", GUILayout.MinWidth(80), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            if (!TryResolveMode(ctx.Variables, _modeKey ?? "", out int ptn, out string resolved))
            {
                SandboxServices.Log.LogWarning(
                    "Line of Sight: could not resolve '" + (_modeKey ?? "") + "' to a mode" +
                    (resolved.Length > 0 ? " (got '" + resolved + "')" : "") +
                    ". Use Front, Follow, Avert, Fixed, Adjust, 0–4, [var], or a string variable.");
                ctx.PendingResolveCallback = () => Execute(ctx, onComplete);
                return;
            }

            bool any = false;
            int n = 0;
            foreach (OCIChar oci in GetTargetCharacters())
            {
                n++;
                if (StudioCharStateBridge.TrySetLookEyesPtn(oci, ptn))
                    any = true;
            }

            if (n == 0)
            {
                SandboxServices.Log.LogWarning("Line of Sight: no character selected.");
                onComplete();
                return;
            }

            StudioCharStateBridge.TryRefreshLookAtPanel();

            if (!any)
                SandboxServices.Log.LogWarning("Line of Sight: could not set mode '" + resolved + "' on selected character(s).");

            onComplete();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            string key = (_modeKey ?? "").Trim();
            if (key.Length == 0) return "Mode is empty";
            if (TryParseMode(key, out _)) return null;
            if (key.IndexOf('[') >= 0)
            {
                if (vars != null && !vars.IsValidInterpolation(key))
                    return "Unknown variable in mode";
                return null;
            }
            if (vars != null && (vars.HasString(key) || vars.HasInt(key) || vars.HasBool(key)))
                return null;
            return "Unknown mode (Front, Follow, Avert, Fixed, Adjust) or variable";
        }

        public override string SerializePayload()
        {
            return (_modeKey ?? "").Replace(PayloadSeparator.ToString(), "");
        }

        public override void DeserializePayload(string payload)
        {
            _modeKey = ModeKeys[0];
            if (string.IsNullOrEmpty(payload)) return;
            _modeKey = payload;
        }

        private static List<OCIChar> GetTargetCharacters()
        {
            var list = new List<OCIChar>();

            try
            {
                ObjectCtrlInfo[]? selected = Studio.Studio.GetSelectObjectCtrl();
                if (selected != null)
                {
                    for (int i = 0; i < selected.Length; i++)
                    {
                        if (selected[i] is OCIChar oci)
                            StudioCharacterSelection.AddUnique(list, oci);
                    }
                }
            }
            catch
            {
                // ignored
            }

            if (list.Count == 0)
            {
                foreach (OCIChar oci in StudioCharacterSelection.GetSelectedCharacters())
                    StudioCharacterSelection.AddUnique(list, oci);
            }

            if (list.Count == 0)
                StudioCharacterSelection.AddUnique(list, StudioCharStateBridge.TryGetManipulatePanelCharacter());

            return list;
        }

        internal static int IndexOfModeKey(string? key)
        {
            if (key == null || key.Length == 0) return -1;
            string t = key.Trim();
            for (int i = 0; i < ModeKeys.Length; i++)
            {
                if (string.Equals(ModeKeys[i], t, StringComparison.OrdinalIgnoreCase))
                    return i;
            }
            return -1;
        }

        internal static bool TryParseMode(string raw, out int ptn)
        {
            ptn = 0;
            if (string.IsNullOrEmpty(raw)) return false;
            raw = raw.Trim();
            if (raw.Length == 0) return false;

            int named = IndexOfModeKey(raw);
            if (named >= 0)
            {
                ptn = named;
                return true;
            }

            // Follow is labeled Camera in some Studio translations.
            if (string.Equals(raw, "Camera", StringComparison.OrdinalIgnoreCase))
            {
                ptn = 1;
                return true;
            }

            // Legacy key from the first command mapping (index 2 was labeled Anim, but is Avert).
            if (string.Equals(raw, "Anim", StringComparison.OrdinalIgnoreCase))
            {
                ptn = 2;
                return true;
            }

            if (int.TryParse(raw, out int n) && n >= 0 && n <= 4)
            {
                ptn = n;
                return true;
            }

            return false;
        }

        /// <summary>
        /// Literal key, <c>[interpolation]</c>, or a bare string/int variable name (same as other operands).
        /// </summary>
        internal static bool TryResolveMode(TimelineVariableStore vars, string raw, out int ptn, out string resolved)
        {
            ptn = 0;
            resolved = (raw ?? "").Trim();
            if (resolved.Length == 0) return false;

            resolved = StripWrappingQuotes(resolved);
            if (TryParseMode(resolved, out ptn))
                return true;

            string interpolated = StripWrappingQuotes(vars.Interpolate(resolved).Trim());
            if (interpolated.Length > 0 && TryParseMode(interpolated, out ptn))
            {
                resolved = interpolated;
                return true;
            }

            if (resolved.IndexOf('[') < 0 &&
                (vars.HasString(resolved) || vars.HasInt(resolved) || vars.HasBool(resolved)))
            {
                string fromVar = StripWrappingQuotes(vars.ConvertScalarToString(resolved).Trim());
                if (TryParseMode(fromVar, out ptn))
                {
                    resolved = fromVar;
                    return true;
                }
            }

            if (vars.TryResolveIntOperand(raw, out int iv) && iv >= 0 && iv <= 4)
            {
                ptn = iv;
                resolved = iv.ToString();
                return true;
            }

            if (interpolated.Length > 0)
                resolved = interpolated;
            return false;
        }

        private static string StripWrappingQuotes(string s)
        {
            if (s.Length >= 2 &&
                ((s[0] == '"' && s[s.Length - 1] == '"') || (s[0] == '\'' && s[s.Length - 1] == '\'')))
                return s.Substring(1, s.Length - 2).Trim();
            return s;
        }
    }
}
