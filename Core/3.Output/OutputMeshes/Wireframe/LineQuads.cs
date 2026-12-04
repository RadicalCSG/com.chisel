using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // Indexed lines turned into the four corners of a quad each, as the editor's line meshes hold them: per corner the end
    // it's at, the other end, which side it's on (with the dash size) and the color. Burst compiled with strict float math,
    // so the corners are what UnityEngine's Matrix4x4.MultiplyPoint makes of them, to the bit
    [BurstCompile(FloatMode = FloatMode.Strict)]
    public static class LineQuads
    {
        // Writes the lines of indices (pairs of indices into vertices), transformed by matrix, from corner n on, and returns
        // the corner after the last one written. A line with an end that isn't finite is left out. The arrays need room for
        // four corners a line from n on
        public static unsafe int Add(Matrix4x4 matrix, float3[] vertices, int[] indices,
                                     Vector3[] ends, Vector3[] others, Vector4[] sides, Color32[] colors,
                                     int n, Vector4 left, Vector4 right, Color32 color)
        {
            if (indices.Length < 2)
                return n;
            var required = n + (indices.Length / 2) * 4;
            if (n < 0 || required > ends.Length || required > others.Length || required > sides.Length || required > colors.Length)
                throw new System.ArgumentOutOfRangeException(nameof(n), "not enough room for the lines");

            float4x4 m = matrix;
            int written;
            fixed (float3* vertexPtr = vertices)
            fixed (int* indexPtr = indices)
            fixed (Vector3* endPtr = ends)
            fixed (Vector3* otherPtr = others)
            fixed (Vector4* sidePtr = sides)
            fixed (Color32* colorPtr = colors)
                written = Add(&m, vertexPtr, vertices.Length, indexPtr, indices.Length / 2, endPtr, otherPtr, sidePtr, colorPtr, n, &left, &right, &color);
            if (written < 0)
                throw new System.ArgumentOutOfRangeException(nameof(indices), "an index outside the vertices");
            return written;
        }

        // -1 when an index is outside the vertices, before anything is written
        [BurstCompile(FloatMode = FloatMode.Strict)]
        static unsafe int Add(float4x4* matrix, float3* vertices, int vertexCount, int* indices, int lineCount,
                              Vector3* ends, Vector3* others, Vector4* sides, Color32* colors,
                              int n, Vector4* left, Vector4* right, Color32* color)
        {
            for (int i = 0; i < lineCount * 2; i++)
            {
                if ((uint)indices[i] >= (uint)vertexCount)
                    return -1;
            }
            for (int l = 0; l < lineCount; l++)
            {
                var a = MultiplyPoint(matrix, vertices[indices[l * 2 + 0]]);
                var b = MultiplyPoint(matrix, vertices[indices[l * 2 + 1]]);
                if (!math.all(math.isfinite(a)) || !math.all(math.isfinite(b)))
                    continue;
                ends[n] = b; others[n] = a; sides[n] = *left;  colors[n] = *color; n++;
                ends[n] = b; others[n] = a; sides[n] = *right; colors[n] = *color; n++;
                ends[n] = a; others[n] = b; sides[n] = *left;  colors[n] = *color; n++;
                ends[n] = a; others[n] = b; sides[n] = *right; colors[n] = *color; n++;
            }
            return n;
        }

        // Matrix4x4.MultiplyPoint, term for term in its order, as the editor's Mono runs it: each expression in double
        // precision, rounded to float where it's stored
        static unsafe float3 MultiplyPoint(float4x4* matrix, float3 p)
        {
            var m = *matrix;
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
        }
    }
}
