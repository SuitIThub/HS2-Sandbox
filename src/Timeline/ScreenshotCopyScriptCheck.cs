using System;
using System.Collections;
using System.IO;
using BepInEx;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>CopyScript tracking verification for <see cref="ScreenshotCommand"/>.</summary>
    internal static class ScreenshotCopyScriptCheck
    {
        public const int MaxAttemptsPerRound = 3;
        public const float PollIntervalSeconds = 0.5f;
        public const float TrackingWaitSeconds = 25f;

        public static string ToAbsolutePath(string relativePath)
        {
            return Path.Combine(Paths.GameRootPath, relativePath.Trim().Replace('/', Path.DirectorySeparatorChar));
        }

        public static IEnumerator WaitForHealthyTracking(
            CopyScriptApiClient api,
            string relativePath,
            Action<bool, string?> onDone)
        {
            string baseName = Path.GetFileName(relativePath);
            string absPath = ToAbsolutePath(relativePath);
            float deadline = Time.realtimeSinceStartup + TrackingWaitSeconds;
            bool triedAdd = false;

            while (Time.realtimeSinceStartup < deadline)
            {
                TrackedFilesResponse? tracking = null;
                yield return api.GetTrackedFilesAsync(1, r => tracking = r);

                if (TryIsLatestTrackedScreenshot(tracking, baseName, absPath))
                {
                    if (IsHealthy(relativePath))
                    {
                        onDone(true, null);
                        yield break;
                    }

                    onDone(false, "latest match but file on disk is missing or invalid");
                    yield break;
                }

                if (!triedAdd
                    && Time.realtimeSinceStartup >= deadline - TrackingWaitSeconds * 0.4f
                    && ScreenshotFileWaitHelper.IsValidScreenshotFile(relativePath, out _))
                {
                    triedAdd = true;
                    bool added = false;
                    yield return api.AddTrackedFilesAsync(absPath, ok => added = ok);
                    if (!added)
                        SandboxServices.Log.LogWarning($"Screenshot CopyScript: manual add failed for \"{absPath}\".");
                }

                yield return WaitRealtime(PollIntervalSeconds);
            }

            onDone(false, "latest tracked file did not match in time");
        }

        public static IEnumerator CleanupFailedShot(CopyScriptApiClient api, string relativePath)
        {
            string abs = ToAbsolutePath(relativePath);
            yield return api.RemoveTrackedFilesAsync(abs, _ => { });
            try
            {
                if (File.Exists(abs))
                    File.Delete(abs);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning($"Screenshot CopyScript: could not delete \"{relativePath}\": {ex.Message}");
            }

            if (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable)
                ScreenshotPluginInterop.DiscardPendingScreenshotCompletion();
        }

        /// <summary>
        /// True when the newest tracked file (GET count=1) is the screenshot we just captured.
        /// </summary>
        private static bool TryIsLatestTrackedScreenshot(
            TrackedFilesResponse? response,
            string baseName,
            string absolutePath)
        {
            if (response == null || !response.success || response.returned_count <= 0)
                return false;
            if (response.files == null || response.files.Length == 0)
                return false;

            TrackedFile? entry = response.files[0];
            if (entry == null) return false;

            if (string.Equals(entry.original_name, baseName, StringComparison.OrdinalIgnoreCase))
                return true;

            return !string.IsNullOrEmpty(entry.original_path)
                && string.Equals(
                    NormalizePath(entry.original_path),
                    NormalizePath(absolutePath),
                    StringComparison.OrdinalIgnoreCase);
        }

        private static bool IsHealthy(string relativePath)
            => ScreenshotFileWaitHelper.IsValidScreenshotFile(relativePath, out _);

        private static string NormalizePath(string path)
            => path.Trim().Replace('/', Path.DirectorySeparatorChar);

        private static IEnumerator WaitRealtime(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
                yield return null;
        }
    }
}
