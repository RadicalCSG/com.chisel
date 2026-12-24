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
        internal const int kCurveEdges = 16;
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


        /// <summary>The handle, dragged on a grid of its own instead of the scene's; the lines of hoveredOutlines are drawn
        /// in the color of what is hovered</summary>
        internal static Curve2D Curve2DHandle(int id, Curve2D curve, ref Curve2DSelection curveSelection, Grid grid, System.Collections.Generic.List<int> hoveredOutlines = null) { return Curve2DHandleLogic.Do(id, curve, ref curveSelection, grid: grid, hoveredOutlines: hoveredOutlines); }

        /// <summary>The handle with nothing to change: its points and sides are clicked to select them, as in the handle that
        /// edits, and show which one is under the mouse. A click selects when it is let go of; a press that became a drag
        /// does nothing. Nothing is dragged, added or given another type, and tangents and radiuses have no handles. The
        /// curve is never another one</summary>
        internal static void Curve2DSelectHandle(int id, Curve2D curve, ref Curve2DSelection curveSelection, System.Collections.Generic.List<int> hoveredOutlines = null) { Curve2DHandleLogic.Do(id, curve, ref curveSelection, hoveredOutlines: hoveredOutlines, selectOnly: true); }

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
                using var vertexEnds = new Unity.Collections.NativeList<int>(Unity.Collections.Allocator.Temp);
                blob.Value.AddPathVertices(curveSides, vertices, vertexEnds, withMirrorImages: false);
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

                var points = new System.Collections.Generic.List<Vector3>(vertices.Length + count);
                for (int o = 0, side = 0, start = 0; o < vertexEnds.Length; start = vertexEnds[o], o++)
                {
                    // its first side starts past the first half of its first point's arc, which is its last side's
                    var n       = vertexEnds[o] - start;
                    var first   = 0;
                    var sideEnd = blob.Value.outlineEnds[o];
                    for (int k = 0; k < n; k++)
                    {
                        if (vertices[start + k].segmentIndex == side && vertices[start + (k + n - 1) % n].segmentIndex != side)
                        {
                            first = k;
                            break;
                        }
                    }
                    for (int v = 0; side < sideEnd; side++)
                    {
                        outline.sideStarts[side] = points.Count;
                        var sideStart = v;
                        for (; v < n && vertices[start + (first + v) % n].segmentIndex == side; v++)
                            points.Add((Vector2)vertices[start + (first + v) % n].position);
                        // up to where the next side starts
                        if (v > sideStart)
                            points.Add((Vector2)vertices[start + (first + v) % n].position);
                    }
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
                SetPointConstraintSide  (curve, pointIndex, 0, state);
                SetPointConstraintOfSide(curve, pointIndex, 1, state);
            }

            const float kDefaultRadiusOfSide = 0.25f;

            // A new rounded point's radius: a part of its shorter side, so its arc shows without taking the sides over
            internal static float DefaultRadius(Curve2D curve, int pointIndex)
            {
                var position = curve.controlPoints[pointIndex].position;
                var prev     = curve.controlPoints[curve.PreviousPoint(pointIndex)].position;
                var next     = curve.controlPoints[curve.NextPoint(pointIndex)].position;
                return Mathf.Min(Vector2.Distance(prev, position), Vector2.Distance(position, next)) * kDefaultRadiusOfSide;
            }

            /// <summary>Sets the type of one side of a point; rounded, it gets a radius when it has none</summary>
            public static void SetPointConstraintOfSide(Curve2D curve, int pointIndex, int side, ControlPointConstraint state)
            {
                SetPointConstraintSide(curve, pointIndex, side, state);
                if (state == ControlPointConstraint.Rounded && !(curve.controlPoints[pointIndex].radius > 0))
                    curve.controlPoints[pointIndex].radius = DefaultRadius(curve, pointIndex);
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
                        var prev        = curve.PreviousPoint(pointIndex);
                        var curr        = pointIndex;
                        var next        = curve.NextPoint(pointIndex);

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

            static readonly ControlPointConstraint[] kClickedTypes = { ControlPointConstraint.Straight, ControlPointConstraint.Mirrored, ControlPointConstraint.Broken, ControlPointConstraint.Rounded };

            public static Curve2D ToggleConstraint(Curve2D curve, int index)
            {
                int length = curve.controlPoints.Length;
                if (curve.closed)
                    if (length < 3) return curve;
                else
                    if (length < 2) return curve;

                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D(curve);

                var isEnd = !newCurve.closed && (index == 0 || index == newCurve.controlPoints.Length - 1);
                SetPointConstraint(newCurve, index, ChiselPointTypeCycle.Next(newCurve.controlPoints[index].GetConstraint(0), isEnd, ControlPointConstraint.Broken, kClickedTypes));

                return newCurve;
            }

            public static Curve2D MoveCurveTangent(Curve2D curve, int tangentIndex, Vector2 localDelta)
            {
                var pointIndex  = tangentIndex / 2;
                tangentIndex    = tangentIndex & 1;
                
                // need to create a new curve, otherwise we'd be modifying the original and 
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D(curve);
                ref var point = ref newCurve.controlPoints[pointIndex];
                point.SetTangentPosition(tangentIndex, point.GetTangentPosition(tangentIndex) + localDelta);
                return newCurve;
            }

            // A rounded point with the radius whose arc goes through localPosition, its radius handle on that arc where it is
            // closest to localPosition
            public static Curve2D SetRadiusAt(Curve2D curve, int pointIndex, Vector2 localPosition)
            {
                // need to create a new curve, otherwise we'd be modifying the original and
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D(curve);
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
            // Where on a line the mouse is, seen in perspective too: halfway on the screen is then nearer the end closest to
            // the camera, which HandleUtility.ClosestPointToPolyLine doesn't look at
            static Vector3 PointUnderMouse(Vector3 from, Vector3 to)
            {
                var a     = UnityEditor.HandleUtility.WorldToGUIPoint(from);
                var along = UnityEditor.HandleUtility.WorldToGUIPoint(to) - a;
                if (along.sqrMagnitude < 1e-6f)
                    return from;
                var t      = Mathf.Clamp01(Vector2.Dot(Event.current.mousePosition - a, along) / along.sqrMagnitude);
                var camera = Camera.current;
                if (camera && !camera.orthographic)
                {
                    var fromDepth = camera.WorldToScreenPoint(Handles.matrix.MultiplyPoint(from)).z;
                    var toDepth   = camera.WorldToScreenPoint(Handles.matrix.MultiplyPoint(to)).z;
                    // behind the camera neither end is where the screen says
                    if (fromDepth > 0 && toDepth > 0)
                        t = t * fromDepth / Mathf.Lerp(toDepth, fromDepth, t);
                }
                return Vector3.LerpUnclamped(from, to, t);
            }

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
                using var blob = ChiselCurve2DBlob.Convert(curve, Unity.Collections.Allocator.Temp);
                var side = blob.Value.GetSide(incoming ? curve.PreviousPoint(pointIndex) : pointIndex);
                side.Distance(localPosition, out t);
                return side.PointAt(t);
            }

            // how close (in pixels) the mouse has to be to a side of a rounded point's corner for its radius handle to snap
            // onto it
            const float kSideSnapPixels = 3;

            internal static bool SnapsOntoSide(float pixels) => Snapping.TranslateSnappingActive && pixels <= kSideSnapPixels;

            // A rounded point with the radius whose arc meets a side of its corner at t: the side coming in (incoming), or
            // going out. Its radius handle at that end of the arc
            public static Curve2D SetRadiusOnSide(Curve2D curve, int pointIndex, bool incoming, float t)
            {
                // need to create a new curve, otherwise we'd be modifying the original and
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D(curve);
                // not quantized, which would move the arc off the point
                using (var blob = ChiselCurve2DBlob.Convert(newCurve, Unity.Collections.Allocator.Temp))
                    newCurve.controlPoints[pointIndex].radius = blob.Value.RadiusMeeting(pointIndex, incoming, t);
                newCurve.controlPoints[pointIndex].radiusHandle = incoming ? -0.5f : 0.5f;
                return newCurve;
            }

            // The curve with the selected points moved, or without a selection the ones given
            static Curve2D MovePoints(Curve2D curve, Curve2DSelection curveSelection, int pointIndex1, int pointIndex2, Vector2 localDelta)
            {
                // need to create a new curve, otherwise we'd be modifying the original and
                // this will make it hard to interact with Undo
                var newCurve = new Curve2D(curve);
                for (int i = 0; i < newCurve.controlPoints.Length; i++)
                {
                    if (curveSelection != null ? curveSelection.selectedPoints[i] : (i == pointIndex1 || i == pointIndex2))
                        newCurve.controlPoints[i].position += localDelta;
                }
                return newCurve;
            }

            public static Curve2D MoveCurvePoint(Curve2D curve, Curve2DSelection curveSelection, int pointIndex, Vector2 localDelta)
            {
                return MovePoints(curve, curveSelection, pointIndex, pointIndex, localDelta);
            }

            public static Curve2D MoveCurveEdge(Curve2D curve, Curve2DSelection curveSelection, int edgeIndex, Vector2 localDelta)
            {
                return MovePoints(curve, curveSelection, edgeIndex, curve.NextPoint(edgeIndex), localDelta);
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
                            if (prevConstraint == ControlPointConstraint.Broken) SceneHandles.RenderBorderedTriangle(tangent1, tangentSize1);
                            else SceneHandles.RenderBorderedDiamond(tangent1, tangentSize1);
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
                            if (nextConstraint == ControlPointConstraint.Broken) SceneHandles.RenderBorderedTriangle(tangent2, tangentSize2);
                            else SceneHandles.RenderBorderedDiamond(tangent2, tangentSize2);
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

                    var showPointFocus	= haveFocus && (hoverOverPointID == i && hoverOverTangentID == -1);

                    SceneHandles.Color = SceneHandles.StateColor(color, false, IsSelected(curveSelection, i), showPointFocus);

                    //var dotConstraint	= (prevConstraint == nextConstraint) ? prevConstraint : ControlPointConstraint.Broken;
                    var size = UnityEditor.HandleUtility.GetHandleSize(point) * kCurvePointSize;
                    switch (prevConstraint)
                    {
                        case ControlPointConstraint.Straight:	SceneHandles.RenderBorderedDot(point, size); break;
                        case ControlPointConstraint.Broken:		SceneHandles.RenderBorderedCircle(point, size); break;
                        case ControlPointConstraint.Mirrored:	SceneHandles.RenderBorderedDiamond(point, size); break;
                        case ControlPointConstraint.Rounded:	SceneHandles.RenderBorderedSquare(point, size); break;
                    }
                }
                SceneHandles.Color = color;
            }

            // how much of the handle's color the mirror images of its outlines are drawn with: only the outlines are edited
            const float kMirrorImageAlpha = 0.4f;

            /// <summary>Adds the mirror images of the outlines of a shape to lines, each closed. outline is the shape's</summary>
            internal static void GetMirrorImages(Curve2D curve, Outline outline, System.Collections.Generic.List<Vector3[]> lines)
            {
                for (int o = 0; curve.closed && o < curve.OutlineCount; o++)
                {
                    var symmetry = curve.GetSymmetry(o);
                    var copies   = ShapeSymmetries.CopyCount(symmetry);
                    var start    = outline.sideStarts[curve.OutlineStart(o)];
                    var length   = outline.sideStarts[curve.OutlineEnd(o)] - start;
                    for (int copy = 1; copy < copies; copy++)
                    {
                        var line = new Vector3[length];
                        for (int i = 0; i < length; i++)
                            line[i] = (Vector2)ShapeSymmetries.Mirrored((Vector2)outline.points[start + i], symmetry, copy);
                        lines.Add(line);
                    }
                }
            }

            static void PaintMirrorImages(Curve2D curve, Outline outline)
            {
                var lines = new System.Collections.Generic.List<Vector3[]>();
                GetMirrorImages(curve, outline, lines);
                if (lines.Count == 0)
                    return;
                var color = SceneHandles.Color;
                SceneHandles.Color = SceneHandles.MultiplyTransparency(SceneHandles.StateColor(color, SceneHandles.Disabled, false, false), kMirrorImageAlpha);
                foreach (var line in lines)
                    SceneHandles.DrawAAPolyLine(line);
                SceneHandles.Color = color;
            }

            static bool IsSelected(Curve2DSelection curveSelection, int point)
            {
                return curveSelection?.selectedPoints != null && point < curveSelection.selectedPoints.Length && curveSelection.selectedPoints[point];
            }

            internal static void PaintCurveOutline(Curve2D curve, Outline outline, Curve2DSelection curveSelection, bool haveFocus, int hoverOverPointID, int hoverOverTangentID, int hoverOverEdgeID, int hoverOverRadiusID, System.Collections.Generic.List<int> hoveredOutlines = null)
            {
                var color = SceneHandles.Color;
                var controlPoints = curve.controlPoints;

                var outlineColor = Color.black;
                outlineColor.a = color.a;
                
                var points       = new Vector3[kCurveEdges];
                var pointIndex   = (hoverOverPointID   != -1) ? hoverOverPointID : (hoverOverTangentID / 2);
                var tangentIndex = (hoverOverTangentID != -1) ? (hoverOverTangentID & 1) : -1;

                for (int j = 0; j < controlPoints.Length; j++)
                {
                    var i = curve.NextPoint(j);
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
                    // hovered shows over selected, or a selected outline wouldn't show it is hovered
                    var hovered = hoveredOutlines != null && hoveredOutlines.Contains(curve.OutlineOf(j));
                    SceneHandles.Color = SceneHandles.StateColor(color, isSelected: !hovered && IsSelected(curveSelection, j) && IsSelected(curveSelection, i), isPreSelected: hovered);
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
                    var next = curve.NextPoint(i);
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

            // selectOnly: its points and sides are only selected. The sides of a hovered point aren't shown as going with it,
            // and tangents and radiuses have no handles
            public static void PaintCurve(Curve2D curve, int id, Curve2DSelection curveSelection, int hoverOverPointID, int hoverOverTangentID, int hoverOverEdgeID, int hoverOverRadiusID, int draggedRadiusID = -1, Vector3 draggedRadiusPosition = default, System.Collections.Generic.List<int> hoveredOutlines = null, bool selectOnly = false)
            {
                var originalDisabled    = SceneHandles.Disabled;
                var originalColor       = SceneHandles.Color;

                var isStatic            = (!Tools.hidden && EditorApplication.isPlaying && GameObjectExtensions.ContainsStatic(Selection.gameObjects));
                SceneHandles.Disabled = isStatic || originalDisabled;
                
                var hotControl			= GUIUtility.hotControl;
                var haveFocus           = ((hotControl == 0) && (id == UnityEditor.HandleUtility.nearestControl)) || (id == hotControl);

                var outline = GetOutline(curve, kCurveEdges);
                PaintShapeLines(curve, outline, (hotControl == id) ? hoverOverRadiusID : -1);
                PaintMirrorImages(curve, outline);
                PaintCurveOutline(curve, outline, curveSelection, haveFocus, selectOnly ? -1 : hoverOverPointID, hoverOverTangentID, hoverOverEdgeID, hoverOverRadiusID, hoveredOutlines);
                if (!SceneHandles.Disabled)
                {
                    if (!selectOnly)
                    {
                        PaintConstraintHandles(curve, haveFocus, hoverOverPointID, hoverOverTangentID);
                        PaintRadiusHandles(curve, outline, haveFocus, hoverOverPointID, hoverOverRadiusID, draggedRadiusID, draggedRadiusPosition);
                    }
                    PaintCurveHandles(curve, curveSelection, haveFocus, hoverOverPointID, hoverOverTangentID);
                }

                SceneHandles.Disabled = originalDisabled;

                SceneHandles.Color = originalColor;
            }

            // pointsAndSidesOnly: the handles of tangents and radiuses take no press
            public static void LayoutCurve(Curve2D curve, int id, out int closestPoint, out int closestTangent, out int closestEdge, out Vector3 pointOnEdge, out int closestRadius, bool pointsAndSidesOnly = false)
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

                    if (pointsAndSidesOnly)
                        continue;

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
                                pointOnEdge = PointUnderMouse(point1, point2);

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
                // whether a click on the point pressed changes its type: where points are selected, only when it was the
                // only one that is, and otherwise the click selects it
                public bool         s_ClickChangesType      = false;
                // a side pressed to add a point on it, which it does once it is dragged
                public bool         s_AddsPointOnDrag       = false;
                public Vector2      s_DraggedBeforeAdding;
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

                // the curve as it was when it was clicked on, with the point that put on it
                public Curve2D					s_StartCurve;
                public Curve2DSelection			s_NewCurveSelection;
            }
            
            
            
            /// <summary>The point that the last layout found under the mouse, -1 without one</summary>
            internal static int PointUnderMouse(int id)
            {
                var state = (State)GUIUtility.GetStateObject(typeof(State), id);
                return UnityEditor.HandleUtility.nearestControl == id ? state.s_ClosestPoint : -1;
            }

            /// <summary>Where the point is that is held or under the mouse, or the one a press on the side there would add</summary>
            internal static bool TryGetPointPlace(int id, Curve2D curve, out Vector2 place)
            {
                place = default;
                var state = (State)GUIUtility.GetStateObject(typeof(State), id);
                var held  = GUIUtility.hotControl == id;
                if (!held && (GUIUtility.hotControl != 0 || UnityEditor.HandleUtility.nearestControl != id))
                    return false;
                var point = held ? state.s_HoverOverPoint : state.s_ClosestPoint;
                if (point >= 0 && point < curve.controlPoints.Length)
                {
                    place = curve.controlPoints[point].position;
                    return true;
                }
                if (held ? !state.s_AddsPointOnDrag : state.s_ClosestEdge < 0 || !InCreateVertexMode())
                    return false;
                place = held ? state.s_HoverEdgePoint : state.s_ClosestEdgePoint;
                return true;
            }

            /// <summary>Where the point is that was pressed on a side to be added there</summary>
            internal static bool TryGetAddedPointPlace(int id, out Vector2 place)
            {
                var state = (State)GUIUtility.GetStateObject(typeof(State), id);
                place = state.s_HoverEdgePoint;
                return GUIUtility.hotControl == id && state.s_HoverOverEdge >= 0 && state.s_HoverOverPoint >= 0;
            }

            /// <summary>The side that the last layout found under the mouse, -1 without one</summary>
            internal static int SideUnderMouse(int id)
            {
                var state = (State)GUIUtility.GetStateObject(typeof(State), id);
                return UnityEditor.HandleUtility.nearestControl == id ? state.s_ClosestEdge : -1;
            }

            static bool InCreateVertexMode()
            {
                return Event.current.shift;
            }

            static bool IsOnlySelected(Curve2DSelection selection, int point)
            {
                if (point < 0 || !selection.selectedPoints[point])
                    return false;
                for (int p = 0; p < selection.selectedPoints.Length; p++)
                {
                    if (p != point && selection.selectedPoints[p])
                        return false;
                }
                return true;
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
                                (state.s_HoverOverEdge  == -1 || !(state.s_NewCurveSelection.selectedPoints[state.s_HoverOverEdge] && state.s_NewCurveSelection.selectedPoints[state.s_StartCurve.NextPoint(state.s_HoverOverEdge)]))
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
                    state.s_LocalStartPosition = state.s_StartCurve.controlPoints[pointIndex].GetTangentPosition(tangentIndex);
                } else
                if (state.s_HoverOverPoint != -1)
                {
                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[state.s_HoverOverPoint] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_StartCurve.controlPoints[state.s_HoverOverPoint].position;
                } else
                //if (s_HoverOverEdge != -1)
                {
                    var pointIndex1 = state.s_HoverOverEdge;
                    var pointIndex2 = state.s_StartCurve.NextPoint(state.s_HoverOverEdge);
                    if (state.s_NewCurveSelection != null)
                    {
                        state.s_NewCurveSelection.selectedPoints[pointIndex1] =
                        state.s_NewCurveSelection.selectedPoints[pointIndex2] = (selectionType == SelectionType.Subtractive) ? false : true;
                    }
                    state.s_LocalStartPosition = state.s_StartCurve.controlPoints[state.s_HoverOverEdge].position;
                }
            }

            // selectOnly: points and sides are clicked to select them and show which is under the mouse, and that is all
            // (Curve2DSelectHandle)
            public static Curve2D Do(int id, Curve2D curve, ref Curve2DSelection curveSelection, int defaultControlID = 0, Grid grid = null, System.Collections.Generic.List<int> hoveredOutlines = null, bool selectOnly = false)
            {
                grid ??= Grid.ActiveGrid;
                if (curve == null ||
                    curve.controlPoints == null)
                    return curve;

                var state = (State)GUIUtility.GetStateObject(typeof(State), id);

                var evt = Event.current;
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                    {
                        Curve2DHandleUtility.LayoutCurve(curve, id, out state.s_ClosestPoint, out state.s_ClosestTangent, out state.s_ClosestEdge, out state.s_ClosestEdgePoint, out state.s_ClosestRadius, selectOnly);
                        if (state.s_ClosestPoint >= 0 && !selectOnly)
                            ChiselPointTypeMenu.ShapePointInLayout(id, state.s_ClosestPoint, curve.controlPoints[state.s_ClosestPoint].constraint1);
                        break;
                    }
                    // the type chosen in the Scene view's context menu for a point of this handle
                    case EventType.ExecuteCommand:
                    {
                        if (SceneHandles.Disabled || selectOnly ||
                            !ChiselPointTypeMenu.TryGetChosen(ChiselPointTypeMenu.Kind.Shape, out var control, out var chosenPoint, out var chosenType) ||
                            control != id || chosenPoint >= curve.controlPoints.Length)
                            break;
                        ChiselPointTypeMenu.Taken();
                        // a new curve, so the one given stays as it was for undo
                        curve = new Curve2D(curve);
                        Curve2DHandleUtility.SetPointConstraint(curve, chosenPoint, (ControlPointConstraint)chosenType);
                        GUI.changed = true;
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
                        Curve2DHandleUtility.PaintCurve(curve, id, curveSelection, point, tangent, edge, radius, dragged, state.s_RadiusDragPosition, hoveredOutlines, selectOnly);
                        // nothing is added or dragged where points are only selected
                        if (selectOnly)
                            break;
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

                            // only held: what was pressed is selected when it is let go of, unless it was dragged
                            if (selectOnly)
                            {
                                state.s_StartCurve          = curve;
                                state.s_NewCurveSelection   = null;
                                state.s_ClickChangesType    = false;
                                state.s_AddsPointOnDrag     = false;
                                state.s_DraggedBeforeAdding = Vector2.zero;
                                GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                                EditorGUIUtility.editingTextField = false;
                                evt.Use();
                                break;
                            }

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


                            state.s_ClickChangesType = curveSelection == null || IsOnlySelected(curveSelection, state.s_HoverOverPoint);
                            var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
                            // where points are selected, a click on a side selects its points, also to add them to the
                            // others: only a drag puts a point on it
                            state.s_AddsPointOnDrag = curveSelection != null && state.s_HoverOverEdge != -1 && InCreateVertexMode();
                            if (state.s_HoverOverEdge != -1 && InCreateVertexMode() && !state.s_AddsPointOnDrag)
                            {
                                // a new curve, so the undo system keeps the old one
                                state.s_StartCurve = curve.WithPointOnSide(state.s_HoverOverEdge, state.s_HoverEdgePoint, out state.s_HoverOverPoint);
                                    
                                state.s_PointHasMoved = true;
                            } else
                                state.s_StartCurve = curve;

                            ClickSelect(state, selectionType);
                            
                            Vector3[] localExtentsPoints;
                            if (state.s_HoverOverTangent == -1 && state.s_HoverOverRadius == -1 && state.s_NewCurveSelection != null)
                            { 
                                int selectedCount = 0;
                                for (int i = 0; i < state.s_NewCurveSelection.selectedPoints.Length; i++)
                                    selectedCount += (state.s_NewCurveSelection.selectedPoints[i] ? 1 : 0);

                                if (selectedCount == 0)
                                {
                                    // the last points were taken out of the selection: there is nothing to drag
                                    curveSelection.selectedPoints = state.s_NewCurveSelection.selectedPoints;
                                    state.s_NewCurveSelection = null;
                                    state.s_AddsPointOnDrag = false;
                                    GUI.changed = true;
                                    state.s_PointHasMoved = false;
                                    GUIUtility.hotControl = 0;
                                    GUIUtility.keyboardControl = 0;
                                    EditorGUIUtility.editingTextField = false;
                                    state.s_StartCurve = null;
                                    evt.Use();
                                    EditorGUIUtility.SetWantsMouseJumping(0);
                                    break;
                                }

                                localExtentsPoints = new Vector3[selectedCount];
                                for (int i = 0, n = 0; i < state.s_NewCurveSelection.selectedPoints.Length; i++)
                                {
                                    if (!state.s_NewCurveSelection.selectedPoints[i])
                                        continue;
                                    localExtentsPoints[n] = state.s_StartCurve.controlPoints[i].position;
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
                            state.s_DraggedBeforeAdding  = Vector2.zero;
                            
                            var localToWorldMatrix	= SceneHandles.Matrix;
                            state.s_Snapping2D.Initialize(SlideGrid(grid, localToWorldMatrix), state.s_CurrentMousePosition, state.s_LocalStartPosition, localToWorldMatrix);
                            state.s_Snapping2D.CalculateExtents(localExtentsPoints);
                        }
                        break;
                    }
                    case EventType.MouseDrag:
                    {
                        if (GUIUtility.hotControl != id)
                            break;

                        // nothing goes with the mouse: once it has gone further than a click does, letting go selects nothing
                        if (selectOnly)
                        {
                            state.s_DraggedBeforeAdding += evt.delta;
                            if (state.s_DraggedBeforeAdding.magnitude > SceneHandleUtility.kDragThreshold)
                                state.s_PointHasMoved = true;
                            evt.Use();
                            break;
                        }

                        if (state.s_AddsPointOnDrag)
                        {
                            evt.Use();
                            state.s_DraggedBeforeAdding += evt.delta;
                            if (state.s_DraggedBeforeAdding.magnitude <= SceneHandleUtility.kDragThreshold)
                                break;
                            state.s_AddsPointOnDrag = false;
                            // dragged from where the side was pressed, with only the new point selected. A new curve, so the
                            // undo system keeps the old one
                            state.s_StartCurve = curve.WithPointOnSide(state.s_HoverOverEdge, state.s_HoverEdgePoint, out state.s_HoverOverPoint);
                            state.s_LocalStartPosition = state.s_StartCurve.controlPoints[state.s_HoverOverPoint].position;
                            curveSelection.selectedPoints = new bool[state.s_StartCurve.controlPoints.Length];
                            curveSelection.selectedPoints[state.s_HoverOverPoint] = true;
                            state.s_NewCurveSelection = null;
                            var toWorld = SceneHandles.Matrix;
                            state.s_Snapping2D.Initialize(SlideGrid(grid, toWorld), state.s_CurrentMousePosition, state.s_LocalStartPosition, toWorld);
                            state.s_Snapping2D.CalculateExtents(new[] { state.s_LocalStartPosition });
                            // with what the mouse went before
                            state.s_CurrentMousePosition += state.s_DraggedBeforeAdding - evt.delta;
                            curve = state.s_StartCurve;
                            GUI.changed = true;
                        }

                        state.s_PointHasMoved = true;
                        evt.Use();
                        if (state.s_HoverOverPoint == -1 && state.s_HoverOverTangent == -1 && state.s_HoverOverEdge == -1 && state.s_HoverOverRadius == -1)
                            break;

                        // necessary to get accurate mouse cursor position when wrapping around screen due to using EditorGUIUtility.SetWantsMouseJumping
                        state.s_CurrentMousePosition += evt.delta;

                        // the grid size can change while the handle is held, so snap at the spacing of the moment
                        FollowGridSize(state.s_Snapping2D.WorldSlideGrid, grid, SceneHandles.Matrix);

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
                            var corner   = state.s_StartCurve;
                            var mouse    = (Vector2)worldToLocalMatrix.MultiplyPoint(state.s_Snapping2D.WorldPosition);
                            var onSide   = Curve2DHandleUtility.ClosestPointOnCornerSides(corner, state.s_HoverOverRadius, mouse, out var incoming, out _);
                            var matrix   = SceneHandles.Matrix;
                            var pixels   = Vector2.Distance(UnityEditor.HandleUtility.WorldToGUIPoint(matrix.MultiplyPoint(mouse)),
                                                            UnityEditor.HandleUtility.WorldToGUIPoint(matrix.MultiplyPoint(onSide)));
                            if (Curve2DHandleUtility.SnapsOntoSide(pixels))
                            {
                                state.s_RadiusDragPosition = Curve2DHandleUtility.ClosestPointOnCornerSide(corner, state.s_HoverOverRadius, incoming, state.s_RadiusDragPosition, out var t);
                                curve = Curve2DHandleUtility.SetRadiusOnSide(corner, state.s_HoverOverRadius, incoming, t);
                            } else
                                curve = Curve2DHandleUtility.SetRadiusAt(corner, state.s_HoverOverRadius, state.s_RadiusDragPosition);
                        }
                        else if (state.s_HoverOverTangent != -1) curve = Curve2DHandleUtility.MoveCurveTangent(state.s_StartCurve,                 state.s_HoverOverTangent, localQuantizedDelta);
                        else if (state.s_HoverOverPoint   != -1) curve = Curve2DHandleUtility.MoveCurvePoint  (state.s_StartCurve, curveSelection, state.s_HoverOverPoint,   localQuantizedDelta);
                        else if (state.s_HoverOverEdge    != -1) curve = Curve2DHandleUtility.MoveCurveEdge   (state.s_StartCurve, curveSelection, state.s_HoverOverEdge,    localQuantizedDelta);
                        GUI.changed = GUI.changed || (prevCurve != curve);
                        break;
                    }
                    case EventType.MouseUp:
                    {
                        if (GUIUtility.hotControl != id || (evt.button != 0 && evt.button != 2))
                            break;

                        if (selectOnly)
                        {
                            // a click: what was pressed is selected, as a click on it with the handle that edits selects
                            if (!state.s_PointHasMoved && curveSelection != null)
                            {
                                var selectionType = SelectionUtility.GetCurrentSelectionType(evt);
                                var pointCount    = curve.controlPoints.Length;
                                var selected      = curveSelection.selectedPoints != null && curveSelection.selectedPoints.Length == pointCount
                                                  ? curveSelection.selectedPoints.ToArray() : new bool[pointCount];
                                state.s_NewCurveSelection = new Curve2DSelection { selectedPoints = selected };
                                ClickSelect(state, selectionType, forceClear: selectionType == SelectionType.Replace);
                                curveSelection.selectedPoints = selected;
                                GUI.changed = true;
                            }
                            Release(state, evt);
                            break;
                        }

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

                                if (state.s_ClickChangesType && SceneHandleUtility.ClickChangesPointType(evt, state.s_PointHasMoved))
                                {
                                    curve = Curve2DHandleUtility.ToggleConstraint(curve, state.s_HoverOverPoint);
                                    GUI.changed = true;
                                }
                            }
                        }

                        Release(state, evt);
                        break;
                    }
                }
                return curve;
            }

            // the handle is let go of
            static void Release(State state, Event evt)
            {
                state.s_NewCurveSelection = null;
                GUIUtility.hotControl = 0;
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
                state.s_StartCurve = null;
                evt.Use();
                EditorGUIUtility.SetWantsMouseJumping(0);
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
