using System;
using System.IO;
using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class FileEditorWindow
    {
        private string _browserDir = string.Empty;
        private string _listedDir = "\0";
        private string[] _browserDirs = Array.Empty<string>();
        private string[] _browserFiles = Array.Empty<string>();
        private string _browserError = string.Empty;
        private Vector2 _browserScroll;
        private Vector2 _driveScroll;

        private void EnsureBrowserDir()
        {
            if (string.IsNullOrEmpty(_browserDir) || !Directory.Exists(_browserDir))
            {
                _browserDir = SafeDefaultDir();
                _listedDir = "\0";
            }

            if (_listedDir != _browserDir)
                RefreshListing();
        }

        private static string SafeDefaultDir()
        {
            try
            {
                string root = BepInEx.Paths.GameRootPath;
                if (!string.IsNullOrEmpty(root) && Directory.Exists(root))
                    return root;
            }
            catch { /* fall through */ }

            return Directory.GetCurrentDirectory();
        }

        private void NavigateTo(string path)
        {
            _browserDir = path;
            _listedDir = "\0";
            MarkSessionDirty();
        }

        private void RefreshListing()
        {
            try
            {
                _browserDirs = Directory.GetDirectories(_browserDir);
                _browserFiles = Directory.GetFiles(_browserDir);
                Array.Sort(_browserDirs, StringComparer.OrdinalIgnoreCase);
                Array.Sort(_browserFiles, StringComparer.OrdinalIgnoreCase);
                _browserError = string.Empty;
            }
            catch (Exception ex)
            {
                _browserDirs = Array.Empty<string>();
                _browserFiles = Array.Empty<string>();
                _browserError = ex.Message;
            }

            _listedDir = _browserDir;
        }

        private void DrawBrowserPane()
        {
            EnsureBrowserDir();

            GUILayout.BeginVertical(GUI.skin.box, GUILayout.Width(BrowserPaneWidth), GUILayout.ExpandHeight(true));

            GUILayout.BeginHorizontal();
            GUILayout.Label("Files", GUILayout.ExpandWidth(true));
            if (GUILayout.Button("⟳", GUILayout.Width(26f)))
                RefreshListing();
            GUILayout.EndHorizontal();

            DrawDrivesRow();

            GUILayout.BeginHorizontal();
            var parent = SafeParent(_browserDir);
            GUI.enabled = parent != null;
            if (GUILayout.Button("↑", GUILayout.Width(26f)) && parent != null)
                NavigateTo(parent);
            GUI.enabled = true;
            GUILayout.Label(Ellipsize(_browserDir, 30), GUILayout.ExpandWidth(true));
            GUILayout.EndHorizontal();

            _browserScroll = GUILayout.BeginScrollView(_browserScroll, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));

            if (!string.IsNullOrEmpty(_browserError))
                GUILayout.Label("⚠ " + _browserError, GUILayout.ExpandWidth(true));

            foreach (var dir in _browserDirs)
            {
                if (GUILayout.Button("📁 " + LeafName(dir), GUILayout.ExpandWidth(true)))
                {
                    NavigateTo(dir);
                    break;
                }
            }

            foreach (var file in _browserFiles)
            {
                if (GUILayout.Button(LeafName(file), GUILayout.ExpandWidth(true)))
                    OpenFile(file);
            }

            GUILayout.EndScrollView();
            GUILayout.EndVertical();
        }

        private void DrawDrivesRow()
        {
            string[] drives;
            try
            {
                drives = Directory.GetLogicalDrives();
            }
            catch
            {
                return;
            }

            _driveScroll = GUILayout.BeginScrollView(_driveScroll, false, false, GUILayout.Height(26f));
            GUILayout.BeginHorizontal();
            foreach (var drive in drives)
            {
                if (GUILayout.Button(drive, GUILayout.Height(20f)))
                    NavigateTo(drive);
            }
            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();
        }

        private static string? SafeParent(string dir)
        {
            try
            {
                var p = Directory.GetParent(dir);
                return p?.FullName;
            }
            catch
            {
                return null;
            }
        }

        private static string LeafName(string path)
        {
            string name = Path.GetFileName(path);
            return string.IsNullOrEmpty(name) ? path : name;
        }

        private static string Ellipsize(string s, int max)
        {
            if (string.IsNullOrEmpty(s) || s.Length <= max)
                return s;
            return "…" + s.Substring(s.Length - (max - 1));
        }
    }
}
