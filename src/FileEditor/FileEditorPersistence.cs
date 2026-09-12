using System;
using System.IO;
using System.Text;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>Session state saved to <c>BepInEx/config/com.hs2.sandbox/fileeditor.json</c>.</summary>
    [Serializable]
    internal sealed class FileEditorSessionState
    {
        public float windowX = 360f;
        public float windowY = 90f;
        public float windowW = 900f;
        public float windowH = 620f;

        /// <summary>File-backed tabs to reopen (untitled buffers are not persisted).</summary>
        public string[] openPaths = Array.Empty<string>();

        /// <summary>Per-path manual language override parallel to <see cref="openPaths"/>; -1 = auto.</summary>
        public int[] languages = Array.Empty<int>();

        public int activeIndex;
        public string browserDir = string.Empty;
        public int fontSize = 14;
        public bool showBrowser = true;
    }

    internal static class FileEditorPersistence
    {
        public static string GetDefaultPath()
            => Path.Combine(BepInEx.Paths.ConfigPath, "com.hs2.sandbox", "fileeditor.json");

        public static bool TryLoad(string path, out FileEditorSessionState state)
        {
            state = new FileEditorSessionState();
            if (!File.Exists(path))
                return false;

            try
            {
                string json = File.ReadAllText(path, Encoding.UTF8);
                var parsed = JsonUtility.FromJson<FileEditorSessionState>(json);
                if (parsed == null)
                    return false;

                parsed.openPaths ??= Array.Empty<string>();
                parsed.languages ??= Array.Empty<int>();
                state = parsed;
                return true;
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogWarning($"FileEditor: could not load {path}: {ex.Message}");
                return false;
            }
        }

        public static void Save(string path, FileEditorSessionState state)
        {
            try
            {
                string? dir = Path.GetDirectoryName(path);
                if (!string.IsNullOrEmpty(dir) && !Directory.Exists(dir))
                    Directory.CreateDirectory(dir);

                string json = JsonUtility.ToJson(state, prettyPrint: true);
                string tempPath = path + ".tmp";
                var utf8 = new UTF8Encoding(encoderShouldEmitUTF8Identifier: false);
                File.WriteAllText(tempPath, json, utf8);

                if (File.Exists(path))
                    File.Replace(tempPath, path, null);
                else
                    File.Move(tempPath, path);
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"FileEditor: could not save {path}: {ex.Message}");
            }
        }
    }
}
