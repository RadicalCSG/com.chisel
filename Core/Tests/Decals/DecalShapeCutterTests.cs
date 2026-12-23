using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Whole meshes cut by polygon decals (DecalShapeCutter), without the CSG: every triangle of a closed mesh is cut, and
    // what comes out is looked at edge by edge, with the positions as they are worked out (doubles, nothing welded)
    [TestFixture]
    public sealed class DecalShapeCutterTests
    {
        struct ListSink : IDecalPieceSink
        {
            public List<(DecalPiece piece, bool inside)> pieces;
            public void Add(in DecalPiece piece, bool inside) => pieces.Add((piece, inside));
        }

        // A mesh as its triangles, counter-clockwise seen from outside; corners at one place are the same floats
        sealed class Mesh
        {
            public readonly List<float3> corners   = new();
            public readonly List<int3>   triangles = new();

            public double3 Corner(int triangle, int corner) => corners[triangles[triangle][corner]];

            public double3 Normal(int triangle) => math.cross(Corner(triangle, 1) - Corner(triangle, 0), Corner(triangle, 2) - Corner(triangle, 0));

            public Mesh Moved(quaternion rotation, float3 offset)
            {
                var moved = new Mesh();
                foreach (var corner in corners)
                    moved.corners.Add(math.mul(rotation, corner) + offset);
                moved.triangles.AddRange(triangles);
                return moved;
            }
        }

        // each side in steps x steps squares
        static Mesh Box(float3 min, float3 max, int steps = 1)
        {
            var mesh  = new Mesh();
            var index = new Dictionary<int3, int>();
            int Corner(int3 at)
            {
                if (!index.TryGetValue(at, out var corner))
                {
                    index.Add(at, corner = mesh.corners.Count);
                    mesh.corners.Add(math.lerp(min, max, (float3)at / steps));
                }
                return corner;
            }
            for (int axis = 0; axis < 3; axis++)
            {
                int u = (axis + 1) % 3, v = (axis + 2) % 3;
                for (int side = 0; side < 2; side++)
                {
                    for (int i = 0; i < steps; i++)
                    {
                        for (int j = 0; j < steps; j++)
                        {
                            int3 At(int a, int b) { var at = new int3(); at[axis] = side * steps; at[u] = a; at[v] = b; return at; }
                            int a = Corner(At(i, j)), b = Corner(At(i + 1, j)), c = Corner(At(i + 1, j + 1)), d = Corner(At(i, j + 1));
                            if (side == 1) { mesh.triangles.Add(new int3(a, b, c)); mesh.triangles.Add(new int3(a, c, d)); }
                            else           { mesh.triangles.Add(new int3(a, c, b)); mesh.triangles.Add(new int3(a, d, c)); }
                        }
                    }
                }
            }
            return mesh;
        }

        static Mesh Sphere(float radius, int rings, int segments)
        {
            var mesh = new Mesh();
            mesh.corners.Add(new float3(0, radius, 0));
            for (int r = 1; r < rings; r++)
            {
                math.sincos(math.PI * r / rings, out var sin, out var cos);
                for (int s = 0; s < segments; s++)
                {
                    math.sincos(2 * math.PI * s / segments, out var sinAround, out var cosAround);
                    mesh.corners.Add(new float3(sin * cosAround, cos, sin * sinAround) * radius);
                }
            }
            mesh.corners.Add(new float3(0, -radius, 0));
            int At(int ring, int segment) => 1 + (ring - 1) * segments + segment % segments;
            var last = mesh.corners.Count - 1;
            for (int s = 0; s < segments; s++)
            {
                mesh.triangles.Add(new int3(0, At(1, s + 1), At(1, s)));
                for (int r = 1; r + 1 < rings; r++)
                {
                    mesh.triangles.Add(new int3(At(r, s), At(r, s + 1), At(r + 1, s + 1)));
                    mesh.triangles.Add(new int3(At(r, s), At(r + 1, s + 1), At(r + 1, s)));
                }
                mesh.triangles.Add(new int3(last, At(rings - 1, s), At(rings - 1, s + 1)));
            }
            return mesh;
        }

        sealed class Decal : IDisposable
        {
            public DecalVolume           volume;
            public NativeList<DecalWall> walls;
            public float2x2[]            edges;
            DecalShapeCutter             cutter = DecalShapeCutter.Create(Allocator.Persistent);

            // facing along its z: down onto what is below it by default
            public Decal(Curve2D shape, float3 position, quaternion rotation, float depth)
            {
                var settings = ChiselDecalSettings.Default;
                settings.size        = new float3(1, 1, depth);
                settings.transparent = false;
                settings.projection  = ChiselDecalProjection.Polygon;
                edges = DecalShapes.Edges(shape);
                var instance = new ChiselDecalInstance
                {
                    entityID         = 1,
                    decalToTree      = float4x4.TRS(position, rotation, new float3(1)),
                    settings         = settings,
                    renderMaterial   = 42,
                    destinationFlags = SurfaceDestinationFlags.Default,
                    edgeCount        = edges.Length
                };
                walls = new NativeList<DecalWall>(edges.Length, Allocator.Persistent);
                using var given = new NativeArray<float2x2>(edges, Allocator.Temp);
                Assert.That(DecalVolume.TryCreate(instance, given, walls, out volume), Is.True, "the decal makes a volume");
                Assert.That(walls.Length, Is.EqualTo(edges.Length));
            }

            public void Dispose()
            {
                walls.Dispose();
                cutter.Dispose();
            }

            public double Area
            {
                get
                {
                    var area = 0.0;
                    foreach (var edge in edges)
                        area += ((double)edge.c0.x * edge.c1.y - (double)edge.c1.x * edge.c0.y) * 0.5;
                    return area;
                }
            }

            // Whether a point is in its volume, and how far from the nearest of its walls and caps it is
            public bool Covers(double3 point, out double clearance)
            {
                clearance = math.min(math.abs(volume.Distance(4, point)), math.abs(volume.Distance(5, point)));
                for (int w = 0; w < walls.Length; w++)
                {
                    var along = walls[w].Along(point);
                    if (along >= -0.01 && along <= walls[w].length + 0.01)
                        clearance = math.min(clearance, math.abs(walls[w].Distance(point)));
                }
                return volume.Distance(4, point) >= 0 && volume.Distance(5, point) >= 0 && DecalWalls.Cover(walls.AsArray(), volume.treeToDecal, point);
            }

            // Every triangle of the mesh cut, as the surface builder does: those outside its bounds are left as they are.
            // divide: whether a triangle's surface takes the decal
            public List<(DecalPiece piece, bool inside, int source)> Cut(Mesh mesh, Func<int, bool> divide = null)
            {
                var found = new List<(DecalPiece piece, bool inside, int source)>();
                var sink  = new ListSink { pieces = new List<(DecalPiece piece, bool inside)>() };
                for (int t = 0; t < mesh.triangles.Count; t++)
                {
                    var piece = new DecalPiece
                    {
                        v0     = new DecalClipVertex { position = mesh.Corner(t, 0), barycentric = new double3(1, 0, 0) },
                        v1     = new DecalClipVertex { position = mesh.Corner(t, 1), barycentric = new double3(0, 1, 0) },
                        v2     = new DecalClipVertex { position = mesh.Corner(t, 2), barycentric = new double3(0, 0, 1) },
                        owner  = -1,
                        region = -1
                    };
                    sink.pieces.Clear();
                    if (!volume.Overlaps(piece.Min, piece.Max))
                        sink.pieces.Add((piece, false));
                    else
                        cutter.Cut(volume, walls.AsArray(), piece, divide == null || divide(t), ref sink);
                    foreach (var (cut, inside) in sink.pieces)
                        found.Add((cut, inside, t));
                }
                return found;
            }
        }

        static double3 Cross(in DecalPiece piece) => math.cross(piece.v1.position - piece.v0.position, piece.v2.position - piece.v0.position);

        static double Height(in DecalPiece piece)
        {
            var longest = math.max(math.distance(piece.v0.position, piece.v1.position),
                                   math.max(math.distance(piece.v1.position, piece.v2.position), math.distance(piece.v2.position, piece.v0.position)));
            return math.length(Cross(piece)) / longest;
        }

        // The cut mesh is as closed as the mesh was: every edge is run once each way, by the positions as they are
        static void AssertClosed(List<(DecalPiece piece, bool inside, int source)> pieces)
        {
            var edges = new Dictionary<(double3, double3), int>();
            foreach (var (piece, _, _) in pieces)
            {
                double3 a = piece.v0.position, b = piece.v1.position, c = piece.v2.position;
                foreach (var edge in new[] { (a, b), (b, c), (c, a) })
                    edges[edge] = edges.TryGetValue(edge, out var count) ? count + 1 : 1;
            }
            int twice = 0, open = 0;
            var example = "";
            foreach (var edge in edges)
            {
                if (edge.Value != 1)
                    twice++;
                else if (!edges.ContainsKey((edge.Key.Item2, edge.Key.Item1)))
                {
                    open++;
                    example = $"{edge.Key.Item1} - {edge.Key.Item2}";
                }
            }
            Assert.That(twice, Is.Zero, "edges run the same way by more than one triangle");
            Assert.That(open, Is.Zero, $"edges with a triangle on one side only, such as {example}");
        }

        // How far a point is from the line through two others
        static double DistanceToLine(double3 point, double3 from, double3 to)
        {
            var along = math.normalize(to - from);
            var offset = point - from;
            return math.length(offset - along * math.dot(offset, along));
        }

        // No piece is flat or turned over, the pieces of a triangle are as large as it together, and a corner of a piece is
        // on a side of its triangle or well away from it: what comes after the cut (the model's weld, the mesh cleanup)
        // takes a corner within kJunctionDistance of an edge for one on it
        static void AssertWhole(Mesh mesh, List<(DecalPiece piece, bool inside, int source)> pieces)
        {
            var areas = new double[mesh.triangles.Count];
            foreach (var (piece, _, source) in pieces)
            {
                var cross = Cross(piece);
                Assert.That(math.dot(cross, mesh.Normal(source)), Is.GreaterThan(0), $"a piece of triangle {source} is turned over");
                Assert.That(Height(piece), Is.GreaterThan(1e-7), $"a piece of triangle {source} is flat");
                areas[source] += math.length(cross);
                foreach (var corner in new[] { piece.v0, piece.v1, piece.v2 })
                {
                    // inside its triangle: none of the triangle's corners is without weight
                    if (math.cmin(corner.barycentric) <= 0)
                        continue;
                    for (int side = 0; side < 3; side++)
                        Assert.That(DistanceToLine(corner.position, mesh.Corner(source, side), mesh.Corner(source, (side + 1) % 3)),
                                    Is.GreaterThan(OutputMeshCleanup.kJunctionDistance * 0.999), $"a corner inside triangle {source} at {corner.position}, beside its side {side}");
                }
            }
            for (int t = 0; t < areas.Length; t++)
            {
                var whole = math.length(mesh.Normal(t));
                Assert.That(areas[t], Is.EqualTo(whole).Within(1e-9 * whole + 1e-12), $"the pieces of triangle {t} together");
            }
        }

        // A piece is inside when the decal covers it; those right on a wall or cap can be either
        static void AssertInside(Decal decal, List<(DecalPiece piece, bool inside, int source)> pieces, Func<int, bool> divide = null)
        {
            foreach (var (piece, inside, source) in pieces)
            {
                var middle  = (piece.v0.position + piece.v1.position + piece.v2.position) / 3.0;
                var covered = decal.Covers(middle, out var clearance);
                if (divide != null && !divide(source))
                    Assert.That(inside, Is.False, $"a piece of triangle {source}, which doesn't take the decal");
                else if (clearance > 2 * OutputMeshCleanup.kJunctionDistance)
                    Assert.That(inside, Is.EqualTo(covered), $"a piece of triangle {source} at {middle}, {clearance} from the decal's sides");
            }
        }

        static double InsideArea(List<(DecalPiece piece, bool inside, int source)> pieces)
        {
            var area = 0.0;
            foreach (var (piece, inside, _) in pieces)
            {
                if (inside)
                    area += math.length(Cross(piece)) * 0.5;
            }
            return area;
        }

        static readonly quaternion kDown = quaternion.LookRotation(new float3(0, -1, 0), new float3(0, 0, 1));

        static Curve2D Polygon(int count, float radius)
        {
            var corners = new float2[count];
            for (int i = 0; i < count; i++)
            {
                math.sincos(i * 2 * math.PI / count, out var sin, out var cos);
                corners[i] = new float2(cos, sin) * radius;
            }
            return DecalShapes.Shape(corners);
        }

        // 2 * its corners inside + the triangle's three - 2: no triangulation of those points has fewer
        [Test]
        public void ARoundShapeInsideOneTriangle_TakesAsFewTrianglesAsItsCornersNeed([Values(3, 8, 32, 64)] int count)
        {
            var mesh = new Mesh();
            mesh.corners.AddRange(new[] { new float3(-5, 0, -4), new float3(0, 0, 6), new float3(5, 0, -4) });
            mesh.triangles.Add(new int3(0, 1, 2));
            using var decal = new Decal(Polygon(count, 1), new float3(0.1f, 0, 0.3f), kDown, 1);
            var pieces = decal.Cut(mesh);
            AssertWhole(mesh, pieces);
            AssertInside(decal, pieces);
            Assert.That(pieces.Count, Is.EqualTo(2 * count + 3 - 2));
            Assert.That(pieces.FindAll(piece => piece.inside).Count, Is.EqualTo(count - 2));
            // as large as the shape, turned by a transformation of floats
            Assert.That(InsideArea(pieces), Is.EqualTo(decal.Area).Within(1e-6));
        }

        static IEnumerable<TestCaseData> Shapes()
        {
            float2[] Square(float min, float max) => new[] { new float2(min, min), new float2(max, min), new float2(max, max), new float2(min, max) };
            yield return new TestCaseData(DecalShapes.Shape(new float2(-0.9f, -1.1f), new float2(1.1f, -1.1f), new float2(1.1f, -0.1f), new float2(0.1f, -0.1f),
                                                            new float2(0.1f, 0.9f), new float2(-0.9f, 0.9f))).SetName("{m}(an L)");
            yield return new TestCaseData(DecalShapes.Shape(Square(-1, 1)).WithOutline(DecalShapes.Points(Square(-0.4f, 0.5f)), ShapeOperation.Subtractive)).SetName("{m}(a hole)");
            yield return new TestCaseData(DecalShapes.Shape(Square(-1, 0.2f)).WithOutline(DecalShapes.Points(Square(-0.3f, 1.1f)), ShapeOperation.Additive)).SetName("{m}(overlapping)");
            yield return new TestCaseData(new Curve2D(DecalShapes.Round(new float2(0.1f, -0.1f), 1)).WithOutline(DecalShapes.Round(new float2(0.3f, 0.2f), 0.4f), ShapeOperation.Subtractive))
                .SetName("{m}(round with a round hole)");
            yield return new TestCaseData(DecalShapes.Shape(Square(-1.2f, -0.2f)).WithOutline(DecalShapes.Points(Square(0.1f, 1.3f)), ShapeOperation.Additive)).SetName("{m}(two apart)");
        }

        // On a surface square to the decal's direction, what is inside is as large as the shape; a point of it moves at
        // most kJunctionDistance to a corner of the mesh
        [TestCaseSource(nameof(Shapes))]
        public void OnAFlatSurface_TheShapeCoversItsOwnArea(Curve2D shape)
        {
            foreach (var steps in new[] { 1, 2, 7 })
            {
                var mesh = Box(new float3(-3, -1, -3), new float3(3, 0, 3), steps);
                using var decal = new Decal(shape, new float3(0.13f, 0, 0.07f), math.mul(kDown, quaternion.RotateZ(0.3f)), 0.5f);
                var pieces = decal.Cut(mesh);
                AssertClosed(pieces);
                AssertWhole(mesh, pieces);
                AssertInside(decal, pieces);
                Assert.That(InsideArea(pieces), Is.EqualTo(decal.Area).Within(0.02), $"{steps} squares a side");
            }
        }

        static Mesh MeshOf(int kind)
        {
            switch (kind)
            {
                case 0:  return Box(new float3(-2, -1, -2), new float3(2, 0, 2));
                case 1:  return Box(new float3(-2, -1, -2), new float3(2, 0, 2), 5);
                case 2:  return Sphere(1.5f, 8, 12).Moved(quaternion.identity, new float3(0, -1.3f, 0));
                default: return Sphere(2.5f, 24, 36).Moved(quaternion.Euler(0.3f, 0.2f, 0.1f), new float3(0, -2.4f, 0));
            }
        }

        // Shapes with curves, holes and outlines that overlap, at random over meshes with flat and round sides, turned
        // every way: the cut mesh is closed, whole, and inside where the decal covers it
        [Test]
        public void RandomShapesOverAMesh_LeaveItClosedAndWhole([Values(0, 1, 2, 3)] int kind, [Range(0, 49)] int seed)
        {
            var random   = new Unity.Mathematics.Random((uint)(seed * 6151 + kind * 977 + 17));
            var mesh     = MeshOf(kind).Moved(random.NextQuaternionRotation(), random.NextFloat3(-3, 3));
            var toMesh   = float4x4.identity;
            var facing   = math.normalize(new float3(random.NextFloat(-0.5f, 0.5f), -1, random.NextFloat(-0.5f, 0.5f)));
            var rotation = math.mul(quaternion.LookRotation(facing, new float3(0, 0, 1)), quaternion.RotateZ(random.NextFloat(0, 6.28f)));
            var position = new float3(random.NextFloat(-2, 2), random.NextFloat(-0.4f, 0.2f), random.NextFloat(-2, 2));
            // where the mesh is: its own corners say
            var middle = float3.zero;
            foreach (var corner in mesh.corners)
                middle += corner / mesh.corners.Count;
            using var decal = new Decal(DecalShapes.Random(ref random), middle + new float3(0, kind < 2 ? 0.5f : 1.4f, 0) + position, rotation, random.NextFloat(0.5f, 3));
            var pieces = decal.Cut(mesh);
            AssertClosed(pieces);
            AssertWhole(mesh, pieces);
            AssertInside(decal, pieces);
        }

        // Surfaces that don't take the decal get no lines across them, but still meet those that do
        [Test]
        public void SurfacesThatDontTakeTheDecal_StillMeetThoseThatDo([Values(1, 3)] int kind, [Range(0, 19)] int seed)
        {
            var random = new Unity.Mathematics.Random((uint)(seed * 3331 + kind * 71 + 5));
            var mesh   = MeshOf(kind);
            var takes  = new bool[mesh.triangles.Count];
            for (int t = 0; t < takes.Length; t++)
                takes[t] = random.NextBool();
            var rotation = math.mul(kDown, quaternion.RotateZ(random.NextFloat(0, 6.28f)));
            using var decal = new Decal(DecalShapes.Random(ref random), new float3(random.NextFloat(-1, 1), kind == 1 ? 0.2f : 0, random.NextFloat(-1, 1)), rotation, 2);
            var pieces = decal.Cut(mesh, t => takes[t]);
            AssertClosed(pieces);
            AssertWhole(mesh, pieces);
            AssertInside(decal, pieces, t => takes[t]);
        }

        // The sides of a box under a decal that points straight down run along its direction: a wall crosses them in a
        // line, and they meet the top where it does
        [Test]
        public void SurfacesAlongTheDecalsDirection_AreCutToo([Range(0, 19)] int seed)
        {
            var random = new Unity.Mathematics.Random((uint)(seed * 911 + 29));
            var mesh   = Box(new float3(-1, -1, -1), new float3(1, 0, 1), seed % 3 + 1);
            using var decal = new Decal(DecalShapes.Random(ref random), new float3(random.NextFloat(-1, 1), 0, random.NextFloat(-1, 1)),
                                        math.mul(kDown, quaternion.RotateZ(random.NextFloat(0, 6.28f))), random.NextFloat(0.4f, 1.5f));
            var pieces = decal.Cut(mesh);
            AssertClosed(pieces);
            AssertWhole(mesh, pieces);
            AssertInside(decal, pieces);
        }

        // A decal drawn onto the corners of a surface: its shape ends where the surface does, to within what a float
        // transformation keeps. The surface isn't cut, and all of it is inside
        [Test]
        public void AShapeOnTheCornersOfASurface_TakesAllOfIt_WithoutCuttingIt([Values(0f, 0.37f, 1.1f)] float turn)
        {
            var rotation = quaternion.Euler(0.4f, turn, 0.2f);
            var offset   = new float3(12.3f, -4.56f, 7.89f);
            var mesh     = Box(new float3(-1, -1, -1), new float3(1, 0, 1)).Moved(rotation, offset);
            var shape    = DecalShapes.Shape(new float2(-1, -1), new float2(1, -1), new float2(1, 1), new float2(-1, 1));
            using var decal = new Decal(shape, math.mul(rotation, new float3(0, 0, 0)) + offset, math.mul(rotation, kDown), 0.5f);
            var pieces = decal.Cut(mesh);
            AssertClosed(pieces);
            AssertWhole(mesh, pieces);
            // each of the sides' eight triangles in three, by the one line where the decal's depth ends
            Assert.That(pieces.Count, Is.EqualTo(mesh.triangles.Count + 8 * 2), "only the sides are cut");
            Assert.That(InsideArea(pieces), Is.EqualTo(4 + 8 * 0.25).Within(1e-3), "the top, and the sides as deep as the decal");
        }

        // A shape with a side along an edge of the surface and its corners on that edge
        [Test]
        public void AShapeWithASideAlongAnEdge_EndsOnTheEdge()
        {
            var mesh  = Box(new float3(-2, -1, -2), new float3(2, 0, 2));
            var shape = DecalShapes.Shape(new float2(-0.5f, 0), new float2(0.5f, 0), new float2(0.5f, 1), new float2(-0.5f, 1));
            // its lower side on the box's edge at z = 2, turned so that it is the top's edge exactly but for rounding
            using var decal = new Decal(shape, new float3(0.25f, 0, 2), math.mul(kDown, quaternion.RotateZ(math.PI)), 0.5f);
            var pieces = decal.Cut(mesh);
            AssertClosed(pieces);
            AssertWhole(mesh, pieces);
            Assert.That(InsideArea(pieces.FindAll(piece => math.abs(Cross(piece.piece).y) > 1e-6)), Is.EqualTo(1).Within(1e-3), "on the top");
        }
    }
}
