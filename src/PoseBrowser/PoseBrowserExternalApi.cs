using System;
using System.Collections.Generic;
using Studio;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Public entry point other plugins can call (directly, or via reflection across plugin
    /// assemblies) to trigger a pose from the Pose Browser by its path. The path is the pose file's
    /// path relative to the pose root (<c>studio/pose</c>), e.g. <c>MyFolder/cool pose.png</c>; an
    /// absolute path is also accepted. This is the same path produced by the "Copy path" button in
    /// the Pose Browser action bar.
    /// </summary>
    public static class PoseBrowserExternalApi
    {
        /// <summary>Live Pose Browser window; set while the window component exists.</summary>
        internal static PoseBrowserWindow? ActiveInstance { get; set; }

        /// <summary>True when a Pose Browser window is alive and able to service apply requests.</summary>
        public static bool IsAvailable => ActiveInstance != null || PoseBrowserHostService.IsReady;

        /// <summary>
        /// Applies the pose at <paramref name="posePath"/> to the characters currently marked in the
        /// Studio workspace, using the Pose Browser's normal apply logic.
        /// Falls back to headless <see cref="PoseBrowserHostService"/> when no window is alive.
        /// </summary>
        public static bool TryApplyPoseByPath(string posePath)
        {
            if (ActiveInstance != null)
                return ActiveInstance.ExternalApplyPoseByPath(posePath, null);
            return PoseBrowserHostService.TryApplyPoseByPath(posePath, null);
        }

        /// <summary>
        /// Applies the pose at <paramref name="posePath"/> to <paramref name="targetCharacter"/> only.
        /// </summary>
        public static bool TryApplyPoseByPath(string posePath, OCIChar? targetCharacter)
        {
            if (ActiveInstance != null)
                return ActiveInstance.ExternalApplyPoseByPath(posePath, targetCharacter);
            return PoseBrowserHostService.TryApplyPoseByPath(posePath, targetCharacter);
        }

        /// <summary>
        /// Applies all member poses of the pose group identified by <paramref name="groupPath"/>.
        /// </summary>
        public static bool TryApplyGroupPoseByPath(string groupPath)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyGroupPoseByPath(groupPath, null);
        }

        /// <summary>
        /// Applies all member poses of the pose group identified by <paramref name="groupPath"/> to
        /// <paramref name="characters"/>.
        /// </summary>
        public static bool TryApplyGroupPoseByPath(string groupPath, IList<OCIChar>? characters)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyGroupPoseByPath(groupPath, characters);
        }

        /// <summary>Pose library root (<c>UserData/studio/pose</c>), if host is ready.</summary>
        public static string? GetPoseRoot() => PoseBrowserHostService.PoseRoot;

        /// <summary>
        /// Stage 5a: restrict Pose Browser grid to AI search hit paths (relative or absolute).
        /// Requires an alive window. Pass null/empty to clear.
        /// </summary>
        public static bool TrySetAiSearchResults(IEnumerable<string>? paths)
        {
            if (ActiveInstance == null)
                return false;
            ActiveInstance.SetAiSearchResults(paths);
            return true;
        }

        /// <summary>Clear AI search allowlist filter.</summary>
        public static bool TryClearAiSearchResults()
        {
            if (ActiveInstance == null)
                return false;
            ActiveInstance.ClearAiSearchResults();
            return true;
        }

        /// <summary>True when AI search filter is active on the live window.</summary>
        public static bool IsAiSearchActive =>
            ActiveInstance != null && ActiveInstance.AiSearchActive;

        /// <summary>
        /// Show a temporary AI link-folder of existing library poses (references only).
        /// Paths may be absolute or library-relative.
        /// </summary>
        public static bool TryShowAiLinkFolder(IEnumerable<string>? paths, string? title = null)
        {
            if (ActiveInstance == null)
                return false;
            ActiveInstance.ShowAiLinkFolder(paths, title);
            return true;
        }

        /// <summary>Clear the temporary AI link-folder view.</summary>
        public static bool TryClearAiLinkFolder()
        {
            if (ActiveInstance == null)
                return false;
            ActiveInstance.ClearAiLinkFolder();
            return true;
        }

        /// <summary>Absolute file paths of checkbox-selected library poses (alive window only).</summary>
        public static bool TryGetSelectedPoseAbsolutePaths(out IReadOnlyList<string> paths)
        {
            paths = Array.Empty<string>();
            if (ActiveInstance == null)
                return false;
            var list = ActiveInstance.GetSelectedLibraryAbsolutePaths();
            paths = list;
            return true;
        }

        /// <summary>Relative paths of checkbox-selected library poses.</summary>
        public static bool TryGetSelectedPoseRelativePaths(out IReadOnlyList<string> paths)
        {
            paths = Array.Empty<string>();
            if (ActiveInstance == null)
                return false;
            var list = ActiveInstance.GetSelectedLibraryRelativePaths();
            paths = list;
            return true;
        }

        /// <summary>
        /// Load the pose's Main item (pos/rot/scale from item system) for StudioAI index capture.
        /// Caller must wait at least one frame after pose apply (FK/tree settle), matching thumbnail
        /// capture. Returns <c>false</c> when an attached Main's body-part parent is not ready yet
        /// — yield and retry. Returns <c>true</c> when done (no Main, or load attempted).
        /// Call <see cref="TryCleanupIndexCaptureMainItems"/> after screenshots.
        /// </summary>
        public static bool TryLoadMainItemForPose(string posePath)
        {
            return PoseBrowserHostService.TryLoadMainItemForPose(posePath, null);
        }

        /// <summary>Unload items spawned by <see cref="TryLoadMainItemForPose"/>.</summary>
        public static bool TryCleanupIndexCaptureMainItems()
        {
            PoseBrowserHostService.CleanupIndexCaptureMainItems();
            return true;
        }

        /// <summary>
        /// True when Main item attach parent is still missing from the workspace tree after pose apply.
        /// </summary>
        public static bool IsMainItemAttachParentPending(string posePath)
        {
            return PoseBrowserHostService.IsMainItemAttachParentPending(posePath, null);
        }
    }
}
