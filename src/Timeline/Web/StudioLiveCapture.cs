using System;
using System.IO;
using System.Threading;
using BepInEx;
using UnityEngine;

namespace HS2SandboxPlugin
{
    internal enum StudioViewMode
    {
        Live,
        ScreenshotFollow,
    }

    /// <summary>MJPEG live capture, on-demand snapshot, and screenshot-follow from Timeline screenshot commands.</summary>
    internal static class StudioLiveCapture
    {
        private static int _viewerCount;
        private static int _mjpegStreamCount;
        private static StudioViewMode _mode = StudioViewMode.Live;
        private static string? _lastScreenshotRelativePath;
        private static long _lastScreenshotTimestamp;
        private static byte[]? _lastSnapshotJpeg;
        private static byte[]? _liveJpeg;
        private static int _liveJpegVersion;
        private static readonly object _liveJpegLock = new();
        private static float _nextLiveCaptureTime;
        private static float _lastFrameTime;
        private static int _framesThisSecond;
        private static int _reportedFps;

        public static event Action<string>? OnScreenshotReady;

        public static StudioViewMode Mode
        {
            get => _mode;
            set => _mode = value;
        }

        public static int ViewerCount => _viewerCount;

        public static void SetViewerCount(int count) => _viewerCount = Math.Max(0, count);

        public static void OnMjpegStreamOpened() => Interlocked.Increment(ref _mjpegStreamCount);

        public static void OnMjpegStreamClosed()
        {
            if (Interlocked.Decrement(ref _mjpegStreamCount) < 0)
                Interlocked.Exchange(ref _mjpegStreamCount, 0);
        }

        public static int MjpegStreamCount => Volatile.Read(ref _mjpegStreamCount);

        private static bool HasLiveConsumers =>
            _viewerCount > 0 || Volatile.Read(ref _mjpegStreamCount) > 0;

        public static bool ShouldCaptureLive =>
            _mode == StudioViewMode.Live
            && HasLiveConsumers
            && !StudioCaptureGuard.IsTimelineScreenshotActive;

        /// <summary>Capture at most one MJPEG frame per Unity frame (main thread only).</summary>
        public static void TickLiveFrame(TimelineWebConfig config)
        {
            if (!ShouldCaptureLive) return;

            float now = Time.realtimeSinceStartup;
            StudioPreset preset = config.GetActivePreset();
            float interval = 1f / Math.Max(1, preset.Fps);
            if (now < _nextLiveCaptureTime) return;
            _nextLiveCaptureTime = now + interval;

            byte[]? jpeg = CaptureJpegFrame(config);
            if (jpeg == null || jpeg.Length == 0) return;

            lock (_liveJpegLock)
            {
                _liveJpeg = jpeg;
                _liveJpegVersion++;
            }
        }

        public static bool TryCopyLiveJpeg(int afterVersion, out byte[] jpeg, out int version)
        {
            lock (_liveJpegLock)
            {
                jpeg = _liveJpeg ?? Array.Empty<byte>();
                version = _liveJpegVersion;
            }
            return jpeg.Length > 0 && version > afterVersion;
        }

        private static bool CanUseMainCameraForWebCapture =>
            !StudioCaptureGuard.IsTimelineScreenshotActive;

        private static Camera? FindCaptureCamera()
        {
            Camera? cam = Camera.main;
            if (cam != null && cam.enabled && cam.gameObject.activeInHierarchy)
                return cam;

            Camera? best = null;
            float bestDepth = float.MinValue;
            foreach (Camera c in Camera.allCameras)
            {
                if (c == null || !c.enabled || !c.gameObject.activeInHierarchy) continue;
                if (c.depth > bestDepth)
                {
                    bestDepth = c.depth;
                    best = c;
                }
            }
            return best;
        }

        public static void NotifyScreenshotFileReady(string? relativePath)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return;
            if (!ScreenshotFileWaitHelper.IsValidScreenshotFile(relativePath, out long bytes))
            {
                SandboxServices.Log.LogWarning(
                    $"StudioLiveCapture: ignoring screenshot notification for empty/missing file \"{relativePath}\" ({bytes} bytes).");
                return;
            }
            _lastScreenshotRelativePath = relativePath.Trim().Replace('\\', '/');
            _lastScreenshotTimestamp = DateTimeOffset.UtcNow.ToUnixTimeMilliseconds();
            string json = BuildScreenshotEventJson();
            TimelineMainThreadQueue.Enqueue(() => TimelineWebServer.BroadcastEvent("screenshot:new", json));
            OnScreenshotReady?.Invoke(json);
        }

