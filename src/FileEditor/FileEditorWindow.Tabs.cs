using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class FileEditorWindow
    {
        private void DrawTabBar()
        {
            GUILayout.BeginHorizontal();

            _tabScroll = GUILayout.BeginScrollView(_tabScroll, false, false, GUILayout.Height(30f), GUILayout.ExpandWidth(true));
            GUILayout.BeginHorizontal();

            int closeRequest = -1;
            for (int i = 0; i < _docs.Count; i++)
            {
                var doc = _docs[i];
                bool selected = i == _active;

                var oldColor = GUI.color;
                if (selected)
                    GUI.color = new Color(0.70f, 0.90f, 1f, 1f);

                string label = (doc.Dirty ? "● " : string.Empty) + doc.DisplayName;
                if (label.Length > 22)
                    label = label.Substring(0, 21) + "…";

                if (GUILayout.Button(label, GUILayout.Height(22f), GUILayout.MinWidth(90f)))
                    _active = i;

                GUI.color = oldColor;

                if (GUILayout.Button("×", GUILayout.Height(22f), GUILayout.Width(22f)))
                    closeRequest = i;
            }

            GUILayout.EndHorizontal();
            GUILayout.EndScrollView();

            if (GUILayout.Button("+", GUILayout.Width(28f), GUILayout.Height(22f)))
                NewDocument();

            GUILayout.EndHorizontal();

            if (closeRequest >= 0)
                RequestCloseTab(closeRequest);
        }

        private void DrawConfirmBar()
        {
            int idx = _confirmCloseIndex;
            if (idx < 0 || idx >= _docs.Count)
            {
                _confirmCloseIndex = -1;
                return;
            }

            GUILayout.BeginHorizontal(GUI.skin.box);
            GUILayout.Label($"Discard unsaved changes to '{_docs[idx].DisplayName}'?", GUILayout.ExpandWidth(true));

            if (!_docs[idx].IsUntitled && GUILayout.Button("Save", GUILayout.Width(70f)))
            {
                int prevActive = _active;
                _active = idx;
                SaveActive();
                _active = prevActive;
                if (!_docs[idx].Dirty)
                    CloseTab(idx);
            }

            if (GUILayout.Button("Discard", GUILayout.Width(80f)))
                CloseTab(idx);

            if (GUILayout.Button("Cancel", GUILayout.Width(70f)))
                _confirmCloseIndex = -1;

            GUILayout.EndHorizontal();
        }
    }
}
