using System.Runtime.InteropServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // One corner of a line's quad, as the editor's line shaders read it. The fields are in the order Unity wants the
    // attributes of one vertex stream in: position, color, then the texture coordinates
    [StructLayout(LayoutKind.Sequential)]
    internal struct LineVertex
    {
        public float3  position;    // the end of the line the corner is at
        public Color32 color;
        public float3  other;       // the other end
        public float4  side;        // the thickness in pixels, negative on one side of the line, the dash size and dash offset
    }

    // The lines of an outline to write into one of two lists of corners (LineQuads.AddOutlines)
    internal struct OutlineLines
    {
        public BlobAssetReference<NativeWireframeBlob> outline;    // its visible outer lines
        public int     matrixIndex;
        public float   thickness;   // in pixels
        public float   dashSize;
        public Color32 color;
        public bool    second;      // into the second list rather than the first
    }

    // Indexed lines turned into the four corners of a quad each. Burst compiled with strict float math, so the corners are
    // what UnityEngine's Matrix4x4.MultiplyPoint makes of them, to the bit
    [BurstCompile(FloatMode = FloatMode.Strict)]
    internal static class LineQuads
    {
        // Adds the lines of indices (pairs of indices into vertices), transformed by matrix. A line with an end that isn't
        // finite is left out
        public static unsafe void Add(NativeList<LineVertex> output, Matrix4x4 matrix, float3[] vertices, int[] indices,
                                      float thickness, float dashSize, Color32 color)
        {
            var lineCount = indices.Length / 2;
            if (lineCount == 0)
                return;
            var start = output.Length;
            output.ResizeUninitialized(start + lineCount * 4);
            float4x4 m = matrix;
            int written;
            fixed (float3* vertexPtr = vertices)
            fixed (int* indexPtr = indices)
                written = Write(&m, vertexPtr, vertices.Length, indexPtr, lineCount, output.GetUnsafePtr() + start, thickness, dashSize, &color);
            output.ResizeUninitialized(start + math.max(0, written));
            if (written < 0)
                throw new System.ArgumentOutOfRangeException(nameof(indices), "an index outside the vertices");
        }

        // Adds the lines of each item's outline, transformed by its matrix, to its list, in the order of the items. An outline
        // with an index outside its vertices is left out
        public static void AddOutlines(NativeArray<OutlineLines> items, NativeArray<float4x4> matrices, NativeList<LineVertex> first, NativeList<LineVertex> second)
        {
            new AddOutlinesJob { items = items, matrices = matrices, first = first, second = second }.Run();
        }

        // Adds the lines of a ChiselCachedOutline's batches, transformed by matrix, as the line renderer adds them one by one:
        // a line with an end that isn't finite is left out, a loop's dashes go on from line to line, and a line drawn where
        // a side faces the camera only when it does. camera: the camera's position in the space of the lines, or for an
        // orthographic one the way back along its view; with no camera, every line is drawn
        public static unsafe void AddCached(NativeList<LineVertex> output, Matrix4x4 matrix, ChiselCachedOutline.Lines lines,
                                            float pixelsPerPoint, bool hasCamera, bool orthographic, float3 camera)
        {
            if (lines.lineCount == 0)
                return;
            var start = output.Length;
            output.ResizeUninitialized(start + lines.lineCount * 4);
            float4x4 m = matrix;
            int written;
            fixed (float3* pointPtr = lines.points)
            fixed (float3* normalPtr = lines.normals)
            fixed (LineBatch* batchPtr = lines.batches)
                written = WriteCached(&m, batchPtr, lines.batchCount, pointPtr, normalPtr, pixelsPerPoint,
                                      hasCamera, orthographic, &camera, output.GetUnsafePtr() + start);
            output.ResizeUninitialized(start + written);
        }

        // Writes the corners of the batches' lines and returns how many
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal static unsafe int WriteCached(float4x4* matrix, LineBatch* batches, int batchCount, float3* points, float3* normals,
                                               float pixelsPerPoint, bool hasCamera, bool orthographic, float3* camera, LineVertex* output)
        {
            int n = 0;
            for (int i = 0; i < batchCount; i++)
            {
                var batch         = batches[i];
                var thickness     = batch.thickness * pixelsPerPoint;
                var left          = -thickness;
                var right         =  thickness;
                var isLoop        = (batch.flags & LineBatch.kLoop)        != 0;
                var isFrontFacing = (batch.flags & LineBatch.kFrontFacing) != 0 && hasCamera;
                var dashFrom      = 0.0f;
                for (int l = batch.start; l < batch.start + batch.count; l++)
                {
                    var from = points[l * 2 + 0];
                    if (isFrontFacing)
                    {
                        var view = orthographic ? *camera : *camera - from;
                        if (math.dot(view, normals[l]) <= 0)
                            continue;
                    }
                    var a = MultiplyPoint(matrix, from);
                    var b = MultiplyPoint(matrix, points[l * 2 + 1]);
                    if (!math.all(math.isfinite(a)) || !math.all(math.isfinite(b)))
                        continue;
                    var dashTo  = isLoop ? dashFrom + Length(b - a) : 0;
                    var offsetA = isLoop ? dashFrom : 0;
                    output[n++] = new LineVertex { position = b, color = batch.color, other = a, side = new float4(left,  batch.dashSize, dashTo, 0) };
                    output[n++] = new LineVertex { position = b, color = batch.color, other = a, side = new float4(right, batch.dashSize, dashTo, 0) };
                    output[n++] = new LineVertex { position = a, color = batch.color, other = b, side = new float4(left,  batch.dashSize, offsetA, 0) };
                    output[n++] = new LineVertex { position = a, color = batch.color, other = b, side = new float4(right, batch.dashSize, offsetA, 0) };
                    dashFrom = dashTo;
                }
            }
            return n;
        }

        // Vector3.magnitude, as the runtime Unity uses runs it
        static float Length(float3 v)
        {
#if ENABLE_MONO
            return (float)math.sqrt((double)v.x * v.x + (double)v.y * v.y + (double)v.z * v.z);
#else
            return math.sqrt(v.x * v.x + v.y * v.y + v.z * v.z);
#endif
        }

        // The bounds of the positions of count corners from start on
        public static unsafe Bounds BoundsOf(NativeArray<LineVertex> vertices, int start, int count)
        {
            if (start < 0 || count < 0 || start + count > vertices.Length)
                throw new System.ArgumentOutOfRangeException(nameof(count));
            float3 min, max;
            BoundsOf((LineVertex*)vertices.GetUnsafeReadOnlyPtr() + start, count, &min, &max);
            var bounds = new Bounds();
            bounds.SetMinMax(min, max);
            return bounds;
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        struct AddOutlinesJob : IJob
        {
            [ReadOnly] public NativeArray<OutlineLines> items;
            [ReadOnly] public NativeArray<float4x4>     matrices;
            public NativeList<LineVertex> first;
            public NativeList<LineVertex> second;

            public unsafe void Execute()
            {
                var matrixPtr = (float4x4*)matrices.GetUnsafeReadOnlyPtr();
                for (int i = 0; i < items.Length; i++)
                {
                    var item = items[i];
                    ref var outline = ref item.outline.Value;
                    var lineCount = outline.visibleOuterLines.Length / 2;
                    if (lineCount == 0)
                        continue;
                    var output = item.second ? second : first;
                    var start  = output.Length;
                    output.ResizeUninitialized(start + lineCount * 4);
                    var written = Write(matrixPtr + item.matrixIndex,
                                        (float3*)outline.vertices.GetUnsafePtr(), outline.vertices.Length,
                                        (int*)outline.visibleOuterLines.GetUnsafePtr(), lineCount,
                                        output.GetUnsafePtr() + start, item.thickness, item.dashSize, &item.color);
                    output.ResizeUninitialized(start + math.max(0, written));
                }
            }
        }

        // Writes the corners and returns how many, or -1 when an index is outside the vertices
        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal static unsafe int Write(float4x4* matrix, float3* vertices, int vertexCount, int* indices, int lineCount,
                                         LineVertex* output, float thickness, float dashSize, Color32* color)
        {
            for (int i = 0; i < lineCount * 2; i++)
            {
                if ((uint)indices[i] >= (uint)vertexCount)
                    return -1;
            }
            var left  = new float4(-thickness, dashSize, 0, 0);
            var right = new float4( thickness, dashSize, 0, 0);
            var c = *color;
            int n = 0;
            for (int l = 0; l < lineCount; l++)
            {
                var a = MultiplyPoint(matrix, vertices[indices[l * 2 + 0]]);
                var b = MultiplyPoint(matrix, vertices[indices[l * 2 + 1]]);
                if (!math.all(math.isfinite(a)) || !math.all(math.isfinite(b)))
                    continue;
                output[n++] = new LineVertex { position = b, color = c, other = a, side = left  };
                output[n++] = new LineVertex { position = b, color = c, other = a, side = right };
                output[n++] = new LineVertex { position = a, color = c, other = b, side = left  };
                output[n++] = new LineVertex { position = a, color = c, other = b, side = right };
            }
            return n;
        }

        [BurstCompile(FloatMode = FloatMode.Strict)]
        internal static unsafe void BoundsOf(LineVertex* vertices, int count, float3* min, float3* max)
        {
            if (count == 0)
            {
                *min = *max = float3.zero;
                return;
            }
            var lo = vertices[0].position;
            var hi = lo;
            for (int i = 1; i < count; i++)
            {
                lo = math.min(lo, vertices[i].position);
                hi = math.max(hi, vertices[i].position);
            }
            *min = lo;
            *max = hi;
        }

        // Matrix4x4.MultiplyPoint, term for term in its order, as the runtime Unity uses runs it. Mono evaluates each
        // expression in double precision and rounds it to float where it's stored; CoreCLR and IL2CPP stay in float
        static unsafe float3 MultiplyPoint(float4x4* matrix, float3 p)
        {
            var m = *matrix;
#if ENABLE_MONO
            double x = p.x, y = p.y, z = p.z;
            float3 result;
            result.x = (float)((double)m.c0.x * x + (double)m.c1.x * y + (double)m.c2.x * z + m.c3.x);
            result.y = (float)((double)m.c0.y * x + (double)m.c1.y * y + (double)m.c2.y * z + m.c3.y);
            result.z = (float)((double)m.c0.z * x + (double)m.c1.z * y + (double)m.c2.z * z + m.c3.z);
            var w    = (float)((double)m.c0.w * x + (double)m.c1.w * y + (double)m.c2.w * z + m.c3.w);
            w = (float)(1.0 / w);
            result.x = (float)((double)result.x * w);
            result.y = (float)((double)result.y * w);
            result.z = (float)((double)result.z * w);
            return result;
#else
            var result = m.c0 * p.x + m.c1 * p.y + m.c2 * p.z + m.c3;
            return result.xyz * (1.0f / result.w);
#endif
        }
    }
}
