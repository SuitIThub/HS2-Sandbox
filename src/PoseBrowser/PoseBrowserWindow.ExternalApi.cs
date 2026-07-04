using System;
using System.Collections.Generic;
using System.IO;
using System.Linq;
using Studio;

namespace HS2SandboxPlugin
{
    public partial class PoseBrowserWindow
    {
        /// <summary>
        /// Resolves a pose by <paramref name="posePath"/> and applies it. When
        /// <paramref name="targetCharacter"/> is non-null the pose is applied to that character only;
        /// otherwise the normal apply runs against the workspace selection (same path as clicking a
        /// pose card). Backs <see cref="PoseBrowserExternalApi"/>.
        /// </summary>
        internal bool ExternalApplyPoseByPath(string posePath, OCIChar? targetCharacter)
        {
            if (_dataService == null || string.IsNullOrEmpty(posePath))
                return false;

            PoseGridItem? item = ResolvePoseItemByPath(posePath);
            if (item == null)
            {
                SandboxServices.Log.LogWarning($"PoseBrowser: pose not found for path '{posePath}'.");
                return false;
            }

            _tagDb?.ApplyToItem(item);
            _groupDb?.ApplyMembershipToItems(new[] { item });

            if (targetCharacter != null)
            {
                _tagDb?.RecordLastUsed(item);
                bool ok = _dataService.ApplyPose(item, targetCharacter);
#if HS2 || AI
                if (ok)
                    HeelzControlService.ApplyTagRulesForSelectedCharacters(new[] { targetCharacter }, item.Tags);
#endif
                return ok;
            }

            if (!_dataService.GetSelectedCharacters().Any())
            {
                SandboxServices.Log.LogMessage("PoseBrowser: no character marked in the workspace to apply the pose to.");
                return false;
            }

            ApplyPoseToSelectedWithUsage(item);
            return true;
        }

        /// <summary>
        /// Resolves a pose group by <paramref name="groupPath"/> and applies all of its member poses to a
        /// set of characters using the priority list (and group relative-layout, where enabled). When
        /// <paramref name="characters"/> is null/empty the workspace selection is used instead, matching the
        /// normal "Apply to characters…" behaviour. The priority list is applied in both cases.
        /// Backs <see cref="PoseBrowserExternalApi"/>.
        /// </summary>
        internal bool ExternalApplyGroupPoseByPath(string groupPath, IList<OCIChar>? characters)
        {
            if (_dataService == null || string.IsNullOrEmpty(groupPath))
                return false;

            PoseGroup? group = ResolveGroupByPath(groupPath);
            if (group == null)
            {
                SandboxServices.Log.LogWarning($"PoseBrowser: pose group not found for path '{groupPath}'.");
                return false;
            }

            var members = GetGroupMemberItems(group.Id);
            if (members.Count == 0)
            {
                SandboxServices.Log.LogWarning($"PoseBrowser: group '{group.Name}' has no member poses to apply.");
                return false;
            }

            List<OCIChar> chars = characters != null && characters.Count > 0
                ? new List<OCIChar>(characters)
                : _dataService.GetSelectedCharacters().ToList();
            if (chars.Count == 0)
            {
                SandboxServices.Log.LogMessage("PoseBrowser: no character marked in the workspace to apply the group pose to.");
                return false;
            }

            ApplyPosesListToSelectedCharacters(members, group.Id, chars);
            return true;
        }

        /// <summary>
        /// Resolves a pose group from <paramref name="groupPath"/> — its group id, or (case-insensitively)
        /// its name. The "Copy path" button on a group copies its name.
        /// </summary>
        private PoseGroup? ResolveGroupByPath(string groupPath)
        {
            string raw = groupPath.Trim();
            if (raw.Length == 0 || _groupDb == null)
                return null;

            PoseGroup? byId = _groupDb.TryGetGroup(raw);
            if (byId != null)
                return byId;

            foreach (var g in _groupDb.GetAllGroups())
            {
                if (!string.IsNullOrEmpty(g.Name) &&
                    string.Equals(g.Name.Trim(), raw, StringComparison.OrdinalIgnoreCase))
                    return g;
            }

            return null;
        }

        /// <summary>
        /// Finds a loaded pose item matching <paramref name="posePath"/> (relative to the pose root, or
        /// absolute) so its tags/group state are reused; falls back to loading directly from disk.
        /// </summary>
        private PoseGridItem? ResolvePoseItemByPath(string posePath)
        {
            string raw = posePath.Trim().Trim('"');
            if (raw.Length == 0)
                return null;

            string root = _dataService.PoseRootPath;
            string fullPath;
            try
            {
                fullPath = Path.IsPathRooted(raw)
                    ? Path.GetFullPath(raw)
                    : Path.GetFullPath(Path.Combine(root, raw));
            }
            catch
            {
                return null;
            }

            foreach (var existing in _allItems)
            {
                if (string.IsNullOrEmpty(existing.FilePath))
                    continue;
                string existingFull;
                try { existingFull = Path.GetFullPath(existing.FilePath); }
                catch { continue; }
                if (string.Equals(existingFull, fullPath, StringComparison.OrdinalIgnoreCase))
                    return existing;
            }

            if (!File.Exists(fullPath))
                return null;

            return _dataService.TryLoadPoseItem(new FileInfo(fullPath));
        }
    }
}
