using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Temporary AI link-folder (session) + save-to-permanent + Duplicate-here materialize.
    /// </summary>
    public partial class PoseBrowserWindow
    {
        private bool _aiLinkFolderActive;
        private bool _aiLinkFolderIsTemp;
        private string _aiLinkFolderTitle = "AI results";
        private readonly List<string> _aiLinkRelativePaths = new List<string>();
        private bool _showSaveAiLinkFolderPopup;
        private string _saveAiLinkFolderName = "AI results";

        public bool AiLinkFolderActive => _aiLinkFolderActive;

        /// <summary>
        /// Open/focus a temporary link-folder of library poses (references only).
        /// </summary>
        public void ShowAiLinkFolder(IEnumerable<string>? paths, string? title = null)
        {
            _aiLinkRelativePaths.Clear();
            var seen = new HashSet<string>(StringComparer.OrdinalIgnoreCase);
            if (paths != null && _dataService != null)
            {
                string root = _dataService.PoseRootPath;
                foreach (var raw in paths)
                {
                    if (string.IsNullOrWhiteSpace(raw)) continue;
                    string rel = NormalizeToLibraryRelative(raw, root);
                    if (string.IsNullOrEmpty(rel) || !seen.Add(rel)) continue;
                    _aiLinkRelativePaths.Add(rel);
                }
            }

            _aiLinkFolderTitle = string.IsNullOrWhiteSpace(title) ? "AI results" : title!.Trim();
            _aiLinkFolderIsTemp = true;
            _aiLinkFolderActive = true;
            _showSaveAiLinkFolderPopup = false;
            _saveAiLinkFolderName = SanitizeFolderName(_aiLinkFolderTitle);

            ClearAiSearchResults();
            if (!isVisible)
                SetVisible(true);

            ActivateAiLinkFolderView();
            _aiUiStatus = _aiLinkRelativePaths.Count == 0
                ? "AI folder empty"
                : $"{_aiLinkRelativePaths.Count} linked poses";
        }

        public void ClearAiLinkFolder()
        {
            _aiLinkFolderActive = false;
            _aiLinkFolderIsTemp = false;
            _aiLinkRelativePaths.Clear();
            _showSaveAiLinkFolderPopup = false;
            if (!_viewAllPosesRecursive && !_browseFavoritesOnly)
            {
                if (_folderTree.SelectedNode != null)
                    LoadFolder(_folderTree.SelectedNode.FullPath);
                else
                    LoadFolder(_folderTree.RootPath);
            }
        }

        private static string NormalizeToLibraryRelative(string raw, string root)
        {
            try
            {
                string full;
                if (Path.IsPathRooted(raw))
                    full = Path.GetFullPath(raw);
                else
                {
                    string key = PoseGroupDatabase.NormalizeMemberPath(raw.Replace('\\', '/'));
                    full = Path.GetFullPath(Path.Combine(root, key.Replace('/', Path.DirectorySeparatorChar)));
                }

                if (!File.Exists(full))
                {
                    // Still return relative key if under root
                    var item = new PoseGridItem { FilePath = full };
                    string relGuess = item.RelativePath(root);
                    return string.IsNullOrEmpty(relGuess) ? "" : relGuess;
                }

                return new PoseGridItem { FilePath = full }.RelativePath(root);
            }
            catch
            {
                return PoseGroupDatabase.NormalizeMemberPath(raw.Replace('\\', '/'));
            }
        }

        private void ActivateAiLinkFolderView()
        {
            StopThumbnailLoading();
            _viewAllPosesRecursive = false;
            _browseFavoritesOnly = false;
            _folderTree.SelectedNode = null;
            ClearTreeFolderActionUi();

            _allItems = BuildLinkItems(_aiLinkRelativePaths);
            foreach (var item in _allItems)
                _tagDb.ApplyToItem(item);
            _groupDb.ApplyMembershipToItems(_allItems);

            ResortPoseItemsInPlace();
            ApplyFilters();
            _gridScroll = Vector2.zero;
            _lastClickedGlobalIndex = -1;
            MaybeStartThumbnailsAfterLoad();
        }

        private List<PoseGridItem> BuildLinkItems(IList<string> relativePaths)
        {
            var list = new List<PoseGridItem>();
            if (_dataService == null || relativePaths == null)
                return list;
            foreach (var rel in relativePaths)
            {
                var item = _dataService.TryCreateLinkItem(rel);
                if (item != null)
                    list.Add(item);
            }
            return list;
        }

        private void DrawAiLinkFolderTreeRow()
        {
            if (_aiLinkRelativePaths.Count == 0 && !_aiLinkFolderActive)
                return;

            bool selected = !IsPickingFolderDestination && _aiLinkFolderActive;
            var style = selected ? _treeNodeSelectedStyle! : _treeNodeStyle!;
            string label = _aiLinkFolderIsTemp
                ? $"🔗 {_aiLinkFolderTitle} (temp)"
                : $"🔗 {_aiLinkFolderTitle}";
            GUI.enabled = !IsPickingFolderDestination;
            if (GUILayout.Button(label, style, PoseBrowserScale.H(22f)))
            {
                _aiLinkFolderActive = true;
                ActivateAiLinkFolderView();
            }
            GUI.enabled = true;
        }

        private void DrawAiLinkFolderActions()
        {
            if (!_aiLinkFolderActive || !_aiLinkFolderIsTemp)
                return;

            GUILayout.BeginVertical(GUI.skin.box, GUILayout.ExpandWidth(true));
            GUILayout.Label($"Temp link folder · {_aiLinkRelativePaths.Count} pose(s)", PoseBrowserScale.MinH(20f));
            GUILayout.BeginHorizontal();
            if (GUILayout.Button("Save as folder…", PoseBrowserScale.H(22f)))
            {
                _showSaveAiLinkFolderPopup = true;
                _saveAiLinkFolderName = SanitizeFolderName(_aiLinkFolderTitle);
            }
            if (GUILayout.Button("Clear", PoseBrowserScale.H(22f)))
                ClearAiLinkFolder();
            GUILayout.EndHorizontal();

            if (_showSaveAiLinkFolderPopup)
            {
                GUILayout.Space(4f);
                GUILayout.Label("Folder name under pose library root:");
                _saveAiLinkFolderName = GUILayout.TextField(_saveAiLinkFolderName ?? "");
                GUILayout.BeginHorizontal();
                if (GUILayout.Button("Save", PoseBrowserScale.H(22f)))
                    SaveAiLinkFolderPermanent();
                if (GUILayout.Button("Cancel", PoseBrowserScale.H(22f)))
                    _showSaveAiLinkFolderPopup = false;
                GUILayout.EndHorizontal();
            }

            GUILayout.EndVertical();
        }

        private void SaveAiLinkFolderPermanent()
        {
            if (_dataService == null) return;
            string name = SanitizeFolderName(_saveAiLinkFolderName);
            if (string.IsNullOrEmpty(name))
            {
                _folderActionError = "Name is empty.";
                return;
            }

            if (!_dataService.TryCreateChildFolder(_folderTree.RootPath, name, out var created, out var err) ||
                string.IsNullOrEmpty(created))
            {
                _folderActionError = err ?? "Could not create folder.";
                return;
            }

            PoseLinkManifest.Save(created!, _aiLinkRelativePaths);
            _aiLinkFolderIsTemp = false;
            _aiLinkFolderActive = false;
            _showSaveAiLinkFolderPopup = false;
            _aiLinkRelativePaths.Clear();
            _folderTree.RefreshAndSelect(created);
            LoadFolder(created!);
            _aiUiStatus = "Saved link folder";
            SandboxServices.Log.LogInfo("[PoseBrowser] Saved AI link folder: " + created);
        }

        private static string SanitizeFolderName(string? name)
        {
            string t = (name ?? "").Trim();
            if (string.IsNullOrEmpty(t)) return "AI results";
            foreach (var c in Path.GetInvalidFileNameChars())
                t = t.Replace(c, '_');
            return t;
        }

        private bool IsCurrentPermanentLinkFolder(out string folderPath)
        {
            folderPath = "";
            if (_aiLinkFolderActive && _aiLinkFolderIsTemp)
                return false;
            if (_viewAllPosesRecursive || _browseFavoritesOnly)
                return false;
            string path = _folderTree.SelectedNode != null
                ? _folderTree.SelectedNode.FullPath
                : _folderTree.RootPath;
            if (string.IsNullOrEmpty(path) || !Directory.Exists(path))
                return false;
            if (!PoseLinkManifest.TryLoad(path, out var links) || links.Count == 0)
                return false;
            folderPath = path;
            return true;
        }

        private void DuplicateLinksHere(IList<PoseGridItem> selected)
        {
            if (_dataService == null || selected == null || selected.Count == 0)
                return;
            if (!IsCurrentPermanentLinkFolder(out var folderPath))
                return;

            var links = selected.Where(i => i.IsPoseLink).ToList();
            if (links.Count == 0)
                return;

            foreach (var link in links)
            {
                var copy = _dataService.CopyPoseFileToFolder(link, folderPath, _tagDb);
                if (copy == null)
                    continue;
                string rel = link.LinkTargetRelativePath ?? link.RelativePath(_dataService.PoseRootPath);
                PoseLinkManifest.RemoveLink(folderPath, rel);
            }

            NotifyLibraryCacheStructureChanged();
            LoadFolder(folderPath);
            _aiUiStatus = "Duplicated here";
        }

        private void RemoveSelectedPoseLinks(IList<PoseGridItem> selected)
        {
            if (_dataService == null || selected == null) return;

            if (_aiLinkFolderActive && _aiLinkFolderIsTemp)
            {
                var remove = new HashSet<string>(
                    selected.Where(i => i.IsPoseLink).Select(i =>
                        i.LinkTargetRelativePath ?? i.RelativePath(_dataService.PoseRootPath)),
                    StringComparer.OrdinalIgnoreCase);
                _aiLinkRelativePaths.RemoveAll(p => remove.Contains(p));
                ActivateAiLinkFolderView();
                return;
            }

            if (!IsCurrentPermanentLinkFolder(out var folderPath))
                return;

            foreach (var link in selected.Where(i => i.IsPoseLink))
            {
                string rel = link.LinkTargetRelativePath ?? link.RelativePath(_dataService.PoseRootPath);
                PoseLinkManifest.RemoveLink(folderPath, rel);
            }

            LoadFolder(folderPath);
        }

        /// <summary>Call when leaving AI temp view via another browse target.</summary>
        private void DeactivateAiLinkFolderViewIfNeeded()
        {
            if (_aiLinkFolderActive)
                _aiLinkFolderActive = false;
        }
    }
}
