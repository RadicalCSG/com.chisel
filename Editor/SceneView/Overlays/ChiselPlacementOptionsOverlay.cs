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

        // shown while its tool is in use: Unity's active tool, whatever tool comes next
        public bool visible => UnityEditor.EditorTools.ToolManager.activeToolType == typeof(ChiselPlacementTool);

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
