using System;
using System.Collections.Generic;
using System.Globalization;
using System.Linq;
using System.Text;
using UnityEngine;

namespace HS2SandboxPlugin
{
    public partial class ActionTimeline
    {
        public static ActionTimeline? ActiveInstance { get; private set; }

        private TimelineWebServer? _webServer;
        private float _webBroadcastTimer;
        private const float WebBroadcastInterval = 0.25f;
        private bool _webTimelineBroadcastPending;
        private bool _webVariablesBroadcastPending;
        private float _webTimelineBroadcastTimer;
        private float _webVariablesBroadcastTimer;
        private const float WebChangeBroadcastDelay = 0.2f;

        /// <summary>Debounced push of the active timeline view to connected web clients.</summary>
        internal void WebScheduleTimelineBroadcast()
        {
            _webTimelineBroadcastPending = true;
            _webTimelineBroadcastTimer = 0f;
        }

        /// <summary>Debounced push of timeline/global variables to connected web clients.</summary>
        internal void WebScheduleVariablesBroadcast()
        {
            _webVariablesBroadcastPending = true;
            _webVariablesBroadcastTimer = 0f;
        }

        private void WebFlushPendingBroadcasts()
        {
            if (_webServer == null || !_webServer.IsRunning) return;
            if (StudioCaptureGuard.IsTimelineScreenshotActive) return;

            if (_webTimelineBroadcastPending)
            {
                _webTimelineBroadcastTimer += Time.unscaledDeltaTime;
                if (_webTimelineBroadcastTimer >= WebChangeBroadcastDelay)
                {
                    _webTimelineBroadcastPending = false;
                    TimelineWebServer.BroadcastEvent("timelineChanged", WebGetTimelineJson());
                }
            }

            if (_webVariablesBroadcastPending)
            {
                _webVariablesBroadcastTimer += Time.unscaledDeltaTime;
                if (_webVariablesBroadcastTimer >= WebChangeBroadcastDelay)
                {
                    _webVariablesBroadcastPending = false;
                    TimelineWebServer.BroadcastEvent("variablesChanged", WebGetVariablesJson());
                    TimelineWebServer.BroadcastEvent("globalsChanged", WebGetGlobalsJson());
                }
            }
        }

        private static readonly string[] WebCategoryNames =
        {
            "CopyScript Controls", "CopyScript Checks", "CopyScript Config", "Input", "VNGE", "Studio",
            "Screenshot", "Simple Variables", "Advanced Variables", "Nav", "Misc", "Video", "FashionLine", "Pose", "Subtimeline"
        };

        private static readonly string[][] WebCategoryButtons =
        {
            new[] { "start_tracking", "stop_tracking", "copy_rename", "clear_tracked" },
            new[] { "wait_empty_screenshots", "resolve_on_issue", "resolve_on_count" },
            new[] { "set_source_path", "set_destination_path", "set_name_pattern", "set_rule_counter", "set_rule_list", "set_rule_batch" },
            new[] { "simulate_key", "simulate_mouse", "move_mouse", "scroll", "confirm" },
            new[] { "vnge_load_scene", "vnge_scene_next", "vnge_scene_prev", "vnge_next_scene", "vnge_prev_scene" },
            new[] { "pose_library", "clothing_state", "accessory_state", "gdc_wardrobe_state", "set_camera_by_name", "select_object_by_name", "set_object_visible_by_name", "replace_chara_card", "load_coordinate_card" },
            new[] { "screenshot", "screenshot_alpha", "screenshot_resolution", "screenshot_save_path", "screenshot_alt_path_var" },
            new[] { "set", "get", "calc", "display" },
            new[] { "set_list", "list", "list_insert", "list_remove", "dict_set", "dict_get", "str_replace", "str_split", "range", "list_apply_dict" },
            new[] { "checkpoint", "jump", "loop", "label", "if", "return" },
            new[] { "pause", "sound" },
            new[] { "video_record" },
            new[] { "outfit_rotate", "outfit_by_name", "get_fashion" },
            new[] { "pose_apply", "pose_apply_group" },
            new[] { "sub_timeline", "sub_timeline_param", "sub_if", "sub_elseif", "sub_else", "sub_endif" },
        };

