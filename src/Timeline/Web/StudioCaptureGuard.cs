using System.Threading;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Prevents Studio Live JPEG capture from touching the main camera while a Timeline
    /// <c>screenshot</c> command is in progress (avoids empty/corrupt ScreenshotManager output).
    /// </summary>
    internal static class StudioCaptureGuard
    {
        private static int _timelineScreenshotDepth;

        public static bool IsTimelineScreenshotActive => Volatile.Read(ref _timelineScreenshotDepth) > 0;

        public static void EnterTimelineScreenshot()
        {
            Interlocked.Increment(ref _timelineScreenshotDepth);
        }

        public static void ExitTimelineScreenshot()
        {
            int next = Interlocked.Decrement(ref _timelineScreenshotDepth);
            if (next < 0)
                Interlocked.Exchange(ref _timelineScreenshotDepth, 0);
        }
    }
}
