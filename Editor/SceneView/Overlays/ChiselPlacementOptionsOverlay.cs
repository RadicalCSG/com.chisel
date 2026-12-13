using UnityEngine;
using Chisel.Components;
using UnityEditor;
using UnityEditor.Overlays;

namespace Chisel.Editors
{
    [Overlay(typeof(SceneView), ChiselPlacementOptionsOverlay.kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "size_base_from_corner" + ChiselNodeComponent.kIconExtension)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselPlacementOptionsOverlay : IMGUIOverlay, ITransientOverlay
    {
        public const string kOverlayTitle = "Placement Options";

        public const int kMinWidth = ((245 + 32) - ((32 + 2) * ChiselPlacementToolsSelectionWindow.kToolsWide)) + (ChiselPlacementToolsSelectionWindow.kButtonSize * ChiselPlacementToolsSelectionWindow.kToolsWide);
        public readonly static GUILayoutOption kMinWidthLayout = GUILayout.MinWidth(kMinWidth);

        static bool s_Visible = false;
        public bool visible { get { return s_Visible && Tools.current == Tool.Custom; } }

        public static void Show() { s_Visible = true; }
        public static void Hide() { s_Visible = false; }

        static ChiselPlacementToolInstance currentInstance;

        public override void OnGUI()
        {
            EditorGUILayout.GetControlRect(false, 0, kMinWidthLayout);
            var sceneView = containerWindow as SceneView;
            var generatorMode = ChiselGeneratorManager.GeneratorMode;
            if (currentInstance != generatorMode)
            {
                currentInstance = generatorMode;
                this.displayName = $"Create {generatorMode.ToolName}";
            }
            generatorMode.OnSceneSettingsGUI(sceneView);
        }
    }
}
