using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>Pose Browser thumbnail capture — the shared session with Pose-specific framing/capture.</summary>
    internal sealed class PoseThumbnailCapture : ThumbnailCaptureSession<PoseGridItem>
    {
        private static readonly GUIContent _gcLoadMainItem = new GUIContent(
            "Load main item",
            "Spawn the pose's main registered item for this thumbnail, then remove it after capture/skip.");

        /// <summary>When true, the overlay shows the main-item toggle (library thumbnail capture only).</summary>
        public bool ShowLoadMainItemOption { get; set; }

        /// <summary>When true, library thumbnail capture loads the pose's main item (if any).</summary>
        public bool LoadMainItem { get; set; } = true;

        /// <summary>Raised when the user toggles <see cref="LoadMainItem"/> in the overlay.</summary>
        public Action? OnLoadMainItemChanged { get; set; }

        protected override string GetDisplayName(PoseGridItem item) => item.DisplayName ?? string.Empty;

        protected override float ScalePx(float value) => PoseBrowserScale.Px(value);

        protected override float AutoCaptureDelaySeconds()
        {
            PoseBrowserConfig.Register(SandboxServices.Config);
            var entry = PoseBrowserConfig.AutoCaptureDelaySeconds;
            return entry == null ? 2f : Mathf.Clamp(entry.Value, 0.5f, 30f);
        }

        protected override Texture2D CaptureScreenArea(Camera camera, Rect screenRect) =>
            PoseDataService.CaptureScreenArea(camera, screenRect);

        protected override float ExtraOverlayControlsHeight() =>
            ShowLoadMainItemOption ? ScalePx(22f) : 0f;

        protected override void DrawExtraOverlayControls()
        {
            if (!ShowLoadMainItemOption)
                return;

            bool next = GUILayout.Toggle(LoadMainItem, _gcLoadMainItem, GUILayout.Height(ScalePx(20f)));
            if (next == LoadMainItem)
                return;

            LoadMainItem = next;
            OnLoadMainItemChanged?.Invoke();
        }
    }
}
