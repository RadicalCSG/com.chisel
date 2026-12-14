using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // A convex brush made as the convex hull of its corners, its faces named by whoever makes it (shared by the warped
    // cylinder and the pieces of an extruded shape along a bent or twisted path)
    [TestFixture]
    public class ConvexPieceTests
    {
        const float kEpsilon = 1e-4f;

        // every face the same surface; with nameCorner >= 0, faces with that corner surface 1
        struct ByCorner : BrushMeshFactory.IConvexPieceFaces
        {
            public int nameCorner;
            public int calls;

            public void Name(ReadOnlySpan<int> corners, ReadOnlySpan<float3> positions, double epsilon, out int surface, out bool shown, out uint smoothingGroup, out int side)
            {
                calls++;
                side = -1;
                surface = 0;
                for (int i = 0; i < corners.Length; i++)
                {
                    if (corners[i] == nameCorner)
                        surface = 1;
                }
                shown = true;
                smoothingGroup = 0;
            }
        }

        static BlobAssetReference<InternalChiselSurfaceArray> Surfaces(int count)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<InternalChiselSurfaceArray>();
            var surfaces = builder.Allocate(ref root.surfaces, count);
            for (int i = 0; i < count; i++)
                surfaces[i] = InternalChiselSurface.Default;
            return builder.CreateBlobAssetReference<InternalChiselSurfaceArray>(Allocator.Persistent);
        }

        struct Face
        {
            public float3[] corners;
            public float4   plane;
            public int      surface;
        }

        struct Hull
        {
            public float3[]   vertices;
            public List<Face> faces;
            public int        edges;
        }

        static Hull HullOf(IReadOnlyList<float3> points, int nameCorner = -1)
        {
            return HullOf(points, float4x4.identity, nameCorner);
        }

        // its faces found from the points, the brush moved by transform
        static Hull HullOf(IReadOnlyList<float3> points, float4x4 transform, int nameCorner = -1)
        {
            var surfaces = Surfaces(2);
            var piece    = new BrushMeshFactory.ConvexPiece(points.Count, Allocator.Temp);
            try
            {
                foreach (var point in points)
                    piece.corners.Add(point);
                var names = new ByCorner { nameCorner = nameCorner };
                Assert.That(piece.AddHullFaces(ref names), Is.True, "a hull");
                Assert.That(piece.Build(in surfaces, transform, Allocator.Temp, out var brushMesh), Is.True, "built");
                try
                {
                    ref var mesh = ref brushMesh.Value;
                    var hull = new Hull { vertices = new float3[mesh.localVertices.Length], faces = new List<Face>(), edges = mesh.halfEdges.Length / 2 };
                    for (int v = 0; v < hull.vertices.Length; v++)
                        hull.vertices[v] = mesh.localVertices[v];
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        ref var polygon = ref mesh.polygons[p];
                        var corners = new float3[polygon.edgeCount];
                        for (int e = 0; e < polygon.edgeCount; e++)
                            corners[e] = mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e].vertexIndex];
                        hull.faces.Add(new Face { corners = corners, plane = mesh.localPlanes[p], surface = polygon.descriptionIndex });
                    }
                    return hull;
                }
                finally
                {
                    brushMesh.Dispose();
                }
            }
            finally
            {
                piece.Dispose();
                surfaces.Dispose();
            }
        }

        // Convex, every face in its plane, closed (Euler), made only of the points, and holding every one of them
        static void AssertIsTheHullOf(Hull hull, IReadOnlyList<float3> points)
        {
            foreach (var face in hull.faces)
            {
                foreach (var corner in face.corners)
                    Assert.That(math.abs(math.dot(face.plane.xyz, corner) + face.plane.w), Is.LessThan(kEpsilon), "a face out of its plane");
                foreach (var point in points)
                    Assert.That(math.dot(face.plane.xyz, point) + face.plane.w, Is.LessThan(kEpsilon), "a point outside the hull");
            }
            Assert.That(hull.vertices.Length - hull.edges + hull.faces.Count, Is.EqualTo(2), "closed");
            foreach (var vertex in hull.vertices)
            {
                var found = false;
                foreach (var point in points)
                    found |= math.distance(point, vertex) < kEpsilon;
                Assert.That(found, Is.True, "a corner that isn't one of the points");
            }
        }

        static float3[] Cube()
        {
            var corners = new List<float3>();
            for (int i = 0; i < 8; i++)
                corners.Add(new float3(i & 1, (i >> 1) & 1, (i >> 2) & 1));
            return corners.ToArray();
        }

        static List<float3> Ring(int sides, float radius, float z, float degrees)
        {
            var ring = new List<float3>(sides);
            for (int i = 0; i < sides; i++)
            {
                var angle = math.radians(degrees) + i * math.PI * 2 / sides;
                ring.Add(new float3(math.cos(angle) * radius, math.sin(angle) * radius, z));
            }
            return ring;
        }

        [Test]
        public void ACube_IsSixQuads()
        {
            var hull = HullOf(Cube());
            AssertIsTheHullOf(hull, Cube());
            Assert.That(hull.faces.Count, Is.EqualTo(6));
            foreach (var face in hull.faces)
                Assert.That(face.corners.Length, Is.EqualTo(4));
        }

        // a point inside, in the middle of a face and in the middle of an edge is no corner of it
        [Test]
        public void PointsInsideOrOnItsFacesAndEdges_AreLeftOut()
        {
            var points = new List<float3>(Cube()) { new(0.5f, 0.5f, 0.5f), new(0.5f, 0.5f, 0), new(0.5f, 0, 0) };
            var hull = HullOf(points);
            AssertIsTheHullOf(hull, points);
            Assert.That(hull.vertices.Length, Is.EqualTo(8));
            Assert.That(hull.faces.Count, Is.EqualTo(6));
        }

        [Test]
        public void DuplicateCorners_CountOnce()
        {
            var points = new List<float3>(Cube()) { new(0, 0, 0), new(1, 1, 1) };
            var hull = HullOf(points);
            AssertIsTheHullOf(hull, points);
            Assert.That(hull.vertices.Length, Is.EqualTo(8));
        }

        // the far end turned round the way it goes: each side is folded into two triangles, the brush stays convex
        [Test]
        public void ATwistedSquare_IsTwoCapsAndEightTriangles()
        {
            var points = Ring(4, 1, 0, 0);
            points.AddRange(Ring(4, 1, 1, 30));
            var hull = HullOf(points);
            AssertIsTheHullOf(hull, points);
            var caps = 0;
            var triangles = 0;
            foreach (var face in hull.faces)
            {
                if (face.corners.Length == 4) caps++;
                if (face.corners.Length == 3) triangles++;
            }
            Assert.That(caps, Is.EqualTo(2));
            Assert.That(triangles, Is.EqualTo(8));
        }

        // far more corners than fit in a bit mask
        [Test]
        public void TwoEndsOfSixtyFourCorners_AreOneConvexBrush()
        {
            var points = Ring(64, 1, 0, 0);
            points.AddRange(Ring(64, 1.2f, 0.5f, 2));
            var hull = HullOf(points);
            AssertIsTheHullOf(hull, points);
            Assert.That(hull.vertices.Length, Is.EqualTo(128));
        }

        [Test]
        public void RandomPoints_AreMadeIntoTheirConvexHull([Values(1, 2, 3, 4, 5, 6, 7, 8)] int seed)
        {
            var random = new Unity.Mathematics.Random((uint)seed * 7919u);
            var points = new List<float3>();
            var count  = random.NextInt(5, 40);
            for (int i = 0; i < count; i++)
                points.Add(random.NextFloat3(new float3(-3, -1, -2), new float3(3, 1, 2)));
            AssertIsTheHullOf(HullOf(points), points);
        }

        // A step of a wide shape along a curve, copied from a scene: two thin, nearly parallel ends close together
        [Test]
        public void ATwistedThinSlab_IsOneConvexBrush()
        {
            var points = new[]
            {
                new float3(4.741435f, 9.902908f, 3.32377458f), new float3(2.55898452f, 8.876097f, 5.6679306f),
                new float3(-2.26278687f, 8.458936f, 0.9960462f), new float3(1.140837f, 10.6331043f, -5.70756f),
                new float3(4.48219f, 10.6062717f, 3.490566f), new float3(2.34376526f, 9.350298f, 5.762606f),
                new float3(-2.355208f, 8.718567f, 0.990754366f), new float3(0.9876549f, 11.3403816f, -5.58201933f)
            };
            AssertIsTheHullOf(HullOf(points), points);
        }

        // Halves of steps of a wide shape folding over its bend, in the space of the step's start: the start flat on z = 0,
        // corners of the end on it too (on the line the step turns round), one of them just off it beside them
        static readonly float3[][] kHalvesBesideTheirTurn =
        {
            new[]
            {
                new float3(3.0769782f, -0.87387466f, 0f), new float3(2.1443996f, 3.237067f, 0f), new float3(2.125f, 3.25f, 0f), new float3(-1.625f, -5.75f, 0f),
                new float3(3.0631828f, -0.9267594f, 0f), new float3(2.2020874f, 3.1997478f, 0f), new float3(2.1831918f, 3.213073f, 0.0029984117f), new float3(-1.6251627f, -5.7001953f, 1.0577908f)
            },
            new[]
            {
                new float3(2.613821f, -1.3541856f, 0f), new float3(2.1285672f, 3.247622f, 0f), new float3(2.125f, 3.25f, 0f), new float3(-1.625f, -5.75f, 0f),
                new float3(2.3275988f, -1.8090298f, 0f), new float3(2.6906714f, 2.804026f, 0f), new float3(2.6876786f, 2.8070087f, 0.00072425604f), new float3(-2.5288787f, -5.366007f, 1.0263157f)
            },
            new[]
            {
                new float3(2.125f, 3.25f, 0f), new float3(2.1224663f, 3.2528152f, 0f), new float3(-4.7736025f, 1.5662575f, 0f), new float3(-5.125f, 1.25f, 0f), new float3(-1.625f, -5.75f, 0f),
                new float3(2.1601577f, 3.253989f, 0.0011155605f), new float3(2.1577044f, 3.2566504f, 0f), new float3(-4.7599673f, 1.6610091f, 0f), new float3(-5.1183877f, 1.3619367f, 0.07476288f), new float3(-1.8094302f, -5.2560534f, 2.6248631f)
            },
            new[]
            {
                new float3(-5.130272f, 1.1247886f, 0f), new float3(-5.1590557f, 1.0972804f, -0.0007479191f), new float3(-5.142473f, 1.066417f, 0f),
                new float3(-5.095401f, 1.2766395f, 0f), new float3(-5.125f, 1.25f, 0f), new float3(-5.109328f, 1.2186553f, 0f)
            },
            new[]
            {
                new float3(2.125f, 3.25f, 0f), new float3(-0.125f, 5.75f, 0f), new float3(-4.695456f, 1.63658953f, 0f), new float3(-4.82246828f, 0.6449368f, 0f), new float3(-1.625f, -5.75f, 0f),
                new float3(1.65827954f, 3.43569231f, 1.36912274f), new float3(-0.7536636f, 5.718662f, 0.8370656f), new float3(-4.84281063f, 1.20341921f, 0f), new float3(-4.879108f, 0.204324633f, 0f), new float3(-1.200958f, -5.87012243f, 0.8314629f)
            },
            new[]
            {
                new float3(0.503646135f, -0.6412492f, 0f), new float3(2.125f, 3.25f, 0f), new float3(-0.125f, 5.75f, 0f), new float3(-5.125f, 1.25f, 0f), new float3(-5.03977728f, 1.07955432f, 0f),
                new float3(0.510799348f, -0.711391449f, 0f), new float3(1.74928713f, 2.54605556f, 2.37187648f), new float3(-0.7001615f, 4.63584852f, 3.34422827f), new float3(-5.213225f, 0.8659464f, 0.07771617f), new float3(-5.11344051f, 0.72340554f, 0f)
            },
        };

        [Test]
        public void AHalfBesideItsTurn_IsOneConvexBrush([Values(0, 1, 2, 3, 4, 5)] int half)
        {
            var points = kHalvesBesideTheirTurn[half];
            AssertIsTheHullOf(HullOf(points), points);
        }

        // A step of a straight path to an end tilted far, in the space of its start: two corners of its end slid onto the
        // edges of its start, just off them by a rounding
        [Test]
        public void AStepWithEndCornersOnTheEdgesOfItsStart_IsOneConvexBrush()
        {
            var points = new[]
            {
                new float3(-1f, -1f, 0f), new float3(0.98335445f, -1f, 0f), new float3(0.9833508f, 1f, 0f), new float3(-1f, 1f, 0f),
                new float3(-1.0983343f, -1.0000004f, 0.1728611f), new float3(0.8774731f, -1.0000004f, 0f), new float3(0.87746984f, 1.0000004f, 0f), new float3(-1.0983341f, 1.0000004f, 0.1728608f)
            };
            AssertIsTheHullOf(HullOf(points), points);
        }

        // A half whose turn cuts a corner off its shape, two of its corners at each end close together, and the step's
        // matrix it is moved into the world by, which mirrors: built, facing out
        [Test]
        public void AHalfMovedByItsStep_IsOneConvexBrush()
        {
            var points = new[]
            {
                new float3(-1.61078429f, -5.73525763f, 0f), new float3(5.125f, 1.25f, 0f), new float3(2.125f, 3.25f, 0f), new float3(-1.61473179f, -5.725356f, 0f),
                new float3(-1.65792394f, -5.69455f, 0f), new float3(4.852111f, 1.06040823f, 2.4808495f), new float3(1.95982063f, 3.13531828f, 1.90691066f), new float3(-1.66171944f, -5.684589f, 0f)
            };
            var step = new float4x4(new float4(0.9130401f, -0.4076794f, -0.0124625266f, 0f), new float4(-0.0468190163f, -0.1351113f, 0.9897236f, 0f),
                                    new float4(0.405173779f, 0.9030739f, 0.14244917f, 0f), new float4(5.17395f, 8.0390625f, 1.89013672f, 1f));
            var moved = new float3[points.Length];
            for (int i = 0; i < points.Length; i++)
                moved[i] = math.transform(step, points[i]);
            AssertIsTheHullOf(HullOf(points, step), moved);
        }

        // the part of the hull of the points behind a plane, built; null when nothing is left. Corners within epsilon of the
        // plane are on it (the piece's own Epsilon when not given)
        static Hull? CutHullOf(IReadOnlyList<float3> points, double4 plane, int cutSurface, double epsilon = 0)
        {
            var surfaces = Surfaces(3);
            var piece    = new BrushMeshFactory.ConvexPiece(points.Count, Allocator.Temp);
            var part     = new BrushMeshFactory.ConvexPiece(points.Count * 2, Allocator.Temp);
            try
            {
                foreach (var point in points)
                    piece.corners.Add(point);
                var names = new ByCorner { nameCorner = 7 };
                Assert.That(piece.AddHullFaces(ref names), Is.True, "a hull");
                if (!piece.CutInto(ref part, plane, epsilon > 0 ? epsilon : piece.Epsilon, cutSurface, true, 0, -1))
                    return null;
                Assert.That(part.Build(in surfaces, Allocator.Temp, out var brushMesh), Is.True, "built");
                try
                {
                    ref var mesh = ref brushMesh.Value;
                    var hull = new Hull { vertices = new float3[mesh.localVertices.Length], faces = new List<Face>(), edges = mesh.halfEdges.Length / 2 };
                    for (int v = 0; v < hull.vertices.Length; v++)
                        hull.vertices[v] = mesh.localVertices[v];
                    for (int p = 0; p < mesh.polygons.Length; p++)
                    {
                        ref var polygon = ref mesh.polygons[p];
                        var corners = new float3[polygon.edgeCount];
                        for (int e = 0; e < polygon.edgeCount; e++)
                            corners[e] = mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e].vertexIndex];
                        hull.faces.Add(new Face { corners = corners, plane = mesh.localPlanes[p], surface = polygon.descriptionIndex });
                    }
                    return hull;
                }
                finally
                {
                    brushMesh.Dispose();
                }
            }
            finally
            {
                part.Dispose();
                piece.Dispose();
                surfaces.Dispose();
            }
        }

        static float3[] Box(float3 min, float3 max)
        {
            var corners = new List<float3>();
            for (int i = 0; i < 8; i++)
                corners.Add(new float3((i & 1) != 0 ? max.x : min.x, (i & 2) != 0 ? max.y : min.y, (i & 4) != 0 ? max.z : min.z));
            return corners.ToArray();
        }

        // cut through its middle: the half behind the plane, the cut face named as asked, the others as they were
        [Test]
        public void ACubeCutThroughItsMiddle_IsTheHalfBehind()
        {
            var hull = CutHullOf(Cube(), new double4(1, 0, 0, -0.5), cutSurface: 2).Value;
            AssertIsTheHullOf(hull, Box(float3.zero, new float3(0.5f, 1, 1)));
            Assert.That(hull.faces.Count, Is.EqualTo(6));
            var cut = 0; var named = 0;
            foreach (var face in hull.faces)
            {
                var onCut = true; var hasCorner = false;
                foreach (var corner in face.corners)
                {
                    onCut &= math.abs(corner.x - 0.5f) < kEpsilon;
                    hasCorner |= corner.y == 1 && corner.z == 1;
                }
                if (onCut) { cut++; Assert.That(face.surface, Is.EqualTo(2), "the face where it was cut"); }
                else if (hasCorner && face.surface == 1) named++;
            }
            Assert.That(cut, Is.EqualTo(1));
            Assert.That(named, Is.EqualTo(2), "the faces at the named corner (1,1,1) that are left keep their name");
        }

        // cut through two of its edges: a wedge, the corners on the plane its own
        [Test]
        public void ACubeCutThroughTwoEdges_IsAWedge()
        {
            var hull = CutHullOf(Cube(), new double4(1, 1, 0, -1), cutSurface: 2).Value;
            AssertIsTheHullOf(hull, new[]
            {
                new float3(0, 0, 0), new float3(1, 0, 0), new float3(0, 1, 0),
                new float3(0, 0, 1), new float3(1, 0, 1), new float3(0, 1, 1)
            });
            Assert.That(hull.faces.Count, Is.EqualTo(5));
        }

        // a plane along one of its faces leaves it whole, without a second face there; one past it leaves nothing
        [Test]
        public void ACubeCutAlongAFace_IsWhole_AndPastIt_IsNothing()
        {
            var hull = CutHullOf(Cube(), new double4(1, 0, 0, -1), cutSurface: 2).Value;
            AssertIsTheHullOf(hull, Cube());
            Assert.That(hull.faces.Count, Is.EqualTo(6));
            Assert.That(CutHullOf(Cube(), new double4(1, 0, 0, 2), cutSurface: 2), Is.Null);
        }

        // A face that crosses the plane at so small an angle that three of its corners are on it and the others in front: what
        // is left of it is in the face where it was cut, not a second face there
        [Test]
        public void AFaceAlmostAlongTheCut_LeavesNoSecondFaceThere()
        {
            var outline = new[] { new float2(0, 0), new float2(0, 1), new float2(1, 1.5f), new float2(10, 1), new float2(10, 0) };
            const float slope = 5e-5f;
            var points = new List<float3>();
            foreach (var point in outline) points.Add(new float3(point, -1));
            foreach (var point in outline) points.Add(new float3(point, slope * point.x));

            var hull = CutHullOf(points, new double4(0, 0, 1, 0), cutSurface: 2, epsilon: slope * 4).Value;
            var expected = new List<float3>();
            foreach (var point in outline) expected.Add(new float3(point, -1));
            foreach (var point in outline) expected.Add(new float3(point, point.x < 5 ? slope * point.x : 0));
            AssertIsTheHullOf(hull, expected);
            Assert.That(hull.faces.Count, Is.EqualTo(7), "its five sides, its bottom, and the face where it was cut");
        }

        // whoever makes the piece names each face from its corners, numbered as they were given
        [Test]
        public void EachFace_IsNamedByItsCorners()
        {
            var hull = HullOf(Cube(), nameCorner: 7);
            var named = 0;
            foreach (var face in hull.faces)
            {
                var hasCorner = false;
                foreach (var corner in face.corners)
                    hasCorner |= math.distance(corner, new float3(1, 1, 1)) < kEpsilon;
                Assert.That(face.surface, Is.EqualTo(hasCorner ? 1 : 0));
                if (hasCorner) named++;
            }
            Assert.That(named, Is.EqualTo(3), "the three faces at that corner");
        }

        // the brush of piece's corners in used, with the faces whose corners are all in one of flat joined (JoinFlat): its
        // corners and its faces' corner counts
        static (float3[] vertices, int[] faceCorners) JoinedHull(float3[] corners, int[] used, int4[] flat)
        {
            var surfaces = Surfaces(2);
            var piece    = new BrushMeshFactory.ConvexPiece(corners.Length, Allocator.Temp);
            try
            {
                foreach (var corner in corners)
                    piece.corners.Add(corner);
                var names = new ByCorner { nameCorner = -1 };
                Assert.That(piece.AddHullFaces(ref names, used), Is.True, "a hull");
                piece.JoinFlat(flat);
                Assert.That(piece.Build(in surfaces, float4x4.identity, Allocator.Temp, out var brushMesh), Is.True, "built");
                try
                {
                    ref var mesh = ref brushMesh.Value;
                    var vertices = new float3[mesh.localVertices.Length];
                    for (int v = 0; v < vertices.Length; v++)
                        vertices[v] = mesh.localVertices[v];
                    var counts = new int[mesh.polygons.Length];
                    for (int p = 0; p < counts.Length; p++)
                        counts[p] = mesh.polygons[p].edgeCount;
                    return (vertices, counts);
                }
                finally
                {
                    brushMesh.Dispose();
                }
            }
            finally
            {
                piece.Dispose();
                surfaces.Dispose();
            }
        }

        // A box whose side is twisted a little: the hull has that side as two triangles, joined as the one face it is
        [Test]
        public void ATwistedSideJoined_IsOneFace()
        {
            var corners = new[]
            {
                new float3(0, 0, 0), new float3(2, 0, 0), new float3(2, 1, 0), new float3(0, 1, 0),
                new float3(0, 0, 3), new float3(2, 0, 3), new float3(2, 1, 3.0003f), new float3(0, 1, 3)
            };
            var (vertices, faces) = JoinedHull(corners, new int[0], new[] { new int4(4, 5, 6, 7) });
            Assert.That(vertices.Length, Is.EqualTo(8));
            Assert.That(faces.Length, Is.EqualTo(6), "a box's faces");
            foreach (var count in faces)
                Assert.That(count, Is.EqualTo(4));
        }

        // A part of a step at a sharp bend (the corners as built there): its end corners 3 and 4 are on the start's plane,
        // and the flat side 2, 0, 3, 5 has 2, 0 and 3 in the start's face, 3 only just off the line through 2 and 0. Joined,
        // 3 would be in only that face and the side's: it is left out, and the brush is built
        [Test]
        public void ACornerAFlatSideLeavesInOneOtherFace_IsLeftOut()
        {
            var corners = new[]
            {
                new float3(-0.21958673f, 1.46644449f, 0), new float3(-1.81282449f, 4.230958f, 0), new float3(-1.32296133f, 3.27235913f, 0),
                new float3(-0.235800147f, 1.4915005f, 0), new float3(-1.96924853f, 4.170325f, 0), new float3(-1.42550826f, 3.24156547f, 0.0251132846f),
                new float3(-1.11845744f, 2.98992062f, 0), new float3(-1.21018553f, 2.967797f, 0.00837099552f)
            };
            var (vertices, faces) = JoinedHull(corners, new[] { 6, 2, 0, 3, 5 }, new[] { new int4(0, 1, 4, 3), new int4(2, 0, 3, 5) });
            Assert.That(vertices.Length, Is.EqualTo(4), "corners 6, 2, 0 and 5");
            foreach (var vertex in vertices)
                Assert.That(math.distance(vertex, corners[3]), Is.GreaterThan(kEpsilon), "corner 3 left out");
            Assert.That(faces.Length, Is.EqualTo(4));
        }

        // A thin part of a rolled step next to the line it turns round (the corners as built there): the hull's two triangles
        // of the flat side 0, 1, 2, 3 fold over each other round one of its edges. They aren't joined, and the brush is built
        [Test]
        public void TrianglesFoldedRoundAnEdgeOfAFlatSide_AreNotJoined()
        {
            var corners = new[]
            {
                new float3(1, 4.5f, 0), new float3(0.987949133f, 4.51338959f, 0), new float3(0.961545348f, 4.62499332f, 0),
                new float3(1.08718908f, 4.479696f, -0.00388621166f), new float3(1.57672215f, 3.2422955f, -0.0063170814f)
            };
            var (vertices, _) = JoinedHull(corners, new int[0], new[] { new int4(0, 1, 2, 3) });
            Assert.That(vertices.Length, Is.EqualTo(5));
        }

        // so big that its corners are only told apart by more than the width a plane is given
        [Test]
        public void AHugeCube_IsAHull()
        {
            var points = Cube();
            for (int i = 0; i < points.Length; i++)
                points[i] *= 4096;
            var hull = HullOf(points);
            Assert.That(hull.faces.Count, Is.EqualTo(6));
            Assert.That(hull.vertices.Length, Is.EqualTo(8));
        }

        // flat, it has no inside
        [Test]
        public void PointsInOnePlane_AreNoHull()
        {
            var piece = new BrushMeshFactory.ConvexPiece(4, Allocator.Temp);
            try
            {
                foreach (var point in Ring(4, 1, 0, 0))
                    piece.corners.Add(point);
                var names = new ByCorner { nameCorner = -1 };
                Assert.That(piece.AddHullFaces(ref names), Is.False);
            }
            finally
            {
                piece.Dispose();
            }
        }

        // Flat pyramids, a corner of each a few hundredths of a millimetre off the line between two others: near enough to
        // be in the planes of both faces that meet there, too far to be in the middle of their edge
        static readonly float3[][] kFlatPyramids =
        {
            new[] { new float3(-0.40887782f, -2.90235066f, 0), new float3(-4.03490353f, -0.95112896f, 0), new float3(-4.011154f, -0.9974461f, -0.00140398741f), new float3(-0.4367844f, -2.89828253f, 0), new float3(-4.04386854f, -0.9122627f, 0), new float3(-4.020582f, -0.9588354f, 0) },
            new[] { new float3(-0.412626415f, -2.911598f, 0), new float3(-4.05909729f, -0.9038844f, 0), new float3(-4.034883f, -0.9511084f, -0.00141213834f), new float3(-0.440621853f, -2.90749264f, 0), new float3(-4.06760645f, -0.86478734f, 0), new float3(-4.04386425f, -0.9122713f, 0) },
            new[] { new float3(1.62830234f, 2.05792522f, 0), new float3(-2.3401866f, 3.756332f, 0), new float3(-2.3723073f, 3.72742319f, 0), new float3(1.6060003f, 2.075377f, 0), new float3(-2.38058543f, 3.73086119f, 0), new float3(-2.41236734f, 3.701668f, 0.00226680934f) },
            new[] { new float3(1.62550545f, 2.05121279f, 0), new float3(-2.30812478f, 3.78518772f, 0), new float3(-2.34016752f, 3.756349f, 0), new float3(1.6032753f, 2.068633f, 0), new float3(-2.34883714f, 3.76005864f, 0), new float3(-2.380541f, 3.73093629f, 0.00227211416f) },
            new[] { new float3(1.40560269f, 1.52344656f, 0), new float3(-2.65837741f, 3.46996021f, 0), new float3(-2.69162035f, 3.44004154f, 0), new float3(1.38938677f, 1.53824925f, 0), new float3(-2.694983f, 3.441608f, 0), new float3(-2.7278614f, 3.41143751f, 0.00299683213f) },
        };

        [Test]
        public void ACornerInBothFacesOfAnEdgeButNotOnIt_StillGivesAHull([Values(0, 1, 2, 3, 4)] int index)
        {
            AssertIsTheHullOf(HullOf(kFlatPyramids[index]), kFlatPyramids[index]);
        }
    }
}
