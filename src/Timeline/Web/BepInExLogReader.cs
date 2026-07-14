using System;
using System.IO;
using System.Text;
using BepInEx;

namespace HS2SandboxPlugin
{
    /// <summary>Reads the Unity game log (<c>output_log.txt</c>) or BepInEx log with shared read access.</summary>
    internal static class BepInExLogReader
    {
        private const int MaxInitialBytes = 8 * 1024 * 1024;
        private static string? _resolvedLogPath;

        public static string LogFilePath => ResolveLogFilePath();

        private static string ResolveLogFilePath()
        {
            if (_resolvedLogPath != null && File.Exists(_resolvedLogPath))
                return _resolvedLogPath;

            string[] candidates =
            {
                Path.Combine(Paths.GameRootPath, "output_log.txt"),
                Path.Combine(Paths.BepInExRootPath, "LogOutput.log"),
                Path.Combine(Paths.GameRootPath, "BepInEx", "LogOutput.log"),
            };

            foreach (string path in candidates)
            {
                if (File.Exists(path))
                {
                    _resolvedLogPath = path;
                    return path;
                }
            }

            return candidates[0];
        }

        public struct LogSnapshot
        {
            public string Text;
            public long TotalBytes;
            public long StartOffset;
            public bool Truncated;
            public bool FileMissing;
            public string? Error;
        }

        public static LogSnapshot Read(long fromOffset = 0, bool allowTruncate = true)
        {
            string path = LogFilePath;
            if (!File.Exists(path))
            {
                return new LogSnapshot
                {
                    Text = "",
                    TotalBytes = 0,
                    StartOffset = 0,
                    FileMissing = true,
                    Error = "Log file not found (expected output_log.txt in game folder). Path tried: " + path,
                };
            }

            _resolvedLogPath = path;

            try
            {
                using var fs = new FileStream(path, FileMode.Open, FileAccess.Read, FileShare.ReadWrite);
                long total = fs.Length;
                if (total == 0)
                {
                    return new LogSnapshot { Text = "", TotalBytes = 0, StartOffset = 0 };
                }

                if (fromOffset > total)
                    fromOffset = 0;

                long readStart = fromOffset;
                bool truncated = false;

                if (fromOffset == 0 && allowTruncate && total > MaxInitialBytes)
                {
                    readStart = total - MaxInitialBytes;
                    truncated = true;
                }

                fs.Seek(readStart, SeekOrigin.Begin);
                int toRead = (int)Math.Min(int.MaxValue, total - readStart);
                var buf = new byte[toRead];
                int read = 0;
                while (read < toRead)
                {
                    int n = fs.Read(buf, read, toRead - read);
                    if (n <= 0) break;
                    read += n;
                }

                string text = Encoding.UTF8.GetString(buf, 0, read);
                if (truncated)
                    text = $"[… log truncated — showing last {MaxInitialBytes / (1024 * 1024)} MB of {total} bytes …]\n" + text;

                return new LogSnapshot
                {
                    Text = text,
                    TotalBytes = total,
                    StartOffset = readStart,
                    Truncated = truncated,
                };
            }
            catch (Exception ex)
            {
                return new LogSnapshot
                {
                    Text = "",
                    TotalBytes = 0,
                    StartOffset = fromOffset,
                    Error = ex.Message,
                };
            }
        }
    }
}
