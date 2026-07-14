using System.Globalization;
using BepInEx.Configuration;
using UnityEngine;

namespace HS2SandboxPlugin.WorkspaceTreeLock
{
    /// <summary>
    /// Persists the Studio workspace window's on-screen position across sessions.
    /// Studio itself always spawns the window at its default spot, so the panel is
    /// re-positioned every launch. This component restores the last saved
    /// <see cref="RectTransform.anchoredPosition"/> once the window exists and writes it
    /// back to the BepInEx config whenever the user drags it.
    /// </summary>
    internal sealed class WorkspaceTreeLockWindowPosition : MonoBehaviour
    {
        // How often to look for the window / check for drag changes. Cheap; keeps disk writes rare.
        private const float PollInterval = 0.5f;
        private const float MoveEpsilonSqr = 0.01f;

        /// <summary>
        /// Movable workspace window panels for the known Studio UI variants. These are the
        /// <c>ObjectTreeContentPaths</c> from <see cref="WorkspaceTreeLockInput"/> trimmed to the
        /// draggable panel (the direct canvas child that contains the scroll view).
        /// </summary>
        private static readonly string[] WorkspaceWindowPaths =
        {
            "StudioScene/Canvas Object List/Image Bar",
            "StudioScene/Canvas Work Space/Image Bar",
            "StudioScene/CanvasWorkSpace/Image Bar",
        };

        private static ConfigEntry<string>? _savedPosition;

        private RectTransform? _window;
        private bool _restored;
        private Vector2 _lastKnownPosition;
        private float _nextPoll;

        internal static void EnsureConfig()
        {
            _savedPosition ??= SandboxServices.Config.Bind(
                "Workspace Window",
                "Position",
                string.Empty,
                "Persisted position (anchoredPosition \"x,y\") of the Studio workspace window. Managed automatically; edit only if the window ends up off-screen.");
        }

        private void Update()
        {
            if (Time.unscaledTime < _nextPoll)
                return;

            _nextPoll = Time.unscaledTime + PollInterval;

            // Unity-null check: covers both "not created yet" and "destroyed since last poll".
            if (_window == null)
            {
                _restored = false;
                _window = FindWorkspaceWindow();
                if (_window == null)
                    return;
            }

            if (!_restored)
            {
                RestorePosition(_window);
                _lastKnownPosition = _window.anchoredPosition;
                _restored = true;
                return;
            }

            Vector2 current = _window.anchoredPosition;
            if ((current - _lastKnownPosition).sqrMagnitude <= MoveEpsilonSqr)
                return;

            _lastKnownPosition = current;
            SavePosition(current);
        }

        private static RectTransform? FindWorkspaceWindow()
        {
            for (int i = 0; i < WorkspaceWindowPaths.Length; i++)
            {
                GameObject? go = GameObject.Find(WorkspaceWindowPaths[i]);
                if (go != null && go.transform is RectTransform rt)
                    return rt;
            }

            return null;
        }

        private static void RestorePosition(RectTransform window)
        {
            if (_savedPosition == null || !TryParsePosition(_savedPosition.Value, out Vector2 pos))
                return;

            window.anchoredPosition = pos;
            SandboxServices.Log.LogInfo($"Workspace window: restored saved position {pos}.");
        }

        private static void SavePosition(Vector2 pos)
        {
            if (_savedPosition == null)
                return;

            // Writing the value auto-persists (BepInEx SaveOnConfigSet). Poll throttling keeps this rare.
            _savedPosition.Value =
                pos.x.ToString("R", CultureInfo.InvariantCulture) + "," +
                pos.y.ToString("R", CultureInfo.InvariantCulture);
        }

        private static bool TryParsePosition(string? raw, out Vector2 pos)
        {
            pos = Vector2.zero;
            if (string.IsNullOrEmpty(raw))
                return false;

            string[] parts = raw!.Split(',');
            if (parts.Length != 2)
                return false;

            if (!float.TryParse(parts[0], NumberStyles.Float, CultureInfo.InvariantCulture, out float x) ||
                !float.TryParse(parts[1], NumberStyles.Float, CultureInfo.InvariantCulture, out float y))
                return false;

            pos = new Vector2(x, y);
            return true;
        }
    }
}
