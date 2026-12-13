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

        static bool s_Visible = false;
        public bool visible { get { return s_Visible && Tools.current == Tool.Custom; } }

        public static void Show() { s_Visible = true; }
        public static void Hide() { s_Visible = false; }

        public override void OnGUI()
        {
            EditorGUILayout.GetControlRect(false, 0, kMinWidthLayout);
            var sceneView = containerWindow as SceneView;
            ChiselUVTool.ModeButtonsGUI();
            ChiselUVToolCommon.Instance.OnSceneSettingsGUI(sceneView);
        }
    }
}
