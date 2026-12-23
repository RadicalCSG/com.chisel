using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Handles without a scene view, for a generator's edit handles and a placement tool's preview: what is drawn is kept
    // as lines (through the matrix), and one drag can be made along an axis: the first slider or direction handle that
    // moves along it is moved by an amount, and the handles are then modified
    public sealed class FakeChiselHandles : IChiselHandles
    {
        public sealed class Handle : IChiselCircleHandle, IChiselEllipsoidHandle, IChiselLineHandle, IChiselLineLoopHandle, IChiselNormalHandle
        {
            public Color     Color       { get; set; }
            public Vector3   Center      { get; set; }
            public Vector3   Normal      { get; set; }
            public float     Diameter    { get; set; }
            public float     DiameterX   { get; set; }
            public float     DiameterZ   { get; set; }
            public float     Rotation    { get; set; }
            public float     StartAngle  { get; set; }
            public float     TotalAngles { get; set; }
            public float     DashSize    { get; set; }
            public Vector3   Outward     { get; set; }
            public Vector3   From        { get; set; }
            public Vector3   To          { get; set; }
            public Vector3[] Vertices    { get; set; }
            public int       Offset      { get; set; }
            public int       Count       { get; set; }
            public Vector3   Origin      { get; set; }

            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true) { closestPoint = Center; return false; }
        }

        public readonly List<(Vector3 from, Vector3 to)> lines = new();
        // those of them drawn whole, not dashed
        public readonly List<(Vector3 from, Vector3 to)> wholeLines = new();
        // the cylinders drawn by RenderCylinder, in the matrix's space
        public readonly List<(Bounds bounds, int segments)> cylinders = new();
        // every line as it was drawn, through the matrix
        public readonly List<Stroke> strokes = new();
        public readonly struct Stroke
        {
            public Stroke(Vector3 from, Vector3 to, Color color, LineMode mode, float thickness, float dashSize)
            {
                this.from = from; this.to = to; this.color = color; this.mode = mode; this.thickness = thickness; this.dashSize = dashSize;
            }
            public readonly Vector3  from, to;
            public readonly Color    color;
            public readonly LineMode mode;
            public readonly float    thickness, dashSize;
            public override string ToString() { return $"{from} - {to} {mode} thickness {thickness} dash {dashSize} {color}"; }
        }

        // the lines not drawn as a generator's outline is: dashed through everything, and where nothing is in front whole
        // (RenderLine) or, inside a flat part, dashed (RenderFlatLine)
        public List<Stroke> StrokesNotOfAnOutline()
        {
            var left = new List<Stroke>(strokes);
            foreach (var whole in strokes)
            {
                if (whole.mode != LineMode.ZTest || whole.thickness != 1 || (whole.dashSize != 0 && whole.dashSize != 2))
                    continue;
                var hidden = left.FindIndex(dashed => dashed.mode == LineMode.NoZTest && dashed.thickness == 0.5f && dashed.dashSize == 2 &&
                                                      dashed.from == whole.from && dashed.to == whole.to && dashed.color == ChiselHandleColors.Hidden(whole.color));
                if (hidden < 0)
                    continue;
                left.RemoveAt(hidden);
                left.Remove(whole);
            }
            return left;
        }

        // the lines of the generator's outline, through the matrix
        public readonly List<(Vector3 from, Vector3 to)> outlines = new();
        // its lines that are no edges, inside a flat part, through the matrix
        public readonly List<(Vector3 from, Vector3 to)> flatLines = new();

        // the outlines but the sides of the base of bounds
        public List<(Vector3 from, Vector3 to)> ShapeOutlines(Bounds bounds)
        {
            const float kEpsilon = 1e-4f;
            bool IsBaseCorner(Vector3 point)
            {
                return Mathf.Abs(point.y - bounds.min.y) < kEpsilon &&
                       (Mathf.Abs(point.x - bounds.min.x) < kEpsilon || Mathf.Abs(point.x - bounds.max.x) < kEpsilon) &&
                       (Mathf.Abs(point.z - bounds.min.z) < kEpsilon || Mathf.Abs(point.z - bounds.max.z) < kEpsilon);
            }
            return outlines.FindAll(line => !IsBaseCorner(line.from) || !IsBaseCorner(line.to));
        }
        // where a 2D shape handle was put, if one was
        public Matrix4x4? shapeHandleTransformation;
        // how many 2D shape handles were asked for, and how many of them before the path handle was
        public int shapeHandleCount;
        public int shapeHandlesBeforePathHandle = -1;
        public Vector3 dragAxis;
        // when set, only a handle facing this way takes the drag: a side's, not that of the side opposite it
        public Vector3 dragFacing;
        // when set, an edge with its middle here takes the drag, not a handle
        public Vector3? edgeToDrag;
        public float   dragAmount;
        // when set, the circle this wide is dragged to another width; with dragAxis, the ellipse this wide along it
        public (float from, float to)? circleToDrag;
        // when set, the angle ring with this name is turned by this much
        public (string name, float by)? ringToTurn;
        // when set, the knob of the angle ring with this name is moved to this place along the straight side it is on
        public (string name, float along)? ringToSlide;
        // the knobs of the angle rings, through the matrix, by name
        public readonly Dictionary<string, Vector3> ringKnobs = new();
        // the middle of each angle ring and how many rings out it is, by name
        public readonly Dictionary<string, (Vector3 center, int ring)> rings = new();
        bool dragged;
        // the path point handle, counted in the order they're asked for, that is moved to pathPointMovedTo
        public int             pathPointToMove = -1;
        public ChiselPathPoint pathPointMovedTo;
        int pathPointsAsked;
        // the segment of a path a point is put into halfway, and the point of a path that is removed
        public int pathSegmentToSplit = -1;
        public int pathPointToRemove  = -1;
        // the end of an open path (0: its start, 1: its end) a point is added on and dragged out from, a length along the
        // way the path goes there
        public int   pathEndToExtend    = -1;
        public float pathExtendDistance = 1;

        // the first handle moving along the drag axis takes the drag
        bool TryDrag(Vector3 direction, out float along)
        {
            along = 0;
            if (edgeToDrag.HasValue || dragged || dragAmount == 0 || direction.sqrMagnitude < 1e-12f)
                return false;
            direction.Normalize();
            if (Vector3.Cross(direction, dragAxis).sqrMagnitude > 1e-6f)
                return false;
            if (dragFacing != Vector3.zero && Vector3.Dot(direction, dragFacing) <= 0)
                return false;
            dragged  = true;
            modified = true;
            along    = Vector3.Dot(direction, dragAxis) * dragAmount;
            return true;
        }

        void Line(Vector3 from, Vector3 to, LineMode lineMode, float thickness, float dashSize)
        {
            from = matrix.MultiplyPoint(from);
            to   = matrix.MultiplyPoint(to);
            strokes.Add(new Stroke(from, to, color, lineMode, thickness, dashSize));
            lines.Add((from, to));
            if (dashSize != 0)
            {
                if (lineMode == LineMode.ZTest)
                    flatLines.Add((from, to));
                return;
            }
            wholeLines.Add((from, to));
            if (lineMode == LineMode.ZTest && thickness == 1)
                outlines.Add((from, to));
        }

        // IChiselHandleRenderer
        public Matrix4x4 matrix        { get; set; } = Matrix4x4.identity;
        public Matrix4x4 inverseMatrix => matrix.inverse;
        public Color     color         { get; set; } = Color.white;
        public bool      disabled      => false;
        public bool      backfaced     { get; set; }
        public bool      IsIn2DMode    => false;
        public Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced) { return baseColor; }
        // the boxes drawn by RenderBox, in the matrix's space
        public readonly List<Bounds> boxes = new();
        public void RenderBox(Bounds bounds) { boxes.Add(bounds); }
        // how often the lengths of a box were shown, only drawn or to type in
        public int boxMeasurements;
        public void RenderBoxMeasurements(Bounds bounds) { boxMeasurements++; }
        public void RenderCylinder(Bounds bounds, int segments) { cylinders.Add((bounds, segments)); }
        // the names of the measurements only drawn, not typed in
        public readonly List<string> renderedMeasurements = new();
        // which way the last of them was off what it measures
        public Vector3 renderedOffset;
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to) { renderedMeasurements.Add(null); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null, Vector3 offsetDirection = default) { renderedMeasurements.Add(name); renderedOffset = offsetDirection; }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName) { renderedMeasurements.Add(name); }
        public void RenderLabel(Vector3 position, Vector3 toward, string text) { }
        public void RenderShape(Curve2D shape, float height) { }
        public void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            Line(from, to, lineMode, thickness, dashSize);
        }
        public void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = startIndex + 1; i < startIndex + length; i++)
                Line(points[i - 1], points[i], lineMode, thickness, dashSize);
        }
        public void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = startIndex + 1; i < startIndex + length; i++)
                Line(points[i - 1], points[i], lineMode, thickness, dashSize);
        }
        public void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 0; i < length; i++)
                Line(points[startIndex + i], points[startIndex + (i + 1) % length], lineMode, thickness, dashSize);
        }
        public void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 0; i < length; i++)
                Line(points[startIndex + i], points[startIndex + (i + 1) % length], lineMode, thickness, dashSize);
        }

        // IChiselHandleAllocation
        // when set, what makes the handles, to have the ones a scene view draws
        public IChiselHandleAllocation allocation;
        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, Color color, float startAngle = 0, float angles = 360) { return CreateCircleHandle(center, normal, diameter, startAngle, angles); }
        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, float startAngle = 0, float angles = 360)
        {
            if (allocation != null) return allocation.CreateCircleHandle(center, normal, diameter, startAngle, angles);
            return new Handle { Center = center, Normal = normal, Diameter = diameter, DiameterX = diameter, DiameterZ = diameter, StartAngle = startAngle, TotalAngles = angles };
        }
        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, Color color, float rotation = 0, float startAngle = 0, float angles = 360) { return CreateEllipsoidHandle(center, normal, diameterX, diameterZ, rotation, startAngle, angles); }
        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, float rotation = 0, float startAngle = 0, float angles = 360)
        {
            if (allocation != null) return allocation.CreateEllipsoidHandle(center, normal, diameterX, diameterZ, rotation, startAngle, angles);
            return new Handle { Center = center, Normal = normal, DiameterX = diameterX, DiameterZ = diameterZ, Rotation = rotation, StartAngle = startAngle, TotalAngles = angles };
        }
        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, Color color, bool highlightOnly = false) { return CreateLineHandle(from, to, highlightOnly); }
        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, bool highlightOnly = false) { return allocation != null ? allocation.CreateLineHandle(from, to, highlightOnly) : new Handle { From = from, To = to }; }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, Color color) { return CreateLineLoopHandle(vertices, 0, vertices.Length); }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices) { return CreateLineLoopHandle(vertices, 0, vertices.Length); }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count, Color color) { return CreateLineLoopHandle(vertices, offset, count); }
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count) { return allocation != null ? allocation.CreateLineLoopHandle(vertices, offset, count) : new Handle { Vertices = vertices, Offset = offset, Count = count }; }
        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, Color color, float dashSize = 0) { return CreateNormalHandle(origin, normal, dashSize); }
        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, float dashSize = 0) { return allocation != null ? allocation.CreateNormalHandle(origin, normal, dashSize) : new Handle { Origin = origin, Normal = normal, DashSize = dashSize }; }

        // IChiselHandles
        public bool    modified             { get; private set; }
        public bool    changeRefused        { get; private set; }
        public void    RefuseChange()       { changeRefused = true; }
        // every handle hovered or dragged
        public bool    focused;
        public bool    lastHandleHadFocus   => focused;
        public bool    lastHandleIsDragged  => holding;
        // when set, every handle is held, as during a drag that goes on over more than one edit
        public bool    holding;
        public Vector3 moveSnappingSteps    => Vector3.zero;
        public object  generatorState       { get; set; }
        public Ray     mouseRay             => default;
        // a handle is this big wherever it is
        public float   handleSize           = 1;
        public float GetHandleSize(Vector3 position) => handleSize;
        public bool    isEditingMeasurement => false;

        // a hovered handle has a point closest to the mouse
        public bool TryGetClosestPoint(IChiselHandle[] handles, out Vector3 closestPoint, bool interpolate = true) { closestPoint = default; return focused; }
        public bool TryGetClosestPoint(IChiselHandle handle, out Vector3 closestPoint, bool interpolate = true) { closestPoint = default; return focused; }
        // the handles drawn
        public readonly List<IChiselHandle> renderedHandles = new();
        public void DoRenderHandles(IChiselHandle[] handles) { renderedHandles.AddRange(handles); }

        public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null) { return DoDirectionHandle(ref position, direction); }
        public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null) { return DoDirectionHandle(ref position, direction); }
        public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle[] handles, float snappingStep = 0, string undoMessage = null)
        {
            if (circleToDrag.HasValue)
            {
                if (dragged || dragAxis == Vector3.zero || Vector3.Cross(direction, dragAxis).sqrMagnitude > 1e-6f || Mathf.Abs(Mathf.Abs(distance) - circleToDrag.Value.from) > 1e-4f)
                    return false;
                dragged  = true;
                modified = true;
                distance = Mathf.Sign(distance) * circleToDrag.Value.to;
                return true;
            }
            if (!TryDrag(direction, out var along))
                return false;
            distance += along;
            return true;
        }
        public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null) { return DoSlider1DHandle(ref distance, center, direction, (IChiselHandle[])null, snappingStep, undoMessage); }
        // the direction handles, where they are and the way they face
        public readonly List<(Vector3 position, Vector3 direction)> directionHandles = new();
        public bool DoDirectionHandle(ref Vector3 position, Vector3 direction, float snappingStep = 0, string undoMessage = null)
        {
            directionHandles.Add((position, direction));
            if (!TryDrag(direction, out _))
                return false;
            position += dragAxis * dragAmount;
            return true;
        }

        public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle handle, string undoMessage = null)
        {
            if (!circleToDrag.HasValue || Mathf.Abs(distance - circleToDrag.Value.from) > 1e-4f)
                return false;
            distance = circleToDrag.Value.to;
            modified = true;
            return true;
        }
        public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle[] handles, string undoMessage = null) { return false; }
        public bool IsSurfaceBackFaced(Vector3 point, Vector3 normal) { return false; }
        // the box the next box handle is dragged to, as the box handle gives it: a side dragged past the one across from it
        // leaves its size negative
        public Bounds? boundsDraggedTo;
        public bool DoBoundsHandle(ref Bounds bounds, Vector3? snappingSteps = null, string undoMessage = null)
        {
            if (!boundsDraggedTo.HasValue)
                return false;
            bounds = boundsDraggedTo.Value;
            boundsDraggedTo = null;
            modified = true;
            return true;
        }
        public bool DoShapeHandle(ref Curve2D shape, string undoMessage = null) { shapeHandleCount++; return false; }
        public bool DoShapeHandle(ref Curve2D shape, Matrix4x4 transformation, string undoMessage = null) { shapeHandleCount++; shapeHandleTransformation = transformation; return false; }
        // whether its shape may be changed
        public bool shapeLocked;
        public bool DoShapeChange(ref Curve2D shape, Curve2D changed, string undoMessage = null)
        {
            if (shapeLocked)
                return false;
            shape = changed;
            modified = true;
            return true;
        }
        public IChiselHandles shapeHandles => this;
        public bool DoRadiusHandle(ref float outerRadius, Vector3 direction, Vector3 position, bool renderDisc = true, string undoMessage = null) { return false; }
        public bool DoRadius2DHandle(ref Vector3 radius1, ref Vector3 radius2, Vector3 center, Vector3 up, float minRadius1 = 0, float minRadius2 = 0, float maxRadius1 = float.PositiveInfinity, float maxRadius2 = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null) { return false; }
        public bool DoRadius2DHandle(ref Vector3 radius, Vector3 center, Vector3 up, float minRadius = 0, float maxRadius = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null) { return false; }
        public bool DoAngleRingHandle(ref float angle, Vector3 center, Vector3 axis, Vector3 zeroDirection, float radius, string undoMessage = null, string name = null, Vector3? lineFrom = null, float sideRadius = 0)
        {
            var outline  = new RingOutline(new float2(radius, sideRadius > 0 ? sideRadius : radius), float2.zero);
            var position = outline.Position(angle, 0);
            if (!DoAngleRingHandle(ref position, center, axis, zeroDirection, outline, undoMessage, name, lineFrom))
                return false;
            angle = RingOutline.Angle(position);
            return true;
        }
        public bool DoAngleRingHandle(ref float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, RingOutline outline, string undoMessage = null, string name = null, Vector3? lineFrom = null, int ring = 0)
        {
            var point = outline.Point(position);
            rings[name ?? ""]     = (matrix.MultiplyPoint(center), ring);
            ringKnobs[name ?? ""] = matrix.MultiplyPoint(center + zeroDirection * point.x + Vector3.Cross(axis, zeroDirection) * point.y);
            if (ringToSlide.HasValue && ringToSlide.Value.name == name)
            {
                // along the straight side it is on
                var k = math.floor(position * 0.5f);
                position = 2 * k + ringToSlide.Value.along;
                modified = true;
                return true;
            }
            if (!ringToTurn.HasValue || ringToTurn.Value.name != name)
                return false;
            position = outline.Position(RingOutline.Angle(position) + ringToTurn.Value.by, RingOutline.Along(position));
            modified = true;
            return true;
        }
        public bool DoTurnHandle(ref Bounds bounds, string undoMessage = null) { return false; }
        // the label buttons drawn, and the text of the one clicked, if any
        public readonly List<(Vector3 position, Vector3 direction, string text)> labelButtons = new();
        public string labelButtonToClick;
        public bool DoLabelButton(Vector3 position, Vector3 direction, string text, string undoMessage = null)
        {
            labelButtons.Add((position, direction, text));
            if (text != labelButtonToClick)
                return false;
            modified = true;
            return true;
        }
        public bool DoBoxMeasurements(ref Bounds bounds, string undoMessage = null) { boxMeasurements++; return false; }
        // the measurements that can be typed in, where they are and which way their line is off it
        public readonly List<(string name, Vector3 from, Vector3 to, Vector3 offset)> measurements = new();
        // when set, what is typed in the measurement with this name
        public (string name, float value)? measurementToType;
        public bool DoDistanceMeasurement(ref float distance, Vector3 from, Vector3 to, string undoMessage = null, Vector3 offsetDirection = default, string name = null)
        {
            measurements.Add((name, from, to, offsetDirection));
            if (!measurementToType.HasValue || measurementToType.Value.name != name)
                return false;
            distance = measurementToType.Value.value;
            modified = true;
            return true;
        }
        // the lines of the edges dragged along an axis, in the order they were asked for, with what their undo is called
        public readonly List<(Axis axis, Vector3 from, Vector3 to, string undoMessage)> edgeLines = new();
        // as the scene view's: where the edge is along the axis, after the drag
        public bool DoEdgeHandle1D(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, string undoMessage = null, float thickness = 0)
        {
            var dragged3D = DoEdgeHandle1DOffset(out Vector3 offset3D, axis, from, to, Matrix4x4.identity.GetColumn((int)axis), snappingStep, handleSize, true, undoMessage, thickness);
            offset = offset3D[(int)axis] + ((from + to) * 0.5f)[(int)axis];
            return dragged3D;
        }
        public bool DoEdgeHandle1DOffset(out Vector3 offset, Axis axis, Vector3 from, Vector3 to, Vector3 direction, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null, float thickness = 0)
        {
            edgeLines.Add((axis, from, to, undoMessage));
            offset = default;
            if (!edgeToDrag.HasValue || dragged || Vector3.Distance((from + to) * 0.5f, edgeToDrag.Value) > 1e-3f)
                return false;
            dragged  = true;
            modified = true;
            offset   = direction * Vector3.Dot(direction, dragAxis * dragAmount);
            return true;
        }
        // as the scene view's: the drag along the axis of the edge's handle
        public bool DoEdgeHandle1DOffset(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null)
        {
            var dragged3D = DoEdgeHandle1DOffset(out Vector3 offset3D, axis, from, to, Matrix4x4.identity.GetColumn((int)axis), snappingStep, handleSize, renderLine, undoMessage);
            offset = offset3D[(int)axis];
            return dragged3D;
        }
        public bool DoMoveGizmo(Vector3 point) { return false; }
        public bool DoPathPointHandle(ref ChiselPathPoint pathPoint, string undoMessage = null)
        {
            if (pathPointsAsked++ != pathPointToMove)
                return false;
            pathPoint = pathPointMovedTo;
            modified  = true;
            return true;
        }
        // every point's handle, then the split or the removal asked for, once
        public bool DoPathHandle(ref ChiselPath path, Curve2D endShape = null, string undoMessage = null)
        {
            shapeHandlesBeforePathHandle = shapeHandleCount;
            var changed = false;
            for (int i = 0; i < path.segments.Length; i++)
            {
                var point = path.segments[i];
                if (!DoPathPointHandle(ref point))
                    continue;
                path = new ChiselPath(path);
                path.segments[i] = point;
                changed = true;
            }
            if (pathSegmentToSplit >= 0)
            {
                path = new ChiselPath(path);
                path.InsertPoint(pathSegmentToSplit, 0.5f);
                pathSegmentToSplit = -1;
                changed = true;
            }
            if (pathEndToExtend >= 0)
            {
                path = new ChiselPath(path);
                var atStart   = pathEndToExtend == 0;
                var direction = path.EndDirection(atStart);
                var added     = path.Extend(atStart);
                if (added >= 0)
                {
                    var from = path.segments[added].position;
                    path.segments[added].position = ChiselPath.ForwardOnly(from, direction, from + direction * pathExtendDistance);
                    path.RemoveIfOnNeighbor(added);
                    changed = true;
                }
                pathEndToExtend = -1;
            }
            if (pathPointToRemove >= 0)
            {
                path = new ChiselPath(path);
                changed |= path.RemovePoint(pathPointToRemove);
                pathPointToRemove = -1;
            }
            modified |= changed;
            return changed;
        }
        public bool DoPositionHandle(ref Vector3 position, Quaternion rotation, string undoMessage = null) { return false; }
        public bool DoScaleHandle(ref float scale, Vector3 position, Quaternion rotation, string undoMessage = null) { return false; }
    }
}
