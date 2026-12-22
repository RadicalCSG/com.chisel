using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Transparent decals that cut their surface and keep the part they cover (ChiselDecalSettings.cutsSurface): each of
    // their triangles is one of the surface's, to the bit, so the two have the same depth wherever they are drawn
    [TestFixture]
    [Category("Contents")]
    public class DecalCutSurfaceTests
    {
        const ulong  kFirst     = 0xDECA1;
        const ulong  kSecond    = 0xDECA2;
        const ulong  kOpaque    = 0xDECA3;
        const double kTolerance = 1e-4;

        static readonly quaternion kDown = quaternion.LookRotation(new float3(0, -1, 0), new float3(0, 0, 1));

        static ContentsSceneNode Box(string name, float3 min, float3 max, CSGOperationType operation = CSGOperationType.Additive)
        {
            return ContentsSceneNode.Brush(ContentsScene.BoxPlanes(min, max), operation: operation, name: name);
        }

        static ContentsScene Floor() => new ContentsScene().Add(Box("floor", new float3(-2, -1, -2), new float3(2, 0, 2)));

        static ChiselDecalInstance Decal(ulong material, float3 position, quaternion rotation, float3 size,
                                         ChiselDecalProjection projection = ChiselDecalProjection.Orthographic)
        {
            var settings = ChiselDecalSettings.Default;
            settings.size        = size;
            settings.projection  = projection;
            settings.cutsSurface = true;
            return new ChiselDecalInstance
            {
                entityID         = material,
                decalToTree      = float4x4.TRS(position, rotation, new float3(1)),
                settings         = settings,
                renderMaterial   = material,
                destinationFlags = SurfaceDestinationFlags.Default
            };
        }

        // turned, so its outline crosses the surfaces' triangles anywhere
        static quaternion Down(float degrees) => math.mul(kDown, quaternion.RotateZ(math.radians(degrees)));

        static ContentsTreeHarness Build(ContentsScene scene, params ChiselDecalInstance[] decals)
        {
            var harness = ContentsTreeHarness.Build(scene);
            SetDecals(harness, decals);
            Update(harness);
            return harness;
        }

        static void SetDecals(ContentsTreeHarness harness, params ChiselDecalInstance[] decals)
        {
            using var array = new NativeArray<ChiselDecalInstance>(decals, Allocator.Temp);
            harness.Tree.SetDecals(array);
        }

        static void Update(ContentsTreeHarness harness)
        {
            Assert.That(harness.Update(), Is.True, "the CSG update did not run");
            Assert.That(harness.Delivered, Is.True, "no meshes were delivered: " + harness.LastUpdateReport);
        }

        static bool IsTransparentCutMaterial(ulong material) => material == kFirst || material == kSecond;

        static double Area(ContentsTreeHarness harness, System.Func<ulong, bool> drawnWith)
        {
            var area = 0.0;
            foreach (var triangle in harness.Triangles)
            {
                if (drawnWith(triangle.material))
                    area += math.length(math.cross((double3)triangle.b - triangle.a, (double3)triangle.c - triangle.a)) * 0.5;
            }
            return area;
        }

        static double SurfaceArea(ContentsTreeHarness harness) => Area(harness, material => !IsTransparentCutMaterial(material) && material != kOpaque);
        static double AreaOf(ContentsTreeHarness harness, ulong material) => Area(harness, drawn => drawn == material);

        // Every triangle of the decals is a triangle below them, its corners the same floats in the same order
        static void AssertOnTheSurfacesTriangles(ContentsTreeHarness harness)
        {
            var below = new HashSet<(float3, float3, float3)>();
            foreach (var triangle in harness.Triangles)
            {
                if (!IsTransparentCutMaterial(triangle.material))
                    below.Add((triangle.a, triangle.b, triangle.c));
            }
            var count = 0;
            foreach (var triangle in harness.Triangles)
            {
                if (!IsTransparentCutMaterial(triangle.material))
                    continue;
                count++;
                Assert.That(below.Contains((triangle.a, triangle.b, triangle.c)), Is.True, $"nothing below {triangle.a} {triangle.b} {triangle.c}");
            }
            Assert.That(count, Is.GreaterThan(0), "a decal is drawn");
        }

        // No side of a drawn surface ends in the middle of another's: what is cut leaves no cracks
        static void AssertNoCracks(ContentsTreeHarness harness)
        {
            var sides = new Dictionary<(float3, float3), int>();
            foreach (var triangle in harness.Triangles)
            {
                if (IsTransparentCutMaterial(triangle.material))
                    continue;
                foreach (var (from, to) in new[] { (triangle.a, triangle.b), (triangle.b, triangle.c), (triangle.c, triangle.a) })
                {
                    sides.TryGetValue((from, to), out var count);
                    sides[(from, to)] = count + 1;
                }
            }
            foreach (var side in sides)
                Assert.That(sides.ContainsKey((side.Key.Item2, side.Key.Item1)), Is.True, $"the side from {side.Key.Item1} to {side.Key.Item2} is open");
        }

        [Test]
        public void ItIsDrawnOnTheSurfacesOwnTriangles([Values(0f, 27f)] float degrees)
        {
            using var harness = Build(Floor(), Decal(kFirst, new float3(0.1f, 0, 0.2f), Down(degrees), new float3(1, 1, 0.5f)));
            AssertOnTheSurfacesTriangles(harness);
            AssertNoCracks(harness);
            Assert.That(AreaOf(harness, kFirst), Is.EqualTo(1).Within(kTolerance), "the decal");
            Assert.That(SurfaceArea(harness), Is.EqualTo(48).Within(kTolerance), "the whole box is still drawn");
        }

        [Test]
        public void ItsImage_IsWhereTheLiftedDecalHasIt([Values(ChiselDecalProjection.Orthographic, ChiselDecalProjection.Perspective)] ChiselDecalProjection projection,
                                                         [Values(0, 1, 2, 3)] int turns)
        {
            var decal = Decal(kFirst, new float3(0.1f, 0.2f, 0.2f), math.mul(Down(27), quaternion.RotateX(0.3f)), new float3(1, 0.8f, 2), projection);
            decal.settings.imageTurns = turns;
            decal.settings.uvScale    = new float2(2, -0.5f);
            decal.settings.uvOffset   = new float2(0.25f, 0.5f);
            using var harness = Build(Floor(), decal);
            AssertOnTheSurfacesTriangles(harness);
            Assert.That(DecalVolume.TryCreate(decal, out var volume), Is.True);
            foreach (var triangle in harness.Triangles)
            {
                if (triangle.material != kFirst)
                    continue;
                Assert.That(math.distance(triangle.uvA, volume.ProjectUV(triangle.a)), Is.LessThan(1e-4f));
                Assert.That(math.distance(triangle.uvB, volume.ProjectUV(triangle.b)), Is.LessThan(1e-4f));
                Assert.That(math.distance(triangle.uvC, volume.ProjectUV(triangle.c)), Is.LessThan(1e-4f));
                Assert.That(math.length(triangle.tangentA.xyz), Is.EqualTo(1).Within(1e-3f));
            }
        }

        [Test]
        public void Overlapping_EachIsDrawnOnTheSurfacesTriangles()
        {
            using var harness = Build(Floor(), Decal(kFirst, float3.zero, Down(0), new float3(1, 1, 0.5f)),
                                               Decal(kSecond, new float3(0.5f, 0, 0.5f), Down(0), new float3(1, 1, 0.5f)));
            AssertOnTheSurfacesTriangles(harness);
            AssertNoCracks(harness);
            Assert.That(AreaOf(harness, kFirst),  Is.EqualTo(1).Within(kTolerance), "the lower decal");
            Assert.That(AreaOf(harness, kSecond), Is.EqualTo(1).Within(kTolerance), "the upper decal");
            Assert.That(SurfaceArea(harness), Is.EqualTo(48).Within(kTolerance));
        }

        // the opaque one replaces the surface, and is what lies below a decal above it; it hides one below it
        [Test]
        public void WithAnOpaqueDecal_ItIsDrawnOnTopOrHidden([Values(true, false)] bool opaqueFirst)
        {
            var opaque = Decal(kOpaque, float3.zero, Down(0), new float3(1, 1, 0.5f));
            opaque.settings.transparent = false;
            var transparent = Decal(kFirst, new float3(0.5f, 0, 0), Down(0), new float3(1, 1, 0.5f));
            using var harness = opaqueFirst ? Build(Floor(), opaque, transparent) : Build(Floor(), transparent, opaque);
            AssertOnTheSurfacesTriangles(harness);
            AssertNoCracks(harness);
            Assert.That(AreaOf(harness, kOpaque), Is.EqualTo(1).Within(kTolerance), "the opaque decal");
            Assert.That(AreaOf(harness, kFirst),  Is.EqualTo(opaqueFirst ? 1 : 0.5).Within(kTolerance), "the transparent cut");
            Assert.That(SurfaceArea(harness), Is.EqualTo(47).Within(kTolerance));
        }

        // round an outside edge and over two brushes: nothing is lifted, so nothing is left open between its pieces
        [Test]
        public void OverAnEdgeAndAnotherBrush_ItIsOnTheirTriangles()
        {
            var scene = Floor().Add(Box("wall", new float3(-2, -1, 2), new float3(2, 1.3f, 3))).Add(Box("hole", new float3(0, -2, -0.3f), new float3(0.4f, 1, 0.3f), CSGOperationType.Subtractive));
            using var harness = Build(scene, Decal(kFirst, new float3(0.1f, 0, 0), math.mul(Down(20), quaternion.RotateX(0.7f)), new float3(1.5f, 4.5f, 3)));
            AssertOnTheSurfacesTriangles(harness);
        }

        [Test]
        public void OmniDirectional_IsOnTheSurfacesTriangles()
        {
            var scene = Floor().Add(Box("wall", new float3(-2, -1, 2), new float3(2, 1, 3)));
            using var harness = Build(scene, Decal(kFirst, new float3(0, 0.2f, 1.8f), quaternion.identity, new float3(0.7f, 0.7f, 1), ChiselDecalProjection.Omni));
            AssertOnTheSurfacesTriangles(harness);
        }

        [Test]
        public void Polygon_IsOnTheSurfacesTriangles()
        {
            // an L, so it is cut in parts
            var outline = new[] { new float2(-0.9f, -1.1f), new float2(1.1f, -1.1f), new float2(1.1f, -0.1f), new float2(0.1f, -0.1f), new float2(0.1f, 0.9f), new float2(-0.9f, 0.9f) };
            var decal   = Decal(kFirst, float3.zero, kDown, new float3(1, 1, 0.5f), ChiselDecalProjection.Polygon);
            decal.outlineCount = outline.Length;
            using var harness  = ContentsTreeHarness.Build(Floor());
            using var decals   = new NativeArray<ChiselDecalInstance>(new[] { decal }, Allocator.Temp);
            using var outlines = new NativeArray<float2>(outline, Allocator.Temp);
            harness.Tree.SetDecals(decals, default, outlines);
            Update(harness);
            AssertOnTheSurfacesTriangles(harness);
            AssertNoCracks(harness);
            Assert.That(AreaOf(harness, kFirst), Is.EqualTo(3).Within(kTolerance));
            Assert.That(SurfaceArea(harness), Is.EqualTo(48).Within(kTolerance));
        }

        [Test]
        public void CoveringAWholeSurface_BothAreDrawn()
        {
            using var harness = Build(Floor(), Decal(kFirst, float3.zero, kDown, new float3(5, 5, 0.5f)));
            AssertOnTheSurfacesTriangles(harness);
            Assert.That(AreaOf(harness, kFirst), Is.EqualTo(20).Within(kTolerance), "its top, and its sides as far down as it reaches");
            Assert.That(SurfaceArea(harness), Is.EqualTo(48).Within(kTolerance));
        }

        // more decals over one point than a surface is cut into parts for: the rest are lifted, none is left out
        [Test]
        public void ManyOverOnePoint_AreAllDrawn()
        {
            var decals = new ChiselDecalInstance[12];
            for (int i = 0; i < decals.Length; i++)
            {
                decals[i] = Decal(kFirst, new float3(0.013f * i, 0, 0.007f * i), Down(7 * i), new float3(1, 1, 0.5f));
                decals[i].entityID = (ulong)(i + 1);
            }
            using var harness = Build(Floor(), decals);
            Assert.That(AreaOf(harness, kFirst), Is.EqualTo(decals.Length).Within(1e-2));
            Assert.That(SurfaceArea(harness), Is.EqualTo(48).Within(1e-2));
        }

        [Test]
        public void TheCollider_AndTheSurfacesLook_AreAsWithoutIt()
        {
            using var harness = ContentsTreeHarness.Build(Floor());
            Update(harness);
            var vertices = harness.ColliderVertexCount;
            var area     = harness.ColliderArea;
            var plain    = new List<ContentsTreeHarness.CapturedTriangle>(harness.Triangles);

            SetDecals(harness, Decal(kFirst, new float3(0.1f, 0, 0.2f), Down(27), new float3(1, 1, 0.5f)));
            Update(harness);
            Assert.That(harness.ColliderVertexCount, Is.EqualTo(vertices));
            Assert.That(harness.ColliderArea, Is.EqualTo(area).Within(kTolerance));

            // the floor's texture and lightmap coordinates are one mapping of the position, before and with the decal
            var before = MappingOf(plain, lightmap: false);
            var with   = MappingOf(harness.Triangles, lightmap: false);
            for (int column = 0; column < 3; column++)
                Assert.That(math.distance(before[column], with[column]), Is.LessThan(1e-4f), "its texture");
            MappingOf(harness.Triangles, lightmap: true);
        }

        // u and v as functions of x and z on top of the floor, the same for every triangle of it
        static float3x2 ColumnsOf(in ContentsTreeHarness.CapturedTriangle t, bool lightmap)
        {
            var toUVs = math.inverse(math.transpose(new float3x3(new float3(t.a.xz, 1), new float3(t.b.xz, 1), new float3(t.c.xz, 1))));
            var a = lightmap ? t.lightmapA : t.uvA; var b = lightmap ? t.lightmapB : t.uvB; var c = lightmap ? t.lightmapC : t.uvC;
            return new float3x2(math.mul(toUVs, new float3(a.x, b.x, c.x)), math.mul(toUVs, new float3(a.y, b.y, c.y)));
        }

        static float2[] MappingOf(IEnumerable<ContentsTreeHarness.CapturedTriangle> triangles, bool lightmap)
        {
            float3x2? first = null;
            foreach (var triangle in triangles)
            {
                if (IsTransparentCutMaterial(triangle.material) || triangle.Normal.y < 0.99f)
                    continue;
                if (math.length(math.cross(triangle.b - triangle.a, triangle.c - triangle.a)) < 0.05f)
                    continue;
                var mapping = ColumnsOf(triangle, lightmap);
                first ??= mapping;
                Assert.That(math.distance(mapping.c0, first.Value.c0) + math.distance(mapping.c1, first.Value.c1), Is.LessThan(1e-3f),
                            lightmap ? "one lightmap chart" : "one texture mapping");
            }
            Assert.That(first.HasValue, Is.True);
            return new[] { new float2(first.Value.c0.x, first.Value.c1.x), new float2(first.Value.c0.y, first.Value.c1.y), new float2(first.Value.c0.z, first.Value.c1.z) };
        }

        [Test]
        public void ClickingIt_SelectsIt()
        {
            using var harness = Build(Floor(), Decal(kFirst, float3.zero, kDown, new float3(1, 1, 0.5f)));
            foreach (var triangle in harness.Triangles)
                Assert.That(triangle.selectedEntityID == kFirst, Is.EqualTo(triangle.material == kFirst));
        }

        // What was made of a brush is kept while the brush stays the same, and freed when it or the decal goes
        [Test]
        public void WhatIsMade_IsMadeOnlyForWhatChanged_AndFreed()
        {
            var scene = Floor().Add(Box("far", new float3(10, -1, -2), new float3(14, 0, 2)));
            var near  = Decal(kFirst, new float3(0.1f, 0, 0.2f), Down(27), new float3(1, 1, 0.5f));
            var far   = Decal(kSecond, new float3(12, 0, 0), Down(0), new float3(1, 1, 0.5f));
            using var harness = Build(scene, near, far);
            var first = TransparentCutSerials(harness);
            Assert.That(first.Count, Is.EqualTo(2), "one for each brush");

            near.decalToTree = float4x4.TRS(new float3(0.3f, 0, 0.2f), Down(27), new float3(1));
            SetDecals(harness, near, far);
            Update(harness);
            var second = TransparentCutSerials(harness);
            Assert.That(second.Count, Is.EqualTo(2));
            second.IntersectWith(first);
            Assert.That(second.Count, Is.EqualTo(1), "the far brush's is still the same");
            AssertOnTheSurfacesTriangles(harness);

            SetDecals(harness);
            Update(harness);
            Assert.That(TransparentCutSerials(harness), Is.Empty);
        }

        static HashSet<ulong> TransparentCutSerials(ContentsTreeHarness harness)
        {
            var serials = new HashSet<ulong>();
            foreach (var entry in ChiselTreeLookup.Value[harness.Tree].transparentCutCache)
                serials.Add(entry.Value.result.Value.serial);
            return serials;
        }

        [Test]
        public void TurnedOffOrRemoved_TheSurfaceIsWholeAgain()
        {
            using var harness = ContentsTreeHarness.Build(Floor());
            Update(harness);
            var triangles = harness.Triangles.Count;
            var decal = Decal(kFirst, new float3(0.1f, 0, 0.2f), Down(27), new float3(1, 1, 0.5f));
            SetDecals(harness, decal);
            Update(harness);
            AssertOnTheSurfacesTriangles(harness);
            // lifted instead
            decal.settings.cutsSurface = false;
            SetDecals(harness, decal);
            Update(harness);
            foreach (var triangle in harness.Triangles)
            {
                if (triangle.material == kFirst)
                    Assert.That(triangle.a.y, Is.EqualTo(ChiselDecalSettings.kDefaultSurfaceOffset).Within(1e-6));
            }
            SetDecals(harness);
            Update(harness);
            Assert.That(harness.Triangles.Count, Is.EqualTo(triangles));
        }
    }
}
