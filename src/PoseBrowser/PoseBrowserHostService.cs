using System;
using System.Collections.Generic;
using System.IO;
using Studio;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Headless Pose Browser host for StudioAI (Stage 5a). Works without a visible window
    /// when a <see cref="PoseDataService"/> has been registered (plugin Start).
    /// Apply still prefers <see cref="PoseBrowserExternalApi.ActiveInstance"/> when present.
    /// </summary>
    public static class PoseBrowserHostService
    {
        private static PoseDataService? _data;
        private static string? _poseRoot;
        private static PoseItemDatabase? _itemDb;
        private static readonly List<OCIItem> IndexCaptureSpawnedMainItems = new List<OCIItem>();

        public static bool IsReady => _data != null && !string.IsNullOrEmpty(_poseRoot);

        public static string? PoseRoot => _poseRoot;

        internal static void Register(PoseDataService dataService)
        {
            _data = dataService ?? throw new ArgumentNullException(nameof(dataService));
            _poseRoot = dataService.PoseRootPath;
            _itemDb = null;
        }

        internal static void Unregister(PoseDataService dataService)
        {
            if (_data == dataService)
            {
                CleanupIndexCaptureMainItems();
                _data = null;
                _poseRoot = null;
                _itemDb = null;
            }
        }

        /// <summary>
        /// Apply pose by relative or absolute path without requiring ActiveInstance.
        /// </summary>
        public static bool TryApplyPoseByPath(string posePath, OCIChar? targetCharacter = null)
        {
            if (PoseBrowserExternalApi.ActiveInstance != null)
                return PoseBrowserExternalApi.TryApplyPoseByPath(posePath, targetCharacter);

            if (_data == null || string.IsNullOrEmpty(_poseRoot) || string.IsNullOrWhiteSpace(posePath))
                return false;

            string full = ResolveFullPath(posePath);
            if (!File.Exists(full))
                return false;

            var item = _data.TryLoadPoseItem(new FileInfo(full));
            if (item == null)
                return false;

            if (targetCharacter != null)
                return _data.ApplyPose(item, targetCharacter);

            _data.ApplyPoseToSelected(item);
            return true;
        }

        /// <summary>
        /// One attempt to spawn the pose's Main item for StudioAI index capture.
        /// Mirrors thumbnail capture: wait for FK/tree (caller yields frames), then load.
        /// </summary>
        /// <returns>
        /// <c>true</c> when finished (no Main item, or load attempted);
        /// <c>false</c> when the attach parent is not ready yet — caller should yield and retry.
        /// </returns>
        public static bool TryLoadMainItemForPose(string posePath, OCIChar? anchor = null)
        {
            if (string.IsNullOrWhiteSpace(posePath) || string.IsNullOrEmpty(_poseRoot))
            {
                SandboxServices.Log.LogWarning(
                    "PoseBrowser: TryLoadMainItemForPose skipped — host not ready or empty path.");
                return true;
            }

            PoseItemDatabase db = EnsureItemDb();
            if (!db.TryGetMainItem(posePath, out PoseAssociatedItemRecord record))
            {
                SandboxServices.Log.LogMessage(
                    $"PoseBrowser: no Main item for index path \"{posePath}\" " +
                    $"(key=\"{NormalizePoseKey(posePath)}\").");
                return true;
            }

            OCIChar? charAnchor = ResolveSingleAnchor(anchor);
            if (charAnchor == null)
            {
                SandboxServices.Log.LogWarning(
                    "PoseBrowser: Main item for index needs exactly one selected Studio character.");
                return true;
            }

            if (IsMainItemAttachParentPending(charAnchor, record))
                return false;

            CleanupIndexCaptureMainItems();

            var options = new PoseItemLoadOptions
            {
                LoadPosition = true,
                LoadRotation = true,
                LoadScale = true,
                ForceFreePlacement = false,
            };

            // Same spawn/transform path as Items-pane click / thumbnail main load.
            bool ok = PoseBrowserItemService.TryApplyRecordToCharacter(
                record,
                charAnchor,
                adjustForBodyHeight: true,
                adjustForObjectScale: true,
                options,
                out OCIItem? spawned,
                out string? warn);

            // Track even when transform fails so cleanup can remove a half-spawned item
            // (thumbnail capture does the same).
            if (spawned != null)
                IndexCaptureSpawnedMainItems.Add(spawned);

            if (!ok)
            {
                SandboxServices.Log.LogWarning(
                    $"PoseBrowser: Main item spawn/transform failed for index" +
                    (string.IsNullOrEmpty(warn) ? "." : $": {warn}"));
                return true;
            }

            if (!string.IsNullOrEmpty(warn))
                SandboxServices.Log.LogMessage($"PoseBrowser: Main item loaded with note: {warn}");
            else
                SandboxServices.Log.LogMessage(
                    $"PoseBrowser: Main item loaded for index \"{record.DisplayName}\".");

            return true;
        }

        /// <summary>Delete items spawned by <see cref="TryLoadMainItemForPose"/>.</summary>
        public static void CleanupIndexCaptureMainItems()
        {
            if (IndexCaptureSpawnedMainItems.Count == 0)
                return;

            for (int i = 0; i < IndexCaptureSpawnedMainItems.Count; i++)
            {
                try
                {
                    PoseBrowserItemService.TryDeleteWorkspaceItem(IndexCaptureSpawnedMainItems[i]);
                }
                catch
                {
                    // ignored
                }
            }

            IndexCaptureSpawnedMainItems.Clear();
        }

        public static IReadOnlyList<string> EnumerateRelativePosePaths(int limit = 5000)
        {
            if (_data == null || string.IsNullOrEmpty(_poseRoot))
                return Array.Empty<string>();

            var items = _data.LoadPosesRecursive(_poseRoot!);
            var list = new List<string>();
            foreach (var item in items)
            {
                if (list.Count >= limit) break;
                string rel = PoseGroupDatabase.NormalizeMemberPath(item.RelativePath(_poseRoot!));
                if (!string.IsNullOrEmpty(rel))
                    list.Add(rel);
            }
            return list;
        }

        public static string NormalizePoseKey(string pathOrRel)
        {
            if (string.IsNullOrWhiteSpace(pathOrRel))
                return "";

            if (!string.IsNullOrEmpty(_poseRoot))
            {
                try
                {
                    string rootFull = Path.GetFullPath(_poseRoot!)
                        .TrimEnd(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                    string fullPath = Path.GetFullPath(ResolveFullPath(pathOrRel));
                    if (fullPath.StartsWith(rootFull, StringComparison.OrdinalIgnoreCase))
                    {
                        string rel = fullPath.Substring(rootFull.Length)
                            .TrimStart(Path.DirectorySeparatorChar, Path.AltDirectorySeparatorChar);
                        return PoseGroupDatabase.NormalizeMemberPath(rel);
                    }
                }
                catch
                {
                    // fall through
                }
            }

            return PoseGroupDatabase.NormalizeMemberPath(
                pathOrRel.Replace('\\', '/').Trim().TrimStart('/'));
        }

        /// <summary>
        /// True when the Main item is parented to a body part that is not in the workspace tree yet
        /// (pose apply still settling). Same check as thumbnail capture.
        /// </summary>
        public static bool IsMainItemAttachParentPending(string posePath, OCIChar? anchor = null)
        {
            if (string.IsNullOrWhiteSpace(posePath) || string.IsNullOrEmpty(_poseRoot))
                return false;

            PoseItemDatabase db = EnsureItemDb();
            if (!db.TryGetMainItem(posePath, out PoseAssociatedItemRecord record))
                return false;

            OCIChar? charAnchor = ResolveSingleAnchor(anchor);
            if (charAnchor == null)
                return false;

            return IsMainItemAttachParentPending(charAnchor, record);
        }

        private static bool IsMainItemAttachParentPending(OCIChar anchor, PoseAssociatedItemRecord record)
        {
            if (StringEx.IsNullOrWhiteSpace(record.ParentTreePath) &&
                StringEx.IsNullOrWhiteSpace(record.ParentObjectName))
                return false;

            if (PoseItemTreeAttach.ResolveParentTreeNode(anchor, record.ParentTreePath) != null)
                return false;
            if (!StringEx.IsNullOrWhiteSpace(record.ParentObjectName) &&
                PoseItemTreeAttach.FindDescendantUnderCharacter(anchor, record.ParentObjectName.Trim()) != null)
                return false;

            return true;
        }

        /// <summary>
        /// Same rule as Items-pane / thumbnail load: exactly one selected character.
        /// </summary>
        private static OCIChar? ResolveSingleAnchor(OCIChar? preferred)
        {
            if (preferred != null)
                return preferred;

            if (_data == null)
                return null;

            OCIChar? only = null;
            int count = 0;
            foreach (var c in _data.GetSelectedCharacters())
            {
                count++;
                if (count == 1)
                    only = c;
                else
                    return null;
            }

            return count == 1 ? only : null;
        }

        private static PoseItemDatabase EnsureItemDb()
        {
            if (string.IsNullOrEmpty(_poseRoot))
                throw new InvalidOperationException("PoseBrowserHostService not registered.");
            // Always re-read pose_items.tsv so Main flags set in the UI are visible immediately.
            _itemDb = new PoseItemDatabase(_poseRoot!);
            return _itemDb;
        }

        private static string ResolveFullPath(string posePath)
        {
            if (Path.IsPathRooted(posePath))
                return posePath;
            return Path.Combine(_poseRoot ?? "", posePath.Replace('/', Path.DirectorySeparatorChar));
        }
    }
}
