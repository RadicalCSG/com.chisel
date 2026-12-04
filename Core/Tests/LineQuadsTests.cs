using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public class LineQuadsTests
    {
        // The lines written one by one with UnityEngine's own math, as the editor's line meshes always were
        static int Reference(Matrix4x4 matrix, float3[] vertices, int[] indices, Vector3[] ends, Vector3[] others, Vector4[] sides, Color32[] colors,
                             int n, Vector4 left, Vector4 right, Color32 color)
        {
            for (int i = 0; i < indices.Length; i += 2)
            {
                var A = matrix.MultiplyPoint(vertices[indices[i + 0]]);
                var B = matrix.MultiplyPoint(vertices[indices[i + 1]]);
                if (float.IsInfinity(A.x) || float.IsInfinity(A.y) || float.IsInfinity(A.z) ||
                    float.IsInfinity(B.x) || float.IsInfinity(B.y) || float.IsInfinity(B.z) ||
                    float.IsNaN(A.x) || float.IsNaN(A.y) || float.IsNaN(A.z) ||
                    float.IsNaN(B.x) || float.IsNaN(B.y) || float.IsNaN(B.z))
                    continue;
                ends[n] = B; others[n] = A; sides[n] = left;  colors[n] = color; n++;
                ends[n] = B; others[n] = A; sides[n] = right; colors[n] = color; n++;
                ends[n] = A; others[n] = B; sides[n] = left;  colors[n] = color; n++;
                ends[n] = A; others[n] = B; sides[n] = right; colors[n] = color; n++;
            }
            return n;
        }

        static bool SameBits(Vector3 a, Vector3 b) { return math.all(math.asint((float3)a) == math.asint((float3)b)); }
        static bool SameBits(Vector4 a, Vector4 b) { return math.all(math.asint((float4)a) == math.asint((float4)b)); }
        static bool Same(Color32 a, Color32 b) { return a.r == b.r && a.g == b.g && a.b == b.b && a.a == b.a; }

        // Every corner is what UnityEngine's Matrix4x4.MultiplyPoint makes of it, to the bit, after what was there already,
        // and a line with an end that isn't finite is left out
        [Test]
        public void LineQuads_AreTheLinesAsUnityTransformsThem()
        {
            var random = new Unity.Mathematics.Random(273);
            var vertices = new float3[64];
            for (int v = 0; v < vertices.Length; v++)
                vertices[v] = random.NextFloat3(-1000, 1000) * random.NextFloat(0.001f, 1);
            vertices[5]  = new float3(float.NaN, 0, 0);
            vertices[17] = new float3(0, float.PositiveInfinity, 1);
            var indices = new int[400];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = random.NextInt(vertices.Length);
            indices[11] = 5;
            indices[40] = 17;

            var perspective = Matrix4x4.Perspective(60, 1.5f, 0.1f, 100) * Matrix4x4.TRS(new Vector3(1, 2, -30), Quaternion.Euler(10, 20, 30), Vector3.one);
            var matrices = new[]
            {
                Matrix4x4.TRS(new Vector3(3.7f, -12.25f, 1000.5f), Quaternion.Euler(13, -71, 222), new Vector3(1.37f, 0.25f, 3.1f)),
                Matrix4x4.identity,
                perspective,
            };
            var left  = new Vector4(-1.5f, 0.25f, 0);
            var right = new Vector4( 1.5f, 0.25f, 0);
            var color = new Color32(10, 200, 30, 128);
            const int kStart = 8;
            foreach (var matrix in matrices)
            {
                var size = kStart + indices.Length * 2;
                Vector3[] e1 = new Vector3[size], o1 = new Vector3[size], e2 = new Vector3[size], o2 = new Vector3[size];
                Vector4[] s1 = new Vector4[size], s2 = new Vector4[size];
                Color32[] c1 = new Color32[size], c2 = new Color32[size];
                for (int k = 0; k < kStart; k++)
                {
                    e1[k] = e2[k] = new Vector3(k, k, k);
                    c1[k] = c2[k] = new Color32(1, 2, 3, 4);
                }

                var expected = Reference(matrix, vertices, indices, e1, o1, s1, c1, kStart, left, right, color);
                var written  = LineQuads.Add(matrix, vertices, indices, e2, o2, s2, c2, kStart, left, right, color);
                Assert.That(written, Is.EqualTo(expected));
                Assert.That(written, Is.LessThan(kStart + indices.Length * 2), "the lines with a NaN or infinite end are left out");
                for (int k = 0; k < size; k++)
                {
                    Assert.That(SameBits(e2[k], e1[k]) && SameBits(o2[k], o1[k]) && SameBits(s2[k], s1[k]) && Same(c2[k], c1[k]), Is.True,
                                $"corner {k} of {matrix}: {e2[k]} {o2[k]} {s2[k]} {c2[k]}, expected {e1[k]} {o1[k]} {s1[k]} {c1[k]}");
                }
            }
        }
    }
}
