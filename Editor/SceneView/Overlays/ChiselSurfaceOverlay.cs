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
        
        // the surface flags fit in two rows beside the preview
        internal static float MinWidth => ChiselUVToolCommon.WidthForShortestMaterialProp;

        // shown while its tool is in use: Unity's active tool, whatever tool comes next
        public bool visible => UnityEditor.EditorTools.ToolManager.activeToolType == typeof(ChiselUVTool);

        public override void OnGUI()
        {
            EditorGUILayout.GetControlRect(false, 0, GUILayout.MinWidth(MinWidth));
            var sceneView = containerWindow as SceneView;
            ChiselUVTool.ModeButtonsGUI();
            ChiselUVToolCommon.Instance.OnSceneSettingsGUI(sceneView);
        }
    }
}
