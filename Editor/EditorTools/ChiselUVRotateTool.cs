using Chisel.Core;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    // The UV tool's Rotate mode
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselUVRotateTool
    {
		const float kMinRotateDiameter = 1.0f;

		static Vector3 s_FromWorldVector = default;
		static bool s_HaveRotateStartAngle = false;
		static float s_RotateAngle = 0;

        readonly static int kSurfaceRotateHash			= "SurfaceRotate".GetHashCode();
        
        // True when the Scene view needs a repaint
        internal static bool OnSceneGUI(Rect dragArea)
        {
            // only the selected surfaces light up: they're what can be dragged
            var repaint = ChiselUVToolCommon.UpdateSurfaceHover(dragArea, SelectionType.Subtractive);
            return SurfaceRotateTool(dragArea) || repaint;
        }

        #region Surface Rotate Tool
        internal static void RotateSurfacesInWorldSpace(Vector3 center, Vector3 normal, float rotateAngle)
        {
            if (!ChiselLockGUI.TryRecord(ChiselUVToolCommon.s_SelectedNodes, "Rotate UV coordinates"))
                return;
            for (int i = 0; i < ChiselUVToolCommon.s_SelectedSurfaceReferences.Length; i++)
                RotateSurfaceInWorldSpace(i, center, normal, rotateAngle);
        }

        // Of one of the selected surfaces
        internal static void RotateSurfaceInWorldSpace(int index, Vector3 center, Vector3 normal, float rotateAngle)
        {
            var surface = ChiselUVToolCommon.s_SelectedSurfaceReferences[index];
            // a hotspot mapped surface's texture turns by its rotation (the uv rotation is the other way round)
            if (ChiselUVToolCommon.IsHotspotMapped(surface))
            {
                ChiselUVToolCommon.RotateHotspot(surface, index, normal, -rotateAngle);
                return;
            }
            var rotation = ChiselUVMath.RotationInPlane(surface.WorldToPlaneSpaceRotation, center, normal, rotateAngle);
            surface.PlaneSpaceTransformUV(rotation, ChiselUVToolCommon.s_SelectedUVMatrices[index]);
        }

        private static bool SurfaceRotateTool(Rect dragArea)
        {
            var id = GUIUtility.GetControlID(kSurfaceRotateHash, FocusType.Keyboard, dragArea);
            if (!ChiselUVToolCommon.SurfaceToolBase(id, dragArea))
                return false;
            
            bool needRepaint = false;            
            if (!ChiselUVToolCommon.IsToolEnabled(id))
            {
                needRepaint = s_HaveRotateStartAngle;
                s_HaveRotateStartAngle = false;
                ChiselUVToolCommon.s_PointHasSnapped = false;
            }
            
            switch (Event.current.GetTypeForControl(id))
            {
                case EventType.Repaint:
                {
                    if (s_HaveRotateStartAngle)
                    {
                        var toWorldVector   = ChiselUVToolCommon.s_WorldDragDeltaVector;
                        var magnitude       = toWorldVector.magnitude;
                        toWorldVector /= magnitude;

                        Handles.DrawWireDisc(ChiselUVToolCommon.s_WorldStartPosition, ChiselUVToolCommon.s_WorldProjectionPlane.normal, magnitude);
                        if (s_HaveRotateStartAngle)
                        {
                            var snappedToWorldVector = Quaternion.AngleAxis(s_RotateAngle, ChiselUVToolCommon.s_WorldDragPlane.normal) * s_FromWorldVector;
                            Handles.DrawDottedLine(ChiselUVToolCommon.s_WorldStartPosition, ChiselUVToolCommon.s_WorldStartPosition + (s_FromWorldVector      * magnitude), 4.0f);
                            Handles.DrawDottedLine(ChiselUVToolCommon.s_WorldStartPosition, ChiselUVToolCommon.s_WorldStartPosition + (snappedToWorldVector * magnitude), 4.0f);
                        } else
                            Handles.DrawDottedLine(ChiselUVToolCommon.s_WorldStartPosition, ChiselUVToolCommon.s_WorldStartPosition + (toWorldVector * magnitude), 4.0f);
                    }
                    if (ChiselUVToolCommon.IsToolEnabled(id))
                    {
                        if (s_HaveRotateStartAngle)
                            ChiselUVToolCommon.RenderValue(Units.ToRoundedAngleString(s_RotateAngle));
                        if (s_HaveRotateStartAngle &&
                            ChiselUVToolCommon.s_PointHasSnapped)
                        {
                            ChiselUVToolCommon.RenderIntersectionPoint();
                            ChiselUVToolCommon.RenderSnapEvent();
                        }
                    } 
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!ChiselUVToolCommon.IsToolEnabled(id))
                        break;
                    
                    if (ChiselUVToolCommon.StartToolDragging())
                    {
                        s_HaveRotateStartAngle = false;
                        ChiselUVToolCommon.s_PointHasSnapped = false;
                    }

                    var toWorldVector = ChiselUVToolCommon.s_WorldDragDeltaVector;
                    if (!s_HaveRotateStartAngle)
                    {
                        var handleSize		= HandleUtility.GetHandleSize(ChiselUVToolCommon.s_WorldStartPosition);	
                        var minDiameterSqr	= handleSize * kMinRotateDiameter;
                        // Only start rotating when we've moved the cursor far away enough from the center of rotation
                        if (toWorldVector.sqrMagnitude > minDiameterSqr)
                        {
                            // Switch to rotation mode, we have a center and a start angle to compare with, 
                            // from now on, when we move the mouse we change the rotation angle relative to this first angle.
                            s_HaveRotateStartAngle = true;
                            ChiselUVToolCommon.s_PointHasSnapped = false;
                            s_FromWorldVector = toWorldVector.normalized;
                            s_RotateAngle = 0;

                            // We override the snapping settings to only allow snapping against vertices & edges, 
                            // we do this only after we have our starting vector, so that when we rotate we're not constantly
                            // snapping against the grid when we really just want to be able to snap against the current rotation step.
                            // On the other hand, we do want to be able to snap against vertices ..
                            ChiselUVToolCommon.s_ToolSnapOverrides = SnapSettings.UVGeometryVertices | SnapSettings.UVGeometryEdges; 
                        }
                    } else
                    {
                        // Get the angle between 'from' and 'to' on the plane we're dragging over
                        s_RotateAngle = MathExtensions.SignedAngle(s_FromWorldVector, toWorldVector.normalized, ChiselUVToolCommon.s_WorldDragPlane.normal);
                        
                        // If we snapped against something, ignore angle snapping
                        if (!ChiselUVToolCommon.s_PointHasSnapped) s_RotateAngle = ChiselUVToolCommon.SnapAngle(s_RotateAngle);

                        RotateSurfacesInWorldSpace(ChiselUVToolCommon.s_WorldStartPosition, ChiselUVToolCommon.s_WorldDragPlane.normal, -s_RotateAngle);
                    }
                    break;
                }
            }
            return needRepaint;
        }
        #endregion
    }
}
