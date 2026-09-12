using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class FileEditorWindow
    {
        private void MarkSessionDirty()
        {
            _sessionDirty = true;
            _nextSessionSaveAt = Time.unscaledTime + 0.75f;
        }

        private void LoadSession()
        {
            if (!FileEditorPersistence.TryLoad(_savePath, out FileEditorSessionState state))
                return;

            if (state.windowW > 0f && state.windowH > 0f)
            {
                windowRect = new Rect(
                    state.windowX,
                    state.windowY,
                    Mathf.Clamp(state.windowW, MinWidth, MaxWidth),
                    Mathf.Clamp(state.windowH, MinHeight, MaxHeight));
            }

            _fontSize = Mathf.Clamp(state.fontSize, MinFontSize, MaxFontSize);
            _showBrowser = state.showBrowser;
            if (!string.IsNullOrEmpty(state.browserDir))
                _browserDir = state.browserDir;

            for (int i = 0; i < state.openPaths.Length; i++)
            {
                string path = state.openPaths[i];
                if (string.IsNullOrEmpty(path))
                    continue;

                if (!FileEditorIO.TryRead(path, out FileEditorDocument? doc, out _) || doc == null)
                    continue; // dropped: missing or unreadable

                int langCode = i < state.languages.Length ? state.languages[i] : -1;
                if (langCode >= 0)
                    doc.SetLanguageManual((EditorLanguage)langCode);

                _docs.Add(doc);
            }

            _active = Mathf.Clamp(state.activeIndex, 0, Mathf.Max(0, _docs.Count - 1));
        }

        private void SaveSession()
        {
            var paths = new List<string>(_docs.Count);
            var langs = new List<int>(_docs.Count);
            int savedActive = 0;

            for (int i = 0; i < _docs.Count; i++)
            {
                var doc = _docs[i];
                if (doc.IsUntitled)
                    continue; // untitled buffers are not persisted

                if (i == _active)
                    savedActive = paths.Count;

                paths.Add(doc.FilePath);
                langs.Add(doc.LanguageAuto ? -1 : (int)doc.Language);
            }

            var state = new FileEditorSessionState
            {
                windowX = windowRect.x,
                windowY = windowRect.y,
                windowW = windowRect.width,
                windowH = windowRect.height,
                openPaths = paths.ToArray(),
                languages = langs.ToArray(),
                activeIndex = savedActive,
                browserDir = _browserDir,
                fontSize = _fontSize,
                showBrowser = _showBrowser,
            };

            FileEditorPersistence.Save(_savePath, state);
            _sessionDirty = false;
        }
    }
}