        private void WebOnEnable()
        {
            ActiveInstance = this;
            TimelineWebServer.MarkMainThread();
            WebTryAutoStart();
        }

        private void WebTryAutoStart()
        {
            if (_webServer != null && _webServer.IsRunning) return;
            var cfg = TimelineWebConfig.Load();
            if (!cfg.AutoStart) return;
            StartWebServer(cfg);
        }

        internal static void NotifyWebConfigChanged()
        {
            ActiveInstance?.OnWebBepInConfigChanged();
        }

        private void OnWebBepInConfigChanged()
        {
            if (_webServer != null && _webServer.IsRunning)
            {
                SandboxServices.Log.LogInfo(
                    "Timeline web config changed in Configuration Manager. Stop and start Web to apply port/bind/token changes.");
                return;
            }

            WebTryAutoStart();
        }

        private void StartWebServer(TimelineWebConfig? config = null)
        {
            if (_webServer != null && _webServer.IsRunning) return;
            _webServer = new TimelineWebServer();
            _webServer.Start(config);
        }

        private void StopWebServer()
        {
            _webServer?.Stop();
            _webServer = null;
        }

        private void WebOnDisable()
        {
            StopWebServer();
            if (ActiveInstance == this) ActiveInstance = null;
        }

        private void WebUpdate()
        {
            TimelineMainThreadQueue.Drain(maxItems: 4);
            if (_webServer == null || !_webServer.IsRunning) return;
            StudioLiveCapture.TickLiveFrame(_webServer.Config);
            WebFlushPendingBroadcasts();
            _webBroadcastTimer += Time.unscaledDeltaTime;
            if (_webBroadcastTimer >= WebBroadcastInterval)
            {
                _webBroadcastTimer = 0f;
                _webServer.TickBroadcast();
            }
        }

        private void DrawWebServerControls()
        {
            GUILayout.Space(4);
            bool running = _webServer != null && _webServer.IsRunning;
            string btnLabel = running ? "Web Stop" : "Web";
            if (GUILayout.Button(btnLabel, GUILayout.Width(62), GUILayout.Height(26)))
            {
                if (running)
                    StopWebServer();
                else
                    StartWebServer();
            }
            if (running && _webServer != null)
            {
                string url = _webServer.GetPublicUrl();
                if (GUILayout.Button(new GUIContent("Open", url), GUILayout.Width(44), GUILayout.Height(26)))
                    Application.OpenURL(url);
            }
        }

        internal static string WebGetStatusJson(TimelineWebServer server)
        {
            var cfg = server.Config;
            var sb = new StringBuilder();
            sb.Append("{\"running\":true");
            sb.Append(",\"port\":").Append(cfg.Port);
            sb.Append(",\"url\":\"").Append(TimelineJsonHelper.EscapeJsonString(server.GetPublicUrl())).Append('"');
            sb.Append(",\"tokenRequired\":").Append(cfg.RequiresAuth ? "true" : "false");
            sb.Append(",\"tlsEnabled\":").Append(cfg.Tls.Enabled ? "true" : "false");
            if (cfg.Tls.Enabled)
            {
                sb.Append(",\"tlsPort\":").Append(cfg.Tls.Port);
                sb.Append(",\"tlsUrl\":\"").Append(TimelineJsonHelper.EscapeJsonString(server.GetTlsUrl())).Append('"');
                sb.Append(",\"httpDisabled\":").Append(cfg.Tls.HttpDisabled ? "true" : "false");
            }
            sb.Append('}');
            return sb.ToString();
        }

