using Chisel.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using UnityEngine;
using UnityEngine.Rendering;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class LineMeshManagerTests
    {
        LineMeshManager manager;

        [SetUp]
        public void SetUp() { manager = new LineMeshManager(); }

        [TearDown]
        public void TearDown() { manager.Destroy(); }

        static float3[] RandomVertices(int count, uint seed)
        {
            var random = new Unity.Mathematics.Random(seed);
            var vertices = new float3[count];
            for (int i = 0; i < count; i++)
                vertices[i] = random.NextFloat3(-50, 50);
            return vertices;
        }

        static int[] Lines(int lineCount, int vertexCount)
        {
            var indices = new int[lineCount * 2];
            for (int i = 0; i < indices.Length; i++)
                indices[i] = (i * 7 + i / 2) % vertexCount;
            return indices;
        }

        static bool Same(LineVertex a, LineVertex b)
        {
            return math.all(math.asint(a.position) == math.asint(b.position)) &&
                   math.all(math.asint(a.other) == math.asint(b.other)) &&
                   math.all(math.asint(a.side) == math.asint(b.side)) &&
                   a.color.r == b.color.r && a.color.g == b.color.g && a.color.b == b.color.b && a.color.a == b.color.a;
        }

        // The mesh holds count corners from start on, two triangles a line, with the bounds of their positions
        static void AssertMeshHolds(Mesh mesh, NativeArray<LineVertex> stream, int start, int count, string what)
        {
            Assert.That(mesh, Is.Not.Null, what);
            Assert.That(mesh.subMeshCount, Is.EqualTo(1), what);
            var subMesh = mesh.GetSubMesh(0);
            Assert.That(subMesh.vertexCount, Is.EqualTo(count), what);
            Assert.That(subMesh.indexCount, Is.EqualTo(count / 4 * 6), what);
            Assert.That(mesh.indexFormat, Is.EqualTo(IndexFormat.UInt16), what);

            var indices = mesh.GetIndices(0);
            for (int q = 0, i = 0; q < count; q += 4, i += 6)
            {
                if (indices[i + 0] != q + 0 || indices[i + 1] != q + 1 || indices[i + 2] != q + 2 ||
                    indices[i + 3] != q + 0 || indices[i + 4] != q + 2 || indices[i + 5] != q + 3)
                    Assert.Fail($"{what}: the triangles of corner {q} are {indices[i]} {indices[i + 1]} {indices[i + 2]} {indices[i + 3]} {indices[i + 4]} {indices[i + 5]}");
            }

            using (var data = Mesh.AcquireReadOnlyMeshData(mesh))
            {
                var corners = data[0].GetVertexData<LineVertex>(0);
                Assert.That(corners.Length, Is.GreaterThanOrEqualTo(count), what);
                for (int k = 0; k < count; k++)
                {
                    if (!Same(corners[k], stream[start + k]))
                        Assert.Fail($"{what}: corner {k} is {corners[k].position} {corners[k].other} {corners[k].side}, not {stream[start + k].position} {stream[start + k].other} {stream[start + k].side}");
                }
            }

            var expected = LineQuads.BoundsOf(stream, start, count);
            Assert.That(mesh.bounds.min, Is.EqualTo(expected.min), what);
            Assert.That(mesh.bounds.max, Is.EqualTo(expected.max), what);
            Assert.That(subMesh.bounds.min, Is.EqualTo(expected.min), what);
            Assert.That(subMesh.bounds.max, Is.EqualTo(expected.max), what);
        }

        // The corners are laid out in the meshes as LineVertex holds them, where the line shaders read them
        [Test]
        public void MeshVertices_AreLaidOutAsLineVertex()
        {
            manager.AddLine(Vector3.zero, Vector3.one, 1, 0, new Color32(1, 2, 3, 4));
            manager.End();
            var mesh = manager.GetMesh(0);
            Assert.That(mesh.vertexBufferCount, Is.EqualTo(1));
            Assert.That(mesh.GetVertexBufferStride(0), Is.EqualTo(UnsafeUtility.SizeOf<LineVertex>()));
            int Offset(string field) { return UnsafeUtility.GetFieldOffset(typeof(LineVertex).GetField(field)); }
            Assert.That(mesh.GetVertexAttributeOffset(VertexAttribute.Position),  Is.EqualTo(Offset(nameof(LineVertex.position))));
            Assert.That(mesh.GetVertexAttributeOffset(VertexAttribute.Color),     Is.EqualTo(Offset(nameof(LineVertex.color))));
            Assert.That(mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord0), Is.EqualTo(Offset(nameof(LineVertex.other))));
            Assert.That(mesh.GetVertexAttributeOffset(VertexAttribute.TexCoord1), Is.EqualTo(Offset(nameof(LineVertex.side))));
            Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord0), Is.EqualTo(3));
            Assert.That(mesh.GetVertexAttributeDimension(VertexAttribute.TexCoord1), Is.EqualTo(4));
            Assert.That(mesh.GetVertexAttributeFormat(VertexAttribute.Color), Is.EqualTo(VertexAttributeFormat.UNorm8));
        }

        // More lines than one mesh holds are cut into meshes of whole lines, which together hold every corner in the order
        // drawn; drawn again from Begin, the meshes are used again for what is drawn then
        [Test]
        public void LinesPastOneMesh_AreCutIntoMeshes_InTheOrderDrawn()
        {
            Assert.That(LineMeshManager.MaxVertexCount % 4, Is.EqualTo(0));
            var vertices = RandomVertices(97, 1);
            var linesPerMesh = LineMeshManager.MaxVertexCount / 4;
            var matrix = Matrix4x4.TRS(new Vector3(1, 2, 3), Quaternion.Euler(10, 20, 30), new Vector3(2, 1, 0.5f));

            manager.Begin();
            manager.AddLine(new Vector3(-1, -1, -1), new Vector3(1, 1, 1), 2, 0, new Color32(9, 9, 9, 9));
            LineQuads.Add(manager.Vertices, matrix, vertices, Lines(linesPerMesh * 2 + 6, vertices.Length), 1.5f, 1, new Color32(200, 100, 50, 255));
            manager.End();

            var stream = manager.Vertices.AsArray();
            Assert.That(stream.Length, Is.EqualTo((linesPerMesh * 2 + 7) * 4));
            Assert.That(manager.MeshCount, Is.EqualTo(3));
            AssertMeshHolds(manager.GetMesh(0), stream, 0,                                   LineMeshManager.MaxVertexCount, "mesh 0");
            AssertMeshHolds(manager.GetMesh(1), stream, LineMeshManager.MaxVertexCount,      LineMeshManager.MaxVertexCount, "mesh 1");
            AssertMeshHolds(manager.GetMesh(2), stream, LineMeshManager.MaxVertexCount * 2,  28,                             "mesh 2");

            var first = manager.GetMesh(0);
            manager.Begin();
            Assert.That(manager.MeshCount, Is.EqualTo(0), "nothing is drawn after Begin until End");
            Assert.That(manager.Vertices.Length, Is.EqualTo(0));
            LineQuads.Add(manager.Vertices, Matrix4x4.identity, vertices, Lines(10, vertices.Length), 1, 0, new Color32(1, 1, 1, 1));
            manager.End();
            Assert.That(manager.MeshCount, Is.EqualTo(1));
            Assert.That(manager.GetMesh(0), Is.SameAs(first), "the mesh is used again");
            AssertMeshHolds(manager.GetMesh(0), manager.Vertices.AsArray(), 0, 40, "drawn again");
        }

        // Lines drawn one at a time, with their dash offsets, are four corners each, in the order drawn; a line with an end
        // that isn't finite is left out
        [Test]
        public void SingleLines_AreFourCornersEach()
        {
            var color = new Color32(3, 4, 5, 6);
            manager.AddLine(new Vector3(1, 2, 3), new Vector3(4, 5, 6), 2, 0.5f, color, 7, 8);
            manager.AddLine(new Vector3(float.NaN, 0, 0), new Vector3(4, 5, 6), 2, 0.5f, color);
            manager.AddLine(new Vector3(0, 0, 0), new Vector3(0, float.PositiveInfinity, 0), 2, 0.5f, color);
            var corners = manager.Vertices;
            Assert.That(corners.Length, Is.EqualTo(4));
            var t = 2 * LineMeshManager.PixelsPerPoint;
            var A = new float3(1, 2, 3);
            var B = new float3(4, 5, 6);
            Assert.That(Same(corners[0], new LineVertex { position = B, other = A, side = new float4(-t, 0.5f, 8, 0), color = color }), Is.True);
            Assert.That(Same(corners[1], new LineVertex { position = B, other = A, side = new float4( t, 0.5f, 8, 0), color = color }), Is.True);
            Assert.That(Same(corners[2], new LineVertex { position = A, other = B, side = new float4(-t, 0.5f, 7, 0), color = color }), Is.True);
            Assert.That(Same(corners[3], new LineVertex { position = A, other = B, side = new float4( t, 0.5f, 7, 0), color = color }), Is.True);
        }

        // Destroy lets go of the meshes and of the corners' memory; the manager can be drawn into again after
        [Test]
        public void Destroy_FreesTheMeshesAndCorners()
        {
            manager.AddLine(Vector3.zero, Vector3.one, 1, 0, new Color32());
            manager.End();
            var mesh = manager.GetMesh(0);
            manager.Destroy();
            Assert.That(mesh == null, Is.True, "the mesh is destroyed");
            Assert.That(manager.HasVertices, Is.False, "the corners' memory is freed");
            Assert.That(manager.MeshCount, Is.EqualTo(0));

            manager.AddLine(Vector3.zero, Vector3.one, 1, 0, new Color32());
            manager.End();
            Assert.That(manager.MeshCount, Is.EqualTo(1));
        }
    }
}
