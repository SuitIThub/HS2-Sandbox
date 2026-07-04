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
        public static bool IsAvailable => ActiveInstance != null;

        /// <summary>
        /// Applies the pose at <paramref name="posePath"/> to the characters currently marked in the
        /// Studio workspace, using the Pose Browser's normal apply logic.
        /// </summary>
        /// <returns>True when the pose was found and applied.</returns>
        public static bool TryApplyPoseByPath(string posePath)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyPoseByPath(posePath, null);
        }

        /// <summary>
        /// Applies the pose at <paramref name="posePath"/> to <paramref name="targetCharacter"/> only.
        /// When <paramref name="targetCharacter"/> is <c>null</c>, falls back to the normal apply logic
        /// against the workspace selection (same as <see cref="TryApplyPoseByPath(string)"/>).
        /// </summary>
        /// <returns>True when the pose was found and applied.</returns>
        public static bool TryApplyPoseByPath(string posePath, OCIChar? targetCharacter)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyPoseByPath(posePath, targetCharacter);
        }

        /// <summary>
        /// Applies all member poses of the pose group identified by <paramref name="groupPath"/> (its group
        /// name, as produced by the group "Copy path" button — the group id is also accepted) to the
        /// characters currently marked in the Studio workspace. The priority list is applied.
        /// </summary>
        /// <returns>True when the group was found and applied.</returns>
        public static bool TryApplyGroupPoseByPath(string groupPath)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyGroupPoseByPath(groupPath, null);
        }

        /// <summary>
        /// Applies all member poses of the pose group identified by <paramref name="groupPath"/> to
        /// <paramref name="characters"/>. When <paramref name="characters"/> is <c>null</c> or empty, falls
        /// back to the workspace selection (same as <see cref="TryApplyGroupPoseByPath(string)"/>). The
        /// priority list is applied in both cases.
        /// </summary>
        /// <returns>True when the group was found and applied.</returns>
        public static bool TryApplyGroupPoseByPath(string groupPath, IList<OCIChar>? characters)
        {
            return ActiveInstance != null && ActiveInstance.ExternalApplyGroupPoseByPath(groupPath, characters);
        }
    }
}
