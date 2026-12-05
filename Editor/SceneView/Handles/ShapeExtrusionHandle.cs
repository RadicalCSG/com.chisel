using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Editors
{
    public enum ShapeExtrusionState
    {
        HoverMode,
        ShapeMode,
        ExtrusionMode,
        Commit,
        Cancel,
        Create,
        Modified
    }

#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ShapeExtrusionHandle
    {
        static Matrix4x4		    s_Transformation = Matrix4x4.identity;
        static ChiselModelComponent	s_ModelBeneathCursor;
        static List<Vector3>	    s_Points = new();
        static Curve2D              s_Curve2D = null;
        static bool                 s_ExtrusionMode = false;
        
        public static void Reset()
        {
            s_OnCorner = s_XFrom = s_ZFrom = -1;
            s_ExtrusionMode = false;
            s_Curve2D = null;
            s_Points.Clear();
            PointDrawing.Reset();
        }

        static Curve2D GetShape()
        {
            if (s_Points.Count < 2)
            {
                s_Curve2D = null;
                return null;
            }

            if (s_Curve2D == null)
            {
                s_Curve2D = new Curve2D();
                s_Curve2D.closed = true;
            }

            var pointCount = s_ExtrusionMode ? s_Points.Count - 1 : s_Points.Count;

            if ((s_Points[pointCount - 1] - s_Points[0]).sqrMagnitude < PointDrawing.kDistanceEpsilon)
                pointCount--;

            if (s_Curve2D.controlPoints.Length != pointCount)
                s_Curve2D.controlPoints = new CurveControlPoint2D[pointCount];
            
            for (int i = 0; i < pointCount; i++)
                s_Curve2D.controlPoints[i].position = new Vector2(s_Points[i].x, s_Points[i].z);

            return s_Curve2D;
        }

        static float GetHeight(Axis axis)
        {
            if (!s_ExtrusionMode) return 0;
            return (s_Points[s_Points.Count - 1] - s_Points[1])[(int)axis];
        }

        /// <summary>The shape closed at the corners placed so far (the last point follows the mouse), as clicking on its
        /// first corner closes it: its first corner again, and the point its height is dragged from. False, and the points
        /// left as they are, with fewer than three corners.</summary>
        internal static bool Close(List<Vector3> points)
        {
            var placed = PointDrawing.PlacedCorners(points);
            if (placed < 3)
                return false;
            points.RemoveRange(placed, points.Count - placed);
            points.Add(points[0]);
            points.Add(points[0]);
            return true;
        }

        /// <summary>The shape of the first count points has no area: its corners on one line, or it is thinner than
        /// minimumSize across</summary>
        internal static bool IsFlat(List<Vector3> points, int count, float minimumSize)
        {
            // the area over the longest distance between two corners: how wide the shape is across that distance, as
            // a rectangle (half the height of a triangle)
            var doubleArea = 0.0;
            var longest    = 0.0;
            for (int i = 0; i < count; i++)
            {
                var a = points[i];
                var b = points[(i + 1) % count];
                doubleArea += (double)a.x * b.z - (double)b.x * a.z;
                for (int j = i + 1; j < count; j++)
                {
                    var dx = (double)points[j].x - a.x;
                    var dz = (double)points[j].z - a.z;
                    longest = System.Math.Max(longest, dx * dx + dz * dz);
                }
            }
            if (longest <= 0)
                return true;
            return System.Math.Abs(doubleArea) * 0.5 / System.Math.Sqrt(longest) < minimumSize;
        }

        // How near (in pixels) the shape's own corners pull the corner being placed onto them, or into line with them
        const float kOwnCornerPixels = 10;
        // which corner the one being placed is on, and which it lines up with along x and z: -1 for none
        static int s_OnCorner = -1, s_XFrom = -1, s_ZFrom = -1;

        static void SnapToOwnCorners(Matrix4x4 transformation)
        {
            s_OnCorner = s_XFrom = s_ZFrom = -1;
            if (s_Points.Count < 2)
                return;
            var last  = s_Points.Count - 1;
            var world = transformation.MultiplyPoint3x4(s_Points[last]);
            var scale = ((Vector3)transformation.GetColumn(0)).magnitude;
            var reach = UnityEditor.HandleUtility.GetHandleSize(world) * kOwnCornerPixels / 80.0f / (scale > 0 ? scale : 1);
            s_Points[last] = PointDrawing.SnapToOwnCorners(s_Points, reach, out s_OnCorner, out s_XFrom, out s_ZFrom);
        }

        // the lines the corner being placed lines up along, from the corners it lines up with
        static void DrawOwnCornerGuides(Matrix4x4 transformation)
        {
            if (Event.current.type != EventType.Repaint || (s_XFrom < 0 && s_ZFrom < 0) || s_Points.Count < 2)
                return;
            var point = s_Points[s_Points.Count - 1];
            var color = UnityEditor.Handles.selectedColor;
            color.a = 0.5f;
            using (new UnityEditor.Handles.DrawingScope(color, transformation))
            {
                if (s_XFrom >= 0) SceneHandles.DrawDottedLine(s_Points[s_XFrom], point, 4.0f);
                if (s_ZFrom >= 0) SceneHandles.DrawDottedLine(s_Points[s_ZFrom], point, 4.0f);
            }
        }

        static bool IsEnter(Event evt) => evt.keyCode == PointDrawing.kCommitKey || evt.keyCode == KeyCode.KeypadEnter;

        public static ShapeExtrusionState Do(Rect dragArea, out Curve2D shape, out float height, out ChiselModelComponent modelBeneathCursor, out Matrix4x4 transformation, Axis axis)
        {
            try
            {
                if (!s_ExtrusionMode)
                {
                    // Enter closes the shape at the corners placed so far; on its release, which would otherwise also
                    // finish the height straight away
                    var evt = Event.current;
                    if ((evt.type == EventType.KeyDown || evt.type == EventType.KeyUp) && IsEnter(evt) &&
                        PointDrawing.PlacedCorners(s_Points) >= 3)
                    {
                        evt.Use();
                        if (evt.type == EventType.KeyDown || !Close(s_Points))
                            return ShapeExtrusionState.ShapeMode;
                        PointDrawing.Release();
                        s_OnCorner = s_XFrom = s_ZFrom = -1;
                        // a shape without area has no height to be drawn: the generator is stopped
                        if (IsFlat(s_Points, s_Points.Count - 2, ChiselGeneratorLimits.kMinSize))
                            return ShapeExtrusionState.Cancel;
                        s_ExtrusionMode = true;
                        return ShapeExtrusionState.Create;
                    }

                    PointDrawing.PointDrawHandle(dragArea, ref s_Points, out s_Transformation, out s_ModelBeneathCursor, releaseOnMouseUp: true, Chisel.Editors.SceneHandles.OutlinedDotHandleCap);
                    SnapToOwnCorners(s_Transformation);
                    DrawOwnCornerGuides(s_Transformation);

                    if (s_Points.Count <= 1)
                        return ShapeExtrusionState.HoverMode;

                    if (s_Points.Count <= 3)
                        return ShapeExtrusionState.ShapeMode;

                    if ((s_Points[s_Points.Count - 2] - s_Points[0]).sqrMagnitude < PointDrawing.kDistanceEpsilon)
                    {
                        // the corners placed, without the first corner clicked on again
                        if (IsFlat(s_Points, s_Points.Count - 2, ChiselGeneratorLimits.kMinSize))
                        {
                            PointDrawing.Release();
                            return ShapeExtrusionState.Cancel;
                        }
                        s_ExtrusionMode = true;
                        s_Points[s_Points.Count - 1] = s_Points[0];
                        return ShapeExtrusionState.Create;
                    }
                    return ShapeExtrusionState.ShapeMode;
                } else
                {
                    var tempPoint = s_Points[s_Points.Count-1];
                    var oldMatrix = UnityEditor.Handles.matrix;
                    UnityEditor.Handles.matrix = UnityEditor.Handles.matrix * s_Transformation;
                    var extrusionState = ExtrusionHandle.DoHandle(ref tempPoint, axis);
                    UnityEditor.Handles.matrix = oldMatrix;
                    s_Points[s_Points.Count - 1] = tempPoint;
                
                    switch (extrusionState)
                    {
                        case ExtrusionState.Cancel:		{ s_ExtrusionMode = false; return ShapeExtrusionState.Cancel; }
                        case ExtrusionState.Commit:		{ s_ExtrusionMode = false; return ShapeExtrusionState.Commit; }
                        case ExtrusionState.Modified:	{ return ShapeExtrusionState.Modified; }
                    }				
                    return ShapeExtrusionState.ExtrusionMode;
                }
            }
            finally
            {
                modelBeneathCursor = s_ModelBeneathCursor;
                transformation = s_Transformation;
                shape = GetShape();
                height = GetHeight(axis);
            }
        }
    }
}
