using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // The geometry decals are made of (Documentation~/Design/Decals.md): the volume, the projection, and cutting
    // surface triangles by the volume. Pure functions, no CSG.
    public sealed class DecalClippingTests
    {
        const double kAreaTolerance = 1e-9;

        struct ListSink : IDecalPieceSink
        {
            public List<(DecalPiece piece, bool inside)> pieces;
            public void Add(in DecalPiece piece, bool inside) => pieces.Add((piece, inside));
        }

        static ChiselDecalInstance Decal(float3 size, float4x4 decalToTree, bool transparent = true,
                                         ChiselDecalProjection projection = ChiselDecalProjection.Orthographic,
                                         float fieldOfView = 30, float maxAngle = 180)
        {
            var settings = ChiselDecalSettings.Default;
            settings.size        = size;
            settings.transparent = transparent;
            settings.projection  = projection;
            settings.fieldOfView = fieldOfView;
            settings.maxAngle    = maxAngle;
            return new ChiselDecalInstance
            {
                entityID         = 1,
                decalToTree      = decalToTree,
                settings         = settings,
                renderMaterial   = 42,
                destinationFlags = SurfaceDestinationFlags.Default
            };
        }

        static DecalVolume Volume(ChiselDecalInstance instance)
        {
            Assert.That(DecalVolume.TryCreate(instance, out var volume), Is.True, "the decal should make a volume");
            return volume;
        }

        // Two surfaces meeting on the X axis at an angle, a piece of one decal on each, lifted: both end on one line, as far
        // above either surface. Away from the edge each is lifted straight up
        [Test]
        public void TwoJoinedPieces_LiftedOffTheirSurfaces_MeetAtTheirEdge([Values(30, 60, 90, 120, 150, 175)] float solidAngle)
        {
            const double offset = 0.01;
            var turned  = math.radians(180 - solidAngle);
            var up      = new float3(0, 1, 0);
            var normal  = new float3(0, math.cos(turned), math.sin(turned));
            // the second surface goes down from the edge, the first back from it
            var first   = Decal(new float3(2, 2, 1), new float4x4(new float4(1, 0, 0, 0), new float4(0, 0, -1, 0), new float4(-up, 0), new float4(5, 6, 7, 1)));
            var across  = new float3(0, -math.sin(turned), math.cos(turned));
            var second  = Decal(new float3(2, 2, 1), new float4x4(new float4(1, 0, 0, 0), new float4(across, 0), new float4(-normal, 0), new float4(5, 6, 7, 1)));
            first.joins.fold  = math.mul(normal, new float3x3(first.decalToTree));
            second.joins.fold = math.mul(up, new float3x3(second.decalToTree));

            var edge = new double3(5.5, 6, 7);
            var a = Volume(first).Lift(edge, up, offset);
            var b = Volume(second).Lift(edge, normal, offset);
            Assert.That(math.distance(a, b), Is.LessThan(1e-6), $"{a} and {b}");
            Assert.That(math.dot(a, up), Is.EqualTo(offset).Within(1e-6));
            Assert.That(math.dot(a, normal), Is.EqualTo(offset).Within(1e-6));
            Assert.That(math.distance(Volume(first).Lift(edge - new double3(0, 0, 0.1), up, offset), new double3(0, offset, 0)), Is.LessThan(1e-9));
        }

        static DecalVolume UnitBox(bool transparent = true) => Volume(Decal(new float3(1, 1, 1), float4x4.identity, transparent));

        static DecalPiece Triangle(double3 a, double3 b, double3 c)
        {
            return new DecalPiece
            {
                v0 = new DecalClipVertex { position = a, barycentric = new double3(1, 0, 0) },
                v1 = new DecalClipVertex { position = b, barycentric = new double3(0, 1, 0) },
                v2 = new DecalClipVertex { position = c, barycentric = new double3(0, 0, 1) },
                owner  = -1,
                region = -1
            };
        }

        static double Area(in DecalPiece piece)
        {
            return math.length(math.cross(piece.v1.position - piece.v0.position, piece.v2.position - piece.v0.position)) * 0.5;
        }

        static double3 Normal(in DecalPiece piece)
        {
            return math.cross(piece.v1.position - piece.v0.position, piece.v2.position - piece.v0.position);
        }

        static List<(DecalPiece piece, bool inside)> Split(in DecalVolume volume, in DecalPiece triangle)
        {
            var sink = new ListSink { pieces = new List<(DecalPiece, bool)>() };
            var split = DecalClipping.Split(volume, triangle, ref sink, out var failure);
            var corners = $"{triangle.v0.position} {triangle.v1.position} {triangle.v2.position}";
            Assert.That(split, Is.True, () => $"the split failed ({failure}) for the triangle {corners}");
            return sink.pieces;
        }

        // The pieces must cover the triangle exactly, keep its winding, and lie on the side of the volume they say
        static void AssertValidSplit(in DecalVolume volume, in DecalPiece triangle, List<(DecalPiece piece, bool inside)> pieces,
                                     out double insideArea)
        {
            insideArea = 0;
            var total = 0.0;
            var normal = Normal(triangle);
            foreach (var (piece, inside) in pieces)
            {
                var area = Area(piece);
                total += area;
                Assert.That(math.dot(Normal(piece), normal), Is.GreaterThan(0), "a piece is turned over");
                var center = (piece.v0.position + piece.v1.position + piece.v2.position) / 3.0;
                if (inside)
                {
                    insideArea += area;
                    Assert.That(volume.Contains(piece.v0.position) && volume.Contains(piece.v1.position) && volume.Contains(piece.v2.position),
                                Is.True, "an inside piece reaches outside the volume");
                } else
                    Assert.That(volume.Contains(center) && !OnBoundary(volume, center), Is.False, "an outside piece has its center inside the volume");

                // Every point keeps the barycentric of where it is in the triangle
                foreach (var vertex in new[] { piece.v0, piece.v1, piece.v2 })
                {
                    var b = vertex.barycentric;
                    var expected = b.x * triangle.v0.position + b.y * triangle.v1.position + b.z * triangle.v2.position;
                    Assert.That(math.distance(expected, vertex.position), Is.LessThan(1e-9), "a point lost its barycentric");
                }
            }
            Assert.That(total, Is.EqualTo(Area(triangle)).Within(kAreaTolerance + 1e-9 * Area(triangle)), "the pieces don't cover the triangle");
        }

        // A side of the volume half a millimeter from a corner: the cut puts no point that close to it, the mesh cleanup
        // would take the two for one on one side of the edge and not the other
        [Test]
        public void ASideJustPastACorner_PutsNoPointNextToIt()
        {
            var volume   = UnitBox(transparent: false);
            var corner   = new double3(0.5005, 0.1, 0.2);
            var triangle = Triangle(corner, new double3(-0.3, 0.1, -0.4), new double3(-0.2, 0.1, 0.45));
            foreach (var (piece, _) in Split(volume, triangle))
            {
                foreach (var vertex in new[] { piece.v0, piece.v1, piece.v2 })
                {
                    var apart = math.distance(vertex.position, corner);
                    Assert.That(apart == 0 || apart >= OutputMeshCleanup.kJunctionDistance, Is.True, $"a point {apart} from the corner");
                }
            }
        }

        // Where a cut fails the piece is kept whole, but with the points a cut puts on its edges: the piece across each
        // edge, cut, meets it there instead of at a T-junction
        [Test]
        public void APieceLeftUncutWhereACutFailed_HasTheCutsEdgePoints()
        {
            var volume   = UnitBox(transparent: false);
            var triangle = Triangle(new double3(-1.2, 0.1, -1), new double3(1.3, 0.1, -0.9), new double3(0.2, 0.1, 1.4));
            triangle.owner = 3;
            var cut  = Split(volume, triangle);
            var sink = new ListSink { pieces = new List<(DecalPiece, bool)>() };
            Assert.That(DecalClipping.KeepWithEdgePoints(volume, triangle, ref sink), Is.True);
            var pieces = sink.pieces;

            var piecePoints = new HashSet<double3>();
            var area = 0.0;
            foreach (var (piece, inside) in pieces)
            {
                Assert.That(inside, Is.False, "kept as it is, not taken by the decal");
                Assert.That(piece.owner, Is.EqualTo(3), "kept by whoever had it");
                Assert.That(math.dot(Normal(piece), Normal(triangle)), Is.GreaterThan(0), "a piece is turned over");
                area += Area(piece);
                piecePoints.Add(piece.v0.position); piecePoints.Add(piece.v1.position); piecePoints.Add(piece.v2.position);
            }
            Assert.That(area, Is.EqualTo(Area(triangle)).Within(kAreaTolerance), "the kept pieces don't cover the triangle");

            // every point the cut put on one of the triangle's edges
            var onEdges = 0;
            foreach (var (piece, _) in cut)
            {
                foreach (var vertex in new[] { piece.v0, piece.v1, piece.v2 })
                {
                    if (math.cmin(vertex.barycentric) > 1e-9)
                        continue;
                    onEdges++;
                    Assert.That(piecePoints.Contains(vertex.position), Is.True, $"the cut's edge point {vertex.position} is missing");
                }
            }
            Assert.That(onEdges, Is.GreaterThan(3), "the volume should cross the triangle's edges");
        }

        static bool OnBoundary(in DecalVolume volume, double3 point)
        {
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                if (math.abs(volume.Distance(i, point)) <= DecalVolume.kPlaneEpsilon)
                    return true;
            }
            return false;
        }

        #region Volume
        [Test]
        public void UnitBox_ContainsWhatIsInsideIt()
        {
            var volume = UnitBox();
            Assert.That(volume.Contains(new double3(0, 0, 0)), Is.True);
            Assert.That(volume.Contains(new double3(0.49, -0.49, 0.49)), Is.True);
            Assert.That(volume.Contains(new double3(0.5, 0.5, 0.5)), Is.True, "the boundary is inside");
            Assert.That(volume.Contains(new double3(0.51, 0, 0)), Is.False);
            Assert.That(volume.Contains(new double3(0, 0, -0.51)), Is.False);
            for (int i = 0; i < DecalPlanes.kCount; i++)
                Assert.That(math.length(volume.planes[i].xyz), Is.EqualTo(1.0).Within(1e-12));
            Assert.That(volume.boundsMin, Is.EqualTo(new float3(-0.5f) - (float)DecalVolume.kPlaneEpsilon));
        }

        [Test]
        public void Decal_WithoutMaterialOrSizeOrInverse_MakesNoVolume()
        {
            var noMaterial = Decal(new float3(1), float4x4.identity);
            noMaterial.renderMaterial = 0;
            Assert.That(DecalVolume.TryCreate(noMaterial, out _), Is.False);

            var flat = Decal(new float3(1, 1, 0), float4x4.identity);
            Assert.That(DecalVolume.TryCreate(flat, out _), Is.False);

            var squashed = Decal(new float3(1), float4x4.Scale(1, 1, 0));
            Assert.That(DecalVolume.TryCreate(squashed, out _), Is.False);

            var hidden = Decal(new float3(1), float4x4.identity);
            hidden.destinationFlags = SurfaceDestinationFlags.Collidable;
            Assert.That(DecalVolume.TryCreate(hidden, out _), Is.False, "a material that isn't rendered draws nothing");
        }

        [Test]
        public void OrthographicImage_SpansTheBox_AtEveryDepth()
        {
            var volume = Volume(Decal(new float3(2, 4, 1), float4x4.identity));
            Assert.That(volume.ProjectImage(new double3(0, 0, 0)), Is.EqualTo(new double2(0.5, 0.5)));
            Assert.That(volume.ProjectImage(new double3(1, 2, 0.4)), Is.EqualTo(new double2(1, 1)));
            Assert.That(volume.ProjectImage(new double3(-1, -2, -0.4)), Is.EqualTo(new double2(0, 0)));
            Assert.That(volume.ProjectImage(new double3(0.5, -1, 0.3)), Is.EqualTo(new double2(0.75, 0.25)));
        }

        [Test]
        public void UVScaleAndOffset_MapTheImage()
        {
            var instance = Decal(new float3(1), float4x4.identity);
            instance.settings.uvScale  = new float2(-1, 2);
            instance.settings.uvOffset = new float2(1, 0.5f);
            var volume = Volume(instance);
            Assert.That(volume.ProjectUV(new double3(-0.5, -0.5, 0)), Is.EqualTo(new float2(1, 0.5f)));
            Assert.That(volume.ProjectUV(new double3(0.5, 0.5, 0)), Is.EqualTo(new float2(0, 2.5f)));
        }

        // A quarter turn counter-clockwise: the image's lower left corner is at the decal's lower right, its lower right
        // at the decal's upper right
        [Test]
        public void AnImageTurnedLeft_IsTurnedCounterclockwise()
        {
            var instance = Decal(new float3(1), float4x4.identity);
            instance.settings.imageTurns = 1;
            var volume = Volume(instance);
            Assert.That(volume.ProjectUV(new double3(0.5, -0.5, 0)), Is.EqualTo(new float2(0, 0)));
            Assert.That(volume.ProjectUV(new double3(0.5, 0.5, 0)), Is.EqualTo(new float2(1, 0)));
            Assert.That(volume.ProjectUV(new double3(-0.5, 0.5, 0)), Is.EqualTo(new float2(1, 1)));

            instance.settings.imageTurns = 3;
            Assert.That(Volume(instance).ProjectUV(new double3(-0.5, 0.5, 0)), Is.EqualTo(new float2(0, 0)), "turned right, the lower left is at the upper left");
        }

        // Skewed 45 degrees along x, the image's sides lean: its corners are on the parallelogram, and so is its volume
        [Test]
        public void ASkewedDecal_HasAParallelogramFrame()
        {
            var instance = Decal(new float3(1), float4x4.identity);
            instance.settings.skew = new float2(45, 0);
            var volume = Volume(instance);
            Assert.That(math.distance(volume.ProjectUV(new double3(-1, -0.5, 0)), new float2(0, 0)), Is.LessThan(1e-5f));
            Assert.That(math.distance(volume.ProjectUV(new double3( 1,  0.5, 0)), new float2(1, 1)), Is.LessThan(1e-5f));
            Assert.That(math.distance(volume.ProjectUV(new double3( 0.5, 0.5, 0)), new float2(0.5f, 1)), Is.LessThan(1e-5f), "the top edge's middle");
            Assert.That(volume.Contains(new double3(0.9, 0.45, 0)), Is.True, "inside the leaning side");
            Assert.That(volume.Contains(new double3(-0.9, 0.45, 0)), Is.False, "outside the other leaning side");
            Assert.That(volume.boundsMax.x, Is.EqualTo(1).Within(1e-3f));

            instance.settings.skew = new float2(0, 45);
            Assert.That(math.distance(Volume(instance).ProjectUV(new double3(0.5, 1, 0)), new float2(1, 1)), Is.LessThan(1e-5f), "skewed along y, the top and bottom lean");
        }

        // An omni-directional decal 0.3 above a floor, reaching half a meter: the floor's plane is reached from above, not
        // from below, and not with the decal 0.6 above it - unless its reach is a cube turned so its corner points down
        [Test]
        public void AnOmniDecal_ReachesThePlanesPassingWithinItsReach()
        {
            var instance = Decal(new float3(0.5f, 0.5f, 1), float4x4.identity, projection: ChiselDecalProjection.Omni);
            instance.settings.center = new float3(0, 0.3f, 0);
            var floor = new double4(0, 1, 0, 0);
            Assert.That(Volume(instance).Reaches(floor), Is.True);
            Assert.That(Volume(instance).Reaches(-floor), Is.False, "the center is behind it");

            instance.settings.center = new float3(0, 0.6f, 0);
            Assert.That(Volume(instance).Reaches(floor), Is.False, "beyond the sphere");

            instance.settings.reach = ChiselDecalReach.Cube;
            instance.decalToTree    = float4x4.RotateZ(math.radians(45));
            instance.settings.center = new float3(0.6f * math.sin(math.radians(45)), 0.6f * math.cos(math.radians(45)), 0);
            Assert.That(Volume(instance).Reaches(floor), Is.True, "the turned cube's edge reaches 0.71 down");
        }

        // On a surface, an omni-directional decal is its whole image laid flat round the point under its center
        [Test]
        public void AnOmniDecal_OnASurface_IsItsImageRoundThePointUnderItsCenter()
        {
            var lookingDown = new float4x4(new float4(1, 0, 0, 0), new float4(0, 0, 1, 0), new float4(0, -1, 0, 0), new float4(1, 0.3f, 2, 1));
            var surface = OnSurface(lookingDown, new double3(0, 1, 0), new double3(5, 0, 5));
            Assert.That(surface.IsOmni, Is.False);
            Assert.That(math.distance(surface.ProjectUV(new double3(1, 0, 2)), new float2(0.5f, 0.5f)), Is.LessThan(1e-5f));
            Assert.That(math.distance(surface.ProjectUV(new double3(1.25, 0, 2.25)), new float2(1, 1)), Is.LessThan(1e-5f));
            Assert.That(surface.Contains(new double3(1.2, 0, 2.2)), Is.True);
            Assert.That(surface.Contains(new double3(1.3, 0, 2)), Is.False, "past the image's side");
            Assert.That(surface.Accepts(new double3(0, 1, 0), new double3(1, 0, 2)), Is.True);
        }

        static DecalVolume OnSurface(float4x4 decalToTree, double3 normal, double3 pointOnPlane)
        {
            return Volume(Decal(new float3(0.5f, 0.5f, 2), decalToTree, projection: ChiselDecalProjection.Omni)).OnSurface(normal, pointOnPlane);
        }

        // Which way the image's right and up lie in the tree
        static void ImageAxes(DecalVolume volume, out float3 right, out float3 up)
        {
            var origin = volume.ProjectUV(double3.zero);
            var x = volume.ProjectUV(new double3(1, 0, 0)) - origin;
            var y = volume.ProjectUV(new double3(0, 1, 0)) - origin;
            var z = volume.ProjectUV(new double3(0, 0, 1)) - origin;
            right = math.normalizesafe(new float3(x.x, y.x, z.x));
            up    = math.normalizesafe(new float3(x.y, y.y, z.y));
        }

        [Test]
        public void AnOmniDecal_OnASurfaceItFaces_LiesAsAnOrthographicOne([Values] bool mirrored)
        {
            var random = new Random(11);
            for (int i = 0; i < 100; i++)
            {
                var decalToTree = float4x4.TRS(random.NextFloat3(-5, 5), random.NextQuaternionRotation(), new float3(mirrored ? -2 : 2, 0.5f, 3));
                var forward     = math.normalize(decalToTree.c2.xyz);
                var onSurface   = OnSurface(decalToTree, -forward, decalToTree.c3.xyz + forward * 0.2f);
                var straight    = Volume(Decal(new float3(0.5f, 0.5f, 2), decalToTree));
                var point       = math.transform(decalToTree, random.NextFloat3(-0.25f, 0.25f));
                Assert.That(math.distance(onSurface.ProjectUV(point), straight.ProjectUV(point)), Is.LessThan(1e-4f), $"decal {i}");
            }
        }

        // An upright decal facing a wall: upright on the walls beside and behind it too, and folded round its lower or upper
        // side on the floor and ceiling. Surfaces are a hair off, as after a rotation, which may not turn the image
        [TestCase( 0,  0, -1,   1, 0,  0,   0, 1,  0, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(the wall it faces)")]
        [TestCase( 0,  0,  1,  -1, 0,  0,   0, 1,  0, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(behind it)")]
        [TestCase( 1,  0,  0,   0, 0,  1,   0, 1,  0, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(to its left)")]
        [TestCase(-1,  0,  0,   0, 0, -1,   0, 1,  0, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(to its right)")]
        [TestCase( 0,  1,  0,   1, 0,  0,   0, 0,  1, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(the floor)")]
        [TestCase( 0, -1,  0,   1, 0,  0,   0, 0, -1, TestName = "AnOmniDecal_ReadsTheSameOnEverySide(the ceiling)")]
        public void AnOmniDecal_ReadsTheSameOnEverySide(float nx, float ny, float nz, float rx, float ry, float rz, float ux, float uy, float uz)
        {
            var random = new Random(5);
            for (int i = 0; i < 50; i++)
            {
                var normal = math.normalize(new double3(nx, ny, nz) + random.NextDouble3(-1e-5, 1e-5));
                ImageAxes(OnSurface(float4x4.identity, normal, -normal * 0.2), out var right, out var up);
                Assert.That(math.distance(right, new float3(rx, ry, rz)), Is.LessThan(1e-3f), $"its right is {right}");
                Assert.That(math.distance(up, new float3(ux, uy, uz)), Is.LessThan(1e-3f), $"its up is {up}");
            }
        }

        // Whichever way the surface faces and the decal is turned or sheared, the image isn't mirrored
        [Test]
        public void AnOmniDecal_IsNeverMirrored()
        {
            var random = new Random(3);
            for (int i = 0; i < 1000; i++)
            {
                var sheared = math.mul(float4x4.Scale(random.NextFloat3(0.5f, 2)), new float4x4(random.NextQuaternionRotation(), random.NextFloat3(-5, 5)));
                var normal  = (double3)random.NextFloat3Direction();
                ImageAxes(OnSurface(sheared, normal, double3.zero), out var right, out var up);
                Assert.That(math.dot(math.cross(up, right), (float3)normal), Is.GreaterThan(0.999f), $"decal {i}");
            }
        }

        // A mapping turned with TurnMapping gives the same image coordinates as the mapping, turned
        [Test]
        public void ATurnedMapping_IsTheMappingTurned()
        {
            var random = new Random(7);
            for (int i = 0; i < 100; i++)
            {
                var scale  = random.NextFloat2(-3, 3);
                var offset = random.NextFloat2(-3, 3);
                var turns  = random.NextInt(0, 4);
                var p      = random.NextFloat2();
                ChiselDecalSettings.TurnMapping(scale, offset, turns, out var turnedScale, out var turnedOffset);
                var expected = ChiselDecalSettings.TurnImage(offset + scale * p, turns);
                var actual   = turnedOffset + turnedScale * ChiselDecalSettings.TurnImage(p, turns);
                Assert.That(math.distance(actual, expected), Is.LessThan(1e-5f), $"{turns} turns, {scale} {offset} at {p}");
            }
        }

        [Test]
        public void TransformedDecal_MatchesItsTransformation()
        {
            var decalToTree = float4x4.TRS(new float3(3, -2, 5), quaternion.EulerXYZ(0.3f, 1.1f, -0.7f), new float3(2, 0.5f, 3));
            var volume = Volume(Decal(new float3(1, 1, 1), decalToTree));
            var random = new Random(7);
            for (int i = 0; i < 200; i++)
            {
                var local  = random.NextFloat3(-0.7f, 0.7f);
                var tree   = math.transform(decalToTree, local);
                var inside = math.all(math.abs(local) <= 0.5f);
                var nearBoundary = math.any(math.abs(math.abs(local) - 0.5f) < 1e-3f);
                if (!nearBoundary)
                    Assert.That(volume.Contains(tree), Is.EqualTo(inside), $"local {local}");
                var image = volume.ProjectImage(tree);
                Assert.That(image.x, Is.EqualTo(local.x + 0.5).Within(1e-5));
                Assert.That(image.y, Is.EqualTo(local.y + 0.5).Within(1e-5));
            }
        }

        [Test]
        public void PerspectiveImage_HasTheBoxSizeAtItsCenter_AndGrowsWithDepth()
        {
            var volume = Volume(Decal(new float3(2, 2, 2), float4x4.identity, projection: ChiselDecalProjection.Perspective, fieldOfView: 90));
            // fov 90 with a half height of 1: the apex is 1 behind the center plane, at z = -1
            Assert.That(volume.focal, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(volume.ProjectImage(new double3(1, 1, 0)).x, Is.EqualTo(1.0).Within(1e-12));
            // Twice as far from the apex, the image is twice as large
            Assert.That(volume.ProjectImage(new double3(2, 0, 1)).x, Is.EqualTo(1.0).Within(1e-12));
            Assert.That(volume.Contains(new double3(1.9, 1.9, 1)), Is.True, "the far face is wider");
            Assert.That(volume.Contains(new double3(1.1, 0, 0)), Is.False);
            // The near face (z = -1) would sit on the apex; it is moved just in front of it
            Assert.That(volume.Contains(new double3(0, 0, -0.9)), Is.True);
            Assert.That(volume.Contains(new double3(0.2, 0, -0.9)), Is.False, "near the apex the frustum is narrow");
        }

        [Test]
        public void EverySurfaceInTheBox_TakesTheDecal_WithoutAnAngleLimit()
        {
            var volume = UnitBox();
            // A floor at the bottom of the box, facing up at the center
            Assert.That(volume.Accepts(new double3(0, 1, 0), new double3(0, -0.4, 0)), Is.True);
            // Its underside: without an angle limit, a surface facing away takes it as well
            Assert.That(volume.Accepts(new double3(0, -1, 0), new double3(0, -0.4, 0)), Is.True);
            // A surface through the center faces it either way
            Assert.That(volume.Accepts(new double3(0, -1, 0), new double3(0, 0, 0)), Is.True);
            // Without an angle limit a wall at the side takes it too
            Assert.That(volume.Accepts(new double3(-1, 0, 0), new double3(0.4, 0, 0)), Is.True);
        }

        [Test]
        public void AngleLimit_SkipsSteepSurfaces()
        {
            // Projecting along +Z: a surface facing -Z faces the projector
            var volume = Volume(Decal(new float3(1), float4x4.identity, maxAngle: 45));
            Assert.That(volume.Accepts(new double3(0, 0, -1), new double3(0, 0, 0.4)), Is.True);
            Assert.That(volume.Accepts(math.normalize(new double3(0, 0.5, -1)), new double3(0, 0, 0)), Is.True);
            Assert.That(volume.Accepts(math.normalize(new double3(0, 1.5, -1)), new double3(0, 0, 0)), Is.False);
            Assert.That(volume.Accepts(new double3(-1, 0, 0), new double3(0.4, 0, 0)), Is.False);
        }

        [Test]
        public void DestinationFlags_FollowTheSurface()
        {
            var transparent = UnitBox(transparent: true);
            var opaque      = UnitBox(transparent: false);
            var surface     = SurfaceDestinationFlags.Default;
            Assert.That(transparent.GetDestinationFlags(surface),
                        Is.EqualTo(SurfaceDestinationFlags.RenderShadowsReceiving | SurfaceDestinationFlags.ExcludedFromGlobalIllumination),
                        "a transparent decal neither casts shadows nor collides, so it is out of the baked lighting too");
            Assert.That(opaque.GetDestinationFlags(surface), Is.EqualTo(SurfaceDestinationFlags.Default & ~SurfaceDestinationFlags.Collidable),
                        "an opaque decal stands in for the surface it replaces, baked lighting and all, but the collider keeps the surface");
            Assert.That(opaque.GetDestinationFlags(SurfaceDestinationFlags.Renderable),
                        Is.EqualTo(SurfaceDestinationFlags.Renderable | SurfaceDestinationFlags.ExcludedFromGlobalIllumination),
                        "a surface that casts no shadows keeps the decal out of the bake as well");
            Assert.That(opaque.GetDestinationFlags(SurfaceDestinationFlags.Collidable), Is.EqualTo(SurfaceDestinationFlags.None),
                        "a surface that isn't rendered gets no decal");
        }
        #endregion

        #region Edge points
        [Test]
        public void EdgeThroughTheBox_GetsItsEntryAndExit_InOrder()
        {
            var volume = UnitBox();
            var a = new DecalClipVertex { position = new double3(-2, 0, 0), barycentric = new double3(1, 0, 0) };
            var b = new DecalClipVertex { position = new double3( 2, 0, 0), barycentric = new double3(0, 1, 0) };
            Assert.That(DecalClipping.GetEdgePoints(volume, a, b, out var first, out var second), Is.EqualTo(2));
            Assert.That(first.position.x, Is.EqualTo(-0.5).Within(1e-12));
            Assert.That(second.position.x, Is.EqualTo(0.5).Within(1e-12));
            Assert.That(first.barycentric, Is.EqualTo(new double3(0.625, 0.375, 0)));

            Assert.That(DecalClipping.GetEdgePoints(volume, b, a, out var backFirst, out var backSecond), Is.EqualTo(2));
            Assert.That(backFirst.position.x, Is.EqualTo(0.5).Within(1e-12), "walked backwards, the exit comes first");
            Assert.That(backSecond.position.x, Is.EqualTo(-0.5).Within(1e-12));
        }

        [Test]
        public void EdgePoints_AreTheSame_WhicheverWayTheEdgeIsWalked()
        {
            var volume = Volume(Decal(new float3(1.3f, 0.7f, 0.9f),
                                      float4x4.TRS(new float3(0.1f, 0.2f, -0.3f), quaternion.EulerXYZ(0.2f, 0.4f, 0.8f), new float3(1))));
            var random = new Random(11);
            var checkedCount = 0;
            for (int i = 0; i < 500; i++)
            {
                var a = new DecalClipVertex { position = random.NextFloat3(-2, 2), barycentric = new double3(1, 0, 0) };
                var b = new DecalClipVertex { position = random.NextFloat3(-2, 2), barycentric = new double3(0, 1, 0) };
                var forward  = DecalClipping.GetEdgePoints(volume, a, b, out var f0, out var f1);
                var backward = DecalClipping.GetEdgePoints(volume, b, a, out var b0, out var b1);
                Assert.That(backward, Is.EqualTo(forward));
                if (forward == 1)
                    Assert.That(f0.position.Equals(b0.position), Is.True, "bit for bit");
                if (forward == 2)
                {
                    Assert.That(f0.position.Equals(b1.position), Is.True, "bit for bit");
                    Assert.That(f1.position.Equals(b0.position), Is.True, "bit for bit");
                    checkedCount++;
                }
            }
            Assert.That(checkedCount, Is.GreaterThan(10), "too few edges crossed the box to mean anything");
        }

        [Test]
        public void EdgeOutsideOrInside_GetsNoPoints()
        {
            var volume = UnitBox();
            var outside = DecalClipping.GetEdgePoints(volume,
                new DecalClipVertex { position = new double3(-2, 1, 0) }, new DecalClipVertex { position = new double3(2, 1, 0) }, out _, out _);
            Assert.That(outside, Is.EqualTo(0));
            var inside = DecalClipping.GetEdgePoints(volume,
                new DecalClipVertex { position = new double3(-0.2, 0, 0) }, new DecalClipVertex { position = new double3(0.2, 0, 0) }, out _, out _);
            Assert.That(inside, Is.EqualTo(0));
            var endingOnTheBoundary = DecalClipping.GetEdgePoints(volume,
                new DecalClipVertex { position = new double3(-2, 0, 0) }, new DecalClipVertex { position = new double3(-0.5, 0, 0) }, out _, out _);
            Assert.That(endingOnTheBoundary, Is.EqualTo(0), "an end on the boundary is no new point");
        }

        [Test]
        public void EdgeTouchingACorner_GetsTheTouchingPoint()
        {
            var volume = UnitBox();
            // Passes through the box's edge at (0.5, 0.5, z) only
            var count = DecalClipping.GetEdgePoints(volume,
                new DecalClipVertex { position = new double3(0, 1, 0) }, new DecalClipVertex { position = new double3(1, 0, 0) }, out var point, out _);
            Assert.That(count, Is.EqualTo(1));
            Assert.That(math.distance(point.position, new double3(0.5, 0.5, 0)), Is.LessThan(1e-9));
        }
        #endregion

        #region Split
        [Test]
        public void TriangleInside_IsAllInside()
        {
            var volume = UnitBox();
            var triangle = Triangle(new double3(-0.2, 0, 0), new double3(0, 0.3, 0), new double3(0.2, 0, 0));
            var pieces = Split(volume, triangle);
            AssertValidSplit(volume, triangle, pieces, out var inside);
            Assert.That(inside, Is.EqualTo(Area(triangle)).Within(kAreaTolerance));
        }

        [Test]
        public void TriangleOutside_StaysWhole()
        {
            var volume = UnitBox();
            var triangle = Triangle(new double3(2, 0, 0), new double3(2, 1, 0), new double3(3, 0, 0));
            var pieces = Split(volume, triangle);
            Assert.That(pieces.Count, Is.EqualTo(1));
            Assert.That(pieces[0].inside, Is.False);
            Assert.That(pieces[0].piece.v0.position, Is.EqualTo(triangle.v0.position));
        }

        [Test]
        public void TriangleAroundTheBox_KeepsARingAroundIt()
        {
            var volume = UnitBox();
            // A floor triangle (in the XZ plane at y = 0) far larger than the box
            var triangle = Triangle(new double3(-10, 0, -10), new double3(0, 0, 10), new double3(10, 0, -10));
            var pieces = Split(volume, triangle);
            AssertValidSplit(volume, triangle, pieces, out var inside);
            Assert.That(inside, Is.EqualTo(1.0).Within(1e-9), "the box's cross section is 1 by 1");
        }

        [Test]
        public void TriangleOverTheBoxCorner_SplitsAlongTheBox()
        {
            var volume = UnitBox();
            // The triangle's corner (0,0,0) is at the box's center: a quarter of the box's cross section is inside
            var triangle = Triangle(new double3(0, 0, 0), new double3(0, 0, 4), new double3(4, 0, 0));
            var pieces = Split(volume, triangle);
            AssertValidSplit(volume, triangle, pieces, out var inside);
            // Inside: the part of the triangle with x <= 0.5 and z <= 0.5, which is the square [0,0.5]^2
            Assert.That(inside, Is.EqualTo(0.25).Within(1e-9));
        }

        [Test]
        public void TriangleThroughTheBox_SplitsIntoThree()
        {
            var volume = UnitBox();
            // A long thin triangle crossing the box from side to side
            var triangle = Triangle(new double3(-3, 0, -0.2), new double3(3, 0, 0.2), new double3(3, 0, -0.2));
            var pieces = Split(volume, triangle);
            AssertValidSplit(volume, triangle, pieces, out var inside);
            var expected = 0.0;
            for (int i = 0; i < 1000; i++)
            {
                var x = -0.5 + (i + 0.5) / 1000.0;
                var top = -0.2 + (x + 3) / 6.0 * 0.4;
                expected += (top + 0.2) / 1000.0;
            }
            Assert.That(inside, Is.EqualTo(expected).Within(1e-6));
        }

        [Test]
        public void TriangleFacingEitherWay_KeepsItsWinding()
        {
            var volume = UnitBox();
            var front = Triangle(new double3(-3, 0, -3), new double3(0, 0, 3), new double3(3, 0, -3));
            var back  = Triangle(new double3(-3, 0, -3), new double3(3, 0, -3), new double3(0, 0, 3));
            AssertValidSplit(volume, front, Split(volume, front), out var frontInside);
            AssertValidSplit(volume, back, Split(volume, back), out var backInside);
            Assert.That(frontInside, Is.EqualTo(1.0).Within(1e-9));
            Assert.That(backInside, Is.EqualTo(1.0).Within(1e-9));
        }

        [Test]
        public void RandomTrianglesAndDecals_SplitValidly()
        {
            var random = new Random(1234);
            var splits = 0;
            for (int i = 0; i < 400; i++)
            {
                var decalToTree = float4x4.TRS(random.NextFloat3(-1, 1),
                                               quaternion.EulerXYZ(random.NextFloat3(-3, 3)),
                                               random.NextFloat3(0.5f, 2));
                var perspective = (i % 3) == 0;
                var volume = Volume(Decal(random.NextFloat3(0.3f, 2), decalToTree,
                                          projection: perspective ? ChiselDecalProjection.Perspective : ChiselDecalProjection.Orthographic,
                                          fieldOfView: random.NextFloat(10, 120)));
                var triangle = Triangle(random.NextFloat3(-3, 3), random.NextFloat3(-3, 3), random.NextFloat3(-3, 3));
                if (Area(triangle) < 1e-3)
                    continue;
                var pieces = Split(volume, triangle);
                AssertValidSplit(volume, triangle, pieces, out var inside);

                // What is inside matches clipping the triangle on its own
                var clipped = new ListSink { pieces = new List<(DecalPiece, bool)>() };
                var expected = 0.0;
                if (DecalClipping.AddInside(volume, triangle, 0, ref clipped))
                {
                    foreach (var (piece, _) in clipped.pieces)
                        expected += Area(piece);
                }
                Assert.That(inside, Is.EqualTo(expected).Within(1e-9 + 1e-9 * Area(triangle)), $"case {i}");
                if (inside > 0 && inside < Area(triangle) - 1e-6)
                    splits++;
            }
            Assert.That(splits, Is.GreaterThan(40), "too few triangles were actually split to mean anything");
        }

        // Two triangles sharing an edge, cut by the same decal, must put the same points on that edge: otherwise the
        // pieces on either side leave a crack (a T-junction) along it.
        [Test]
        public void NeighboringTriangles_GetTheSamePointsOnTheirSharedEdge()
        {
            var random = new Random(99);
            var compared = 0;
            for (int i = 0; i < 300; i++)
            {
                var decalToTree = float4x4.TRS(random.NextFloat3(-0.5f, 0.5f), quaternion.EulerXYZ(random.NextFloat3(-3, 3)), new float3(1));
                var volume = Volume(Decal(random.NextFloat3(0.5f, 1.5f), decalToTree));
                var a = (double3)random.NextFloat3(-2, 2);
                var b = (double3)random.NextFloat3(-2, 2);
                // Two triangles on either side of a-b, in one plane, wound the same way (so they walk a-b oppositely)
                var side = math.normalize(math.cross(b - a, random.NextFloat3Direction()));
                var mid = (a + b) * 0.5;
                var left  = Triangle(a, b, mid + side);
                var right = Triangle(b, a, mid - side);
                if (Area(left) < 1e-3 || Area(right) < 1e-3)
                    continue;

                var leftPoints  = PointsOnSegment(Split(volume, left), a, b);
                var rightPoints = PointsOnSegment(Split(volume, right), a, b);
                Assert.That(rightPoints, Is.EquivalentTo(leftPoints), $"case {i}");
                if (leftPoints.Count > 2)
                    compared++;
            }
            Assert.That(compared, Is.GreaterThan(20), "too few shared edges crossed the decal to mean anything");
        }

        static List<double3> PointsOnSegment(List<(DecalPiece piece, bool inside)> pieces, double3 a, double3 b)
        {
            var result = new HashSet<double3>();
            var direction = b - a;
            var lengthSqr = math.lengthsq(direction);
            foreach (var (piece, _) in pieces)
            {
                foreach (var vertex in new[] { piece.v0, piece.v1, piece.v2 })
                {
                    var t = math.dot(vertex.position - a, direction) / lengthSqr;
                    if (t < -1e-12 || t > 1 + 1e-12)
                        continue;
                    if (math.distancesq(a + direction * t, vertex.position) > 1e-18)
                        continue;
                    result.Add(vertex.position);
                }
            }
            return new List<double3>(result);
        }
        #endregion
    }
}
