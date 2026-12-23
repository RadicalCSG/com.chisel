using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // What the cuts after the CSG (decals, hotspot sections) leave of a closed model is still closed: every edge drawn is
    // drawn by exactly two triangles, with corners at exactly the same positions, and no triangle is without area
    [TestFixture]
    [Category("Contents")]
    public class CutWatertightTests
    {
        const ulong kDecalMaterial = 0xDECA1;

        static readonly quaternion kDown = quaternion.LookRotation(new float3(0, -1, 0), new float3(0, 0, 1));

        // Two boxes side by side, one closed solid
        static ContentsScene TwoBoxes()
        {
            return new ContentsScene()
                .Add(ContentsSceneNode.Brush(ContentsScene.BoxPlanes(new float3(-2, -1, -2), new float3(0, 0, 2)), name: "a"))
                .Add(ContentsSceneNode.Brush(ContentsScene.BoxPlanes(new float3( 0, -1, -2), new float3(2, 0, 2)), name: "b"));
        }

        static ChiselDecalInstance Decal(ulong id, float3 position, quaternion rotation, float3 size,
                                         ChiselDecalProjection projection = ChiselDecalProjection.Orthographic)
        {
            var settings = ChiselDecalSettings.Default;
            settings.size        = size;
            settings.transparent = false;
            settings.projection  = projection;
            return new ChiselDecalInstance
            {
                entityID         = id,
                decalToTree      = float4x4.TRS(position, rotation, new float3(1)),
                settings         = settings,
                renderMaterial   = kDecalMaterial,
                destinationFlags = SurfaceDestinationFlags.Default
            };
        }

        const ulong kBoxA = 101;
        // the box's side that faces up, among its planes
        const int   kTop  = 3;

        // The two boxes with a wedge on top of them and a post with eight sides through them: sides facing every way, and
        // edges where three and more surfaces meet
        static ContentsScene ManySides()
        {
            var post = new float4[10];
            for (int side = 0; side < 8; side++)
            {
                math.sincos(side * math.PI / 4 + 0.2f, out var sin, out var cos);
                post[side] = new float4(cos, 0, sin, -1.1f - 0.3f * cos - 0.4f * sin);
            }
            post[8] = new float4(0, -1, 0, -0.5f);
            post[9] = new float4(0,  1, 0, -0.6f);
            return TwoBoxes()
                .Add(ContentsSceneNode.Brush(ContentsScene.WedgePlanes(new float3(-1.8f, -0.2f, -1.5f), new float3(-0.2f, 0.8f, 1)), name: "wedge"))
                .Add(ContentsSceneNode.Brush(post, name: "post"));
        }

        static ContentsTreeHarness Build(ChiselDecalInstance decal, Curve2D shape) => Build(TwoBoxes(), new[] { (decal, shape) });

        // shape: null for a box decal
        static ContentsTreeHarness Build(ContentsScene scene, (ChiselDecalInstance decal, Curve2D shape)[] decals, ChiselDecalTarget[] targets = null)
        {
            var harness   = ContentsTreeHarness.Build(scene);
            var instances = new ChiselDecalInstance[decals.Length];
            var edges     = new List<float2x2>();
            for (int d = 0; d < decals.Length; d++)
            {
                instances[d] = decals[d].decal;
                if (decals[d].shape == null)
                    continue;
                var own = DecalShapes.Edges(decals[d].shape);
                instances[d].edgeStart = edges.Count;
                instances[d].edgeCount = own.Length;
                edges.AddRange(own);
            }
            using var instanceArray = new NativeArray<ChiselDecalInstance>(instances, Allocator.Temp);
            using var targetArray   = new NativeArray<ChiselDecalTarget>(targets ?? new ChiselDecalTarget[0], Allocator.Temp);
            using var edgeArray     = new NativeArray<float2x2>(edges.ToArray(), Allocator.Temp);
            harness.Tree.SetDecals(instanceArray, targetArray, edgeArray);
            return Updated(harness);
        }

        static ContentsTreeHarness Build(params ChiselDecalInstance[] decals)
        {
            var harness = ContentsTreeHarness.Build(TwoBoxes());
            using var array = new NativeArray<ChiselDecalInstance>(decals, Allocator.Temp);
            harness.Tree.SetDecals(array);
            return Updated(harness);
        }

        static ContentsTreeHarness Updated(ContentsTreeHarness harness)
        {
            Assert.That(harness.Update(), Is.True, "the CSG update did not run");
            Assert.That(harness.Delivered, Is.True, "no meshes were delivered: " + harness.LastUpdateReport);
            return harness;
        }

        // without: the triangles drawn with this material are left out
        static MeshManifoldReport Classify(ContentsTreeHarness harness, int leaveOut = -1, ulong without = 0)
        {
            var vertices = new List<float3>();
            var indices  = new List<int>();
            for (int t = 0; t < harness.Triangles.Count; t++)
            {
                if (t == leaveOut)
                    continue;
                var triangle = harness.Triangles[t];
                if (without != 0 && triangle.material == without)
                    continue;
                indices.Add(vertices.Count); vertices.Add(triangle.a);
                indices.Add(vertices.Count); vertices.Add(triangle.b);
                indices.Add(vertices.Count); vertices.Add(triangle.c);
            }
            using var vertexArray = new NativeArray<float3>(vertices.ToArray(), Allocator.Temp);
            using var indexArray  = new NativeArray<int>(indices.ToArray(), Allocator.Temp);
            return MeshManifoldValidation.Classify(vertexArray, indexArray, 0);
        }

        // without: the triangles of this material are drawn over the others, and are no part of what is closed
        static void AssertClosed(ContentsTreeHarness harness, ulong without = 0)
        {
            var report = Classify(harness, without: without);
            Assert.That(report.degenerateTriangleCount, Is.Zero, "triangles without area");
            Assert.That(report.nonManifoldEdgeCount, Is.Zero, "edges drawn by more than two triangles");
            Assert.That(report.boundaryEdgeCount, Is.Zero,
                        $"edges drawn by one triangle, {report.boundaryEdgeLength} long in all, the longest from {report.longestBoundaryEdgeFrom}");
            // closed by triangles with a width, facing the way their surface does: not on paper by ones without
            foreach (var triangle in harness.Triangles)
            {
                var cross   = math.cross((double3)triangle.b - triangle.a, (double3)triangle.c - triangle.a);
                var longest = math.max(math.distance(triangle.a, triangle.b), math.max(math.distance(triangle.b, triangle.c), math.distance(triangle.c, triangle.a)));
                Assert.That(math.length(cross) / longest, Is.GreaterThan(1e-6), $"a triangle without width at {triangle.a}");
                Assert.That(math.dot(math.normalize(cross), (double3)triangle.surfaceNormal), Is.GreaterThan(0.5), $"a triangle turned over at {triangle.a}");
            }
        }

        // A shape's edges cut the triangles they cross and no others: six triangles for each edge at most, on top of those
        // the model has without decals
        static void AssertNoMoreTrianglesThanTheShapeNeeds(ContentsTreeHarness harness, ContentsScene scene, params Curve2D[] shapes)
        {
            using var plain = ContentsTreeHarness.Build(scene);
            Updated(plain);
            var edges = 0;
            foreach (var shape in shapes)
                edges += DecalShapes.Edges(shape).Length;
            Assert.That(harness.Triangles.Count, Is.LessThanOrEqualTo(plain.Triangles.Count + 6 * edges), $"{plain.Triangles.Count} triangles without decals, {edges} edges");
        }

        // the check itself: a triangle left out leaves its edges open
        [Test]
        public void ATriangleLeftOut_IsFound()
        {
            using var harness = Build(new ChiselDecalInstance[0]);
            Assert.That(Classify(harness, leaveOut: 0).boundaryEdgeCount, Is.EqualTo(3));
        }

        [Test]
        public void WithoutDecals_TheModelIsClosed()
        {
            using var harness = Build(new ChiselDecalInstance[0]);
            AssertClosed(harness);
        }

        [Test]
        public void ADecalAcrossTheSeam_LeavesTheModelClosed()
        {
            var rotated = math.mul(kDown, quaternion.RotateZ(0.4f));
            using var harness = Build(new[] { Decal(1, new float3(0.1f, 0, 0.2f), rotated, new float3(1.3f, 0.9f, 0.5f)) });
            AssertClosed(harness);
        }

        [Test]
        public void OverlappingDecals_LeaveTheModelClosed()
        {
            using var harness = Build(new[]
            {
                Decal(1, new float3(0.1f, 0, 0.2f), math.mul(kDown, quaternion.RotateZ(0.4f)), new float3(1.3f, 0.9f, 0.5f)),
                Decal(2, new float3(-0.3f, 0, -0.1f), math.mul(kDown, quaternion.RotateZ(-0.7f)), new float3(0.8f, 1.6f, 0.5f))
            });
            AssertClosed(harness);
        }

        [Test]
        public void APolygonDecalAcrossTheSeam_LeavesTheModelClosed()
        {
            float2[] lShape =
            {
                new float2(-0.9f, -1.1f), new float2(1.1f, -1.1f), new float2(1.1f, -0.1f),
                new float2( 0.1f, -0.1f), new float2(0.1f,  0.9f), new float2(-0.9f, 0.9f)
            };
            var decal = Decal(1, new float3(0.13f, 0, 0.07f), math.mul(kDown, quaternion.RotateZ(0.3f)), new float3(1, 1, 0.5f),
                              ChiselDecalProjection.Polygon);
            using var harness = Build(decal, DecalShapes.Shape(lShape));
            AssertClosed(harness);
        }

        // Shapes with curves, holes and outlines that overlap, over the top and its edges
        [Test]
        public void RandomShapes_LeaveTheModelClosed([Range(0, 59)] int seed)
        {
            var random    = new Random((uint)(seed * 6151 + 17));
            var direction = math.normalize(new float3(random.NextFloat(-0.4f, 0.4f), -1, random.NextFloat(-0.4f, 0.4f)));
            var rotation  = math.mul(quaternion.LookRotation(direction, new float3(0, 0, 1)), quaternion.RotateZ(random.NextFloat(0, 6.28f)));
            var position  = new float3(random.NextFloat(-2, 2), 0, random.NextFloat(-2, 2));
            var shape     = DecalShapes.Random(ref random);
            using var harness = Build(Decal(1, position, rotation, new float3(1, 1, 1.2f), ChiselDecalProjection.Polygon), shape);
            AssertClosed(harness);
            AssertNoMoreTrianglesThanTheShapeNeeds(harness, TwoBoxes(), shape);
        }

        static ChiselDecalInstance RandomPolygonDecal(ref Random random, ulong id, float slant = 0.4f)
        {
            var direction = math.normalize(new float3(random.NextFloat(-slant, slant), -1, random.NextFloat(-slant, slant)));
            var rotation  = math.mul(quaternion.LookRotation(direction, new float3(0, 0, 1)), quaternion.RotateZ(random.NextFloat(0, 6.28f)));
            var position  = new float3(random.NextFloat(-2, 2), random.NextFloat(0, 0.5f), random.NextFloat(-2, 2));
            return Decal(id, position, rotation, new float3(1, 1, random.NextFloat(0.6f, 2.5f)), ChiselDecalProjection.Polygon);
        }

        // The same over sides that face every way, where three and more surfaces meet in an edge
        [Test]
        public void RandomShapesOverManySides_LeaveTheModelClosed([Range(0, 59)] int seed)
        {
            var random = new Random((uint)(seed * 4409 + 31));
            var decal  = RandomPolygonDecal(ref random, 1, 0.8f);
            var shape  = DecalShapes.Random(ref random);
            using var harness = Build(ManySides(), new[] { (decal, shape) });
            AssertClosed(harness);
            AssertNoMoreTrianglesThanTheShapeNeeds(harness, ManySides(), shape);
        }

        // Two shapes and a box decal over each other: each cuts what the ones above it left
        [Test]
        public void SeveralDecalsOverEachOther_LeaveTheModelClosed([Range(0, 39)] int seed)
        {
            var random = new Random((uint)(seed * 2903 + 7));
            var first  = RandomPolygonDecal(ref random, 1);
            var second = RandomPolygonDecal(ref random, 2);
            var box    = Decal(3, new float3(random.NextFloat(-1, 1), 0, random.NextFloat(-1, 1)), math.mul(kDown, quaternion.RotateZ(random.NextFloat(0, 6.28f))),
                               new float3(random.NextFloat(0.5f, 2), random.NextFloat(0.5f, 2), 1));
            var scene  = seed % 2 == 0 ? TwoBoxes() : ManySides();
            using var harness = Build(scene, new[] { (first, DecalShapes.Random(ref random)), (box, (Curve2D)null), (second, DecalShapes.Random(ref random)) });
            AssertClosed(harness);
        }

        // A corner of a shape a hair beside the seam between the boxes, and a box decal's side across the seam a hair from
        // that corner: the two are less far apart than the model's weld takes for one place. The corner is on the seam for
        // the cut, so the weld has nothing to move, and no triangle is turned over
        [Test]
        public void AShapesCornerAHairBesideASeam_AndADecalAcrossItThere_LeaveTheModelClosed([Range(0, 59)] int seed)
        {
            var random = new Random((uint)(seed * 104729 + 5));
            var beside = random.NextFloat(1.5e-4f, 9e-4f) * (random.NextBool() ? 1 : -1);
            var at     = random.NextFloat(0.2f, 1.5f);
            // a triangle with a corner there, its other corners well away from the seam
            var shape  = DecalShapes.Shape(new float2(0, 0), new float2(-1.1f, random.NextFloat(-0.9f, -0.2f)), new float2(-0.9f, random.NextFloat(0.3f, 0.8f)));
            var onTop  = Decal(1, new float3(beside, 0, at), kDown, new float3(1, 1, 1), ChiselDecalProjection.Polygon);
            // its lower side through the seam, a hair from the corner
            var height   = random.NextFloat(0.3f, 0.8f);
            var rotation = math.mul(kDown, quaternion.RotateZ(random.NextFloat(-0.4f, 0.4f)));
            var across   = Decal(2, new float3(0, 0, at + random.NextFloat(-6e-4f, 6e-4f)) + math.mul(rotation, new float3(0, height * 0.5f, 0)), rotation,
                                 new float3(1, height, 1));
            using var harness = Build(TwoBoxes(), seed % 2 == 0 ? new[] { (onTop, shape), (across, (Curve2D)null) } : new[] { (across, (Curve2D)null), (onTop, shape) });
            AssertClosed(harness);
            Assert.That(harness.CollapseMoves, Is.Empty, "the weld moves no corner");
        }

        // A shape limited to the top of one box: the surfaces round it are not cut by it, but still meet it
        [Test]
        public void AShapeLimitedToOneSurface_LeavesTheModelClosed([Range(0, 39)] int seed)
        {
            var random = new Random((uint)(seed * 1409 + 3));
            var decal  = RandomPolygonDecal(ref random, 1);
            decal.targetStart = 0;
            decal.targetCount = 1;
            var scene = TwoBoxes();
            scene.roots[0].entityID = kBoxA;
            var shape = DecalShapes.Random(ref random);
            using var harness = Build(scene, new[] { (decal, shape) }, new[] { new ChiselDecalTarget { brushEntityID = kBoxA, surfaceIndex = kTop } });
            AssertClosed(harness);
            foreach (var triangle in harness.Triangles)
            {
                if (triangle.material == kDecalMaterial)
                    Assert.That(triangle.surfaceNormal.y, Is.GreaterThan(0.99f), "the decal is on the top only");
            }
        }

        // A see-through shape that keeps what it cuts draws on the surface's own triangles: the surface under it stays closed
        [Test]
        public void AShapeThatKeepsWhatItCuts_LeavesTheSurfaceClosed([Range(0, 39)] int seed)
        {
            var random = new Random((uint)(seed * 811 + 19));
            var decal  = RandomPolygonDecal(ref random, 1);
            decal.settings.transparent = true;
            decal.settings.cutsSurface = true;
            var scene = seed % 2 == 0 ? TwoBoxes() : ManySides();
            using var harness = Build(scene, new[] { (decal, DecalShapes.Random(ref random)) });
            AssertClosed(harness, without: kDecalMaterial);
        }

        // A see-through shape drawn over the surface leaves it as it was
        [Test]
        public void AShapeDrawnOverTheSurface_LeavesItUncut([Range(0, 9)] int seed)
        {
            var random = new Random((uint)(seed * 577 + 23));
            var decal  = RandomPolygonDecal(ref random, 1);
            decal.settings.transparent = true;
            using var harness = Build(TwoBoxes(), new[] { (decal, DecalShapes.Random(ref random)) });
            using var plain   = Build(TwoBoxes(), new (ChiselDecalInstance, Curve2D)[0]);
            AssertClosed(harness, without: kDecalMaterial);
            var surface = 0;
            foreach (var triangle in harness.Triangles)
            {
                if (triangle.material != kDecalMaterial)
                    surface++;
            }
            Assert.That(surface, Is.EqualTo(plain.Triangles.Count));
        }

        // Decals placed at random over the top and its edges, alone and overlapping
        [Test]
        public void RandomDecals_LeaveTheModelClosed([Range(0, 199)] int seed)
        {
            var random = new Random((uint)(seed * 7919 + 13));
            var count  = 1 + seed % 3;
            var decals = new ChiselDecalInstance[count];
            for (int d = 0; d < count; d++)
            {
                var direction = math.normalize(new float3(random.NextFloat(-0.6f, 0.6f), -1, random.NextFloat(-0.6f, 0.6f)));
                var rotation  = math.mul(quaternion.LookRotation(direction, new float3(0, 0, 1)), quaternion.RotateZ(random.NextFloat(0, 6.28f)));
                var position  = new float3(random.NextFloat(-2.3f, 2.3f), random.NextFloat(-0.3f, 0.2f), random.NextFloat(-2.3f, 2.3f));
                var size      = new float3(random.NextFloat(0.2f, 2.5f), random.NextFloat(0.2f, 2.5f), random.NextFloat(0.3f, 1.5f));
                decals[d] = Decal((ulong)(d + 1), position, rotation, size);
            }
            using var harness = Build(decals);
            AssertClosed(harness);
        }

        // A polygon over an edge, taken by the top but not by the side past its angle: the side is cut by every part, so
        // the top has to be too, or the two have different points on the edge between them
        [TestCase(0.2f)]
        [TestCase(-0.35f)]
        [TestCase(0.6f)]
        public void APolygonDecalOverAnEdge_TakenOnOneSideOnly_LeavesTheModelClosed(float turn)
        {
            float2[] lShape =
            {
                new float2(-0.9f, -1.1f), new float2(1.1f, -1.1f), new float2(1.1f, -0.1f),
                new float2( 0.1f, -0.1f), new float2(0.1f,  0.9f), new float2(-0.9f, 0.9f)
            };
            // about 22 degrees from the top's normal, 68 from the side's
            var slanted = math.mul(quaternion.LookRotation(math.normalize(new float3(-0.4f, -1, 0)), new float3(0, 0, 1)), quaternion.RotateZ(turn));
            var decal = Decal(1, new float3(2, 0, 0.3f), slanted, new float3(1, 1, 1.2f), ChiselDecalProjection.Polygon);
            decal.settings.maxAngle = 50;
            using var harness = Build(decal, DecalShapes.Shape(lShape));
            AssertClosed(harness);
        }

        [Test]
        public void ADecalOverAnEdge_LeavesTheModelClosed()
        {
            // over the top's edge at x = 2, reaching down the side
            var slanted = math.mul(quaternion.LookRotation(math.normalize(new float3(-1, -1, 0)), new float3(0, 0, 1)), quaternion.RotateZ(0.2f));
            using var harness = Build(new[] { Decal(1, new float3(2, 0, 0.3f), slanted, new float3(0.9f, 0.7f, 1.2f)) });
            AssertClosed(harness);
        }
    }
}