        public static string WebGetDashboardJson()
        {
            var inst = ActiveInstance;
            if (inst == null) return "{\"cards\":[]}";
            var sb = new StringBuilder();
            sb.Append("{\"cards\":[");
            bool first = true;
            foreach (var w in inst._displayWindows)
            {
                inst.ResolveDisplay(w.VariableName, out string label, out string value);
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"name\":\"").Append(TimelineJsonHelper.EscapeJsonString(w.VariableName))
                  .Append("\",\"label\":\"").Append(TimelineJsonHelper.EscapeJsonString(label))
                  .Append("\",\"value\":\"").Append(TimelineJsonHelper.EscapeJsonString(value))
                  .Append("\",\"pinned\":").Append(w.Pinned ? "true" : "false").Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static string WebGetRunStateJson()
        {
            var inst = ActiveInstance;
            if (inst == null) return "{}";
            var ctx = inst._runContext;
            sb_clear();
            var sb = _webSb;
            sb.Append("{\"isRunning\":").Append(inst._isRunning ? "true" : "false");
            sb.Append(",\"isPaused\":").Append(inst._isPaused ? "true" : "false");
            sb.Append(",\"autoscroll\":").Append(inst._autoscrollDuringRun ? "true" : "false");
            sb.Append(",\"debug\":").Append(inst._debugMode ? "true" : "false");
            sb.Append(",\"crosses\":").Append(inst._showMousePositions ? "true" : "false");
            float elapsed = inst.GetDisplayElapsedSeconds();
            sb.Append(",\"elapsedSeconds\":").Append(elapsed >= 0 ? elapsed.ToString("F2", CultureInfo.InvariantCulture) : "-1");
            sb.Append(",\"runningIndex\":").Append(inst.GetRunningIndexInActiveView());
            sb.Append(",\"pending\":{");
            sb.Append("\"confirm\":").Append(ctx?.PendingConfirmCallback != null ? "true" : "false");
            sb.Append(",\"resolve\":").Append(ctx?.PendingResolveCallback != null ? "true" : "false");
            sb.Append(",\"retry\":").Append(ctx?.PendingRetryCallback != null ? "true" : "false");
            sb.Append(",\"screenshotContinue\":").Append(ctx?.PendingScreenshotAdvanceCallback != null ? "true" : "false");
            sb.Append("}}");
            return sb.ToString();
        }

        private static readonly StringBuilder _webSb = new();
        private static void sb_clear() => _webSb.Clear();

        public static string WebGetTimelineJson()
        {
            try
            {
                var inst = ActiveInstance;
                if (inst == null) return "{\"commands\":[]}";
                inst.EnsureFrameValidation();
                var sb = new StringBuilder();
                sb.Append('{');
                sb.Append("\"inSubView\":").Append(inst._viewStack.Count > 0 ? "true" : "false");
                sb.Append(",\"viewTitle\":\"").Append(TimelineJsonHelper.EscapeJsonString(inst._activeTitle ?? "")).Append('"');
                sb.Append(",\"viewStack\":[");
                var stackArr = inst._viewStack.ToArray();
                for (int i = stackArr.Length - 1; i >= 0; i--)
                {
                    if (i < stackArr.Length - 1) sb.Append(',');
                    sb.Append('"').Append(TimelineJsonHelper.EscapeJsonString(stackArr[i].title)).Append('"');
                }
                sb.Append(']');
                sb.Append(",\"canStart\":").Append(!inst._frameAnyInvalidEnabled && inst._viewStack.Count == 0 && !inst._isRunning ? "true" : "false");
                sb.Append(",\"commandCount\":").Append(inst._activeCommands?.Count ?? 0);
                sb.Append(",\"commands\":");
                inst.AppendCommandsJson(sb, inst._activeCommands);
                sb.Append('}');
                return sb.ToString();
            }
            catch (Exception ex)
            {
                SandboxServices.Log.LogError($"WebGetTimelineJson: {ex.Message}");
                return "{\"error\":\"" + TimelineJsonHelper.EscapeJsonString(ex.Message) + "\",\"commands\":[]}";
            }
        }

        private void EnsureFrameValidation()
        {
            _activeCommands ??= _commands;
            if (_frameValidationErrors == null || _frameValidationErrors.Length != _activeCommands.Count)
                _frameValidationErrors = new string?[_activeCommands.Count];
            var vs = new TimelineVariableStore();
            vs.CopyFrom(_persistentVariables);
            vs.CopyFrom(_designTimeVariables);
            if (_viewStack.Count > 0)
            {
                foreach (var (parentCmds, _, _) in _viewStack)
                {
                    if (parentCmds == null) continue;
                    foreach (var parentCmd in parentCmds)
                    {
                        if (parentCmd == null) continue;
                        parentCmd.SimulateVariableEffects(vs);
                    }
                }
            }
            CollectCheckpointNames(_commands, vs);
            _frameAnyInvalidEnabled = false;
            for (int i = 0; i < _activeCommands.Count; i++)
            {
                var cmd = _activeCommands[i];
                if (cmd == null)
                {
                    _frameValidationErrors[i] = "Invalid row (null command)";
                    _frameAnyInvalidEnabled = true;
                    continue;
                }
                string? err = cmd.GetValidationError(vs);
                if (err == null && cmd.HasInvalidConfiguration())
                    err = "Invalid configuration";
                _frameValidationErrors[i] = err;
                if (cmd.Enabled && err != null)
                    _frameAnyInvalidEnabled = true;
                cmd.SimulateVariableEffects(vs);
            }
            string? chainErr = SubTimelineCommand.ValidateIfChainStructure(_activeCommands, out int chainErrIdx);
            if (chainErr != null)
            {
                int row = (chainErrIdx >= 0 && chainErrIdx < _frameValidationErrors.Length) ? chainErrIdx : 0;
                if (row >= 0 && row < _frameValidationErrors.Length && _frameValidationErrors[row] == null)
                    _frameValidationErrors[row] = chainErr;
                _frameAnyInvalidEnabled = true;
            }
        }

        private void AppendCommandsJson(StringBuilder sb, List<TimelineCommand> cmds)
        {
            sb.Append('[');
            if (cmds == null)
            {
                sb.Append(']');
                return;
            }
            for (int i = 0; i < cmds.Count; i++)
            {
                if (i > 0) sb.Append(',');
                var cmd = cmds[i];
                if (cmd == null)
                {
                    sb.Append("{\"index\":").Append(i);
                    sb.Append(",\"typeId\":\"invalid\",\"label\":\"(null)\",\"enabled\":false");
                    sb.Append(",\"error\":\"Invalid row (null command)\",\"running\":false,\"fields\":[]}");
                    continue;
                }
                bool isRunning = _isRunning && i == GetRunningIndexInActiveView();
                string? err = _frameValidationErrors != null && i < _frameValidationErrors.Length ? _frameValidationErrors[i] : null;
                sb.Append("{\"index\":").Append(i);
                sb.Append(",\"typeId\":\"").Append(TimelineJsonHelper.EscapeJsonString(cmd.TypeId)).Append('"');
                sb.Append(",\"label\":\"").Append(TimelineJsonHelper.EscapeJsonString(cmd.GetDisplayLabel(_runContext))).Append('"');
                sb.Append(",\"enabled\":").Append(cmd.Enabled ? "true" : "false");
                sb.Append(",\"error\":").Append(err != null ? "\"" + TimelineJsonHelper.EscapeJsonString(err) + "\"" : "null");
                sb.Append(",\"running\":").Append(isRunning ? "true" : "false");
                sb.Append(",\"fields\":").Append(cmd.BuildEditSchemaJson());
                if (cmd is SubTimelineCommand st)
                {
                    sb.Append(",\"subCount\":").Append(st.SubCommands?.Count ?? 0);
                    sb.Append(",\"subTitle\":\"").Append(TimelineJsonHelper.EscapeJsonString(st.Title ?? "")).Append('"');
                }
                sb.Append('}');
            }
            sb.Append(']');
        }

        public static string WebGetVariablesJson()
        {
            var inst = ActiveInstance;
            if (inst == null) return "{\"scope\":\"idle\",\"variables\":[]}";
            bool running = inst._isRunning && inst._runContext != null;
            var store = running ? inst._runContext!.Variables : inst._designTimeVariables;
            return BuildVarStoreJson(running ? "run" : "design", store, inst);
        }

        public static string WebGetGlobalsJson()
        {
            var inst = ActiveInstance;
            if (inst == null) return "{\"variables\":[]}";
            return BuildVarStoreJson("global", inst._persistentVariables, inst, globalsOnly: true);
        }

        private static string BuildVarStoreJson(string scope, TimelineVariableStore store, ActionTimeline inst, bool globalsOnly = false)
        {
            var sb = new StringBuilder();
            sb.Append("{\"scope\":\"").Append(scope).Append("\",\"variables\":[");
            var snapshot = store.GetSnapshotForDisplay();
            var globalNames = new HashSet<string>(StringComparer.Ordinal);
            if (!globalsOnly && inst._isRunning)
                foreach (var (gname, _, _) in inst._persistentVariables.GetSnapshotForDisplay())
                    if (!string.IsNullOrEmpty(gname)) globalNames.Add(gname);
            bool first = true;
            foreach (var (name, type, value) in snapshot)
            {
                if (string.IsNullOrEmpty(name)) continue;
                if (!globalsOnly && globalNames.Contains(name)) continue;
                if (!first) sb.Append(',');
                first = false;
                sb.Append("{\"name\":\"").Append(TimelineJsonHelper.EscapeJsonString(name))
                  .Append("\",\"type\":\"").Append(TimelineJsonHelper.EscapeJsonString(type))
                  .Append("\",\"value\":\"").Append(TimelineJsonHelper.EscapeJsonString(value)).Append('"');
                if (type == "list")
                {
                    sb.Append(",\"editText\":\"").Append(TimelineJsonHelper.EscapeJsonString(
                        WebListToEditText(store.GetList(name)))).Append('"');
                }
                else if (type == "dict")
                {
                    sb.Append(",\"editText\":\"").Append(TimelineJsonHelper.EscapeJsonString(
                        WebSerializeDictText(store.GetDict(name)))).Append('"');
                }
                sb.Append('}');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static string WebGetCategoriesJson()
        {
            var sb = new StringBuilder();
            sb.Append("{\"categories\":[");
            for (int i = 0; i < WebCategoryNames.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append("{\"name\":\"").Append(TimelineJsonHelper.EscapeJsonString(WebCategoryNames[i])).Append("\",\"buttons\":[");
                var buttons = WebCategoryButtons[i];
                for (int b = 0; b < buttons.Length; b++)
                {
                    if (b > 0) sb.Append(',');
                    sb.Append('"').Append(TimelineJsonHelper.EscapeJsonString(buttons[b])).Append('"');
                }
                sb.Append("]}");
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static string WebGetCommandSchemaJson(string typeId)
        {
            try
            {
                var cmd = TimelineCommandFactory.Create(typeId);
                return "{\"typeId\":\"" + TimelineJsonHelper.EscapeJsonString(typeId) + "\",\"fields\":" + cmd.BuildEditSchemaJson() + "}";
            }
            catch (Exception ex)
            {
                return "{\"error\":\"" + TimelineJsonHelper.EscapeJsonString(ex.Message) + "\"}";
            }
        }

        public static string WebGetMetaOptionsJson(string source)
        {
            string[] options = source switch
            {
                "clothingParts" => ClothingStateCache.GetPartNames()?.ToArray() ?? Array.Empty<string>(),
                "accessoryParts" => AccessoryStateCache.GetSlotNames()?.ToArray() ?? Array.Empty<string>(),
                _ => Array.Empty<string>(),
            };
            var sb = new StringBuilder();
            sb.Append("{\"source\":\"").Append(TimelineJsonHelper.EscapeJsonString(source)).Append("\",\"options\":[");
            for (int i = 0; i < options.Length; i++)
            {
                if (i > 0) sb.Append(',');
                sb.Append('"').Append(TimelineJsonHelper.EscapeJsonString(options[i])).Append('"');
            }
            sb.Append("]}");
            return sb.ToString();
        }

        public static void WebPostRun(string body)
        {
            var inst = ActiveInstance;
            if (inst == null) return;
            string action = ReadJsonString(body, "action") ?? "";
            switch (action)
            {
                case "start":
                    int from = ReadJsonInt(body, "fromIndex", 0);
                    inst.StartTimeline(from);
                    break;
                case "stop":
                    inst._stopRequested = true;
                    break;
                case "pause":
                    if (inst._isRunning && !inst._isPaused)
                    {
                        inst._pauseStartTime = Time.realtimeSinceStartup;
                        inst._isPaused = true;
                    }
                    break;
                case "resume":
                    if (inst._isRunning && inst._isPaused)
                    {
                        inst._totalPausedDuration += Time.realtimeSinceStartup - inst._pauseStartTime;
                        inst._pauseStartTime = 0f;
                        inst._isPaused = false;
                    }
                    break;
                case "toggle":
                    string key = ReadJsonString(body, "key") ?? "";
                    if (key == "autoscroll") inst._autoscrollDuringRun = !inst._autoscrollDuringRun;
                    else if (key == "debug") inst._debugMode = !inst._debugMode;
                    else if (key == "crosses") inst._showMousePositions = !inst._showMousePositions;
                    break;
                case "set":
                    key = ReadJsonString(body, "key") ?? "";
                    bool val = ReadJsonBool(body, "value");
                    if (key == "autoscroll") inst._autoscrollDuringRun = val;
                    else if (key == "debug") inst._debugMode = val;
                    else if (key == "crosses") inst._showMousePositions = val;
                    break;
            }
        }

        public static void WebPostPending(string body)
        {
            var inst = ActiveInstance;
            var ctx = inst?._runContext;
            if (ctx == null) return;
            string action = ReadJsonString(body, "action") ?? "";
            Action? cb = action switch
            {
                "confirm" => ctx.PendingConfirmCallback,
                "resolve" => ctx.PendingResolveCallback,
                "retry" => ctx.PendingRetryCallback,
                "screenshotContinue" => ctx.PendingScreenshotAdvanceCallback,
                _ => null,
            };
            if (cb == null) return;
            if (action == "confirm") ctx.PendingConfirmCallback = null;
            else if (action == "resolve") ctx.PendingResolveCallback = null;
            else if (action == "retry") ctx.PendingRetryCallback = null;
            else if (action == "screenshotContinue") ctx.PendingScreenshotAdvanceCallback = null;
            cb.Invoke();
        }

        public static void WebPostView(string body)
        {
            var inst = ActiveInstance;
            if (inst == null) return;
            string action = ReadJsonString(body, "action") ?? "";
            if (action == "back")
            {
                if (inst._viewStack.Count > 0) inst.CloseSubTimelineView();
                return;
            }
            if (action == "open")
            {
                int index = ReadJsonInt(body, "index", -1);
                if (index < 0 || index >= inst._activeCommands.Count) return;
                if (inst._activeCommands[index] is SubTimelineCommand st)
                    inst.OpenSubTimelineView(st);
            }
        }

        public static void WebAddCommand(string body)
        {
            var inst = ActiveInstance;
            if (inst == null) return;
            string typeId = ReadJsonString(body, "typeId") ?? "";
            if (string.IsNullOrEmpty(typeId)) return;
            inst.AddCommand(typeId);
        }

        public static void WebPatchCommand(int index, string body)
        {
            var inst = ActiveInstance;
            if (inst == null || index < 0 || index >= inst._activeCommands.Count) return;
            var cmd = inst._activeCommands[index];
            if (body.Contains("\"enabled\""))
                cmd.Enabled = ReadJsonBool(body, "enabled");
            if (body.Contains("\"payload\""))
                cmd.DeserializePayload(ReadJsonString(body, "payload") ?? "");
            string? move = ReadJsonString(body, "move");
            if (move == "up" && index > 0)
            {
                var c = inst._activeCommands[index];
                inst._activeCommands.RemoveAt(index);
                inst._activeCommands.Insert(index - 1, c);
                inst.SaveTimeline();
            }
            else if (move == "down" && index < inst._activeCommands.Count - 1)
            {
                var c = inst._activeCommands[index];
                inst._activeCommands.RemoveAt(index);
                inst._activeCommands.Insert(index + 1, c);
                inst.SaveTimeline();
            }
            else if (body.Contains("\"duplicate\":true"))
            {
                var clone = inst.CloneCommandDeep(cmd);
                if (clone != null)
                {
                    inst._activeCommands.Insert(index + 1, clone);
                    inst.SaveTimeline();
                }
            }
            else
                inst.SaveTimeline();
        }

        public static void WebPatchCommandField(int index, string body)
        {
            var inst = ActiveInstance;
            if (inst == null || index < 0 || index >= inst._activeCommands.Count) return;
            string fieldId = ReadJsonString(body, "fieldId") ?? "";
            string? value = ReadJsonString(body, "value");
            inst._activeCommands[index].ApplyWebEditField(fieldId, value);
            inst.SaveTimeline();
        }

        public static void WebDeleteCommand(int index)
        {
            var inst = ActiveInstance;
            if (inst == null || index < 0 || index >= inst._activeCommands.Count) return;
            inst._activeCommands.RemoveAt(index);
            inst.SaveTimeline();
        }

        public static void WebPutVariables(string body)
        {
            var inst = ActiveInstance;
            if (inst == null) return;
            ApplyVarPut(body, inst._isRunning && inst._runContext != null ? inst._runContext.Variables : inst._designTimeVariables);
        }

        public static void WebPutGlobals(string body)
        {
            var inst = ActiveInstance;
            if (inst == null) return;
            ApplyVarPut(body, inst._persistentVariables);
            inst.MarkPersistentVarsDirty();
        }

        private static void ApplyVarPut(string body, TimelineVariableStore store)
        {
            string action = ReadJsonString(body, "action") ?? "set";
            if (action == "remove")
            {
                string name = ReadJsonString(body, "name") ?? "";
                if (!string.IsNullOrEmpty(name)) store.Remove(name);
                return;
            }
            if (action == "add")
            {
                string name = ReadJsonString(body, "name") ?? "";
                string type = ReadJsonString(body, "type") ?? "string";
                string value = ReadJsonString(body, "value") ?? "";
                if (string.IsNullOrEmpty(name)) return;
                switch (type)
                {
                    case "int": store.SetIntExclusive(name, int.TryParse(value, out int iv) ? iv : 0); break;
                    case "bool": store.SetBoolExclusive(name, value.Equals("true", StringComparison.OrdinalIgnoreCase) || value == "1"); break;
                    case "list": store.SetList(name, WebParseListLines(value)); break;
                    case "dict": store.SetDict(name, WebParseDictText(value)); break;
                    default: store.SetStringExclusive(name, value); break;
                }
                return;
            }
            string n = ReadJsonString(body, "name") ?? "";
            string t = ReadJsonString(body, "type") ?? "string";
            string v = ReadJsonString(body, "value") ?? "";
            if (string.IsNullOrEmpty(n)) return;
            switch (t)
            {
                case "int": store.SetInt(n, int.TryParse(v, out int i) ? i : 0); break;
                case "bool": store.SetBoolExclusive(n, v.Equals("true", StringComparison.OrdinalIgnoreCase)); break;
                case "list": store.SetList(n, WebParseListLines(v)); break;
                case "dict": store.SetDict(n, WebParseDictText(v)); break;
                default: store.SetString(n, v); break;
            }
        }

        private static string WebListToEditText(IReadOnlyList<string> items)
        {
            if (items == null || items.Count == 0) return "";
            var lines = new List<string>();
            foreach (string item in items)
            {
                if (string.IsNullOrEmpty(item)) continue;
                if (item.IndexOf("\\n", StringComparison.Ordinal) >= 0)
                {
                    foreach (string part in item.Split(new[] { "\\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string p = part.Trim();
                        if (p.Length > 0) lines.Add(p);
                    }
                }
                else lines.Add(item);
            }
            return string.Join("\n", lines);
        }

        private static string[] WebParseListLines(string text)
        {
            if (string.IsNullOrEmpty(text)) return Array.Empty<string>();
            var lines = text.Split(new[] { '\r', '\n' }, StringSplitOptions.None);
            var trimmed = new List<string>(lines.Length);
            foreach (string line in lines)
            {
                string t = line.Trim();
                if (t.Length == 0) continue;
                // Repair list items saved with literal "\n" from the old web JSON parser.
                if (t.IndexOf("\\n", StringComparison.Ordinal) >= 0)
                {
                    foreach (string part in t.Split(new[] { "\\n" }, StringSplitOptions.RemoveEmptyEntries))
                    {
                        string p = part.Trim();
                        if (p.Length > 0) trimmed.Add(p);
                    }
                }
                else trimmed.Add(t);
            }
            return trimmed.ToArray();
        }

        private static Dictionary<string, string> WebParseDictText(string text)
        {
            var dict = new Dictionary<string, string>(StringComparer.OrdinalIgnoreCase);
            if (string.IsNullOrEmpty(text)) return dict;
            foreach (string line in text.Split(new[] { '\r', '\n' }, StringSplitOptions.None))
            {
                string trimmed = line.Trim();
                if (trimmed.Length == 0) continue;
                int eq = trimmed.IndexOf('=');
                if (eq < 0) continue;
                string k = trimmed.Substring(0, eq).Trim();
                if (k.Length == 0) continue;
                dict[k] = trimmed.Substring(eq + 1);
            }
            return dict;
        }

        private static string WebSerializeDictText(Dictionary<string, string> dict)
        {
            if (dict == null || dict.Count == 0) return "";
            var sb = new StringBuilder();
            foreach (var kv in dict)
            {
                if (sb.Length > 0) sb.Append('\n');
                sb.Append(kv.Key).Append('=').Append(kv.Value);
            }
            return sb.ToString();
        }

        internal static void WebApplyStudioSettings(string body, TimelineWebConfig config)
        {
            string? mode = ReadJsonString(body, "mode");
            if (mode == "live") StudioLiveCapture.Mode = StudioViewMode.Live;
            else if (mode == "screenshot-follow") StudioLiveCapture.Mode = StudioViewMode.ScreenshotFollow;
            string? preset = ReadJsonString(body, "preset");
            if (!string.IsNullOrEmpty(preset)) config.StudioPreset = preset;
            int viewers = ReadJsonInt(body, "viewers", -1);
            if (viewers >= 0) StudioLiveCapture.SetViewerCount(viewers);
        }

        private static string? ReadJsonString(string json, string key)
            => TimelineJsonHelper.TryReadJsonStringProperty(json, key);

        private static int ReadJsonInt(string json, string key, int fallback)
        {
            string search = "\"" + key + "\"";
            int i = json.IndexOf(search, StringComparison.Ordinal);
            if (i < 0) return fallback;
            int colon = json.IndexOf(':', i);
            if (colon < 0) return fallback;
            int end = colon + 1;
            while (end < json.Length && char.IsWhiteSpace(json[end])) end++;
            int start = end;
            while (end < json.Length && (char.IsDigit(json[end]) || json[end] == '-')) end++;
            if (end <= start) return fallback;
            return int.TryParse(json.Substring(start, end - start), NumberStyles.Integer, CultureInfo.InvariantCulture, out int v) ? v : fallback;
        }

        private static bool ReadJsonBool(string json, string key)
        {
            string search = "\"" + key + "\"";
            int i = json.IndexOf(search, StringComparison.Ordinal);
            if (i < 0) return false;
            return json.IndexOf("true", i, Math.Min(20, json.Length - i), StringComparison.OrdinalIgnoreCase) >= 0;
        }
    }
}
