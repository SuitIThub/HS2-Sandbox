using System;
using System.Collections;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Triggers a screenshot via the BepInEx ScreenshotManager plugin (GUID: com.bepis.bepinex.screenshotmanager).
    /// Retries the capture trigger when no new file appears, waits indefinitely for a confirmed new file,
    /// and only proceeds without one when the user clicks Continue (logged as a sequence error).
    /// Optional CopyScript Check verifies tracking health and retries up to 3 times per round.
    /// </summary>
    public partial class ScreenshotCommand : TimelineCommand
    {
        private const char PayloadSep = '\u0001';

        public override string TypeId => "screenshot";

        private bool _useAltPath;
        private bool _copyScriptCheck;
        private bool _skipScreenshotDiskCompletionWait;

        public override string GetDisplayLabel()
        {
            if (_copyScriptCheck)
                return "Screenshot CS";
            return "Screenshot";
        }

        public override void DrawInlineConfig(InlineDrawContext ctx)
        {
            GUILayout.BeginHorizontal();
            _useAltPath = GUILayout.Toggle(_useAltPath, "Alt path", GUILayout.Width(72), GUILayout.Height(18));
            GUILayout.Label($"[{ScreenshotPluginInterop.AltPathVariable.Name}]", GUILayout.ExpandWidth(false));
            _copyScriptCheck = GUILayout.Toggle(_copyScriptCheck, "CopyScript Check", GUILayout.Width(118), GUILayout.Height(18));
            GUILayout.FlexibleSpace();
            GUILayout.EndHorizontal();
        }

        public override string? GetValidationError(TimelineVariableStore? vars)
        {
            if (!ScreenshotPluginInterop.IsTakeRenderScreenshotAvailable)
                return "ScreenshotManager plugin not loaded";
            if (_useAltPath && !ScreenshotPluginInterop.IsStaticApiAvailable)
                return "Alt path needs Screenshot plugin path API";
            if (_useAltPath && vars != null && !vars.HasString(ScreenshotPluginInterop.AltPathVariable.Name))
                return $"Set [{ScreenshotPluginInterop.AltPathVariable.Name}] first (SS alt path var)";
            return null;
        }

        public override void Execute(TimelineContext ctx, Action onComplete)
        {
            if (!ScreenshotPluginInterop.IsTakeRenderScreenshotAvailable)
            {
                SandboxServices.Log.LogWarning("ScreenshotManager plugin not loaded (GUID: com.bepis.bepinex.screenshotmanager). Skipping screenshot.");
                onComplete();
                return;
            }

            ctx.Runner.StartCoroutine(ExecuteScreenshotCoroutine(ctx, onComplete));
        }

        private IEnumerator ExecuteScreenshotCoroutine(TimelineContext ctx, Action onComplete)
        {
            StudioCaptureGuard.EnterTimelineScreenshot();
            try
            {
                yield return ExecuteScreenshotCoroutineCore(ctx);
            }
            finally
            {
                StudioCaptureGuard.ExitTimelineScreenshot();
                onComplete();
            }
        }

        private IEnumerator ExecuteScreenshotCoroutineCore(TimelineContext ctx)
        {
            bool swapped = false;
            string? restorePath = null;

            if (_useAltPath && ScreenshotPluginInterop.IsStaticApiAvailable)
            {
                string alt = ctx.Variables.GetString(ScreenshotPluginInterop.AltPathVariable.Name).Trim();
                if (string.IsNullOrEmpty(alt))
                {
                    SandboxServices.Log.LogWarning(
                        $"Screenshot: Alt path enabled but [{ScreenshotPluginInterop.AltPathVariable.Name}] is empty.");
                }
                else
                {
                    restorePath = ScreenshotPluginInterop.TryGetCurrentScreenshotSaveRelativePath();
                    if (restorePath == null)
                    {
                        SandboxServices.Log.LogWarning("Screenshot: Could not read current save path; alt path not applied.");
                    }
                    else if (ScreenshotPluginInterop.TrySetScreenshotSaveRelativePath(alt))
                    {
                        swapped = true;
                    }
                    else
                    {
                        SandboxServices.Log.LogWarning($"Screenshot: SetScreenshotSaveRelativePath failed for alt path \"{alt}\".");
                    }
                }
            }

            string? watchSaveDir = ScreenshotFileWaitHelper.CanonicalizeRelativePath(ResolveWatchSaveDir(ctx, swapped));
            if (string.IsNullOrEmpty(watchSaveDir))
                watchSaveDir = null;

            try
            {
                if (_copyScriptCheck)
                {
                    while (ctx.ApiClient == null)
                    {
                        SandboxServices.Log.LogError("Screenshot CopyScript Check: API client unavailable.");
                        yield return WaitForUserResolve(ctx);
                    }

                    while (true)
                    {
                        if (IsRunStopped(ctx))
                            yield break;

                        bool roundOk = false;
                        yield return RunCopyScriptVerificationRound(ctx, watchSaveDir, ok => roundOk = ok);
                        if (roundOk)
                            break;

                        SandboxServices.Log.LogError(
                            "Screenshot CopyScript Check: round failed after "
                            + ScreenshotCopyScriptCheck.MaxAttemptsPerRound
                            + " attempts. Fix CopyScript/tracking, then click Resolve.");
                        yield return WaitForUserResolve(ctx);
                    }
                }
                else
                {
                    string? completedRelPath = null;
                    yield return CaptureUntilFileReady(ctx, watchSaveDir, path => completedRelPath = path);
                    if (!string.IsNullOrEmpty(completedRelPath))
                        yield return FinalizeSuccessfulCapture(ctx, completedRelPath);
                }
            }
            finally
            {
                ctx.PendingScreenshotAdvanceCallback = null;
                ctx.PendingResolveCallback = null;
            }

            if (swapped && restorePath != null)
            {
                if (!ScreenshotPluginInterop.TrySetScreenshotSaveRelativePath(restorePath))
                    SandboxServices.Log.LogWarning("Screenshot: Failed to restore previous save path.");
            }
        }

        private IEnumerator RunCopyScriptVerificationRound(TimelineContext ctx, string? watchSaveDir, Action<bool> onDone)
        {
            var api = ctx.ApiClient;
            if (api == null)
            {
                onDone(false);
                yield break;
            }

            for (int attempt = 1; attempt <= ScreenshotCopyScriptCheck.MaxAttemptsPerRound; attempt++)
            {
                if (IsRunStopped(ctx))
                {
                    onDone(false);
                    yield break;
                }

                string? completedRelPath = null;
                yield return CaptureUntilFileReady(ctx, watchSaveDir, path => completedRelPath = path);

                if (string.IsNullOrEmpty(completedRelPath))
                {
                    onDone(false);
                    yield break;
                }

                yield return ScreenshotFileWaitHelper.WaitForStableFile(completedRelPath);

                bool healthy = false;
                string? failReason = null;
                yield return ScreenshotCopyScriptCheck.WaitForHealthyTracking(
                    api, completedRelPath, (ok, reason) =>
                    {
                        healthy = ok;
                        failReason = reason;
                    });

                if (healthy)
                {
                    SandboxServices.Log.LogInfo(
                        $"Screenshot CopyScript Check: attempt {attempt}/{ScreenshotCopyScriptCheck.MaxAttemptsPerRound} OK → \"{completedRelPath}\".");
                    yield return FinalizeSuccessfulCapture(ctx, completedRelPath);
                    onDone(true);
                    yield break;
                }

                SandboxServices.Log.LogWarning(
                    $"Screenshot CopyScript Check: attempt {attempt}/{ScreenshotCopyScriptCheck.MaxAttemptsPerRound} failed ({failReason ?? "unknown"}); removing and retrying.");
                yield return ScreenshotCopyScriptCheck.CleanupFailedShot(api, completedRelPath);
            }

            onDone(false);
        }

        private IEnumerator CaptureUntilFileReady(TimelineContext ctx, string? watchSaveDir, Action<string?> onCaptured)
        {
            var filesBefore = ScreenshotFileWaitHelper.SnapshotRelativeFiles(watchSaveDir);
            if (string.IsNullOrWhiteSpace(watchSaveDir))
                SandboxServices.Log.LogWarning("Screenshot: could not resolve save folder for completion watch.");
            else
                SandboxServices.Log.LogInfo($"Screenshot: watching save folder \"{watchSaveDir}\" ({filesBefore.Count} files before capture).");

            if (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable)
                ScreenshotPluginInterop.DiscardPendingScreenshotCompletion();

            _skipScreenshotDiskCompletionWait = false;
            ctx.PendingScreenshotAdvanceCallback = () => { _skipScreenshotDiskCompletionWait = true; };

            string? completedRelPath = null;
            yield return new WaitForEndOfFrame();

            for (int attempt = 1;
                 attempt <= ScreenshotFileWaitHelper.MaxCaptureTriggerAttempts && completedRelPath == null;
                 attempt++)
            {
                if (_skipScreenshotDiskCompletionWait || IsRunStopped(ctx))
                    break;

                if (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable)
                    ScreenshotPluginInterop.DiscardPendingScreenshotCompletion();

                if (!ScreenshotPluginInterop.TryTriggerTakeRenderScreenshot(out IEnumerator? routine))
                {
                    SandboxServices.Log.LogWarning(
                        $"Screenshot: capture trigger failed (attempt {attempt}/{ScreenshotFileWaitHelper.MaxCaptureTriggerAttempts}).");
                }
                else
                {
                    yield return routine;
                    yield return null;
                }

                string? attemptPath = null;
                yield return WaitForConfirmedScreenshot(
                    ctx, watchSaveDir, filesBefore, ScreenshotFileWaitHelper.PostTriggerWatchSeconds,
                    p => attemptPath = p);
                completedRelPath = attemptPath;

                if (completedRelPath != null) break;

                SandboxServices.Log.LogWarning(
                    $"Screenshot: no new file after trigger (attempt {attempt}/{ScreenshotFileWaitHelper.MaxCaptureTriggerAttempts}); retrying.");
                yield return WaitRealtime(ScreenshotFileWaitHelper.CaptureTriggerRetryDelaySeconds);
            }

            float nextSlowRetrigger = Time.realtimeSinceStartup + ScreenshotFileWaitHelper.SlowRetriggerIntervalSeconds;
            while (completedRelPath == null)
            {
                if (_skipScreenshotDiskCompletionWait || IsRunStopped(ctx))
                {
                    if (IsRunStopped(ctx))
                        SandboxServices.Log.LogInfo("Screenshot: run stopped while waiting for capture.");
                    else
                        SandboxServices.Log.LogError(
                            "Screenshot: continuing WITHOUT a confirmed capture — CopyScript sequence may be missing a file.");
                    break;
                }

                if (ScreenshotPluginInterop.TryIsCaptureInProgress())
                {
                    yield return null;
                    continue;
                }

                if (Time.realtimeSinceStartup >= nextSlowRetrigger)
                {
                    if (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable)
                        ScreenshotPluginInterop.DiscardPendingScreenshotCompletion();
                    if (ScreenshotPluginInterop.TryTriggerTakeRenderScreenshot(out IEnumerator? slowRoutine))
                        yield return slowRoutine;
                    else
                        SandboxServices.Log.LogWarning("Screenshot: slow retrigger failed; will retry.");
                    nextSlowRetrigger = Time.realtimeSinceStartup + ScreenshotFileWaitHelper.SlowRetriggerIntervalSeconds;
                    yield return null;
                    continue;
                }

                string? pollPath = null;
                yield return WaitForConfirmedScreenshot(ctx, watchSaveDir, filesBefore, 0.5f, p => pollPath = p);
                completedRelPath = pollPath;
            }

            onCaptured(completedRelPath);
        }

        private static IEnumerator FinalizeSuccessfulCapture(TimelineContext ctx, string completedRelPath)
        {
            StudioLiveCapture.NotifyScreenshotFileReady(completedRelPath);
            yield break;
        }

        private static IEnumerator WaitForUserResolve(TimelineContext ctx)
        {
            bool resolved = false;
            ctx.PendingResolveCallback = () =>
            {
                WindowsInput.SimulateMouseClickAt(0, 0, 0);
                resolved = true;
            };
            while (!resolved && !IsRunStopped(ctx))
                yield return null;
            ctx.PendingResolveCallback = null;
        }

        public override string SerializePayload()
        {
            return (_useAltPath ? "1" : "0") + PayloadSep + (_copyScriptCheck ? "1" : "0");
        }

        public override void DeserializePayload(string payload)
        {
            _useAltPath = false;
            _copyScriptCheck = false;
            if (string.IsNullOrEmpty(payload)) return;

            string trimmed = payload.Trim();
            if (trimmed == "1")
            {
                _useAltPath = true;
                return;
            }

            string[] parts = trimmed.Split(PayloadSep);
            if (parts.Length >= 1)
                _useAltPath = parts[0].Trim() == "1";
            if (parts.Length >= 2)
                _copyScriptCheck = parts[1].Trim() == "1";
        }

        private static string? ResolveWatchSaveDir(TimelineContext ctx, bool swappedToAlt)
        {
            if (swappedToAlt)
            {
                string alt = ctx.Variables.GetString(ScreenshotPluginInterop.AltPathVariable.Name).Trim();
                if (!string.IsNullOrEmpty(alt))
                    return alt;
            }
            return ScreenshotPluginInterop.TryGetCurrentScreenshotSaveRelativePath();
        }

        private static bool IsRunStopped(TimelineContext ctx) => ctx.IsStopRequested?.Invoke() == true;

        private static IEnumerator WaitForConfirmedScreenshot(
            TimelineContext ctx,
            string? saveDir,
            HashSet<string> filesBefore,
            float maxSeconds,
            Action<string?> onResolved)
        {
            var stableSizes = new Dictionary<string, long>(StringComparer.OrdinalIgnoreCase);
            float deadline = maxSeconds > 0f
                ? Time.realtimeSinceStartup + maxSeconds
                : float.PositiveInfinity;

            while (Time.realtimeSinceStartup < deadline)
            {
                if (IsRunStopped(ctx))
                {
                    onResolved(null);
                    yield break;
                }

                if (ScreenshotFileWaitHelper.TryResolveNewScreenshot(
                        saveDir, filesBefore, stableSizes, out string? found, out string source))
                {
                    SandboxServices.Log.LogInfo($"Screenshot: confirmed via {source} → \"{found}\"");
                    onResolved(found);
                    yield break;
                }

                yield return null;
            }

            onResolved(null);
        }

        private static IEnumerator WaitRealtime(float seconds)
        {
            float end = Time.realtimeSinceStartup + seconds;
            while (Time.realtimeSinceStartup < end)
                yield return null;
        }
    }
}
