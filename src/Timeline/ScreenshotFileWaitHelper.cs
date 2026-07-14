using System;
using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Threading;
using BepInEx;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>Filesystem + plugin completion helpers for Timeline screenshot commands.</summary>
    internal static class ScreenshotFileWaitHelper
    {
        public const long MinFileBytes = 64;
        public const int MaxCaptureTriggerAttempts = 12;
        public const float CaptureTriggerRetryDelaySeconds = 0.35f;
        public const float PostTriggerWatchSeconds = 20f;
        public const float SlowRetriggerIntervalSeconds = 3f;

        public static bool IsValidScreenshotFile(string? relativePath, out long length)
        {
            length = 0;
            if (string.IsNullOrWhiteSpace(relativePath)) return false;
            string abs = ToAbsolutePath(relativePath);
            try
            {
                if (!File.Exists(abs)) return false;
                length = new FileInfo(abs).Length;
                if (length < MinFileBytes) return false;
                return HasValidImageHeader(abs);
            }
            catch
            {
                return false;
            }
        }

        public static bool IsNewScreenshotFile(string? relativePath, HashSet<string> filesBeforeCapture)
        {
            if (string.IsNullOrWhiteSpace(relativePath)) return false;
            string name = Path.GetFileName(relativePath.Trim().Replace('\\', '/'));
            return name.Length > 0 && !filesBeforeCapture.Contains(name);
        }

        /// <summary>True when <paramref name="relativePath"/> is a file inside <paramref name="saveRelativeDir"/>.</summary>
        public static bool IsScreenshotInSaveDir(string? relativePath, string? saveRelativeDir)
        {
            if (string.IsNullOrWhiteSpace(relativePath) || string.IsNullOrWhiteSpace(saveRelativeDir))
                return true;
            string file = CanonicalizeRelativePath(NormalizeRelativePath(relativePath, saveRelativeDir));
            string dir = CanonicalizeRelativePath(saveRelativeDir);
            if (string.IsNullOrEmpty(dir)) return true;
            return file.StartsWith(dir + "/", StringComparison.OrdinalIgnoreCase);
        }

        /// <summary>Game-relative path with forward slashes and no leading slash (e.g. <c>UserData/cap_paperdoll</c>).</summary>
        public static string CanonicalizeRelativePath(string? path)
        {
            if (string.IsNullOrWhiteSpace(path)) return "";
            string normalized = path.Trim().Replace('\\', '/');
            while (normalized.StartsWith("/", StringComparison.Ordinal))
                normalized = normalized.Substring(1);
            return normalized.TrimEnd('/');
        }

        public static HashSet<string> SnapshotRelativeFiles(string? saveRelativeDir)
        {
            var set = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrWhiteSpace(saveRelativeDir)) return set;
            string absDir = ToAbsolutePath(saveRelativeDir.TrimEnd('/', '\\'));
            try
            {
                if (!Directory.Exists(absDir)) return set;
                foreach (string file in Directory.GetFiles(absDir))
                {
                    string name = Path.GetFileName(file);
                    if (name.Length > 0) set.Add(name);
                }
            }
            catch { }
            return set;
        }

        /// <summary>
        /// Confirms a new screenshot using plugin completion and/or filesystem detection.
        /// Plugin completions for pre-existing files are ignored (already consumed).
        /// </summary>
        public static bool TryResolveNewScreenshot(
            string? saveRelativeDir,
            HashSet<string> filesBeforeCapture,
            Dictionary<string, long> stableSizes,
            out string? relativePath,
            out string source)
        {
            relativePath = null;
            source = "";

            if (ScreenshotPluginInterop.IsScreenshotCompletionApiAvailable
                && ScreenshotPluginInterop.TryConsumeLastCompletedScreenshot(out string? consumed))
            {
                string normalized = CanonicalizeRelativePath(NormalizeRelativePath(consumed, saveRelativeDir));
                if (IsNewScreenshotFile(normalized, filesBeforeCapture)
                    && IsScreenshotInSaveDir(normalized, saveRelativeDir)
                    && IsValidScreenshotFile(normalized, out _))
                {
                    relativePath = normalized;
                    source = "plugin";
                    return true;
                }

                if (!string.IsNullOrWhiteSpace(consumed))
                {
                    SandboxServices.Log.LogWarning(
                        $"Screenshot: ignored plugin completion for wrong folder, non-new, or invalid file \"{consumed}\".");
                }
            }

            if (TryFindNewStableScreenshot(saveRelativeDir, filesBeforeCapture, stableSizes, out string? detected))
            {
                relativePath = detected;
                source = "filesystem";
                return true;
            }

            return false;
        }

        public static bool TryFindNewStableScreenshot(
            string? saveRelativeDir,
            HashSet<string> filesBefore,
            Dictionary<string, long> stableSizes,
            out string? relativePath)
        {
            relativePath = null;
            if (string.IsNullOrWhiteSpace(saveRelativeDir)) return false;
            string absDir = ToAbsolutePath(saveRelativeDir.TrimEnd('/', '\\'));
            if (!Directory.Exists(absDir)) return false;

            string? bestRel = null;
            long bestTicks = 0;
            try
            {
                foreach (string abs in Directory.GetFiles(absDir))
                {
                    string ext = Path.GetExtension(abs).ToLowerInvariant();
                    if (ext != ".png" && ext != ".jpg" && ext != ".jpeg") continue;
                    string name = Path.GetFileName(abs);
                    if (filesBefore.Contains(name)) continue;

                    long len;
                    try { len = new FileInfo(abs).Length; }
                    catch { continue; }
                    if (len < MinFileBytes || !HasValidImageHeader(abs)) continue;

                    if (!stableSizes.TryGetValue(abs, out long prev) || prev != len)
                    {
                        stableSizes[abs] = len;
                        continue;
                    }

                    long ticks = File.GetLastWriteTimeUtc(abs).Ticks;
                    if (ticks >= bestTicks)
                    {
                        bestTicks = ticks;
                        bestRel = CombineRelative(saveRelativeDir, name);
                    }
                }
            }
            catch
            {
                return false;
            }

            if (bestRel == null) return false;
            relativePath = bestRel;
            return true;
        }

        public static IEnumerator WaitForStableFile(string relativePath, float timeoutSeconds = 10f)
        {
            string abs = ToAbsolutePath(relativePath);
            long lastSize = -1;
            int stableFrames = 0;
            float deadline = Time.realtimeSinceStartup + timeoutSeconds;
            while (Time.realtimeSinceStartup < deadline)
            {
                long size = 0;
                bool ok = false;
                try
                {
                    if (File.Exists(abs))
                    {
                        size = new FileInfo(abs).Length;
                        ok = size >= MinFileBytes && HasValidImageHeader(abs);
                    }
                }
                catch { }

                if (ok)
                {
                    if (size == lastSize)
                    {
                        stableFrames++;
                        if (stableFrames >= 2) yield break;
                    }
                    else stableFrames = 0;
                    lastSize = size;
                }
                else
                {
                    stableFrames = 0;
                    lastSize = -1;
                }

                yield return null;
            }
        }

        public static bool TryReadFileBytes(string relativePath, out byte[] bytes, out string contentType)
        {
            bytes = Array.Empty<byte>();
            contentType = "image/png";
            string abs = ToAbsolutePath(relativePath);
            for (int attempt = 0; attempt < 8; attempt++)
            {
                try
                {
                    if (!File.Exists(abs)) return false;
                    long len = new FileInfo(abs).Length;
                    if (len < MinFileBytes || !HasValidImageHeader(abs))
                    {
                        Thread.Sleep(25);
                        continue;
                    }

                    using var stream = new FileStream(abs, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                    bytes = new byte[len];
                    int read = stream.Read(bytes, 0, (int)len);
                    if (read < MinFileBytes) continue;
                    if (read < len) Array.Resize(ref bytes, read);
                    string ext = Path.GetExtension(abs).ToLowerInvariant();
                    contentType = ext == ".jpg" || ext == ".jpeg" ? "image/jpeg" : "image/png";
                    return true;
                }
                catch (IOException)
                {
                    Thread.Sleep(25);
                }
                catch
                {
                    return false;
                }
            }
            return false;
        }

        private static bool HasValidImageHeader(string absolutePath)
        {
            try
            {
                using var stream = new FileStream(absolutePath, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                byte[] header = new byte[8];
                int read = stream.Read(header, 0, header.Length);
                if (read < 3) return false;
                if (header[0] == 0xFF && header[1] == 0xD8 && header[2] == 0xFF)
                    return true;
                if (read >= 8
                    && header[0] == 0x89 && header[1] == 0x50 && header[2] == 0x4E && header[3] == 0x47
                    && header[4] == 0x0D && header[5] == 0x0A && header[6] == 0x1A && header[7] == 0x0A)
                    return true;
                return false;
            }
            catch
            {
                return false;
            }
        }

        private static string NormalizeRelativePath(string path, string? saveRelativeDir)
        {
            string normalized = path.Trim().Replace('\\', '/');
            if (normalized.IndexOf('/') >= 0)
                return CanonicalizeRelativePath(normalized);
            if (!string.IsNullOrWhiteSpace(saveRelativeDir))
                return CombineRelative(saveRelativeDir, normalized);
            return CanonicalizeRelativePath(normalized);
        }

        private static string ToAbsolutePath(string relativePath)
        {
            string rel = CanonicalizeRelativePath(relativePath);
            if (string.IsNullOrEmpty(rel))
                return Paths.GameRootPath;
            return Path.Combine(Paths.GameRootPath, rel.Replace('/', Path.DirectorySeparatorChar));
        }

        private static string CombineRelative(string dir, string fileName)
        {
            string d = CanonicalizeRelativePath(dir);
            return d + "/" + fileName.Trim().Replace('\\', '/');
        }
    }
}
