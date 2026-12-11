using System.Collections.Generic;
using System.Linq;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // Fitting a texture to a surface (ChiselTextureFit)
    public sealed class ChiselTextureFitTests
    {
        readonly List<Object> made = new();

        [SetUp]
        public void SetUp() { LoadedModels.AssertNone(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in made)
                if (item) Object.DestroyImmediate(item);
            made.Clear();
            Update();
            ChiselTextureScale.Refresh(null);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static List<float2> Turned(float degrees, params float2[] points)
        {
            return points.Select(p => math.mul(float2x2.Rotate(math.radians(degrees)), p) + new float2(3, -2)).ToList();
        }

        static readonly float2[] kRectangle = { new(0, 0), new(4, 0), new(4, 1), new(0, 1) };
        static readonly float2[] kL         = { new(0, 0), new(4, 0), new(4, 1), new(1, 1), new(1, 2), new(0, 2) };

        static float2 At(UVMatrix mapping, float2 point, float2 scale)
        {
            return new float2(math.dot((float4)mapping.U, new float4(point, 0, 1)), math.dot((float4)mapping.V, new float4(point, 0, 1))) * scale;
        }

        static void CoversExactlyOnce(IEnumerable<float2> uvs, string what = "")
        {
            float2 min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var uv in uvs) { min = math.min(min, uv); max = math.max(max, uv); }
            Assert.That(math.length(max - min - 1), Is.LessThan(1e-3f), $"{what} from {min} to {max}");
            Assert.That(math.length(min - math.round(min)), Is.LessThan(1e-3f), $"{what} from {min} to {max}");
        }

        [Test]
        public void ATurnedRectangle_GetsTheWholeTextureExactly([Values(0, 25, 70, -50)] float degrees, [Values(1, 4)] float textureScale)
        {
            var points  = Turned(degrees, kRectangle);
            var mapping = UVMatrix.Identity;
            var scale   = new float2(1, textureScale);

            Assert.That(ChiselTextureFit.TryFit(ref mapping, points, scale), Is.True);

            foreach (var point in points)
            {
                var uv = At(mapping, point, scale);
                Assert.That(math.length(uv - math.round(uv)), Is.LessThan(1e-3f), "every corner of it is a corner of the texture");
            }
            CoversExactlyOnce(points.Select(p => At(mapping, p, scale)));
        }

        [Test]
        public void OneWay_OnlyThatWayIsChanged([Values(TextureFitAxes.U, TextureFitAxes.V)] TextureFitAxes axes, [Values(0, 25)] float degrees, [Values(1, 4)] float textureScale)
        {
            var mapping = UVMatrix.TRS(new Vector2(0.3f, 0.1f), Vector3.forward, 10, new float2(3, 1));
            var before  = mapping;
            var points  = Turned(degrees, kRectangle);
            var scale   = new float2(1, textureScale);

            Assert.That(ChiselTextureFit.TryFit(ref mapping, points, scale, axes), Is.True);

            var row = axes == TextureFitAxes.U ? 0 : 1;
            var along = points.Select(p => At(mapping, p, scale)[row]).ToArray();
            Assert.That(along.Min(), Is.EqualTo(0).Within(1e-3f));
            Assert.That(along.Max(), Is.EqualTo(1).Within(1e-3f));
            if (row == 0)
            {
                Assert.That(mapping.V, Is.EqualTo(before.V));
                Assert.That(Vector3.Angle(mapping.U, before.U), Is.LessThan(0.1f), "not rotated");
            } else
            {
                Assert.That(mapping.U, Is.EqualTo(before.U));
                Assert.That(Vector3.Angle(mapping.V, before.V), Is.LessThan(0.1f), "not rotated");
            }
        }

        // a cylinder's offsets aren't counted as they're set
        [Test]
        public void OneWay_OnACylinder_TheOtherWayStays()
        {
            var cylinder = Make<ChiselCylinderComponent>();
            var top      = SurfacesOf(cylinder).Where(s => Facing(s).y > 99 && IsDrawn(s)).ToArray();
            var before   = top[0].UV0;

            Assert.That(ChiselTextureFit.TryFit(top, TextureFitAxes.U, out var fitted), Is.True);
            top[0].UV0 = fitted;
            Update();

            Assert.That(Vector4.Distance(fitted.V, before.V), Is.LessThan(1e-5f));
            var along = UVsOf(top[0]).Select(uv => uv.x).ToArray();
            Assert.That(along.Max() - along.Min(), Is.EqualTo(1).Within(1e-3f));
            Assert.That(along.Min(), Is.EqualTo(math.round(along.Min())).Within(1e-3f));
        }

        // the sides of stairs' risers are turned: across is across as it is seen
        [Test]
        public void OneWay_IsAsItIsSeen([Values(TextureFitAxes.U, TextureFitAxes.V)] TextureFitAxes axes, [Values] bool stairs)
        {
            var generator = stairs ? (ChiselGeneratorComponent)Make<ChiselLinearStairsComponent>() : Make<ChiselBoxComponent>();
            WithWideTexture(generator);
            var sharing = SurfacesOf(generator).Where(s => Facing(s).x > 99 && IsDrawn(s) && (!stairs || (s.descriptionIndex == (int)StairsSurface.StepSides && IsTurned(s)))).ToArray();
            Assert.That(sharing, Is.Not.Empty);

            Assert.That(ChiselTextureFit.TryFit(sharing, axes, out var fitted), Is.True);
            sharing[0].UV0 = fitted;
            Update();

            float2 min = float.PositiveInfinity, max = float.NegativeInfinity;
            foreach (var uv in sharing.SelectMany(UVsOf)) { min = math.min(min, uv); max = math.max(max, uv); }
            var axis = axes == TextureFitAxes.U ? 0 : 1;
            Assert.That((max - min)[axis], Is.EqualTo(1).Within(1e-3f), $"from {min} to {max}");
        }

        // a shape with a notch: the smallest rectangle around it
        [Test]
        public void AnotherShape_GetsTheTextureOverTheSmallestRectangleAroundIt([Values(0, 25, 70)] float degrees)
        {
            var mapping = UVMatrix.Identity;
            var points  = Turned(degrees, kL);
            Assert.That(ChiselTextureFit.TryFit(ref mapping, points, 1), Is.True);
            CoversExactlyOnce(points.Select(p => At(mapping, p, 1)));
            Assert.That(1 / (((Vector3)mapping.U).magnitude * ((Vector3)mapping.V).magnitude), Is.EqualTo(8).Within(1e-2f), "its area");
        }

        // turned the least from how it is, however it is turned
        [Test]
        public void TheTexture_IsTurnedAtMost45Degrees([Values(0, 30, 100, 190, 280)] float was, [Values(0, 25, 40)] float degrees)
        {
            var mapping = UVMatrix.TRS(Vector2.zero, Vector3.forward, was, new float2(1, 1));
            var before  = (Vector2)(Vector4)mapping.U;
            Assert.That(ChiselTextureFit.TryFit(ref mapping, Turned(degrees, kRectangle), 1), Is.True);
            Assert.That(Vector2.Angle(before, (Vector2)(Vector4)mapping.U), Is.LessThan(45.1f));
        }

        [Test]
        public void TheTexture_StaysMirroredOrNot([Values(1, -1)] int flip)
        {
            var mapping = new UVMatrix(new float4(flip, 0, 0, 0), new float4(0, 1, 0, 0));
            Assert.That(ChiselTextureFit.TryFit(ref mapping, Turned(25, kRectangle), 1), Is.True);
            Assert.That(Mathf.Sign(mapping.U.x * mapping.V.y - mapping.U.y * mapping.V.x), Is.EqualTo(flip));
        }

        // fitted already, it stays as it is
        [Test]
        public void FittingAgain_ChangesNothing()
        {
            var points  = Turned(25, kRectangle);
            var mapping = UVMatrix.Identity;
            ChiselTextureFit.TryFit(ref mapping, points, 1);
            var before = mapping;
            ChiselTextureFit.TryFit(ref mapping, points, 1);
            Assert.That(Vector4.Distance(mapping.U, before.U) + Vector4.Distance(mapping.V, before.V), Is.LessThan(1e-4f));
        }

        [Test]
        public void SomethingWithoutArea_IsLeftAlone()
        {
            var mapping = UVMatrix.Centered;
            Assert.That(ChiselTextureFit.TryFit(ref mapping, new List<float2>(), 1), Is.False);
            Assert.That(ChiselTextureFit.TryFit(ref mapping, Turned(0, new float2(0, 0), new float2(1, 1), new float2(3, 3)), 1), Is.False);
            Assert.That(mapping, Is.EqualTo(UVMatrix.Centered));
        }

        // Fits every surface of a generator, one at a time, and checks what is drawn of it after
        // (oneSideAtATime: the faces looking one way; stairs have the same mapping on both their sides, turned differently)
        void FitsEverySurface(ChiselGeneratorComponent generator, bool inWorld, bool oneSideAtATime = false)
        {
            var count = generator.SurfaceDefinition.surfaces.Length;
            for (int i = 0; i < count; i++)
            {
                var details = generator.GetSurfaceDetails(i);
                if (inWorld) details.detailFlags |=  SurfaceDetailFlags.TextureIsInWorldSpace;
                else         details.detailFlags &= ~SurfaceDetailFlags.TextureIsInWorldSpace;
                details.UV0 = UVMatrix.TRS(new Vector2(0.3f, 0.1f), Vector3.forward, 20, new float2(0.7f, 1.3f));
                generator.SetSurfaceDetails(i, details);
            }
            generator.SetDirty();
            Update();

            var surfaces = SurfacesOf(generator).GroupBy(s => (s.descriptionIndex, oneSideAtATime ? Facing(s) : default)).Where(s => s.Any(IsDrawn))
                                                // the top of a step has its front's mapping, not its own
                                                .Where(s => !oneSideAtATime || s.Key.descriptionIndex != (int)StairsSurface.TreadTop).ToArray();
            Assert.That(surfaces, Is.Not.Empty, $"{SurfacesOf(generator).Count()} surfaces, built: {SurfacesOf(generator).Count(s => ChiselHotspotRepeats.TryGetBuilt(s, out _))}, op {generator.TopTreeNode.Type}");
            foreach (var sharing in surfaces)
            {
                Assert.That(ChiselTextureFit.TryFit(sharing, TextureFitAxes.UV, out var fitted), Is.True);
                sharing.First().UV0 = fitted;
                if (oneSideAtATime)
                {
                    Update();
                    // some pieces' sides are turned and others aren't: each is on one repeat of the texture
                    foreach (var surface in sharing.Where(IsDrawn))
                    {
                        var uvs = UVsOf(surface);
                        float2 min = float.PositiveInfinity, max = float.NegativeInfinity;
                        foreach (var uv in uvs) { min = math.min(min, uv); max = math.max(max, uv); }
                        Assert.That(math.all(max <= math.floor(min + 1e-3f) + 1 + 1e-3f), Is.True, $"surface {sharing.Key} from {min} to {max}");
                    }
                }
            }
            if (oneSideAtATime)
                return;
            Update();
            foreach (var sharing in surfaces)
                CoversExactlyOnce(sharing.SelectMany(UVsOf), $"surface {sharing.Key}");
        }

        static IEnumerable<SurfaceReference> SurfacesOf(ChiselGeneratorComponent generator)
        {
            var found = new List<SurfaceReference>();
            void Add(CSGTreeNode node)
            {
                if (node.Type == CSGNodeType.Brush)
                {
                    var brush = (CSGTreeBrush)node;
                    ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
                    for (int p = 0; p < mesh.polygons.Length; p++)
                        found.Add(new SurfaceReference(generator, mesh.polygons[p].descriptionIndex, brush, p));
                    return;
                }
                var branch = (CSGTreeBranch)node;
                for (int i = 0; i < branch.Count; i++)
                    Add(branch[i]);
            }
            Add(generator.TopTreeNode);
            return found;
        }

        static int3 Facing(SurfaceReference surface)
        {
            return (int3)math.round(BrushMeshManager.GetBrushMeshBlob(surface.brush.BrushMesh).Value.localPlanes[surface.surfaceIndex].xyz * 100);
        }

        // the stairs turned its texture a quarter: not the mapping it was given
        static bool IsTurned(SurfaceReference surface)
        {
            var built = surface.BrushMeshBlob.Value.polygons[surface.surfaceIndex].surface.details.UV0;
            return Vector3.Angle(built.U, surface.UV0.U) > 45;
        }

        static bool IsDrawn(SurfaceReference surface) => UVsOf(surface).Count > 0;

        static List<float2> UVsOf(SurfaceReference surface)
        {
            var uvs = new List<float2>();
            if (!ChiselHotspotRepeats.TryGetBuilt(surface, out var buffer))
                return uvs;
            ref var vertices = ref buffer.Value.surfaces[surface.surfaceIndex].renderVertices;
            for (int i = 0; i < vertices.Length; i++)
                uvs.Add(vertices[i].uv0);
            return uvs;
        }

        T Make<T>() where T : ChiselGeneratorComponent
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.AddComponent<ChiselModelComponent>();
            var go = new GameObject(typeof(T).Name);
            made.Add(go);
            go.transform.SetParent(model.transform, false);
            go.transform.SetLocalPositionAndRotation(new Vector3(1.5f, 2, -0.5f), Quaternion.Euler(20, 35, 0));
            var generator = go.AddComponent<T>();
            Update();
            return generator;
        }

        [Test]
        public void ABoxsSurfaces_AreFitted([Values] bool inWorld) => FitsEverySurface(Make<ChiselBoxComponent>(), inWorld);

        [Test]
        public void ACylindersSurfaces_AreFitted([Values] bool inWorld) => FitsEverySurface(Make<ChiselCylinderComponent>(), inWorld);

        [Test]
        public void ATorusSurfaces_AreFitted() => FitsEverySurface(Make<ChiselTorusComponent>(), false);

        [Test]
        public void ASpheresSurfaces_AreFitted([Values] SphereShape shape)
        {
            var sphere = Make<ChiselSphereComponent>();
            sphere.definition.settings.shape = shape;
            sphere.SetDirty();
            Update();
            FitsEverySurface(sphere, false);
        }

        [Test]
        public void AHemispheresSurfaces_AreFitted() => FitsEverySurface(Make<ChiselHemisphereComponent>(), false);

        [Test]
        public void StairsSurfaces_AreFitted() => FitsEverySurface(Make<ChiselLinearStairsComponent>(), false, oneSideAtATime: true);

        [Test]
        public void PathedStairsSurfaces_AreFitted() => FitsEverySurface(Make<ChiselPathedStairsComponent>(), false, oneSideAtATime: true);

        // seen from behind, as the walls of a subtractive brush are
        [Test]
        public void ASubtractiveBoxsSurfaces_AreFitted()
        {
            var outside = Make<ChiselBoxComponent>();
            outside.Max = new float3(6);
            var inside = new GameObject("Hole");
            made.Add(inside);
            inside.transform.SetParent(outside.transform.parent, false);
            inside.transform.SetLocalPositionAndRotation(outside.transform.localPosition + outside.transform.localRotation * new Vector3(2, 2, 2), outside.transform.localRotation);
            var hole = inside.AddComponent<ChiselBoxComponent>();
            hole.Operation = CSGOperationType.Subtractive;
            Update();
            FitsEverySurface(hole, false);
        }

        // half of it covered by another box: what is left of it
        [Test]
        public void APartlyHiddenSurface_IsFittedToWhatIsVisible()
        {
            var box   = Make<ChiselBoxComponent>();
            var other = new GameObject("Other");
            made.Add(other);
            other.transform.SetParent(box.transform.parent, false);
            other.transform.SetLocalPositionAndRotation(box.transform.localPosition + box.transform.localRotation * new Vector3(0.5f, 0.5f, 0), box.transform.localRotation);
            other.AddComponent<ChiselBoxComponent>();
            Update();
            FitsEverySurface(box, false);
        }

        // the material's texture is twice as wide as high
        [Test]
        public void ATexturesOwnShape_IsFitted() => FitsEverySurface(WithWideTexture(Make<ChiselBoxComponent>()), false);

        // which ignores its material's scale while its texture is fitted
        [Test]
        public void ASpheresSurfacesWithATexturesOwnShape_AreFitted() => FitsEverySurface(WithWideTexture(Make<ChiselSphereComponent>()), false);

        T WithWideTexture<T>(T generator) where T : ChiselGeneratorComponent
        {
            var texture = new Texture2D(64, 32);
            made.Add(texture);
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial) { mainTexture = texture };
            made.Add(material);
            ChiselTextureScale.Refresh(null);
            foreach (var surface in generator.SurfaceDefinition.surfaces)
                surface.RenderMaterial = material;
            generator.SetDirty();
            Update();
            return generator;
        }
    }
}