        public static string BuildScreenshotEventJson()
        {
            return "{\"relativePath\":\"" + TimelineJsonHelper.EscapeJsonString(_lastScreenshotRelativePath ?? "")
                 + "\",\"timestamp\":" + _lastScreenshotTimestamp
                 + ",\"url\":\"/api/studio/screenshot-latest?t=" + _lastScreenshotTimestamp + "\"}";
        }

        public static bool TryReadScreenshotLatest(out byte[] bytes, out string contentType)
        {
            bytes = Array.Empty<byte>();
            contentType = "image/png";
            string? rel = _lastScreenshotRelativePath;
            if (string.IsNullOrEmpty(rel)) return false;
            return ScreenshotFileWaitHelper.TryReadFileBytes(rel, out bytes, out contentType);
        }

        public static byte[]? CaptureJpegFrame(TimelineWebConfig config, bool highRes = false)
        {
            if (!CanUseMainCameraForWebCapture)
                return null;

            Camera? cam = FindCaptureCamera();
            if (cam == null) return null;

            StudioPreset preset = config.GetActivePreset();
            int w = highRes ? Screen.width : preset.Width;
            int h = highRes ? Screen.height : preset.Height;
            int quality = highRes ? 85 : preset.JpegQuality;

            RenderTexture? rt = null;
            RenderTexture? prevTarget = null;
            RenderTexture? prevActive = null;
            Texture2D? tex = null;
            try
            {
                if (!CanUseMainCameraForWebCapture)
                    return null;

                rt = RenderTexture.GetTemporary(w, h, 24);
                prevTarget = cam.targetTexture;
                prevActive = RenderTexture.active;

                cam.targetTexture = rt;
                cam.Render();
                RenderTexture.active = rt;

                tex = new Texture2D(w, h, TextureFormat.RGB24, false);
                tex.ReadPixels(new Rect(0, 0, w, h), 0, 0, false);
                tex.Apply();

                byte[] jpeg = tex.EncodeToJPG(quality);

                float now = Time.realtimeSinceStartup;
                if (now - _lastFrameTime >= 1f)
                {
                    _reportedFps = _framesThisSecond;
                    _framesThisSecond = 0;
                    _lastFrameTime = now;
                }
                _framesThisSecond++;
                return jpeg;
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning($"StudioLiveCapture: {ex.Message}");
                return null;
            }
            finally
            {
                if (cam != null)
                    cam.targetTexture = prevTarget;
                RenderTexture.active = prevActive;
                if (tex != null)
                    UnityEngine.Object.Destroy(tex);
                if (rt != null)
                    RenderTexture.ReleaseTemporary(rt);
            }
        }

        public static void CaptureSnapshot(TimelineWebConfig config)
        {
            _lastSnapshotJpeg = CaptureJpegFrame(config, highRes: true);
        }

        public static byte[]? GetLastSnapshot() => _lastSnapshotJpeg;

        public static int ReportedFps => _reportedFps;

        public static string BuildStatusJson(TimelineWebConfig config)
        {
            var preset = config.GetActivePreset();
            return "{\"mode\":\"" + (_mode == StudioViewMode.Live ? "live" : "screenshot-follow")
                 + "\",\"viewers\":" + _viewerCount
                 + ",\"fps\":" + _reportedFps
                 + ",\"width\":" + preset.Width
                 + ",\"height\":" + preset.Height
                 + ",\"capturing\":" + (ShouldCaptureLive ? "true" : "false")
                 + ",\"screenshotCompletionAvailable\":" + (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable ? "true" : "false")
                 + ",\"lastScreenshot\":" + (_lastScreenshotRelativePath != null
                     ? "{\"relativePath\":\"" + TimelineJsonHelper.EscapeJsonString(_lastScreenshotRelativePath) + "\",\"timestamp\":" + _lastScreenshotTimestamp + "}"
                     : "null")
                 + "}";
        }
    }
}
