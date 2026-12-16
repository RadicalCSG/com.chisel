using System;
using System.Linq;
using UnityEditor;
using UnityEngine;
using Chisel.Core;

namespace Chisel.Editors
{

    //	- clicking on points should cycle between tangent modes
    //	- it should be possible to modify tangents
    //	- we should render curves between points when in the correct mode

    //	- we can hover over edges 
    //	- we can move edges
    //	- we can add points by holding shift (seeing the point) and clicking

    //	- we should have the ability to select multiple points
    public sealed partial class SceneHandles
    {
        const int kCurveEdges = 16;
        const float kMinimumEdgeDistance = 6.0f;
        internal readonly static int kCurve2DDHash = "Curve2DHash".GetHashCode();

        public static Curve2D Curve2DHandle(Quaternion rotation, Vector3 position, Vector3 scale, Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(rotation, position, scale, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(Quaternion rotation, Vector3 position, Vector3 scale, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
        {
            var id = GUIUtility.GetControlID(kCurve2DDHash, FocusType.Keyboard);
            return Curve2DHandle(id, rotation, position, scale, curve, ref curveSelection, defaultControlID);
        }
        
        public static Curve2D Curve2DHandle(int id, Quaternion rotation, Vector3 position, Vector3 scale, Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(id, rotation, position, scale, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(int id, Matrix4x4 orientation, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
        {
            var originalMatrix = SceneHandles.Matrix;
            SceneHandles.Matrix = originalMatrix * orientation;
            var result = Curve2DHandleLogic.Do(id, curve, ref curveSelection, defaultControlID);
            SceneHandles.Matrix = originalMatrix;
            return result;
        }

        public static Curve2D Curve2DHandle(int id, Quaternion rotation, Vector3 position, Vector3 scale, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
        {
            var orientation = Matrix4x4.TRS(position, rotation, scale);
            return Curve2DHandle(id, orientation, curve, ref curveSelection, defaultControlID);
        }

        public static Curve2D Curve2DHandle(int id, Matrix4x4 transformation, Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(id, transformation, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(Matrix4x4 transformation, Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(transformation, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(Matrix4x4 transformation, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
        {
            var id = GUIUtility.GetControlID(kCurve2DDHash, FocusType.Keyboard);
            return Curve2DHandle(id, transformation, curve, ref curveSelection, defaultControlID);
        }
        
        public static Curve2D Curve2DHandle(Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(Matrix4x4.identity, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
        {
            var id = GUIUtility.GetControlID(kCurve2DDHash, FocusType.Keyboard);
            return Curve2DHandle(id, Matrix4x4.identity, curve, ref curveSelection, defaultControlID);
        }

        public static Curve2D Curve2DHandle(int id, Curve2D curve, int defaultControlID = 0) { Curve2DSelection curveSelection = null; return Curve2DHandle(id, Matrix4x4.identity, curve, ref curveSelection, defaultControlID); }
        public static Curve2D Curve2DHandle(int id, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0) { return Curve2DHandle(id, Matrix4x4.identity, curve, ref curveSelection, defaultControlID); }


        internal class Curve2DHandleUtility
        {
            public const float kCurvePointSize      = 0.05f;
            public const float kCurveTangentSize    = kCurvePointSize * 0.75f;
            public const float kCurveLayoutSize     = 0.25f;

            // The outline as it is built, the arcs of rounded points included. Side i's polyline, from where it leaves its
            // point (or the middle of that point's arc) to where it reaches the next, is points[sideStarts[i]] up to
            // points[sideStarts[i + 1]]
            internal sealed class Outline
            {
                public Vector3[] points;
                public int[]     sideStarts;
                // where each rounded point's radius handle is: on its arc, as far along it as the point's radiusHandle says
                public Vector3[] radiusHandles;
                // where each rounded point's arc meets the side coming in, and the side going out
                public Vector3[] arcStarts;
                public Vector3[] arcEnds;
                // each rounded point's arc as it is drawn, null for other points
                public Vector3[][] arcs;
                public bool[]    rounded;
            }

            internal static Outline GetOutline(Curve2D curve, int curveSides)
            {
                var count   = curve.controlPoints.Length;
                var outline = new Outline
                {
                    sideStarts = new int[count + 1],
                    radiusHandles = new Vector3[count],
                    arcStarts  = new Vector3[count],
                    arcEnds    = new Vector3[count],
                    arcs       = new Vector3[count][],
                    rounded    = new bool[count]
                };
                if (count == 0)
                {
                    outline.points = Array.Empty<Vector3>();
                    return outline;
                }

                using var blob     = ChiselCurve2DBlob.Convert(curve, Unity.Collections.Allocator.Temp);
                using var vertices = new Unity.Collections.NativeList<SegmentVertex>(Unity.Collections.Allocator.Temp);
                blob.Value.AddPathVertices(curveSides, vertices);
                using (var corners = new Unity.Collections.NativeArray<ChiselCurve2DBlob.Corner>(count, Unity.Collections.Allocator.Temp))
                {
                    blob.Value.GetCorners(corners);
                    for (int i = 0; i < count; i++)
                    {
                        outline.rounded[i] = corners[i].rounded;
                        if (!corners[i].rounded)
                            continue;
                        outline.radiusHandles[i] = (Vector2)corners[i].PointOnArc(0.5f + Mathf.Clamp(curve.controlPoints[i].radiusHandle, -0.5f, 0.5f));
                        outline.arcStarts[i]  = (Vector2)corners[i].start;
                        outline.arcEnds[i]    = (Vector2)corners[i].end;
                        var parts = ChiselCurve2DBlob.SizedArcParts(corners[i], curveSides);
                        var arc   = outline.arcs[i] = new Vector3[parts + 1];
                        for (int part = 0; part <= parts; part++)
                            arc[part] = (Vector2)corners[i].PointOnArc(part / (float)parts);
                    }
                }

                // side 0 starts past the first half of point 0's arc, which is the last side's
                var n     = vertices.Length;
                var first = 0;
                for (int k = 0; k < n; k++)
                {
                    if (vertices[k].segmentIndex == 0 && vertices[(k + n - 1) % n].segmentIndex != 0)
                    {
                        first = k;
                        break;
                    }
                }
                var points = new System.Collections.Generic.List<Vector3>(n + count);
                for (int side = 0, v = 0; side < count; side++)
                {
                    outline.sideStarts[side] = points.Count;
                    var start = v;
                    for (; v < n && vertices[(first + v) % n].segmentIndex == side; v++)
                        points.Add((Vector2)vertices[(first + v) % n].position);
                    // up to where the next side starts
                    if (v > start)
                        points.Add((Vector2)vertices[(first + v) % n].position);
                }
                outline.sideStarts[count] = points.Count;
                outline.points = points.ToArray();
                return outline;
            }

            static void SideOf(Outline outline, int side, ref Vector3[] points, out int length)
            {
                var start = outline.sideStarts[side];
                length = outline.sideStarts[side + 1] - start;
                if (points == null || points.Length < length)
                    Array.Resize(ref points, length);
                Array.Copy(outline.points, start, points, 0, length);
            }

            public static void SetPointConstraint(Curve2D curve, int pointIndex, ControlPointConstraint state)
            {
                SetPointConstraintSide(curve, pointIndex, 0, state);
                SetPointConstraintSide(curve, pointIndex, 1, state);
                if (state == ControlPointConstraint.Rounded && !(curve.controlPoints[pointIndex].radius > 0))
                    curve.controlPoints[pointIndex].radius = DefaultRadius(curve, pointIndex);
            }

            const float kDefaultRadiusOfSide = 0.25f;

            // A new rounded point's radius: a part of its shorter side, so its arc shows without taking the sides over
            internal static float DefaultRadius(Curve2D curve, int pointIndex)
            {
                var count    = curve.controlPoints.Length;
                var position = curve.controlPoints[pointIndex].position;
                var prev     = curve.controlPoints[(pointIndex + count - 1) % count].position;
                var next     = curve.controlPoints[(pointIndex + 1) % count].position;
                return Mathf.Min(Vector2.Distance(prev, position), Vector2.Distance(position, next)) * kDefaultRadiusOfSide;
            }

            public static void SetPointConstraintSide(Curve2D curve, int pointIndex, int side, ControlPointConstraint state)
            {
                if (curve.controlPoints[pointIndex].GetConstraint(side) == state)
                    return;

                curve.controlPoints[pointIndex].SetConstraint(side, state);
                if (CurveControlPoint2D.HasTangent(state) &&
                    CurveControlPoint2D.HasTangent(curve.controlPoints[pointIndex].GetConstraint(1 - side)))
                {
                    if (state == ControlPointConstraint.Broken &&
                        curve.controlPoints[pointIndex].GetConstraint(1 - side) == ControlPointConstraint.Mirrored)
                        curve.controlPoints[pointIndex].SetConstraint(1 - side, ControlPointConstraint.Broken);

                    curve.controlPoints[pointIndex].SetTangent(side, -curve.controlPoints[pointIndex].GetTangent(1 - side));
                    return;
                }

                switch (state)
                {
                    case ControlPointConstraint.Broken:
                    case ControlPointConstraint.Mirrored:
                    {
                        var count       = curve.controlPoints.Length;
                        var prev        = (pointIndex + count - 1) % count;
                        var curr        = pointIndex;
                        var next        = (pointIndex + count + 1) % count;

                        Vector3 tangentA;

                        if (curve.closed || (pointIndex > 0 && pointIndex < curve.controlPoints.Length - 1))
                        {
                            var vertex0 = curve.controlPoints[prev].position;
                            var vertex1 = curve.controlPoints[curr].position;
                            var vertex2 = curve.controlPoints[next].position;
                            var centerA = (vertex0 + vertex1 + vertex2) / 3;
                            var deltaA = (vertex1 - centerA);
                            var normal = Vector3.Cross(vertex1 - vertex2, vertex1 - vertex0).normalized;
                            tangentA = (Vector2)Vector3.Cross(normal, deltaA);
                        } else
                        if (pointIndex == 0)
                        {
                            var vertex1 = curve.controlPoints[curr].position;
                            var vertex2 = curve.controlPoints[next].position;
                            tangentA = (vertex2 - vertex1).normalized;
                        } else
                        //if (pointIndex < curve.controlPoints.Length - 1)
                        {
                            var vertex0 = curve.controlPoints[prev].position;
                            var vertex1 = curve.controlPoints[curr].position;
                            tangentA = (vertex1 - vertex0).normalized;
                        }

                        if (side == 1)
                            tangentA = -tangentA;

                        curve.controlPoints[pointIndex].SetTangent(side, tangentA);
                        break;
                    }
                }
            }

            public static Curve2D ToggleContraint(Curve2D curve, int index)
            {
                int length = curve.controlPoints.Length;
                if (curve.closed)
                    if (length < 3) return curve;
                else
                    if (length < 2) return curve;

                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve            = new Curve2D() { closed = curve.closed };
                var newControlPoints    = new CurveControlPoint2D[curve.controlPoints.Length];
                curve.controlPoints.CopyTo(newControlPoints, 0);
                newCurve.controlPoints = newControlPoints;
                
                if (newCurve.closed || (index > 0 && index < newCurve.controlPoints.Length - 1))
                { 
                    switch (newCurve.controlPoints[index].GetConstraint(0))
                    {
                        case ControlPointConstraint.Straight: SetPointConstraint(newCurve, index, ControlPointConstraint.Mirrored); break;
                        case ControlPointConstraint.Mirrored: SetPointConstraint(newCurve, index, ControlPointConstraint.Broken); break;
                        case ControlPointConstraint.Broken:   SetPointConstraint(newCurve, index, ControlPointConstraint.Rounded); break;
                        case ControlPointConstraint.Rounded:  SetPointConstraint(newCurve, index, ControlPointConstraint.Straight); break;
                    }
                } else
                {
                    switch (newCurve.controlPoints[index].GetConstraint(0))
                    {
                        case ControlPointConstraint.Straight: SetPointConstraint(newCurve, index, ControlPointConstraint.Broken); break;
                        case ControlPointConstraint.Mirrored: 
                        case ControlPointConstraint.Broken:
                        case ControlPointConstraint.Rounded:  SetPointConstraint(newCurve, index, ControlPointConstraint.Straight); break;
                    }
                }

                return newCurve;
            }

            public static Curve2D MoveCurveTangent(Curve2D curve, CurveControlPoint2D[] localControlPoints, int tangentIndex, Vector2 localDelta)
            {
                var pointIndex  = tangentIndex / 2;
                tangentIndex    = tangentIndex & 1;
                
                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve			= new Curve2D() { closed = curve.closed };
                var newLocalControlPoints	= new CurveControlPoint2D[localControlPoints.Length];
                localControlPoints.CopyTo(newLocalControlPoints, 0);

                newLocalControlPoints[pointIndex].SetTangentPosition(tangentIndex, newLocalControlPoints[pointIndex].GetTangentPosition(tangentIndex) + localDelta);

                newCurve.controlPoints = newLocalControlPoints;
                return newCurve;
            }

            // A rounded point with the radius whose arc goes through localPosition, its radius handle on that arc where it is
            // closest to localPosition
            public static Curve2D SetRadiusAt(Curve2D curve, CurveControlPoint2D[] localControlPoints, int pointIndex, Vector2 localPosition)
            {
                // need to create a new curve, otherwise we'd be modifying the original and
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D() { closed = curve.closed, controlPoints = localControlPoints.ToArray() };
                using (var blob = ChiselCurve2DBlob.Convert(newCurve, Unity.Collections.Allocator.Temp))
                    newCurve.controlPoints[pointIndex].radius = SnappingUtility.Quantize(blob.Value.RadiusAt(pointIndex, localPosition));

                // the arc as it is with that radius, shrunk where it doesn't fit
                using (var blob = ChiselCurve2DBlob.Convert(newCurve, Unity.Collections.Allocator.Temp))
                using (var corners = new Unity.Collections.NativeArray<ChiselCurve2DBlob.Corner>(newCurve.controlPoints.Length, Unity.Collections.Allocator.Temp))
                {
                    blob.Value.GetCorners(corners);
                    newCurve.controlPoints[pointIndex].radiusHandle = corners[pointIndex].rounded ? corners[pointIndex].FractionAt(localPosition) - 0.5f : 0;
                }
                return newCurve;
            }

            // The point of the two sides of a rounded point's corner closest to localPosition: on the side coming in
            // (incoming) or going out, at t along it
            internal static Vector2 ClosestPointOnCornerSides(Curve2D curve, int pointIndex, Vector2 localPosition, out bool incoming, out float t)
            {
                var pointIn  = ClosestPointOnCornerSide(curve, pointIndex, true,  localPosition, out var tIn);
                var pointOut = ClosestPointOnCornerSide(curve, pointIndex, false, localPosition, out var tOut);
                incoming = Vector2.Distance(pointIn, localPosition) <= Vector2.Distance(pointOut, localPosition);
                t = incoming ? tIn : tOut;
                return incoming ? pointIn : pointOut;
            }

            // The point of one side of a rounded point's corner closest to localPosition: the side coming in (incoming) or
            // going out, at t along it
            internal static Vector2 ClosestPointOnCornerSide(Curve2D curve, int pointIndex, bool incoming, Vector2 localPosition, out float t)
            {
                var count = curve.controlPoints.Length;
                using var blob = ChiselCurve2DBlob.Convert(curve, Unity.Collections.Allocator.Temp);
                var side = blob.Value.GetSide(incoming ? (pointIndex + count - 1) % count : pointIndex);
                side.Distance(localPosition, out t);
                return side.PointAt(t);
            }

            // how close (in pixels) the mouse has to be to a side of a rounded point's corner for its radius handle to snap
            // onto it
            const float kSideSnapPixels = 3;

            internal static bool SnapsOntoSide(float pixels) => Snapping.TranslateSnappingActive && pixels <= kSideSnapPixels;

            // A rounded point with the radius whose arc meets a side of its corner at t: the side coming in (incoming), or
            // going out. Its radius handle at that end of the arc
            public static Curve2D SetRadiusOnSide(Curve2D curve, CurveControlPoint2D[] localControlPoints, int pointIndex, bool incoming, float t)
            {
                // need to create a new curve, otherwise we'd be modifying the original and
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D() { closed = curve.closed, controlPoints = localControlPoints.ToArray() };
                // not quantized, which would move the arc off the point
                using (var blob = ChiselCurve2DBlob.Convert(newCurve, Unity.Collections.Allocator.Temp))
                    newCurve.controlPoints[pointIndex].radius = blob.Value.RadiusMeeting(pointIndex, incoming, t);
                newCurve.controlPoints[pointIndex].radiusHandle = incoming ? -0.5f : 0.5f;
                return newCurve;
            }

            public static Curve2D MoveCurvePoint(Curve2D curve, Curve2DSelection curveSelection, CurveControlPoint2D[] localControlPoints, int pointIndex, Vector2 localDelta)
            {
                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D() { closed = curve.closed };
                var newLocalControlPoints = new CurveControlPoint2D[localControlPoints.Length];
                localControlPoints.CopyTo(newLocalControlPoints, 0);

                if (curveSelection != null)
                {
                    for (int i = 0; i < curveSelection.selectedPoints.Length; i++)
                    {
                        if (!curveSelection.selectedPoints[i])
                            continue;
                        newLocalControlPoints[i].position += localDelta;
                    }
                } else
                    newLocalControlPoints[pointIndex].position += localDelta;

                newCurve.controlPoints = newLocalControlPoints;
                return newCurve;
            }

            public static Curve2D MoveCurveEdge(Curve2D curve, Curve2DSelection curveSelection, CurveControlPoint2D[] localControlPoints, int edgeIndex, Vector2 localDelta)
            {
                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve				= new Curve2D() { closed = curve.closed };
                var newLocalControlPoints	= new CurveControlPoint2D[localControlPoints.Length];
                localControlPoints.CopyTo(newLocalControlPoints, 0);

                if (curveSelection != null)
                {
                    for (int i = 0; i < curveSelection.selectedPoints.Length; i++)
                    {
                        if (!curveSelection.selectedPoints[i])
                            continue;
                        newLocalControlPoints[i].position += localDelta;
                    }
                } else
                {
                    newLocalControlPoints[edgeIndex].position += localDelta;
                    newLocalControlPoints[(edgeIndex + 1) % localControlPoints.Length].position += localDelta;
                }

                newCurve.controlPoints = newLocalControlPoints;
                return newCurve;
            }

            internal static void PaintConstraintHandles(Curve2D curve, bool haveFocus, int hoverOverPointID, int hoverOverTangentID)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;
                for (int i = 0; i < controlPoints.Length; i++)
                {
                    var prevConstraint  = controlPoints[i].constraint2;
                    var nextConstraint  = controlPoints[i].constraint1;
                    var point           = controlPoints[i].position;
                    var prevTangent     = controlPoints[i].tangent2;
                    var nextTangent     = controlPoints[i].tangent1;
                    var showPointFocus  = haveFocus && (hoverOverPointID == i && hoverOverTangentID == -1);

                    if (CurveControlPoint2D.HasTangent(prevConstraint))
                    {
                        if (curve.closed || (i < controlPoints.Length - 1))
                        {
                            var tangent1			= point - prevTangent;
                            var tangentSize1		= UnityEditor.HandleUtility.GetHandleSize(tangent1) * kCurveTangentSize;
                            var showTangentFocus	= haveFocus && (hoverOverTangentID == ((i * 2) + 1));
                            SceneHandles.Color = SceneHandles.StateColor(color, false, false, (showPointFocus || showTangentFocus));
                            SceneHandles.DrawDottedLine(point, tangent1, 4.0f);

                            SceneHandles.Color = SceneHandles.StateColor(color, false, showTangentFocus, false);
                            if (prevConstraint == ControlPointConstraint.Broken) SceneHandles.RenderBordererdTriangle(tangent1, tangentSize1);
                            else SceneHandles.RenderBordererdDiamond(tangent1, tangentSize1);
                        }
                    }

                    if (CurveControlPoint2D.HasTangent(nextConstraint))
                    {
                        if (curve.closed || (i > 0))
                        { 
                            var tangent2			= point - nextTangent;
                            var tangentSize2		= UnityEditor.HandleUtility.GetHandleSize(tangent2) * kCurveTangentSize;
                            var showTangentFocus	= haveFocus && (hoverOverTangentID == ((i * 2) + 0));
                            SceneHandles.Color = SceneHandles.StateColor(color, false, (showPointFocus || showTangentFocus));
                            SceneHandles.DrawDottedLine(point, tangent2, 4.0f);
                            
                            SceneHandles.Color = SceneHandles.StateColor(color, false, showTangentFocus, false);
                            if (nextConstraint == ControlPointConstraint.Broken) SceneHandles.RenderBordererdTriangle(tangent2, tangentSize2);
                            else SceneHandles.RenderBordererdDiamond(tangent2, tangentSize2);
                        }
                    }
                }
            }


            internal static void PaintCurveHandles(Curve2D curve, Curve2DSelection curveSelection, bool haveFocus, int hoverOverPointID, int hoverOverTangentID)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;
                for (int i = 0; i < controlPoints.Length; i++)
                {
                    var prevConstraint	= controlPoints[i].constraint2;
                    var point           = controlPoints[i].position;

                    var isSelected		= (curveSelection == null || curveSelection.selectedPoints == null || curveSelection.selectedPoints.Length <= i) ? false : curveSelection.selectedPoints[i];
                    var showPointFocus	= haveFocus && (hoverOverPointID == i && hoverOverTangentID == -1);

                    color = SceneHandles.StateColor(color, false, isSelected, showPointFocus);

                    //var dotConstraint	= (prevConstraint == nextConstraint) ? prevConstraint : ControlPointConstraint.Broken;
                    var size = UnityEditor.HandleUtility.GetHandleSize(point) * kCurvePointSize;
                    switch (prevConstraint)
                    {
                        case ControlPointConstraint.Straight:	SceneHandles.RenderBorderedDot(point, size); break;
                        case ControlPointConstraint.Broken:		SceneHandles.RenderBorderedCircle(point, size); break;
                        case ControlPointConstraint.Mirrored:	SceneHandles.RenderBordererdDiamond(point, size); break;
                        case ControlPointConstraint.Rounded:	SceneHandles.RenderBorderedSquare(point, size); break;
                    }
                }
            }

            internal static void PaintCurveOutline(Curve2D curve, Outline outline, bool haveFocus, int hoverOverPointID, int hoverOverTangentID, int hoverOverEdgeID, int hoverOverRadiusID)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;

                var outlineColor = Color.black;
                outlineColor.a = color.a;
                
                var points       = new Vector3[kCurveEdges];
                var pointIndex   = (hoverOverPointID   != -1) ? hoverOverPointID : (hoverOverTangentID / 2);
                var tangentIndex = (hoverOverTangentID != -1) ? (hoverOverTangentID & 1) : -1;

                for (int j = controlPoints.Length - 2, i = controlPoints.Length - 1, k = 0; k < controlPoints.Length; j = i, i = k, k++)
                {
                    if (!curve.closed)
                    {
                        if (i == 0)
                            continue;
                    }
                    SideOf(outline, j, ref points, out var length);

                    bool renderHighlighted = (j == hoverOverEdgeID);
                    if (haveFocus)
                    {
                        if (hoverOverPointID != -1)
                        {
                            renderHighlighted = (hoverOverPointID == j || hoverOverPointID == i);
                        } else
                        if (hoverOverRadiusID != -1)
                        {
                            renderHighlighted = false;
                        } else
                        if (hoverOverTangentID != -1)
                        {
                            if (curve.controlPoints[pointIndex].GetConstraint(tangentIndex) == ControlPointConstraint.Mirrored)
                            {
                                renderHighlighted = (pointIndex == j || pointIndex == i);
                            } else
                            {
                                var leftTangentIndex = (i * 2) + 0;
                                var rightTangentIndex = (j * 2) + 1;
                                renderHighlighted = (hoverOverTangentID == leftTangentIndex) ||
                                                    (hoverOverTangentID == rightTangentIndex);
                            }
                        } 
                    }

                    if (renderHighlighted)
                    {
                        SceneHandles.Color = SceneHandles.StateColor(outlineColor);
                        SceneHandles.DrawAAPolyLine(5.0f, length, points);
                        SceneHandles.Color = SceneHandles.StateColor(color, isSelected: true);
                        SceneHandles.DrawAAPolyLine(4.0f, length, points);
                        continue;
                    }

                    SceneHandles.Color = SceneHandles.StateColor(outlineColor);
                    SceneHandles.DrawAAPolyLine(3.0f, length, points);
                    SceneHandles.Color = SceneHandles.StateColor(color, isSelected: false);
                    SceneHandles.DrawAAPolyLine(2.0f, length, points);
                }

                // a radius handle sizes its arc alone
                if (haveFocus && hoverOverRadiusID >= 0 && hoverOverRadiusID < outline.arcs.Length && outline.arcs[hoverOverRadiusID] != null)
                {
                    var arc = outline.arcs[hoverOverRadiusID];
                    SceneHandles.Color = SceneHandles.StateColor(outlineColor);
                    SceneHandles.DrawAAPolyLine(5.0f, arc.Length, arc);
                    SceneHandles.Color = SceneHandles.StateColor(color, isSelected: true);
                    SceneHandles.DrawAAPolyLine(4.0f, arc.Length, arc);
                }
                SceneHandles.Color = color;
            }

            const float kShapeLineAlpha = 0.5f;

            // The shape's own lines, faint, along the sides of rounded points: what the arcs round off, which the points
            // sit on. While an arc is sized, only what it rounds off: from where it meets its sides to its point
            internal static void PaintShapeLines(Curve2D curve, Outline outline, int sizingRadiusID)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;
                var count = controlPoints.Length;
                var sideCount = curve.closed ? count : count - 1;
                SceneHandles.Color = SceneHandles.MultiplyTransparency(SceneHandles.StateColor(color), kShapeLineAlpha);
                if (sizingRadiusID >= 0 && sizingRadiusID < count && outline.rounded[sizingRadiusID])
                {
                    var point = (Vector3)controlPoints[sizingRadiusID].position;
                    SceneHandles.DrawDottedLine(outline.arcStarts[sizingRadiusID], point, 4.0f);
                    SceneHandles.DrawDottedLine(point, outline.arcEnds[sizingRadiusID], 4.0f);
                    SceneHandles.Color = color;
                    return;
                }
                for (int i = 0; i < sideCount; i++)
                {
                    var next = (i + 1) % count;
                    if (!outline.rounded[i] && !outline.rounded[next])
                        continue;
                    SceneHandles.DrawDottedLine(controlPoints[i].position, controlPoints[next].position, 4.0f);
                }
                SceneHandles.Color = color;
            }

            // A rounded point's radius handle, in the middle of its arc, on a dotted line from the point; the one being
            // dragged (draggedRadiusID) where it is dragged to
            internal static void PaintRadiusHandles(Curve2D curve, Outline outline, bool haveFocus, int hoverOverPointID, int hoverOverRadiusID, int draggedRadiusID, Vector3 draggedRadiusPosition)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;
                for (int i = 0; i < controlPoints.Length; i++)
                {
                    if (!outline.rounded[i])
                        continue;
                    var point       = (Vector3)controlPoints[i].position;
                    var middle      = (i == draggedRadiusID) ? draggedRadiusPosition : outline.radiusHandles[i];
                    var showFocus   = haveFocus && hoverOverRadiusID == i;
                    var size        = UnityEditor.HandleUtility.GetHandleSize(middle) * kCurveTangentSize;
                    SceneHandles.Color = SceneHandles.StateColor(color, false, false, showFocus || (haveFocus && hoverOverPointID == i));
                    SceneHandles.DrawDottedLine(point, middle, 4.0f);
                    SceneHandles.Color = SceneHandles.StateColor(color, false, showFocus, false);
                    SceneHandles.RenderBorderedCircle(middle, size);
                }
                SceneHandles.Color = color;
            }

            public static void PaintCurve(Curve2D curve, int id, Curve2DSelection curveSelection, int hoverOverPointID, int hoverOverTangentID, int hoverOverEdgeID, int hoverOverRadiusID, int draggedRadiusID = -1, Vector3 draggedRadiusPosition = default)
            {
                var originalDisabled    = SceneHandles.Disabled;
                var originalColor       = SceneHandles.Color;

                var isStatic            = (!Tools.hidden && EditorApplication.isPlaying && GameObjectExtensions.ContainsStatic(Selection.gameObjects));
                SceneHandles.Disabled = isStatic || originalDisabled;
                
                var hotControl			= GUIUtility.hotControl;
                var haveFocus           = ((hotControl == 0) && (id == UnityEditor.HandleUtility.nearestControl)) || (id == hotControl);

                var outline = GetOutline(curve, kCurveEdges);
                PaintShapeLines(curve, outline, (hotControl == id) ? hoverOverRadiusID : -1);
                PaintCurveOutline(curve, outline, haveFocus, hoverOverPointID, hoverOverTangentID, hoverOverEdgeID, hoverOverRadiusID);
                if (!SceneHandles.Disabled)
                {
                    PaintConstraintHandles(curve, haveFocus, hoverOverPointID, hoverOverTangentID);
                    PaintRadiusHandles(curve, outline, haveFocus, hoverOverPointID, hoverOverRadiusID, draggedRadiusID, draggedRadiusPosition);
                    PaintCurveHandles(curve, curveSelection, haveFocus, hoverOverPointID, hoverOverTangentID);
                }

                SceneHandles.Disabled = originalDisabled;

                SceneHandles.Color = originalColor;
            }

            public static void LayoutCurve(Curve2D curve, int id, out int closestPoint, out int closestTangent, out int closestEdge, out Vector3 pointOnEdge, out int closestRadius)
            {
                var closestDistance = float.PositiveInfinity;
                var controlPoints   = curve.controlPoints;
                var outline         = GetOutline(curve, kCurveEdges);
                var points			= new Vector3[kCurveEdges];
                closestPoint    = -1;
                closestTangent  = -1;
                closestEdge		= -1;
                closestRadius   = -1;
                pointOnEdge		= Vector3.zero;
                for (int i = 0; i < controlPoints.Length; i++)
                {
                    var prevConstraint	= controlPoints[i].constraint2;
                    var nextConstraint	= controlPoints[i].constraint1;
                    var point			= controlPoints[i].position;
                    var prevTangent		= controlPoints[i].tangent1;
                    var nextTangent		= controlPoints[i].tangent2;

                    var size = UnityEditor.HandleUtility.GetHandleSize(point) * (kCurvePointSize * kCurveLayoutSize);
                    var distance = UnityEditor.HandleUtility.DistanceToCircle(point, size);
                    if (closestDistance > distance)
                    {
                        closestDistance = distance;
                        closestEdge = -1;
                        closestPoint = i;
                        closestTangent = -1;
                        closestRadius = -1;
                    }

                    if (outline.rounded[i])
                    {
                        var middle = outline.radiusHandles[i];
                        var radiusSize = UnityEditor.HandleUtility.GetHandleSize(middle) * (kCurveTangentSize * kCurveLayoutSize);
                        distance = UnityEditor.HandleUtility.DistanceToCircle(middle, radiusSize);
                        if (closestDistance > distance)
                        {
                            closestDistance = distance;
                            closestEdge = -1;
                            closestPoint = -1;
                            closestTangent = -1;
                            closestRadius = i;
                        }
                    }

                    if (CurveControlPoint2D.HasTangent(prevConstraint))
                    {
                        var tangent1 = point - prevTangent;
                        var tangentSize1 = UnityEditor.HandleUtility.GetHandleSize(tangent1) * (kCurveTangentSize * kCurveLayoutSize);
                        distance = UnityEditor.HandleUtility.DistanceToCircle(tangent1, tangentSize1);
                        if (closestDistance > distance)
                        {
                            closestDistance = distance;
                            closestEdge = -1;
                            closestPoint = -1;
                            closestRadius = -1;
                            closestTangent = (i * 2) + 0;
                        }
                    }

                    if (CurveControlPoint2D.HasTangent(nextConstraint))
                    {
                        var tangent2 = point - nextTangent;
                        var tangentSize2 = UnityEditor.HandleUtility.GetHandleSize(tangent2) * (kCurveTangentSize * kCurveLayoutSize);
                        distance = UnityEditor.HandleUtility.DistanceToCircle(tangent2, tangentSize2);
                        if (closestDistance > distance)
                        {
                            closestDistance = distance;
                            closestEdge = -1;
                            closestPoint = -1;
                            closestRadius = -1;
                            closestTangent = (i * 2) + 1;
                        }
                    }
                }
                if (closestDistance > kMinimumEdgeDistance)
                { 
                    var lastPoint = curve.closed ? controlPoints.Length : controlPoints.Length - 1;
                    for (int i = 0; i < lastPoint; i++)
                    {
                        SideOf(outline, i, ref points, out var length);
                        for (int j = 0; j < length - 1; j++) 
                        {
                            var point1 = points[j    ];
                            var point2 = points[j + 1];
                            var distance = UnityEditor.HandleUtility.DistanceToLine(point1, point2);
                            if (closestDistance > distance && distance < kMinimumEdgeDistance)
                            {
                                pointOnEdge = UnityEditor.HandleUtility.ClosestPointToPolyLine(point1, point2);

                                closestDistance = distance;
                                closestEdge		= i;
                                closestPoint	= -1;
                                closestTangent  = -1;
                                closestRadius   = -1;
                            }
                        }
                    }
                }

                if (!float.IsInfinity(closestDistance))
                    UnityEditor.HandleUtility.AddControl(id, closestDistance);
            }
        }

        public class Curve2DHandleLogic
        {
            class State
            {
                public Snapping2D   s_Snapping2D = new Snapping2D();

                public bool         s_PointHasMoved         = false;
                public Vector2      s_CurrentMousePosition;
                public Vector3      s_LocalStartPosition;

                public int          s_HoverOverPoint        = -1;
                public int          s_HoverOverTangent      = -1;
                public int          s_HoverOverEdge         = -1;
                public int          s_HoverOverRadius       = -1;
                public Vector3      s_HoverEdgePoint        = Vector3.zero;

                public int          s_ClosestPoint          = -1;
                public int          s_ClosestTangent        = -1;
                public int          s_ClosestEdge           = -1;
                public int          s_ClosestRadius         = -1;
                public Vector3      s_RadiusStartPosition;
                // where the held radius handle is: it goes where it is dragged, the arc going through it
                public Vector3      s_RadiusDragPosition;
                public bool         s_HoverShown;
                public Vector3		s_ClosestEdgePoint      = Vector3.zero;
                //public Plane		s_CurvePlane;

                public CurveControlPoint2D[]	s_ControlPoints;
                public Curve2DSelection			s_NewCurveSelection;
            }
            
            
            
            static bool InCreateVertexMode()
            {
                return Event.current.shift;
            }

            static void ClickSelect(State state, SelectionType selectionType, bool forceClear = false)
            {
                if (state.s_NewCurveSelection != null)
                {
                    if (selectionType == SelectionType.Replace && 
                        (forceClear ||
                            (
                                (state.s_HoverOverPoint == -1 || !state.s_NewCurveSelection.selectedPoints[state.s_HoverOverPoint]) &&
                                (state.s_HoverOverRadius == -1 || !state.s_NewCurveSelection.selectedPoints[state.s_HoverOverRadius]) &&
                                (state.s_HoverOverEdge  == -1 || !(state.s_NewCurveSelection.selectedPoints[state.s_HoverOverEdge] && state.s_NewCurveSelection.selectedPoints[(state.s_HoverOverEdge + 1) % state.s_ControlPoints.Length]))
                            )
                        ))
                    {
                        Array.Clear(state.s_NewCurveSelection.selectedPoints, 0, state.s_NewCurveSelection.selectedPoints.Length);
                    }
                }
                            
                if (state.s_HoverOverRadius != -1)
                {
                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[state.s_HoverOverRadius] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_RadiusStartPosition;
                    state.s_RadiusDragPosition = state.s_RadiusStartPosition;
                } else
                if (state.s_HoverOverTangent != -1)
                {
                    var pointIndex = state.s_HoverOverTangent / 2;
                    var tangentIndex = state.s_HoverOverTangent & 1;

                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[pointIndex] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_ControlPoints[pointIndex].GetTangentPosition(tangentIndex);
                } else
                if (state.s_HoverOverPoint != -1)
                {
                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[state.s_HoverOverPoint] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_ControlPoints[state.s_HoverOverPoint].position;
                } else
                //if (s_HoverOverEdge != -1)
                {
                    var pointIndex1 = state.s_HoverOverEdge;
                    var pointIndex2 = (state.s_HoverOverEdge + 1) % state.s_ControlPoints.Length;
                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[pointIndex1] =
                        state.s_NewCurveSelection.selectedPoints[pointIndex2] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_ControlPoints[state.s_HoverOverEdge].position;
                }
            }

            public static Curve2D Do(int id, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0)
            {
                if (curve == null ||
                    curve.controlPoints == null)
                    return curve;

                var state = (State)GUIUtility.GetStateObject(typeof(State), id);

                var evt = Event.current;
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        Curve2DHandleUtility.LayoutCurve(curve, id, out state.s_ClosestPoint, out state.s_ClosestTangent, out state.s_ClosestEdge, out state.s_ClosestEdgePoint, out state.s_ClosestRadius);
                        break;
                    }
                    case EventType.Repaint:
                    {
                        // While held, what was picked; otherwise what the layout just before this repaint found under the
                        // mouse, as a mouse move's control ids don't always match those of the layout before it
                        var held     = GUIUtility.hotControl == id;
                        var hovering = GUIUtility.hotControl == 0 && SceneHandleUtility.FocusControl == id;
                        var point    = held ? state.s_HoverOverPoint   : hovering ? state.s_ClosestPoint   : -1;
                        var tangent  = held ? state.s_HoverOverTangent : hovering ? state.s_ClosestTangent : -1;
                        var edge     = held ? state.s_HoverOverEdge    : hovering ? state.s_ClosestEdge    : -1;
                        var radius   = held ? state.s_HoverOverRadius  : hovering ? state.s_ClosestRadius  : -1;
                        var edgePoint = held ? state.s_HoverEdgePoint : state.s_ClosestEdgePoint;
                        state.s_HoverShown = hovering;

                        var dragged  = (held && state.s_PointHasMoved) ? radius : -1;
                        Curve2DHandleUtility.PaintCurve(curve, id, curveSelection, point, tangent, edge, radius, dragged, state.s_RadiusDragPosition);
                        if (edge != -1 && InCreateVertexMode() && !state.s_PointHasMoved)
                        {
                            var size = UnityEditor.HandleUtility.GetHandleSize(edgePoint) * Curve2DHandleUtility.kCurvePointSize;
                            SceneHandles.RenderBorderedDot(edgePoint, size);
                        }

                        if (GUIUtility.hotControl == id)
                        {
                            var selectedColor = SceneHandles.StateColor(SceneHandles.MultiplyTransparency(SceneHandles.SelectedColor, 0.5f));
                            using (new SceneHandles.DrawingScope(selectedColor))
                                HandleRendering.RenderSnapping3D(state.s_Snapping2D.WorldSlideGrid, state.s_Snapping2D.WorldSnappedExtents, state.s_Snapping2D.GridSnappedPosition, state.s_Snapping2D.SnapResult, true);
                        }
                        break;
                    }
                    case EventType.MouseMove:
                    {
                        state.s_PointHasMoved = false;
                        var haveFocus = id == SceneHandleUtility.FocusControl;
                        if (!haveFocus)
                        {
                            state.s_ClosestPoint	 = -1;
                            state.s_ClosestTangent = -1;
                            state.s_ClosestEdge	 = -1;
                            state.s_ClosestRadius  = -1;
                            state.s_ClosestEdgePoint = Vector3.zero;
                        }

                        if (state.s_HoverOverPoint		!= state.s_ClosestPoint || 
                            state.s_HoverOverTangent	!= state.s_ClosestTangent || 
                            state.s_HoverOverEdge		!= state.s_ClosestEdge ||
                            state.s_HoverOverRadius		!= state.s_ClosestRadius)
                        {
                            state.s_HoverOverPoint		= state.s_ClosestPoint;
                            state.s_HoverOverRadius		= state.s_ClosestRadius;
                            state.s_HoverOverTangent	= state.s_ClosestTangent;
                            state.s_HoverOverEdge		= state.s_ClosestEdge;
                            state.s_HoverEdgePoint		= state.s_ClosestEdgePoint;
                            SceneView.RepaintAll();
                        } else
                        if (state.s_HoverOverEdge	!= -1 &&
                            state.s_HoverEdgePoint	!= state.s_ClosestEdgePoint)
                        {
                            state.s_HoverEdgePoint	= state.s_ClosestEdgePoint;
                            SceneView.RepaintAll();
                        } else
                        // the repaint shows what is under the mouse now, or that it left
                        if (haveFocus || state.s_HoverShown)
                            SceneView.RepaintAll();
                        break;
                    }
                    case EventType.MouseDown:
                    {
                        if (SceneHandles.Disabled)
                            break;

                        // The control ids of a mouse move don't always match those of the layout before it, so what is
                        // hovered over can be stale: the layout just before this click knows what is under the mouse
                        if (UnityEditor.HandleUtility.nearestControl == id && GUIUtility.hotControl == 0)
                        {
                            state.s_HoverOverPoint   = state.s_ClosestPoint;
                            state.s_HoverOverTangent = state.s_ClosestTangent;
                            state.s_HoverOverEdge    = state.s_ClosestEdge;
                            state.s_HoverOverRadius  = state.s_ClosestRadius;
                            state.s_HoverEdgePoint   = state.s_ClosestEdgePoint;
                        }

                        if (state.s_HoverOverPoint == -1 && state.s_HoverOverTangent == -1 && state.s_HoverOverEdge == -1 && state.s_HoverOverRadius == -1)
                            break;

                        if (state.s_HoverOverRadius != -1)
                            state.s_RadiusStartPosition = Curve2DHandleUtility.GetOutline(curve, kCurveEdges).radiusHandles[state.s_HoverOverRadius];

                        if (((UnityEditor.HandleUtility.nearestControl == id && evt.button == 0) ||
                             (GUIUtility.keyboardControl == id && evt.button == 2)) && 
                             GUIUtility.hotControl == 0)
                        {
                            state.s_PointHasMoved = false;

                            if (curveSelection != null)
                            {
                                state.s_NewCurveSelection = new Curve2DSelection();
                                var pointCount = curve.controlPoints.Length;
                                if (curveSelection.selectedPoints == null ||
                                    curveSelection.selectedPoints.Length != pointCount)
                                {
                                    state.s_NewCurveSelection.selectedPoints = new bool[pointCount];
                                    curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                                } else
                                    state.s_NewCurveSelection.selectedPoints = curveSelection.selectedPoints.ToArray();
                            }


                            var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
                            if (state.s_HoverOverEdge != -1 && InCreateVertexMode())
                            {
                                // a new array, so the undo system keeps the old one
                                state.s_HoverOverPoint = (state.s_HoverOverEdge + 1) % curve.controlPoints.Length;
                                state.s_ControlPoints = CurveControlPoint2D.InsertedOnSide(curve.controlPoints, state.s_HoverOverEdge, state.s_HoverEdgePoint);
                                    
                                if (state.s_NewCurveSelection != null)
                                {
                                    ArrayUtility.Insert(ref state.s_NewCurveSelection.selectedPoints, state.s_HoverOverPoint, false);
                                    selectionType = SelectionType.Replace;
                                }
                                state.s_PointHasMoved = true;
                            } else
                                state.s_ControlPoints = curve.controlPoints;

                            ClickSelect(state, selectionType);
                            
                            Vector3[] localExtentsPoints;
                            if (state.s_HoverOverTangent == -1 && state.s_HoverOverRadius == -1 && state.s_NewCurveSelection != null)
                            { 
                                int selectedCount = 0;
                                for (int i = 0; i < state.s_NewCurveSelection.selectedPoints.Length; i++)
                                    selectedCount += (state.s_NewCurveSelection.selectedPoints[i] ? 1 : 0);

                                if (selectedCount == 0)
                                {
                                    state.s_PointHasMoved = false;
                                    GUIUtility.hotControl = 0;
                                    GUIUtility.keyboardControl = 0;
                                    EditorGUIUtility.editingTextField = false;
                                    state.s_ControlPoints = null;
                                    evt.Use();
                                    EditorGUIUtility.SetWantsMouseJumping(0);
                                    break;
                                }

                                localExtentsPoints = new Vector3[selectedCount];
                                for (int i = 0, n = 0; i < state.s_NewCurveSelection.selectedPoints.Length; i++)
                                {
                                    if (!state.s_NewCurveSelection.selectedPoints[i])
                                        continue;
                                    localExtentsPoints[n] = state.s_ControlPoints[i].position;
                                    n++;
                                }
                                
                                if (selectionType == SelectionType.Replace &&
                                    curveSelection != null)
                                {
                                    curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                                    state.s_NewCurveSelection = null;
                                }
                            } else
                                localExtentsPoints = new Vector3[] { state.s_LocalStartPosition };
                                    
                            GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                            EditorGUIUtility.editingTextField = false;
                            evt.Use();
                            EditorGUIUtility.SetWantsMouseJumping(1); 
                                
                            state.s_CurrentMousePosition = evt.mousePosition;
                            
                            var localToWorldMatrix	= SceneHandles.Matrix;
                            state.s_Snapping2D.Initialize(SlideGrid(Grid.ActiveGrid, localToWorldMatrix), state.s_CurrentMousePosition, state.s_LocalStartPosition, localToWorldMatrix);
                            state.s_Snapping2D.CalculateExtents(localExtentsPoints);
                        }
                        break;
                    }
                    case EventType.MouseDrag:
                    {
                        if (GUIUtility.hotControl != id)
                            break;

                        if (!state.s_PointHasMoved)
                        {
                        }
                        
                        state.s_PointHasMoved = true;
                        evt.Use();
                        if (state.s_HoverOverPoint == -1 && state.s_HoverOverTangent == -1 && state.s_HoverOverEdge == -1 && state.s_HoverOverRadius == -1)
                            break;

                        // necessary to get accurate mouse cursor position when wrapping around screen due to using EditorGUIUtility.SetWantsMouseJumping
                        state.s_CurrentMousePosition += evt.delta;

                        // the grid size can change while the handle is held, so snap at the spacing of the moment
                        FollowGridSize(state.s_Snapping2D.WorldSlideGrid, Grid.ActiveGrid, SceneHandles.Matrix);

                        // a radius handle starts on its arc, not on the grid: it snaps to the grid only. Its snapped
                        // position not changing, it may still come onto or leave a side, which only the mouse says
                        if (!state.s_Snapping2D.DragTo(state.s_CurrentMousePosition, snapToStart: state.s_HoverOverRadius == -1) &&
                            state.s_HoverOverRadius == -1)
                            break;
                        
                        var worldToLocalMatrix	= SceneHandles.InverseMatrix;
                        var localSnappedDelta	= worldToLocalMatrix.MultiplyVector(state.s_Snapping2D.WorldSnappedDelta);
                        var localQuantizedDelta	= SnappingUtility.Quantize(state.s_LocalStartPosition + localSnappedDelta) - state.s_LocalStartPosition;


                        Curve2D prevCurve = curve;
                        // a radius handle snaps like a point: the arc goes through where it lands. With the mouse a few
                        // pixels from a side of its corner when snapping, it lands on that side, and the arc meets it
                        // there
                        if (state.s_HoverOverRadius != -1)
                        {
                            // as quantized, not start + (quantized - start), which rounds it off a grid line it is on
                            state.s_RadiusDragPosition = SnappingUtility.Quantize(state.s_LocalStartPosition + localSnappedDelta);
                            var corner   = new Curve2D { closed = curve.closed, controlPoints = state.s_ControlPoints };
                            var mouse    = (Vector2)worldToLocalMatrix.MultiplyPoint(state.s_Snapping2D.WorldPosition);
                            var onSide   = Curve2DHandleUtility.ClosestPointOnCornerSides(corner, state.s_HoverOverRadius, mouse, out var incoming, out _);
                            var matrix   = SceneHandles.Matrix;
                            var pixels   = Vector2.Distance(UnityEditor.HandleUtility.WorldToGUIPoint(matrix.MultiplyPoint(mouse)),
                                                            UnityEditor.HandleUtility.WorldToGUIPoint(matrix.MultiplyPoint(onSide)));
                            if (Curve2DHandleUtility.SnapsOntoSide(pixels))
                            {
                                state.s_RadiusDragPosition = Curve2DHandleUtility.ClosestPointOnCornerSide(corner, state.s_HoverOverRadius, incoming, state.s_RadiusDragPosition, out var t);
                                curve = Curve2DHandleUtility.SetRadiusOnSide(curve, state.s_ControlPoints, state.s_HoverOverRadius, incoming, t);
                            } else
                                curve = Curve2DHandleUtility.SetRadiusAt(curve, state.s_ControlPoints, state.s_HoverOverRadius, state.s_RadiusDragPosition);
                        }
                        else if (state.s_HoverOverTangent != -1) curve = Curve2DHandleUtility.MoveCurveTangent(curve,                 state.s_ControlPoints, state.s_HoverOverTangent, localQuantizedDelta);
                        else if (state.s_HoverOverPoint   != -1) curve = Curve2DHandleUtility.MoveCurvePoint  (curve, curveSelection, state.s_ControlPoints, state.s_HoverOverPoint,   localQuantizedDelta);
                        else if (state.s_HoverOverEdge    != -1) curve = Curve2DHandleUtility.MoveCurveEdge   (curve, curveSelection, state.s_ControlPoints, state.s_HoverOverEdge,    localQuantizedDelta);
                        GUI.changed = GUI.changed || (prevCurve != curve);
                        break;
                    }
                    case EventType.MouseUp:
                    {
                        if (GUIUtility.hotControl != id || (evt.button != 0 && evt.button != 2))
                            break;

                        if (curveSelection != null &&
                            state.s_NewCurveSelection != null)
                        {
                            curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                            GUI.changed = true;
                        }
                        
                        // Check if we clicked instead of dragged
                        if (!state.s_PointHasMoved)
                        {
                            if (state.s_HoverOverTangent != -1)
                            {
                            }
                            if (state.s_HoverOverEdge != -1)
                            {
                                if (curveSelection != null)
                                {
                                    var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
                                    if (selectionType == SelectionType.Replace)
                                    {
                                        if (state.s_NewCurveSelection == null)
                                        {
                                            state.s_NewCurveSelection = new Curve2DSelection();
                                            state.s_NewCurveSelection.selectedPoints = curveSelection.selectedPoints.ToArray();
                                        }
                                        ClickSelect(state, selectionType, forceClear: true);
                                        curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                                    }
                                }			
                                
                            }
                            if (state.s_HoverOverPoint != -1)
                            { 
                                int selectedCount = 0;
                                bool pointSelected = true;

                                if (curveSelection != null)
                                {
                                    for (int i = 0; i < curveSelection.selectedPoints.Length; i++)
                                        selectedCount += (curveSelection.selectedPoints[i] ? 1 : 0);
                                    
                                    var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
                                    if (selectionType == SelectionType.Replace)
                                    {
                                        if (state.s_NewCurveSelection == null)
                                        {
                                            state.s_NewCurveSelection = new Curve2DSelection();
                                            state.s_NewCurveSelection.selectedPoints = curveSelection.selectedPoints.ToArray();
                                        }
                                        ClickSelect(state, selectionType, forceClear: true);
                                        curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                                    }

                                    pointSelected = curveSelection.selectedPoints[state.s_HoverOverPoint];
                                }

                                if (selectedCount <= 1 && pointSelected && evt.modifiers == EventModifiers.None)
                                {
                                    curve = Curve2DHandleUtility.ToggleContraint(curve, state.s_HoverOverPoint);
                                    GUI.changed = true;
                                }
                            }
                        }

                        state.s_NewCurveSelection = null;
                        GUIUtility.hotControl = 0;
                        GUIUtility.keyboardControl = 0;
                        EditorGUIUtility.editingTextField = false;
                        state.s_ControlPoints = null;
                        evt.Use();
                        EditorGUIUtility.SetWantsMouseJumping(0);
                        break;
                    }
                }
                return curve;
            }
            const float kInGridPlane = 0.9999f;

            // The grid a point of the curve is dragged in, along its plane (its local xy plane): the active grid's plane
            // it lies in, so it snaps to the grid's lines, or else one in its own plane round its origin, so a point stays
            // in it and under the mouse however its generator is turned
            internal static Grid SlideGrid(Grid activeGrid, Matrix4x4 localToWorld)
            {
                var forward = localToWorld.MultiplyVector(Vector3.forward).normalized;
                var grid = activeGrid.GetClosestAxis(forward) switch
                {
                    Axis.X => activeGrid.GridYZ,
                    Axis.Z => activeGrid.GridXY,
                    _      => activeGrid,
                };
                if (Mathf.Abs(Vector3.Dot(grid.Up.normalized, forward)) >= kInGridPlane)
                    return grid;
                var curveToWorld = Matrix4x4.TRS(localToWorld.GetColumn(3), localToWorld.rotation, Vector3.one) * Grid.XYPlane;
                return new Grid(curveToWorld, activeGrid.Spacing);
            }

            // Gives a grid from SlideGrid the current size of the active grid, with the axes in the order of its plane
            internal static void FollowGridSize(Grid slideGrid, Grid activeGrid, Matrix4x4 localToWorld)
            {
                slideGrid.Spacing = SlideGrid(activeGrid, localToWorld).Spacing;
            }

            /*
            private static bool GetPlaneIntersection(State state, Vector2 position, out Vector3 hitpos)
            {
                var mouseRay = UnityEditor.HandleUtility.GUIPointToWorldRay(position);
                var dist = 0.0f;
                if (!state.s_CurvePlane.Raycast(mouseRay, out dist))
                {
                    hitpos = Vector3.zero;
                    return false;
                }

                hitpos = mouseRay.GetPoint(dist);
                return true;
            }
            */
        }
    }
}
