using System;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>Lazily creates and caches a monospace OS font for the editor (Windows-only game).</summary>
    internal static class FileEditorFonts
    {
        private static Font? _mono;
        private static bool _tried;

        public static Font? Monospace
        {
            get
            {
                if (_tried)
                    return _mono;

                _tried = true;
                try
                {
                    _mono = Font.CreateDynamicFontFromOSFont(
                        new[] { "Consolas", "Courier New", "Lucida Console", "Monaco", "monospace" },
                        14);
                }
                catch (Exception ex)
                {
                    SandboxServices.Log.LogWarning($"FileEditor: monospace font unavailable, using default. {ex.Message}");
                    _mono = null;
                }

                return _mono;
            }
        }
    }
}
