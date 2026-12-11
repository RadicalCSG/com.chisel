using UnityEngine;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEditor.EditorTools;
#if !UNITY_2020_2_OR_NEWER
using ToolManager = UnityEditor.EditorTools;
#endif

namespace Chisel.Editors
{

    //[EditorTool("Chisel " + kToolName + " Tool", typeof(ChiselNode))]
    sealed class ChiselUVMoveTool : ChiselEditToolBase
    {
        const string kToolName = "UV Move";
        public override string ToolName => kToolName;

        public static bool IsActive() { return ToolManager.activeToolType == typeof(ChiselUVMoveTool); }

        #region Keyboard Shortcut
        const string kEditModeShotcutName = kToolName + " Mode";
        [Shortcut(ChiselKeyboardDefaults.ShortCutEditModeBase + kEditModeShotcutName, ChiselKeyboardDefaults.SwitchToUVMoveMode, displayName = kEditModeShotcutName)]
        public static void ActivateTool() { ToolManager.SetActiveTool<ChiselUVMoveTool>(); }
        #endregion
        public override SnapSettings ToolUsedSnappingModes { get { return Chisel.Editors.SnapSettings.AllUV; } }

        public override void OnActivate()
        {
            base.OnActivate();
            ChiselUVToolCommon.Instance.OnActivate();
            ChiselOutlineRenderer.VisualizationMode = VisualizationMode.Surface;
        }

        public override void OnDeactivate()
        {
            base.OnDeactivate();
            ChiselUVToolCommon.Instance.OnDeactivate();
        }

        readonly static int kSurfaceEditModeHash		= "SurfaceMoveEditMode".GetHashCode();
        readonly static int kSurfaceMoveHash			= "SurfaceMove".GetHashCode();


        public override void OnSceneGUI(SceneView sceneView, Rect dragArea)
        {
            var defaultID = GUIUtility.GetControlID(kSurfaceEditModeHash, FocusType.Keyboard, dragArea);
            HandleUtility.AddDefaultControl(defaultID);

            var selectionType	= ChiselRectSelectionManager.GetCurrentSelectionType();
            var repaint			= ChiselUVToolCommon.SurfaceSelection(dragArea, selectionType);            
            repaint = SurfaceMoveTool(selectionType,   dragArea) || repaint; 
            
            // Set cursor depending on selection type and/or active tool
            {
                MouseCursor cursor;
                switch (selectionType)
                {
                    default: cursor = MouseCursor.MoveArrow; break;
                    case SelectionType.Additive:    cursor = MouseCursor.ArrowPlus; break;
                    case SelectionType.Subtractive: cursor = MouseCursor.ArrowMinus; break;
                }
                EditorGUIUtility.AddCursorRect(dragArea, cursor);
            }
            
            // Repaint the scene-views if we need to
            if (repaint &&
                // avoid infinite loop
                Event.current.type != EventType.Layout &&
                Event.current.type != EventType.Repaint)
                SceneView.RepaintAll();
        }

        #region Surface Move Tool
        internal static void TranslateSurfacesInWorldSpace(Vector3 translation)
        {
            if (!ChiselLockGUI.TryRecord(ChiselUVToolCommon.s_SelectedNodes, "Moved UV coordinates"))
                return;
            for (int i = 0; i < ChiselUVToolCommon.s_SelectedSurfaceReferences.Length; i++)
                TranslateSurfaceInWorldSpace(i, translation);
        }

        // Of one of the selected surfaces
        internal static void TranslateSurfaceInWorldSpace(int index, Vector3 translation)
        {
            var surface = ChiselUVToolCommon.s_SelectedSurfaceReferences[index];
            // a hotspot mapped surface's texture moves by its offset, in repeats (snapped to the tile's texels)
            if (ChiselUVToolCommon.IsHotspotMapped(surface))
            {
                ChiselUVToolCommon.MoveHotspot(surface, index, translation);
                return;
            }
            // Translates the uv surfaces in a given direction. Since the z direction, relatively to the surface, 
            // is basically removed in this calculation, it should behave well when we move multiple selected surfaces
            // in any direction.
            var movementInWorldSpace = Matrix4x4.TRS(-translation, Quaternion.identity, Vector3.one); 
            surface.WorldSpaceTransformUV(movementInWorldSpace, ChiselUVToolCommon.s_SelectedUVMatrices[index]);
        }

        private static bool SurfaceMoveTool(SelectionType selectionType, Rect dragArea)
        {
            var id = GUIUtility.GetControlID(kSurfaceMoveHash, FocusType.Keyboard, dragArea);
            if (!ChiselUVToolCommon.SurfaceToolBase(id, selectionType, dragArea))
                return false;

            bool needRepaint = false;
            switch (Event.current.GetTypeForControl(id))
            {
                case EventType.Repaint:
                {
                    if (!ChiselUVToolCommon.ToolIsDragging)
                        break;

                    ChiselUVToolCommon.RenderIntersectionPoint();
                    ChiselUVToolCommon.RenderSnapEvent();
                    ChiselUVToolCommon.RenderMovement();

                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!ChiselUVToolCommon.IsToolEnabled(id))
                        break;

                    ChiselUVToolCommon.StartToolDragging();
                    TranslateSurfacesInWorldSpace(ChiselUVToolCommon.s_WorldDragDeltaVector);
                    break;
                }
            }
            return needRepaint;
        }
        #endregion
    }
}
