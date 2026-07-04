using System;
using System.Collections;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Helper for timeline commands that mutate the character body (replace card, change outfit): the
    /// Studio FK bone list (<c>OCIChar.listBones</c> / its guide objects) is rebuilt a couple of frames
    /// later, so completing such a command in the same frame lets a following Pose command apply against
    /// not-yet-rebuilt FK bones (null guide object → NRE inside the game's <c>ActiveFKGroup</c>). Deferring
    /// completion by a few frames lets that rebuild settle first.
    /// </summary>
    internal static class TimelineFrameWait
    {
        public static void CompleteAfterFrames(TimelineContext ctx, int frames, Action onComplete)
        {
            MonoBehaviour? runner = ctx?.Runner;
            if (runner == null || frames <= 0)
            {
                onComplete?.Invoke();
                return;
            }
            runner.StartCoroutine(WaitFrames(frames, onComplete));
        }

        private static IEnumerator WaitFrames(int frames, Action onComplete)
        {
            for (int i = 0; i < frames; i++)
                yield return null;
            onComplete?.Invoke();
        }
    }
}
