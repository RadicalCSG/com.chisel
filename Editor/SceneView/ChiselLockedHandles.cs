using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// The handles a locked generator edits itself with, and a generator is placed with: what it draws and measures is shown, as by the handles it wraps,
    /// but nothing that could change it: no handle reacts, and measurements are labels that can't be typed in. Of its handles
    /// only the lines that are its outline are drawn: a box's edges, circles and the lines on a horizon. A shape's
    /// sides are drawn by its generator.
    /// A handle added to <see cref="IChiselHandles"/> has to be given a locked behavior here.
    /// </summary>
    sealed class ChiselLockedHandles : IChiselHandles
    {
        readonly IChiselHandles handles;

        public ChiselLockedHandles(IChiselHandles handles) { this.handles = handles; }

        // drawing, as the wrapped handles draw
        public Matrix4x4 matrix { get => handles.matrix; set => handles.matrix = value; }
        public Matrix4x4 inverseMatrix => handles.inverseMatrix;
        public Color color { get => handles.color; set => handles.color = value; }
        public bool disabled => true;
        public bool backfaced { get => handles.backfaced; set => handles.backfaced = value; }
        public bool IsIn2DMode => handles.IsIn2DMode;
        public Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced) => handles.GetStateColor(baseColor, false, isBackfaced);

        public void RenderBox(Bounds bounds) => handles.RenderBox(bounds);
        public void RenderBoxMeasurements(Bounds bounds) => handles.RenderBoxMeasurements(bounds);
        public void RenderCylinder(Bounds bounds, int segments) => handles.RenderCylinder(bounds, segments);
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to) => handles.RenderDistanceMeasurement(from, to);
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null, Vector3 offsetDirection = default) => handles.RenderDistanceMeasurement(from, to, forceValue, name, offsetDirection);
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName) => handles.RenderDistanceMeasurement(from, to, forceValue, name, secondValue, secondName);
        public void RenderLabel(Vector3 position, Vector3 toward, string text) => handles.RenderLabel(position, toward, text);
        public void RenderShape(Curve2D shape, float height) => handles.RenderShape(shape, height);

        public void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawLine(from, to, lineMode, thickness, dashSize);
        public void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawContinuousLines(points, lineMode, thickness, dashSize);
        public void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawContinuousLines(points, lineMode, thickness, dashSize);
        public void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize);
        public void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawContinuousLines(points, startIndex, length, lineMode, thickness, dashSize);
        public void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawLineLoop(points, lineMode, thickness, dashSize);
        public void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawLineLoop(points, lineMode, thickness, dashSize);
        public void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize);
        public void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1, float dashSize = 0) => handles.DrawLineLoop(points, startIndex, length, lineMode, thickness, dashSize);
        // cached by the wrapped handles, drawn as these draw
        public void DrawCachedOutline<T>(T definition, System.Action<IChiselHandleRenderer, T> draw) where T : class, IChiselNodeGenerator
        {
            if (handles is ChiselEditorHandles editorHandles)
                editorHandles.DrawCachedOutline(definition, draw, this);
            else
                draw(this, definition);
        }

        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, Color color, float startAngle = 0, float angles = 360) => handles.CreateCircleHandle(center, normal, diameter, color, startAngle, angles);
        public IChiselCircleHandle CreateCircleHandle(Vector3 center, Vector3 normal, float diameter, float startAngle = 0, float angles = 360) => handles.CreateCircleHandle(center, normal, diameter, startAngle, angles);
        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, Color color, float rotation = 0, float startAngle = 0, float angles = 360) => handles.CreateEllipsoidHandle(center, normal, diameterX, diameterZ, color, rotation, startAngle, angles);
        public IChiselEllipsoidHandle CreateEllipsoidHandle(Vector3 center, Vector3 normal, float diameterX, float diameterZ, float rotation = 0, float startAngle = 0, float angles = 360) => handles.CreateEllipsoidHandle(center, normal, diameterX, diameterZ, rotation, startAngle, angles);
        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, Color color, bool highlightOnly = false) => handles.CreateLineHandle(from, to, color, highlightOnly);
        public IChiselLineHandle CreateLineHandle(Vector3 from, Vector3 to, bool highlightOnly = false) => handles.CreateLineHandle(from, to, highlightOnly);
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, Color color) => handles.CreateLineLoopHandle(vertices, color);
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices) => handles.CreateLineLoopHandle(vertices);
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count, Color color) => handles.CreateLineLoopHandle(vertices, offset, count, color);
        public IChiselLineLoopHandle CreateLineLoopHandle(Vector3[] vertices, int offset, int count) => handles.CreateLineLoopHandle(vertices, offset, count);
        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, Color color, float dashSize = 0) => handles.CreateNormalHandle(origin, normal, color, dashSize);
        public IChiselNormalHandle CreateNormalHandle(Vector3 origin, Vector3 normal, float dashSize = 0) => handles.CreateNormalHandle(origin, normal, dashSize);

        public bool modified => false;
        public void RefuseChange() { }
        public bool lastHandleHadFocus => false;
        public bool lastHandleIsDragged => false;
        public Vector3 moveSnappingSteps => handles.moveSnappingSteps;
        public object generatorState { get => handles.generatorState; set => handles.generatorState = value; }
        public bool TryGetClosestPoint(IChiselHandle[] handleArray, out Vector3 closestPoint, bool interpolate = true) => handles.TryGetClosestPoint(handleArray, out closestPoint, interpolate);
        public bool TryGetClosestPoint(IChiselHandle handle, out Vector3 closestPoint, bool interpolate = true) => handles.TryGetClosestPoint(handle, out closestPoint, interpolate);
        public Ray mouseRay => handles.mouseRay;
        public float GetHandleSize(Vector3 position) => handles.GetHandleSize(position);
        public bool isEditingMeasurement => false;
        public bool IsSurfaceBackFaced(Vector3 point, Vector3 normal) => handles.IsSurfaceBackFaced(point, normal);

        // the line or circle a handle is dragged by; a point to drag isn't part of the outline
        void Draw(IChiselHandle handle)
        {
            if (handle is IChiselNormalHandle || handle is not ChiselEditorHandles.IChiselEditorHandle drawable)
                return;
            var prevColor = color;
            drawable.Draw(this, focus: false);
            color = prevColor;
        }

        void Draw(IChiselHandle[] handleArray)
        {
            if (handleArray == null)
                return;
            foreach (var handle in handleArray)
                Draw(handle);
        }

        // an edge with a thickness is drawn over the outline, to be dragged
        void DrawEdge(Vector3 from, Vector3 to, bool renderLine, float thickness)
        {
            if (!renderLine || thickness > 0)
                return;
            var prevColor = color;
            color = GetStateColor(prevColor, false, false);
            this.RenderLine(from, to);
            color = prevColor;
        }

        public void DoRenderHandles(IChiselHandle[] handleArray) { Draw(handleArray); }

        // measurements: shown, not typed in
        public bool DoBoxMeasurements(ref Bounds bounds, string undoMessage = null) { handles.RenderBoxMeasurements(bounds); return false; }
        public bool DoDistanceMeasurement(ref float distance, Vector3 from, Vector3 to, string undoMessage = null, Vector3 offsetDirection = default, string name = null)
        {
            handles.RenderDistanceMeasurement(from, to, distance, name, offsetDirection);
            return false;
        }

        // handles: what they are dragged by is drawn, when it is part of the outline
        public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle[] handleArray, float snappingStep = 0, string undoMessage = null) { Draw(handleArray); return false; }
        public bool DoSlider1DHandle(ref Vector3 position, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null) { Draw(handle); return false; }
        public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle[] handleArray, float snappingStep = 0, string undoMessage = null) { Draw(handleArray); return false; }
        public bool DoSlider1DHandle(ref float distance, Vector3 center, Vector3 direction, IChiselHandle handle, float snappingStep = 0, string undoMessage = null) { Draw(handle); return false; }
        public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle handle, string undoMessage = null) { Draw(handle); return false; }
        public bool DoDistanceHandle(ref float distance, Vector3 center, Vector3 normal, IChiselHandle[] handleArray, string undoMessage = null) { Draw(handleArray); return false; }
        public bool DoBoundsHandle(ref Bounds bounds, Vector3? snappingSteps = null, string undoMessage = null) { RenderBox(bounds); return false; }
        public bool DoShapeHandle(ref Curve2D shape, string undoMessage = null) => false;
        public bool DoShapeHandle(ref Curve2D shape, Matrix4x4 transformation, string undoMessage = null) => false;
        public bool DoShapeChange(ref Curve2D shape, Curve2D changed, string undoMessage = null) => false;
        public IChiselHandles shapeHandles => this;
        public bool DoPathHandle(ref ChiselPath path, Curve2D endShape = null, string undoMessage = null) => false;
        public bool DoRadiusHandle(ref float outerRadius, Vector3 direction, Vector3 position, bool renderDisc = true, string undoMessage = null) => false;
        public bool DoRadius2DHandle(ref Vector3 radius1, ref Vector3 radius2, Vector3 center, Vector3 up, float minRadius1 = 0, float minRadius2 = 0, float maxRadius1 = float.PositiveInfinity, float maxRadius2 = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null) => false;
        public bool DoRadius2DHandle(ref Vector3 radius, Vector3 center, Vector3 up, float minRadius = 0, float maxRadius = float.PositiveInfinity, bool renderDisc = true, string undoMessage = null) => false;
        public bool DoDirectionHandle(ref Vector3 position, Vector3 direction, float snappingStep = 0, string undoMessage = null) => false;
        public bool DoAngleRingHandle(ref float angle, Vector3 center, Vector3 axis, Vector3 zeroDirection, float radius, string undoMessage = null, string name = null, Vector3? lineFrom = null, float sideRadius = 0) => false;
        public bool DoAngleRingHandle(ref float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, RingOutline outline, string undoMessage = null, string name = null, Vector3? lineFrom = null, int ring = 0) => false;
        public bool DoTurnHandle(ref Bounds bounds, string undoMessage = null) => false;
        public bool DoLabelButton(Vector3 position, Vector3 direction, string text, string undoMessage = null) => false;
        public bool DoEdgeHandle1D(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, string undoMessage = null, float thickness = 0) { DrawEdge(from, to, true, thickness); offset = 0; return false; }
        public bool DoEdgeHandle1DOffset(out Vector3 offset, Axis axis, Vector3 from, Vector3 to, Vector3 direction, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null, float thickness = 0) { DrawEdge(from, to, renderLine, thickness); offset = Vector3.zero; return false; }
        public bool DoEdgeHandle1DOffset(out float offset, Axis axis, Vector3 from, Vector3 to, float snappingStep = 0, float handleSize = 0, bool renderLine = true, string undoMessage = null) { DrawEdge(from, to, renderLine, 0); offset = 0; return false; }
        public bool DoMoveGizmo(Vector3 point) => false;
        public bool DoPathPointHandle(ref ChiselPathPoint pathPoint, string undoMessage = null) => false;
        public bool DoPositionHandle(ref Vector3 position, Quaternion rotation, string undoMessage = null) => false;
        public bool DoScaleHandle(ref float scale, Vector3 position, Quaternion rotation, string undoMessage = null) => false;
    }
}
