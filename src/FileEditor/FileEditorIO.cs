using System;
using System.IO;
using System.Text;

namespace HS2SandboxPlugin
{
    /// <summary>Reads/writes editor documents. UTF-8, EOL preserved, with a hard size cap.</summary>
    internal static class FileEditorIO
    {
        /// <summary>Files larger than this are refused (keeps IMGUI responsive).</summary>
        public const long MaxFileBytes = 2L * 1024 * 1024;

        /// <summary>Above this character count the syntax-highlight overlay is disabled per document.</summary>
        public const int MaxHighlightChars = 16000;

        public static bool TryRead(string path, out FileEditorDocument? doc, out string error)
        {
            doc = null;
            error = string.Empty;
            try
            {
                var info = new FileInfo(path);
                if (!info.Exists)
                {
                    error = "File not found.";
                    return false;
                }

                if (info.Length > MaxFileBytes)
                {
                    error = $"File too large ({info.Length / 1024} KB, limit {MaxFileBytes / 1024} KB).";
                    return false;
                }

                string raw = File.ReadAllText(path); // encoding/BOM auto-detected by the runtime
                string eol = raw.IndexOf("\r\n", StringComparison.Ordinal) >= 0 ? "\r\n" : "\n";
                string content = raw.Replace("\r\n", "\n").Replace('\r', '\n');

                var d = new FileEditorDocument
                {
                    FilePath = path,
                    Content = content,
                    Eol = eol,
                    Dirty = false,
                };
                d.SetLanguageAuto(HighlighterRegistry.DetectFromPath(path));
                doc = d;
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }

        public static bool TryWrite(FileEditorDocument doc, string path, out string error)
        {
            error = string.Empty;
            try
            {
                string toWrite = doc.Eol == "\n" ? doc.Content : doc.Content.Replace("\n", doc.Eol);

                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                File.WriteAllText(path, toWrite, utf8);
                return true;
            }
            catch (Exception ex)
            {
                error = ex.Message;
                return false;
            }
        }
    }
}
