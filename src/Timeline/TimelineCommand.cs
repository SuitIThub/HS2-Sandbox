using System;
using System.Collections.Generic;
using UnityEngine;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Callbacks passed to commands when drawing inline (e.g. start recording keys/mouse).
    /// </summary>
    public class InlineDrawContext
    {
        public Action? RecordKeys { get; set; }
        public Action? RecordMouse { get; set; }
        /// <summary>When set by ActionTimeline, opens the list editor window (checkbox per item). Unchecked items stay stored but are ignored at run time.</summary>
        public Action<Func<IReadOnlyList<TimelineListEntry>>, Action<IReadOnlyList<TimelineListEntry>>>? OpenListEditor { get; set; }
        /// <summary>When set by ActionTimeline, opens the given subtimeline in the view (push to view stack).</summary>
        public Action<SubTimelineCommand>? OpenSubTimeline { get; set; }
        /// <summary>True when the command is being drawn inside a subtimeline view (view stack depth > 0).</summary>
        public bool IsInSubTimeline { get; set; }
        /// <summary>Called when the user confirms a subtimeline row rename — used to resolve template references by title.</summary>
        public Action<SubTimelineCommand>? OnSubTimelineTitleCommitted { get; set; }
    }

    /// <summary>
    /// Base type for all timeline commands. Implementations are modular and self-contained.
    /// </summary>
    public abstract class TimelineCommand
    {
        /// <summary>When false, this command is skipped when the timeline runs. Default true.</summary>
        public virtual bool Enabled { get; set; } = true;

        public abstract string TypeId { get; }
        public abstract string GetDisplayLabel();
        /// <summary>Optional run context (e.g. when timeline is running) for commands that show iteration/state in the label.</summary>
        public virtual string GetDisplayLabel(TimelineContext? runContext) => GetDisplayLabel();
        /// <summary>When true, the timeline row is drawn with a red highlight (e.g. invalid key shortcuts).</summary>
        public virtual bool HasInvalidConfiguration() => false;
        /// <summary>Same as HasInvalidConfiguration() but with variable store for validation (interpolation / number field vars). Null = skip variable checks.</summary>
        public virtual bool HasInvalidConfiguration(TimelineVariableStore? variablesAtThisIndex) =>
            GetValidationError(variablesAtThisIndex) != null || HasInvalidConfiguration();
        /// <summary>
        /// Returns a short human-readable description of why this command is invalid, or null when valid.
        /// Override this (instead of HasInvalidConfiguration) when you want to show an error tooltip on the row.
        /// The base HasInvalidConfiguration implementation automatically calls this.
        /// </summary>
        public virtual string? GetValidationError(TimelineVariableStore? vars) => null;
        /// <summary>Apply this command's variable effects to the store (for simulating state at a given index). Set, Calc, Get, etc. override.</summary>
        public virtual void SimulateVariableEffects(TimelineVariableStore store) { }
        public abstract void DrawInlineConfig(InlineDrawContext ctx);
        public abstract void Execute(TimelineContext ctx, Action onComplete);
        public abstract string SerializePayload();
        public abstract void DeserializePayload(string payload);

        /// <summary>Describes editable fields for the web remote UI. Override for structured editors; default exposes raw payload.</summary>
        public virtual void AppendEditFields(CommandEditBuilder b)
        {
            b.Payload(() => SerializePayload(), DeserializePayload);
        }

        /// <summary>Apply a single field change from the web UI after <see cref="AppendEditFields"/>.</summary>
        public void ApplyWebEditField(string fieldId, string? value)
        {
            var b = new CommandEditBuilder();
            AppendEditFields(b);
            b.ApplyField(fieldId, value);
        }

        public string BuildEditSchemaJson()
        {
            var b = new CommandEditBuilder();
            AppendEditFields(b);
            return b.BuildJson();
        }
    }

    /// <summary>
    /// DTO for saving/loading the timeline. One entry per command.
    /// </summary>
    [Serializable]
    public class SavedTimelineEntry
    {
        public string typeId = "";
        public string payload = "";
        public bool enabled = true;
    }

    [Serializable]
    public class SavedTimeline
    {
        public SavedTimelineEntry[] entries = Array.Empty<SavedTimelineEntry>();
    }

    /// <summary>
    /// Wrapper used so Unity JsonUtility actually serializes the entries array (it often skips arrays on root/direct fields).
    /// Use this for both export and persistent save/load.
    /// </summary>
    [Serializable]
    public class SavedTimelineWrapper
    {
        public SavedTimelineEntry[] entries = Array.Empty<SavedTimelineEntry>();
    }

    /// <summary>
    /// One subtimeline body in the root <c>subtimelines</c> array (flat storage; instances reference by <c>definitionId</c>).
    /// </summary>
    [Serializable]
    public class SavedSubTimelineDefinition
    {
        public string id = "";
        public string title = "";
        public bool template;
        public SavedTimelineEntry[] entries = Array.Empty<SavedTimelineEntry>();
    }
}
