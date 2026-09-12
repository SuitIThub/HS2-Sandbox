using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Context passed to timeline commands during execution.
    /// Used for API access, checkpoint resolution, and jump target.
    /// </summary>
    public class TimelineContext
    {
        public CopyScriptApiClient? ApiClient { get; set; }
        public MonoBehaviour Runner { get; set; } = null!;

        /// <summary>
        /// Checkpoint name → all (command list, index) pairs with that name.
        /// Populated by pre-scan and updated as checkpoints execute (for runtime variable names).
        /// </summary>
        public Dictionary<string, List<(List<TimelineCommand> List, int Idx)>> CheckpointRegistry { get; }
            = new Dictionary<string, List<(List<TimelineCommand> List, int Idx)>>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Nesting stack of command lists currently executing (root → innermost).
        /// Used to resolve duplicate checkpoint names to the nearest enclosing scope.
        /// </summary>
        public List<List<TimelineCommand>> CommandListScope { get; } = new List<List<TimelineCommand>>();

        /// <summary>
        /// When set by a Jump/Loop/If command, the runner navigates to this (list, index) next.
        /// If the target list is the current level, the jump is handled locally.
        /// If not, the coroutine breaks out and the parent checks whether it owns the list,
        /// eventually re-entering the correct subtimeline.
        /// </summary>
        public (List<TimelineCommand> List, int Idx)? JumpTarget { get; set; }

        /// <summary>
        /// When a cross-level jump targets a checkpoint inside a subtimeline, this stores the
        /// start index so the subtimeline begins execution at the right command rather than 0.
        /// </summary>
        public int? PendingSubEntry { get; set; }

        /// <summary>Per-checkpoint loop count: how many times we've jumped to that checkpoint via a Loop command this run.</summary>
        public Dictionary<string, int> LoopCounts { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>When set by a Confirm command, the UI shows a button; when clicked, this callback is invoked then cleared.</summary>
        public Action? PendingConfirmCallback { get; set; }

        /// <summary>When set by a Resolve on issue command (and issues were detected), the UI shows Resolve; when clicked, this callback is invoked then cleared.</summary>
        public Action? PendingResolveCallback { get; set; }

        /// <summary>When set by a config command after API failure, the UI shows Retry; when clicked, this callback is invoked then cleared (typically re-runs the command).</summary>
        public Action? PendingRetryCallback { get; set; }

        /// <summary>When set by <see cref="ScreenshotCommand"/> while waiting for plugin disk completion, the UI shows Continue; when clicked, execution proceeds without that confirmation.</summary>
        public Action? PendingScreenshotAdvanceCallback { get; set; }

        /// <summary>When set by the timeline runner, long-running commands can abort when the user stops the run.</summary>
        public Func<bool>? IsStopRequested { get; set; }

        /// <summary>Variables (string and int) for this timeline run. Fresh instance per run.</summary>
        public TimelineVariableStore Variables { get; } = new TimelineVariableStore();

        /// <summary>
        /// Set by the runner; a DisplayCommand in "open" mode calls this to open or update a value window.
        /// The second argument is the interpolated custom text when the command overrides the value, or
        /// <c>null</c> to show the variable's live value (including when a previous override should be cleared).
        /// </summary>
        public Action<string, string?>? OpenDisplay { get; set; }

        /// <summary>Set by the runner; a DisplayCommand in "close" mode calls this to close the value window for the given variable name.</summary>
        public Action<string>? CloseDisplay { get; set; }

        /// <summary>When running a <see cref="SubTimelineCommand"/>, set before child commands run so <see cref="SubTimelineParamCommand"/> can apply parent-row values.</summary>
        public SubTimelineParamRuntime? SubTimelineParamRuntime { get; set; }

        /// <summary>Per-variable current index for List commands (variable name -> next index into that list).</summary>
        public Dictionary<string, int> ListIndices { get; } = new Dictionary<string, int>(StringComparer.OrdinalIgnoreCase);

        /// <summary>
        /// Result of the most recently executed block-if condition (SubBlockIfCommand /
        /// SubBlockElseIfCommand). Read by the runner immediately after the command executes to route
        /// the if-block. Transient — overwritten by every condition evaluation.
        /// </summary>
        public bool IfChainConditionResult { get; set; }

        /// <summary>
        /// Set by a ReturnCommand to exit the current command list.
        /// RunCommandList clears it and breaks when it sees this set, so execution
        /// returns to the caller — either the parent subtimeline or RunTimeline (stopping the run).
        /// </summary>
        public bool ReturnRequested { get; set; }

        public void RegisterCheckpoint(string name, List<TimelineCommand> list, int idx)
        {
            if (string.IsNullOrEmpty(name) || list == null) return;
            if (!CheckpointRegistry.TryGetValue(name, out var entries))
            {
                entries = new List<(List<TimelineCommand> List, int Idx)>();
                CheckpointRegistry[name] = entries;
            }

            for (int i = 0; i < entries.Count; i++)
            {
                if (ReferenceEquals(entries[i].List, list) && entries[i].Idx == idx)
                {
                    entries[i] = (list, idx);
                    return;
                }
            }

            entries.Add((list, idx));
        }

        public void SetJumpTarget(string checkpointName)
        {
            if (string.IsNullOrEmpty(checkpointName)) return;
            if (!CheckpointRegistry.TryGetValue(checkpointName, out var entries) || entries.Count == 0)
                return;

            for (int s = CommandListScope.Count - 1; s >= 0; s--)
            {
                var scopeList = CommandListScope[s];
                (List<TimelineCommand> List, int Idx)? best = null;
                for (int i = 0; i < entries.Count; i++)
                {
                    if (!ReferenceEquals(entries[i].List, scopeList)) continue;
                    if (!best.HasValue || entries[i].Idx < best.Value.Idx)
                        best = entries[i];
                }

                if (best.HasValue)
                {
                    JumpTarget = best;
                    return;
                }
            }

            JumpTarget = entries[entries.Count - 1];
        }
    }
}
