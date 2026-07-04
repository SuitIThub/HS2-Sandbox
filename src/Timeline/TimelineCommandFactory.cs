using System;

namespace HS2SandboxPlugin
{
    /// <summary>
    /// Creates timeline commands by type id. Extend when adding new command types.
    /// </summary>
    public static class TimelineCommandFactory
    {
        public static TimelineCommand Create(string typeId)
        {
            return typeId switch
            {
                "simulate_key" => new SimulateKeyCommand(),
                "simulate_mouse" => new SimulateMouseCommand(),
                "move_mouse" => new MoveMouseCommand(),
                "scroll" => new ScrollCommand(),
                "pause" => new PauseCommand(),
                "sound" => new SoundCommand(),
                "wait_screenshot" => new WaitForScreenshotCommand(),
                "wait_empty_screenshots" => new WaitForEmptyScreenshotsCommand(),
                "checkpoint" => new CheckpointCommand(),
                "jump" => new JumpToCheckpointCommand(),
                "loop" => new LoopCommand(),
                "confirm" => new ConfirmCommand(),
                "resolve_on_issue" => new ResolveOnIssueCommand(),
                "resolve_on_count" => new ResolveOnCountCommand(),
                "start_tracking" => new StartTrackingCommand(),
                "stop_tracking" => new StopTrackingCommand(),
                "copy_rename" => new CopyRenameCommand(),
                "clear_tracked" => new ClearTrackedFilesCommand(),
                "pose_library" => new PoseLibraryCommand(),
                "pose_apply" => new PoseApplyCommand(),
                "pose_apply_group" => new PoseApplyGroupCommand(),
                "vnge_scene_next" => new VngeSceneNextCommand(),
                "vnge_scene_prev" => new VngeScenePrevCommand(),
                "vnge_next_scene" => new VngeNextSceneCommand(),
                "vnge_prev_scene" => new VngePrevSceneCommand(),
                "vnge_load_scene" => new VngeLoadSceneByIndexCommand(),
                "clothing_state" => new ClothingStateCommand(),
                "accessory_state" => new AccessoryStateCommand(),
                "gdc_wardrobe_state" => new GdcWardrobeStateCommand(),
                "set_source_path" => new SetSourcePathCommand(),
                "set_destination_path" => new SetDestinationPathCommand(),
                "set_name_pattern" => new SetNamePatternCommand(),
                "set_rule_counter" => new SetCounterRuleCommand(),
                "set_rule_list" => new SetListRuleCommand(),
                "set_rule_batch" => new SetBatchRuleCommand(),
                "screenshot" => new ScreenshotCommand(),
                "screenshot_alpha" => new ScreenshotAlphaModeCommand(),
                "screenshot_resolution" => new ScreenshotResolutionCommand(),
                "screenshot_save_path" => new ScreenshotSavePathCommand(),
                "screenshot_alt_path_var" => new ScreenshotAltPathVarCommand(),
                "outfit_rotate" => new OutfitRotateCommand(),
                "outfit_by_name" => new OutfitByNameCommand(),
                "set" => new SetVariableCommand(),
                "set_string" => new SetStringCommand(),
                "str_replace" => new StrReplaceCommand(),
                "str_split" => new StrSplitCommand(),
                "set_integer" => new SetIntegerCommand(),
                "get" => new GetVariableCommand(),
                "set_list" => new SetListCommand(),
                "calc" => new CalcCommand(),
                "if" => new WhileCommand(),
                "list" => new ListCommand(),
                "range" => new RangeCommand(),
                "label" => new LabelCommand(),
                "display" => new DisplayCommand(),
                "sub_timeline" => new SubTimelineCommand(),
                "sub_timeline_param" => new SubTimelineParamCommand(),
                "sub_if" => new SubBlockIfCommand(),
                "sub_elseif" => new SubBlockElseIfCommand(),
                "sub_else" => new SubBlockElseCommand(),
                "sub_endif" => new SubBlockEndIfCommand(),
                "return" => new ReturnCommand(),
                "video_record" => new VideoRecordCommand(),
                "set_camera_by_name" => new SetCameraByNameCommand(),
                "select_object_by_name" => new SelectObjectByNameCommand(),
                "set_object_visible_by_name" => new SetObjectVisibleByNameCommand(),
                "replace_chara_card" => new ReplaceCharaCardCommand(),
                "load_coordinate_card" => new LoadCoordinateCardCommand(),
                "dict_set" => new DictSetCommand(),
                "dict_get" => new DictGetCommand(),
                "list_apply_dict" => new ListApplyDictCommand(),
                "list_insert" => new ListInsertCommand(),
                "list_remove" => new ListRemoveCommand(),
                "get_fashion" => new GetFashionCommand(),
                _ => throw new ArgumentException($"Unknown timeline command type: {typeId}", nameof(typeId))
            };
        }
    }
}
