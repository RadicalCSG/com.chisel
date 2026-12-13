using UnityEngine;
using Chisel.Components;
using UnityEditor;
using UnityEditor.Overlays;

namespace Chisel.Editors
{
    [Overlay(typeof(SceneView), ChiselSurfaceOverlay.kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "surface_edit" + ChiselNodeComponent.kIconExtension)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselSurfaceOverlay : IMGUIOverlay, ITransientOverlay
    {
        const string kOverlayTitle = "Surface Options";
        
        public const int kMinWidth = ((252 + 32) - ((32 + 2) * ChiselPlacementToolsSelectionWindow.kToolsWide)) + (ChiselPlacementToolsSelectionWindow.kButtonSize * ChiselPlacementToolsSelectionWindow.kToolsWide);
        public readonly static GUILayoutOption kMinWidthLayout = GUILayout.MinWidth(kMinWidth);

        // shown while its tool is in use: Unity's active tool, whatever tool comes next
        public bool visible => UnityEditor.EditorTools.ToolManager.activeToolType == typeof(ChiselUVTool);

        public override void OnGUI()
        {
            EditorGUILayout.GetControlRect(false, 0, kMinWidthLayout);
            var sceneView = containerWindow as SceneView;
            ChiselUVTool.ModeButtonsGUI();
            ChiselUVToolCommon.Instance.OnSceneSettingsGUI(sceneView);
        }
    }
}
