using BepInEx;
using KKAPI.Studio.UI;
using UnityEngine;

namespace HS2SandboxPlugin
{
    [BepInPlugin(PluginGuid, PluginName, PluginVersion)]
    [BepInProcess(PluginProcessTargets.StudioNeoV2)]
    public class FileEditorModulePlugin : BaseUnityPlugin
    {
        public const string PluginGuid = "com.hs2.sandbox.fileeditor";
        public const string PluginName = "HS2 Sandbox - File Editor";
        public const string PluginVersion = "1.0.0";

        private static Texture2D _icon = null!;
        private static ToolbarToggle _toolbarToggle = null!;

        private void Awake()
        {
            SandboxServices.Initialize(Logger, Config);
            Logger.LogInfo($"{PluginName} v{PluginVersion} loaded");
        }

        private void Start()
        {
            var gui = gameObject.AddComponent<SandboxGUI>();
            gui.RegisterWindow(SandboxWindowKeys.FileEditor, gameObject.AddComponent<FileEditorWindow>(), initialVisible: false);

            _icon = ToolbarIconLoader.LoadPng("editor-icon.png");
            _toolbarToggle = CustomToolbarButtons.AddLeftToolbarToggle(
                _icon,
                onValueChanged: val => gui.SetFileEditorVisible(val));
            _toolbarToggle.Value = gui.IsFileEditorVisible;

            gui.WindowVisibilityChanged += (key, visible) =>
            {
                if (key == SandboxWindowKeys.FileEditor && _toolbarToggle != null)
                    _toolbarToggle.Value = visible;
            };
        }
    }
}
