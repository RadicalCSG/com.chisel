using System.Collections.Generic;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    /// <summary>
    /// The lines a generator's outline is made of (<see cref="IChiselNodeGenerator.DrawOutline"/>), collected instead of
    /// drawn: two points each, in the generator's own space. The same seen from everywhere: the dashed lines inside flat
    /// parts and behind what is in front are left out, as are lines that have no place.
    /// </summary>
    public sealed class ChiselOutlineLines : IChiselHandleRenderer
    {
        public readonly List<Vector3> points = new();

        Matrix4x4 toGenerator = Matrix4x4.identity;

        public void Add(IChiselNodeGenerator definition)
        {
            matrix = Matrix4x4.identity;
            color  = Color.white;
            definition.DrawOutline(this);
        }

        void Add(Vector3 from, Vector3 to, LineMode lineMode, float dashSize)
        {
            if (lineMode != LineMode.ZTest || dashSize != 0)
                return;
            from = toGenerator.MultiplyPoint3x4(from);
            to   = toGenerator.MultiplyPoint3x4(to);
            if (from == to || !math.all(math.isfinite((float3)from)) || !math.all(math.isfinite((float3)to)))
                return;
            points.Add(from);
            points.Add(to);
        }

        public Matrix4x4 matrix        { get => toGenerator; set => toGenerator = value; }
        public Matrix4x4 inverseMatrix => toGenerator.inverse;
        public Color     color         { get; set; } = Color.white;
        public bool      disabled      => false;
        public bool      backfaced     { get; set; }
        public bool      IsIn2DMode    => false;

        public Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced) { return baseColor; }

        public void RenderBox(Bounds bounds)
        {
            Vector3 min = bounds.min, max = bounds.max;
            for (int axis = 0; axis < 3; axis++)
            {
                int across = (axis + 1) % 3, up = (axis + 2) % 3;
                for (int corner = 0; corner < 4; corner++)
                {
                    var from = min;
                    if ((corner & 1) != 0) from[across] = max[across];
                    if ((corner & 2) != 0) from[up]     = max[up];
                    var to = from;
                    to[axis] = max[axis];
                    this.RenderLine(from, to);
                }
            }
        }

        // not part of an outline
        public void RenderBoxMeasurements(Bounds bounds) { }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to) { }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null, Vector3 offsetDirection = default) { }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName) { }
        public void RenderLabel(Vector3 position, Vector3 toward, string text) { }
        // what is drawn while a generator is placed
        public void RenderCylinder(Bounds bounds, int segments) { }
        public void RenderShape(Curve2D shape, float height) { }

        public void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { Add(from, to, lineMode, dashSize); }
        // inside a flat part: seen from where the side faces, not an edge
        public void DrawFrontFacingLine(Vector3 from, Vector3 to, Vector3 outward, LineMode lineMode, float thickness, float dashSize) { }

        public void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 1; i < length; i++)
                Add(points[startIndex + i - 1], points[startIndex + i], lineMode, dashSize);
        }
        public void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 1; i < length; i++)
                Add(points[startIndex + i - 1], points[startIndex + i], lineMode, dashSize);
        }

        public void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 0; i < length; i++)
                Add(points[startIndex + i], points[startIndex + (i + 1) % length], lineMode, dashSize);
        }
        public void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = 0; i < length; i++)
                Add(points[startIndex + i], points[startIndex + (i + 1) % length], lineMode, dashSize);
        }
    }
}
