using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    // The UV tool's Move mode
    static class ChiselUVMoveTool
    {
        readonly static int kSurfaceMoveHash			= "SurfaceMove".GetHashCode();

        // True when the Scene view needs a repaint
        internal static bool OnSceneGUI(Rect dragArea)
        {
            // only the selected surfaces light up: they're what can be dragged
            var repaint = ChiselUVToolCommon.UpdateSurfaceHover(dragArea, SelectionType.Subtractive);
            return SurfaceMoveTool(dragArea) || repaint;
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

        private static bool SurfaceMoveTool(Rect dragArea)
        {
            var id = GUIUtility.GetControlID(kSurfaceMoveHash, FocusType.Keyboard, dragArea);
            if (!ChiselUVToolCommon.SurfaceToolBase(id, dragArea))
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
