using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // A shape that is twisted along its path is built of brushes that all take their corners from one table: where two of
    // them meet they have the same triangle, from the same three corners, so they can't have other corners there or another
    // plane. Checked on the brushes' corners and faces themselves, exactly, not by looking for gaps
    [TestFixture]
    public class ChiselTwistedPathTests
    {
        static readonly string[] kRolledShapes = ChiselPathCurveTests.kRolledShapes;

        // what is done with the brushes of a shape
        delegate void Check(NativeList<GeneratedNode> brushes);

        static void ForBrushesOf(string shape, Check check)
        {
            var definition = ChiselPathCurveTests.ARolledShape(shape);
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            var surfaces = BrushMeshManager.BuildInternalSurfaceArrayBlob(definition.RequiredSurfaceCount, Allocator.TempJob);
            var nodes    = new NativeList<GeneratedNode>(Allocator.Temp);
            try
            {
                nodes.Resize(settings.PrepareAndCountRequiredBrushMeshes(), NativeArrayOptions.ClearMemory);
                Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True, "generated");
                check(nodes);
            }
            finally
            {
                foreach (var node in nodes)
                    if (node.brushMesh.IsCreated) node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
                settings.Dispose();
            }
        }

        // a corner by its bits: two that differ by a rounding are two corners
        static int3 Bits(float3 corner) { return math.asint(corner + 0f); }

        static (int3, int3, int3) Triangle(int3 a, int3 b, int3 c)
        {
            var sorted = new[] { a, b, c }.OrderBy(v => v.x).ThenBy(v => v.y).ThenBy(v => v.z).ToArray();
            return (sorted[0], sorted[1], sorted[2]);
        }

        // the triangles of only one brush: the outside of the shape, facing out
        internal static List<float3x3> Outside(string shape)
        {
            var faces = new Dictionary<(int3, int3, int3), (float3x3 corners, int count)>();
            ForBrushesOf(shape, brushes =>
            {
                foreach (var node in brushes)
                {
                    if (!node.brushMesh.IsCreated)
                        continue;
                    ref var mesh = ref node.brushMesh.Value;
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        var first   = mesh.polygons[p].firstEdge;
                        var corners = new float3x3(mesh.localVertices[mesh.halfEdges[first].vertexIndex], mesh.localVertices[mesh.halfEdges[first + 1].vertexIndex], mesh.localVertices[mesh.halfEdges[first + 2].vertexIndex]);
                        var key     = Triangle(Bits(corners.c0), Bits(corners.c1), Bits(corners.c2));
                        faces.TryGetValue(key, out var face);
                        faces[key] = (corners, face.count + 1);
                    }
                }
            });
            return faces.Values.Where(f => f.count == 1).Select(f => f.corners).ToList();
        }

        // Every face is a triangle, and each one inside the shape is of two brushes. Those of one brush are the outside of the
        // shape: its two ends and its sides, closed. Where the path folds the shape back over itself steps overlap and the
        // outside meets itself along a line, so an edge is between an even number of them: an odd number is a hole
        [Test]
        public void ItsBrushes_HaveTheSameTrianglesWhereTheyMeet([ValueSource(nameof(kRolledShapes))] string shape)
        {
            ForBrushesOf(shape, brushes =>
            {
                var faces = new Dictionary<(int3, int3, int3), List<int>>();
                var built = new HashSet<string>();
                int others = 0, count = 0;
                foreach (var node in brushes)
                {
                    if (!node.brushMesh.IsCreated)
                        continue;
                    ref var mesh = ref node.brushMesh.Value;
                    // one so flat that only the CSG's grid has it one way round or the other is built both ways
                    var own = new int3[mesh.localVertices.Length];
                    for (int v = 0; v < own.Length; v++)
                        own[v] = Bits(mesh.localVertices[v]);
                    if (!built.Add(string.Join(" ", own.OrderBy(v => v.x).ThenBy(v => v.y).ThenBy(v => v.z))))
                        continue;
                    count++;
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        var polygon = mesh.polygons[p];
                        if (polygon.edgeCount != 3)
                        {
                            others++;
                            continue;
                        }
                        var triangle = Triangle(Bits(mesh.localVertices[mesh.halfEdges[polygon.firstEdge].vertexIndex]),
                                                Bits(mesh.localVertices[mesh.halfEdges[polygon.firstEdge + 1].vertexIndex]),
                                                Bits(mesh.localVertices[mesh.halfEdges[polygon.firstEdge + 2].vertexIndex]));
                        if (!faces.TryGetValue(triangle, out var of))
                            faces[triangle] = of = new List<int>();
                        of.Add(polygon.descriptionIndex);
                    }
                }
                Assert.That(count, Is.GreaterThan(0));
                Assert.That(others, Is.Zero, "faces that aren't triangles");
                Assert.That(faces.Values.Count(of => of.Count > 2), Is.Zero, "triangles of more than two brushes");

                var edges = new Dictionary<(int3, int3), int>();
                void Edge(int3 a, int3 b) { edges.TryGetValue((a, b), out var n); edges[(a, b)] = n + 1; }
                foreach (var face in faces.Where(f => f.Value.Count == 1))
                {
                    Edge(face.Key.Item1, face.Key.Item2);
                    Edge(face.Key.Item2, face.Key.Item3);
                    Edge(face.Key.Item1, face.Key.Item3);
                }
                Assert.That(edges.Values.Count(n => n % 2 != 0), Is.Zero, $"of {edges.Count} edges of the outside, those between an odd number of its triangles");
            });
        }

        // In the CSG every plane of every brush goes exactly through the corners of its face: the one the CSG makes of it,
        // after it has given faces of different brushes that are one plane the same one (ExactPlaneMerge)
        [Test]
        public void ItsPlanesInTheCSG_GoThroughTheirCorners([ValueSource(nameof(kRolledShapes))] string shape)
        {
            ForBrushesOf(shape, nodes =>
            {
                var brushes = new List<BlobAssetReference<ExactBrush>>();
                var builder = ExactFaceBuilder.Create();
                var corners = new ExactList<ExactVertex>(32);
                var planes  = new NativeList<ExactPlane>(Allocator.Temp);
                var offsets = new NativeList<int>(Allocator.Temp);
                try
                {
                    var report = new System.Text.StringBuilder();
                    int failures = 0, faces = 0, off = 0;
                    foreach (var node in nodes)
                    {
                        if (!node.brushMesh.IsCreated)
                            continue;
                        brushes.Add(ExactBrushes.Build(node.brushMesh, float4x4.identity, ref builder, ref corners, out var failure));
                        if (failure == ExactCSGStat.Count)
                            continue;
                        failures++;
                        report.Append($"\n  {failure}:");
                        for (int v = 0; v < node.brushMesh.Value.localVertices.Length && failures < 5; v++)
                            report.Append($" {node.brushMesh.Value.localVertices[v]}");
                    }
                    Assert.That(failures, Is.Zero, $"brushes the CSG can't build:{report}");
                    using var array = new NativeArray<BlobAssetReference<ExactBrush>>(brushes.ToArray(), Allocator.Temp);
                    ExactPlaneMerge.Merge(array, planes, offsets);
                    for (int b = 0; b < brushes.Count; b++)
                    {
                        ref var brush = ref brushes[b].Value;
                        for (int f = 0; f < brush.faceRanges.Length; f++)
                        {
                            var plane = planes[offsets[b] + f];
                            var range = brush.faceRanges[f];
                            var on    = true;
                            for (int v = 0; v < range.y; v++)
                            {
                                var point = brush.facePoints[range.x + v];
                                var away  = Int128.Add(Int128.Add(Int128.Mul(plane.a, point.x), Int128.Mul(plane.b, point.y)), Int128.Add(Int128.Mul(plane.c, point.z), plane.w));
                                on &= away.Sign() == 0;
                            }
                            faces++;
                            if (!on)
                                off++;
                        }
                    }
                    Assert.That(faces, Is.GreaterThan(0));
                    Assert.That(off, Is.Zero, $"faces, of {faces}, with a corner off their plane");
                }
                finally
                {
                    foreach (var brush in brushes)
                        if (brush.IsCreated) brush.Dispose();
                    builder.Dispose();
                    corners.Dispose();
                    planes.Dispose();
                    offsets.Dispose();
                }
            });
        }
    }
}
