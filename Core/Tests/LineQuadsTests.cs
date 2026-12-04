using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public class LineQuadsTests
    {
        // The lines written one by one with UnityEngine's own math, as the editor's line meshes always were
        static void Reference(NativeList<LineVertex> output, Matrix4x4 matrix, float3[] vertices, int[] indices, float thickness, float dashSize, Color32 color)
        {
            var left  = new float4(-thickness, dashSize, 0, 0);
            var right = new float4( thickness, dashSize, 0, 0);
            for (int i = 0; i < indices.Length; i += 2)
            {
                var A = matrix.MultiplyPoint(vertices[indices[i + 0]]);
                var B = matrix.MultiplyPoint(vertices[indices[i + 1]]);
                if (float.IsInfinity(A.x) || float.IsInfinity(A.y) || float.IsInfinity(A.z) ||
                    float.IsInfinity(B.x) || float.IsInfinity(B.y) || float.IsInfinity(B.z) ||
                    float.IsNaN(A.x) || float.IsNaN(A.y) || float.IsNaN(A.z) ||
                    float.IsNaN(B.x) || float.IsNaN(B.y) || float.IsNaN(B.z))
                    continue;
                output.Add(new LineVertex { position = B, other = A, side = left,  color = color });
                output.Add(new LineVertex { position = B, other = A, side = right, color = color });
                output.Add(new LineVertex { position = A, other = B, side = left,  color = color });
                output.Add(new LineVertex { position = A, other = B, side = right, color = color });
            }
        }

        static bool Same(LineVertex a, LineVertex b)
        {
            return math.all(math.asint(a.position) == math.asint(b.position)) &&
                   math.all(math.asint(a.other) == math.asint(b.other)) &&
                   math.all(math.asint(a.side) == math.asint(b.side)) &&
                   a.color.r == b.color.r && a.color.g == b.color.g && a.color.b == b.color.b && a.color.a == b.color.a;
        }

        static void AssertSame(NativeList<LineVertex> actual, NativeList<LineVertex> expected, string what)
        {
            Assert.That(actual.Length, Is.EqualTo(expected.Length), what);
            for (int k = 0; k < expected.Length; k++)
                Assert.That(Same(actual[k], expected[k]), Is.True,
                            $"{what}, corner {k}: {actual[k].position} {actual[k].other} {actual[k].side}, expected {expected[k].position} {expected[k].other} {expected[k].side}");
        }

        static float3[] RandomVertices(ref Unity.Mathematics.Random random, int count)
        {
            var vertices = new float3[count];
            for (int v = 0; v < vertices.Length; v++)
                vertices[v] = random.NextFloat3(-1000, 1000) * random.NextFloat(0.001f, 1);
            return vertices;
        }

        static int[] RandomLines(ref Unity.Mathematics.Random random, int lineCount, int vertexCount)
        {
            var indices = new int[lineCount * 2];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = random.NextInt(vertexCount);
            return indices;
        }

        static Matrix4x4[] Matrices()
        {
            var perspective = Matrix4x4.Perspective(60, 1.5f, 0.1f, 100) * Matrix4x4.TRS(new Vector3(1, 2, -30), Quaternion.Euler(10, 20, 30), Vector3.one);
            return new[]
            {
                Matrix4x4.TRS(new Vector3(3.7f, -12.25f, 1000.5f), Quaternion.Euler(13, -71, 222), new Vector3(1.37f, 0.25f, 3.1f)),
                Matrix4x4.identity,
                perspective,
            };
        }

        static BlobAssetReference<NativeWireframeBlob> Outline(float3[] vertices, int[] lines)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<NativeWireframeBlob>();
            var blobVertices = builder.Allocate(ref root.vertices, vertices.Length);
            for (int i = 0; i < vertices.Length; i++) blobVertices[i] = vertices[i];
            var blobLines = builder.Allocate(ref root.visibleOuterLines, lines.Length);
            for (int i = 0; i < lines.Length; i++) blobLines[i] = lines[i];
            builder.Allocate(ref root.surfaceVisibleOuterLines, 0);
            builder.Allocate(ref root.surfaceVisibleOuterLineRanges, 0);
            return builder.CreateBlobAssetReference<NativeWireframeBlob>(Allocator.Persistent);
        }

        // Every corner is what UnityEngine's Matrix4x4.MultiplyPoint makes of it, to the bit, after what was there already,
        // and a line with an end that isn't finite is left out
        [Test]
        public void LineQuads_AreTheLinesAsUnityTransformsThem()
        {
            var random = new Unity.Mathematics.Random(273);
            var vertices = RandomVertices(ref random, 64);
            vertices[5]  = new float3(float.NaN, 0, 0);
            vertices[17] = new float3(0, float.PositiveInfinity, 1);
            var indices = RandomLines(ref random, 200, vertices.Length);
            indices[11] = 5;
            indices[40] = 17;

            var color = new Color32(10, 200, 30, 128);
            const int kStart = 8;
            using var expected = new NativeList<LineVertex>(Allocator.Temp);
            using var actual   = new NativeList<LineVertex>(Allocator.Temp);
            foreach (var matrix in Matrices())
            {
                expected.Clear();
                actual.Clear();
                for (int k = 0; k < kStart; k++)
                {
                    var before = new LineVertex { position = new float3(k), other = new float3(-k), side = new float4(k), color = new Color32(1, 2, 3, 4) };
                    expected.Add(before);
                    actual.Add(before);
                }

                Reference(expected, matrix, vertices, indices, 1.5f, 0.25f, color);
                LineQuads.Add(actual, matrix, vertices, indices, 1.5f, 0.25f, color);
                Assert.That(actual.Length, Is.LessThan(kStart + indices.Length * 2), "the lines with a NaN or infinite end are left out");
                AssertSame(actual, expected, $"{matrix}");
            }
        }

        // A line with an end outside the vertices throws, and nothing of those lines is kept
        [Test]
        public void LineQuads_WithAnIndexOutsideTheVertices_Throw()
        {
            var vertices = new float3[] { new float3(0, 0, 0), new float3(1, 0, 0) };
            using var actual = new NativeList<LineVertex>(Allocator.Temp);
            LineQuads.Add(actual, Matrix4x4.identity, vertices, new[] { 0, 1 }, 1, 0, new Color32());
            Assert.Throws<System.ArgumentOutOfRangeException>(() => LineQuads.Add(actual, Matrix4x4.identity, vertices, new[] { 1, 0, 0, 2 }, 1, 0, new Color32()));
            Assert.That(actual.Length, Is.EqualTo(4));
        }

        // The outlines of blobs are written as their lines would be from arrays, each into the list it's for, in the order
        // they're given; an outline with an index outside its vertices is left out
        [Test]
        public void Outlines_AreWrittenAsTheirLines_IntoTheirLists_InOrder()
        {
            var random = new Unity.Mathematics.Random(274);
            var matrices = Matrices();
            var vertexSets = new float3[4][];
            var lineSets   = new int[4][];
            for (int o = 0; o < vertexSets.Length; o++)
            {
                vertexSets[o] = RandomVertices(ref random, 8 + o * 5);
                lineSets[o]   = RandomLines(ref random, 12 + o * 3, vertexSets[o].Length);
            }
            vertexSets[2][3] = new float3(float.NaN, 1, 2);
            lineSets[2][0] = 3;
            var broken = (int[])lineSets[1].Clone();
            broken[7] = vertexSets[1].Length;

            var outlines = new BlobAssetReference<NativeWireframeBlob>[]
            {
                Outline(vertexSets[0], lineSets[0]),
                Outline(vertexSets[1], lineSets[1]),
                Outline(vertexSets[2], lineSets[2]),
                Outline(vertexSets[3], lineSets[3]),
                Outline(vertexSets[1], broken),
                Outline(vertexSets[0], new int[0]),
            };
            // outline, matrix, list, thickness, dash, color
            var draws = new (int outline, int matrix, bool second, float thickness, float dash, Color32 color)[]
            {
                (0, 0, false, 1.0f, 0, new Color32(255, 0, 0, 255)),
                (0, 0, true,  1.0f, 1, new Color32(255, 0, 0, 89)),
                (4, 1, false, 2.0f, 0, new Color32(9, 9, 9, 9)),
                (1, 2, true,  0.5f, 1, new Color32(0, 255, 0, 64)),
                (2, 1, false, 3.0f, 0, new Color32(0, 0, 255, 255)),
                (5, 0, true,  1.0f, 0, new Color32(1, 1, 1, 1)),
                (3, 2, true,  1.0f, 1, new Color32(7, 8, 9, 10)),
                (1, 0, false, 1.0f, 0, new Color32(70, 80, 90, 100)),
            };
            try
            {
                using var items        = new NativeArray<OutlineLines>(draws.Length, Allocator.TempJob);
                using var itemMatrices = new NativeArray<float4x4>(matrices.Length, Allocator.TempJob);
                var nativeMatrices = itemMatrices;
                for (int m = 0; m < matrices.Length; m++)
                    nativeMatrices[m] = matrices[m];
                var nativeItems = items;
                for (int d = 0; d < draws.Length; d++)
                    nativeItems[d] = new OutlineLines { outline = outlines[draws[d].outline], matrixIndex = draws[d].matrix, second = draws[d].second,
                                                        thickness = draws[d].thickness, dashSize = draws[d].dash, color = draws[d].color };

                var before = new LineVertex { position = new float3(5), color = new Color32(5, 5, 5, 5) };
                using var expectedFirst  = new NativeList<LineVertex>(Allocator.Temp);
                using var expectedSecond = new NativeList<LineVertex>(Allocator.Temp);
                expectedFirst.Add(before);
                foreach (var draw in draws)
                {
                    if (draw.outline == 4)
                        continue;
                    var outline = outlines[draw.outline];
                    Reference(draw.second ? expectedSecond : expectedFirst, matrices[draw.matrix],
                              outline.Value.vertices.ToArray(), outline.Value.visibleOuterLines.ToArray(), draw.thickness, draw.dash, draw.color);
                }

                using var first  = new NativeList<LineVertex>(Allocator.TempJob);
                using var second = new NativeList<LineVertex>(Allocator.TempJob);
                first.Add(before);

                LineQuads.AddOutlines(items, itemMatrices, first, second);
                AssertSame(first, expectedFirst, "first list");
                AssertSame(second, expectedSecond, "second list");
            }
            finally
            {
                foreach (var outline in outlines)
                    outline.Dispose();
            }
        }

        // The bounds of a range of corners are those of their positions
        [Test]
        public void Bounds_AreThoseOfThePositionsInTheRange()
        {
            using var vertices = new NativeList<LineVertex>(Allocator.Temp);
            vertices.Add(new LineVertex { position = new float3(-100, -100, -100), other = new float3(500) });
            vertices.Add(new LineVertex { position = new float3(1, 2, 3),          other = new float3(-500) });
            vertices.Add(new LineVertex { position = new float3(-4, 7, 0.5f),      other = new float3(500) });
            vertices.Add(new LineVertex { position = new float3(2, -1, 9),         other = new float3(500) });
            vertices.Add(new LineVertex { position = new float3(100, 100, 100),    other = new float3(500) });

            var bounds = LineQuads.BoundsOf(vertices.AsArray(), 1, 3);
            Assert.That(bounds.min, Is.EqualTo(new Vector3(-4, -1, 0.5f)));
            Assert.That(bounds.max, Is.EqualTo(new Vector3(2, 7, 9)));
        }
    }
}
