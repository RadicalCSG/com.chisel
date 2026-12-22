using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // A batch of lines drawn the same way, one after another, in a ChiselCachedOutline
    internal struct LineBatch
    {
        public const byte kLoop        = 1;  // a line loop: the dashes of each line go on from those of the one before
        public const byte kFrontFacing = 2;  // each line only where its side faces the camera (DrawFrontFacingLine)

        public int     start;           // its first line
        public int     count;
        public Color32 color;
        public float   thickness;       // in points
        public float   dashSize;
        public byte    flags;
    }

    /// <summary>
    /// The lines of an outline as a draw call drew them (<see cref="IChiselHandleRenderer.DrawCachedOutline"/>), cached to draw
    /// them again as they were, all at once: in the space the renderer was in when it was drawn, in the order drawn, those
    /// with depth test apart from those without. A line drawn only where a side faces the camera keeps that side, so it is
    /// left out or not when it is drawn again. What can't be cached as lines, such as a measurement, makes the outline one
    /// that can't be cached: it is drawn as it is every time.
    /// </summary>
    internal sealed class ChiselCachedOutline : IChiselHandleRenderer
    {
        // The lines of one LineMode: two points each, and for a line drawn only where a side faces the camera, that side
        internal sealed class Lines
        {
            public float3[]      points   = Array.Empty<float3>();
            public float3[]      normals  = Array.Empty<float3>();
            public LineBatch[]   batches  = Array.Empty<LineBatch>();
            public int           lineCount;
            public int           batchCount;
            bool                 inLoop;
            bool                 batchEnded;  // the next line starts a batch of its own

            public void Clear()
            {
                lineCount  = 0;
                batchCount = 0;
                inLoop     = false;
                batchEnded = false;
            }

            // a loop's lines are a batch of their own: its dashes go on along that loop only
            public void BeginLoop() { inLoop = true;  batchEnded = true; }
            public void EndLoop()   { inLoop = false; batchEnded = true; }

            public void Add(float3 from, float3 to, Color32 color, float thickness, float dashSize, bool frontFacing, float3 normal)
            {
                var flags = (byte)((inLoop ? LineBatch.kLoop : 0) | (frontFacing ? LineBatch.kFrontFacing : 0));
                if (batchEnded || batchCount == 0 || !SameAs(batches[batchCount - 1], color, thickness, dashSize, flags))
                {
                    if (batchCount == batches.Length)
                        Array.Resize(ref batches, math.max(8, batchCount * 2));
                    batches[batchCount++] = new LineBatch { start = lineCount, count = 0, color = color, thickness = thickness, dashSize = dashSize, flags = flags };
                    batchEnded = false;
                }
                if (lineCount * 2 == points.Length)
                    Array.Resize(ref points, math.max(64, points.Length * 2));
                points[lineCount * 2 + 0] = from;
                points[lineCount * 2 + 1] = to;
                if (frontFacing)
                {
                    if (normals.Length < points.Length / 2)
                        Array.Resize(ref normals, points.Length / 2);
                    normals[lineCount] = normal;
                }
                lineCount++;
                batches[batchCount - 1].count++;
            }

            static bool SameAs(in LineBatch batch, Color32 color, float thickness, float dashSize, byte flags)
            {
                return batch.flags == flags && batch.thickness == thickness && batch.dashSize == dashSize &&
                       batch.color.r == color.r && batch.color.g == color.g && batch.color.b == color.b && batch.color.a == color.a;
            }
        }

        internal readonly Lines zTest   = new();
        internal readonly Lines noZTest = new();

        // what it was drawn for: the definition's input hash, and what of the renderer the lines depend on
        Hash128 inputHash;
        Color   baseColor;
        Color   stateColor;
        bool    wasDisabled;
        bool    was2D;
        bool    hasRecorded;

        /// <summary>The draw call it was recorded from, which it is the cache of</summary>
        internal readonly object draw;

        /// <summary>Whether what was drawn can't be cached as lines: then it's drawn as it is every time</summary>
        internal bool IsUncacheable { get; private set; }

        IChiselHandleRenderer source;
        Matrix4x4             toOutline = Matrix4x4.identity;
        Matrix4x4             normalToOutline = Matrix4x4.identity;    // the inverse transpose of toOutline
        bool                  inOutlineSpace = true;                    // toOutline is the identity

        internal ChiselCachedOutline(object draw) { this.draw = draw; }

        internal int LineCount => zTest.lineCount + noZTest.lineCount;

        /// <summary>Whether it holds what drawing for definition with source as it is now would draw</summary>
        internal bool IsUpToDate(Hash128 hash, IChiselHandleRenderer renderer)
        {
            if (!hasRecorded || hash != inputHash)
                return false;
            var color = renderer.color;
            return color == baseColor && renderer.disabled == wasDisabled && renderer.IsIn2DMode == was2D &&
                   renderer.GetStateColor(color, false, false) == stateColor;
        }

        /// <summary>Caches what draw draws for definition, in the renderer's color and state, instead of what it cached before</summary>
        internal void Record<T>(T definition, Action<IChiselHandleRenderer, T> draw, Hash128 hash, IChiselHandleRenderer renderer)
        {
            zTest.Clear();
            noZTest.Clear();
            IsUncacheable = false;
            source        = renderer;
            inputHash     = hash;
            baseColor     = renderer.color;
            stateColor    = renderer.GetStateColor(baseColor, false, false);
            wasDisabled   = renderer.disabled;
            was2D         = renderer.IsIn2DMode;
            matrix        = Matrix4x4.identity;
            color         = baseColor;
            backfaced     = false;
            hasRecorded   = false;
            try
            {
                draw(this, definition);
                hasRecorded = true;
            }
            finally
            {
                source = null;
            }
        }

        Lines LinesOf(LineMode lineMode) { return lineMode == LineMode.ZTest ? zTest : noZTest; }

        void Add(Vector3 from, Vector3 to, LineMode lineMode, float thickness, float dashSize, bool frontFacing = false, Vector3 outward = default)
        {
            if (IsUncacheable)
                return;
            if (!inOutlineSpace)
            {
                from = toOutline.MultiplyPoint(from);
                to   = toOutline.MultiplyPoint(to);
                // a side's way, as a normal: the same side faces the camera in the outline's space as in the space it was
                // drawn in
                if (frontFacing)
                    outward = normalToOutline.MultiplyVector(outward);
            }
            LinesOf(lineMode).Add(from, to, (Color32)color, thickness, dashSize, frontFacing, outward);
        }

        void MarkUncacheable() { IsUncacheable = true; }

        public Matrix4x4 matrix
        {
            get => toOutline;
            set
            {
                toOutline       = value;
                inOutlineSpace  = value == Matrix4x4.identity;
                normalToOutline = inOutlineSpace ? Matrix4x4.identity : value.inverse.transpose;
            }
        }
        public Matrix4x4 inverseMatrix => toOutline.inverse;
        public Color     color         { get; set; } = Color.white;
        public bool      disabled      => wasDisabled;
        public bool      backfaced     { get; set; }
        public bool      IsIn2DMode    => was2D;

        public Color GetStateColor(Color baseColor, bool hasFocus, bool isBackfaced)
        {
            // only its own state is cached with the lines (IsUpToDate); one with focus or turned away is drawn as it is
            if (hasFocus || isBackfaced || source == null)
            {
                MarkUncacheable();
                return baseColor;
            }
            return source.GetStateColor(baseColor, false, false);
        }

        // not lines it can cache
        public void RenderBox(Bounds bounds) { MarkUncacheable(); }
        public void RenderBoxMeasurements(Bounds bounds) { MarkUncacheable(); }
        public void RenderCylinder(Bounds bounds, int segments) { MarkUncacheable(); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to) { MarkUncacheable(); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name = null, Vector3 offsetDirection = default) { MarkUncacheable(); }
        public void RenderDistanceMeasurement(Vector3 from, Vector3 to, float forceValue, string name, float secondValue, string secondName) { MarkUncacheable(); }
        public void RenderLabel(Vector3 position, Vector3 toward, string text) { MarkUncacheable(); }
        public void RenderShape(Curve2D shape, float height) { MarkUncacheable(); }
        public void DrawCachedOutline<T>(T definition, Action<IChiselHandleRenderer, T> draw) where T : class, IChiselNodeGenerator { draw(this, definition); }

        public void DrawLine(Vector3 from, Vector3 to, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { Add(from, to, lineMode, thickness, dashSize); }

        public void DrawFrontFacingLine(Vector3 from, Vector3 to, Vector3 outward, LineMode lineMode, float thickness, float dashSize) { Add(from, to, lineMode, thickness, dashSize, frontFacing: true, outward); }

        public void DrawContinuousLines(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawContinuousLines(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawContinuousLines(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = startIndex; i < startIndex + length - 1; i++)
                Add(points[i], points[i + 1], lineMode, thickness, dashSize);
        }
        public void DrawContinuousLines(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            for (int i = startIndex; i < startIndex + length - 1; i++)
                Add(points[i], points[i + 1], lineMode, thickness, dashSize);
        }

        public void DrawLineLoop(Vector3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        public void DrawLineLoop(float3[] points, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f) { DrawLineLoop(points, 0, points.Length, lineMode, thickness, dashSize); }
        // from the last point to the first, then on round: the order the line renderer draws a loop in
        public void DrawLineLoop(Vector3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            var lines = LinesOf(lineMode);
            lines.BeginLoop();
            var last = startIndex + length;
            for (int j = last - 1, i = startIndex; i < last; j = i, i++)
                Add(points[j], points[i], lineMode, thickness, dashSize);
            lines.EndLoop();
        }
        public void DrawLineLoop(float3[] points, int startIndex, int length, LineMode lineMode = LineMode.NoZTest, float thickness = 1.0f, float dashSize = 0.0f)
        {
            var lines = LinesOf(lineMode);
            lines.BeginLoop();
            var last = startIndex + length;
            for (int j = last - 1, i = startIndex; i < last; j = i, i++)
                Add(points[j], points[i], lineMode, thickness, dashSize);
            lines.EndLoop();
        }
    }
}
