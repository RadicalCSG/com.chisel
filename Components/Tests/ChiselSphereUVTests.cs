using System.Collections.Generic;
using NUnit.Framework;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A sphere's uvs are one map of it: the texture goes on from one face to the next
    [TestFixture]
    public class ChiselSphereUVTests
    {
        readonly List<GameObject> roots = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
            Update();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // The largest difference between the uvs two faces give a corner they share, away from the poles (where every
        // face has its own longitude) and from where the map is cut (behind the sphere)
        float LargestJump(float3 diameter, out string where)
        {
            var root = new GameObject("sphere uv test");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var go = new GameObject("sphere");
            go.transform.SetParent(model.transform, false);
            var sphere = go.AddComponent<ChiselSphereComponent>();
            sphere.DiameterXYZ = diameter;
            Update();

            var positions = new List<float3>();
            var uvs = new List<float2>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                var mesh = renderable.sharedMesh;
                var vertices = mesh.vertices; var meshUVs = mesh.uv;
                for (int i = 0; i < vertices.Length; i++) { positions.Add(vertices[i]); uvs.Add(meshUVs[i]); }
            }
            Assert.That(positions, Is.Not.Empty);
            var centre = new float3(0, diameter.y * 0.5f, 0);

            var largest = 0.0f; where = "";
            for (int i = 0; i < positions.Count; i++)
            {
                var offset = positions[i] - centre;
                var latitude  = math.degrees(math.atan2(offset.y / (diameter.y * 0.5f), math.length(offset.xz) / (diameter.x * 0.5f)));
                var longitude = math.degrees(math.atan2(offset.z, offset.x));
                if (math.abs(latitude) > 89 || math.abs(longitude) > 150)
                    continue;
                for (int j = i + 1; j < positions.Count; j++)
                {
                    if (math.lengthsq(positions[i] - positions[j]) > 1e-8f)
                        continue;
                    var jump = math.length(uvs[i] - uvs[j]);
                    if (jump > largest) { largest = jump; where = $"at {positions[i]}: {uvs[i]} and {uvs[j]}"; }
                }
            }
            return largest;
        }

        [Test]
        public void TheFacesOfASphere_MeetInItsUVs()
        {
            var jump = LargestJump(new float3(1), out var where);
            Assert.That(jump, Is.LessThan(1e-4f), $"the texture jumps where faces meet, the most {where}");
        }

        [Test]
        public void TheFacesOfAStretchedSphere_MeetInItsUVs()
        {
            var jump = LargestJump(new float3(2, 1, 2), out var where);
            Assert.That(jump, Is.LessThan(1e-4f), $"the texture jumps where faces meet, the most {where}");
        }

        T Generator<T>() where T : ChiselGeneratorComponent
        {
            var root = new GameObject("sphere test");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var go = new GameObject("generator");
            go.transform.SetParent(model.transform, false);
            return go.AddComponent<T>();
        }

        // every edge of the triangles drawn has one going back, so there are no holes, and they face out
        static void AssertDrawnClosed(ChiselGeneratorComponent generator)
        {
            var model  = generator.GetComponentInParent<ChiselModelComponent>();
            var edges  = new HashSet<(int3, int3)>();
            var volume = 0.0f;
            static int3 Place(float3 position) => (int3)math.round(position * 10000);
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                var vertices  = renderable.sharedMesh.vertices;
                var triangles = renderable.sharedMesh.triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    float3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
                    volume += math.dot(a, math.cross(b, c));
                    Assert.That(edges.Add((Place(a), Place(b))) && edges.Add((Place(b), Place(c))) && edges.Add((Place(c), Place(a))), Is.True, "an edge twice");
                }
            }
            Assert.That(edges, Is.Not.Empty, "it is drawn");
            foreach (var (from, to) in edges)
                Assert.That(edges.Contains((to, from)), Is.True, $"a hole at {from} to {to}");
            Assert.That(volume, Is.GreaterThan(0), "it faces out");
        }

        [Test]
        public void ACubeSphere_IsDrawnWithoutHoles([Values(4, 7, 16)] int segments, [Values(2, -1)] float height)
        {
            var sphere = Generator<ChiselSphereComponent>();
            sphere.Shape        = SphereShape.CubeSphere;
            sphere.CubeSegments = segments;
            sphere.DiameterXYZ  = new Vector3(2, height, 2);
            Update();
            AssertDrawnClosed(sphere);
        }

        [Test]
        public void ACubeHemisphere_IsDrawnWithoutHoles([Values(4, 6, 16)] int segments, [Values(1, -1)] float height)
        {
            var hemisphere = Generator<ChiselHemisphereComponent>();
            hemisphere.Shape        = SphereShape.CubeSphere;
            hemisphere.CubeSegments = segments;
            hemisphere.DiameterXYZ  = new Vector3(2, height, 2);
            Update();
            AssertDrawnClosed(hemisphere);
        }

        // its surfaces come and go with its sides, and its new ones are smoothed as a sphere starts
        [Test]
        public void ASphereTurnedIntoACubeSphere_IsSmoothed_AndHasASurfaceForEachSide()
        {
            var sphere = Generator<ChiselSphereComponent>();
            Update();
            Assert.That(sphere.surfaceArray.surfaces.Length, Is.EqualTo(2));
            sphere.Shape = SphereShape.CubeSphere;
            Update();
            Assert.That(sphere.surfaceArray.surfaces.Length, Is.EqualTo(6));
            foreach (var surface in sphere.surfaceArray.surfaces)
                Assert.That(surface.HasMaterial, Is.True, "has a material");
            Assert.That(sphere.Smoothing, Is.EqualTo(Smoothing.Smoothed));
            sphere.Smoothing = Smoothing.Unsmoothed;
            Assert.That(sphere.Smoothing, Is.EqualTo(Smoothing.Unsmoothed));
            sphere.Shape = SphereShape.UVSphere;
            Update();
            Assert.That(sphere.surfaceArray.surfaces.Length, Is.EqualTo(2));
            AssertDrawnClosed(sphere);
        }

        static void SetGroups(ChiselSurfaceArray surfaceArray, params uint[] groups)
        {
            for (int i = 0; i < groups.Length; i++)
                surfaceArray.surfaces[i].surfaceDetails.smoothingGroup = groups[i];
        }

        // neither where some of its faces are smoothed where they meet and some aren't: sides smoothed each on its own have
        // edges between them. Opposite sides don't meet
        [TestCase(new uint[] { 0, 0, 0, 0, 0, 0 }, Smoothing.Unsmoothed)]
        [TestCase(new uint[] { 1, 1, 1, 1, 1, 1 }, Smoothing.Smoothed)]
        [TestCase(new uint[] { 4, 4, 4, 4, 4, 4 }, Smoothing.Smoothed)]
        [TestCase(new uint[] { 1, 1, 1, 1, 1, 0 }, Smoothing.Mixed)]
        [TestCase(new uint[] { 1, 2, 4, 8, 16, 32 }, Smoothing.Mixed)]
        [TestCase(new uint[] { 1, 2, 3, 3, 3, 3 }, Smoothing.Smoothed)]
        public void ACubeSpheresSmoothing_IsWhatItsSurfacesAre(uint[] groups, Smoothing expected)
        {
            var sphere = Generator<ChiselSphereComponent>();
            sphere.Shape = SphereShape.CubeSphere;
            SetGroups(sphere.surfaceArray, groups);
            Assert.That(sphere.Smoothing, Is.EqualTo(expected));
        }

        // its base (the first) doesn't count
        [TestCase(SphereShape.UVSphere,   new uint[] { 0, 1 }, Smoothing.Smoothed)]
        [TestCase(SphereShape.UVSphere,   new uint[] { 1, 0 }, Smoothing.Unsmoothed)]
        [TestCase(SphereShape.CubeSphere, new uint[] { 0, 1, 1, 1, 1, 1 }, Smoothing.Smoothed)]
        [TestCase(SphereShape.CubeSphere, new uint[] { 1, 0, 0, 0, 0, 0 }, Smoothing.Unsmoothed)]
        [TestCase(SphereShape.CubeSphere, new uint[] { 0, 1, 2, 2, 2, 2 }, Smoothing.Mixed)]
        public void AHemispheresSmoothing_IsWhatItsSurfacesAre(SphereShape shape, uint[] groups, Smoothing expected)
        {
            var hemisphere = Generator<ChiselHemisphereComponent>();
            hemisphere.Shape = shape;
            SetGroups(hemisphere.surfaceArray, groups);
            Assert.That(hemisphere.Smoothing, Is.EqualTo(expected));
        }

        // the normals at a place, by the direction they are in
        static Dictionary<int3, HashSet<int3>> NormalsDrawn(ChiselGeneratorComponent generator)
        {
            var normals = new Dictionary<int3, HashSet<int3>>();
            foreach (var renderable in generator.GetComponentInParent<ChiselModelComponent>().generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                var vertices   = renderable.sharedMesh.vertices;
                var meshNormal = renderable.sharedMesh.normals;
                for (int i = 0; i < vertices.Length; i++)
                {
                    // its base's
                    if (meshNormal[i].y < -0.999f)
                        continue;
                    var place = (int3)math.round((float3)vertices[i] * 1000);
                    if (!normals.TryGetValue(place, out var at))
                        normals[place] = at = new HashSet<int3>();
                    at.Add((int3)math.round((float3)meshNormal[i] * 100));
                }
            }
            return normals;
        }

        [Test]
        public void AHemisphere_StartsSmoothed_AndIsTurnedToUnsmoothedAndBack([Values] SphereShape shape)
        {
            var hemisphere = Generator<ChiselHemisphereComponent>();
            hemisphere.Shape = shape;
            foreach (var smoothing in new[] { Smoothing.Smoothed, Smoothing.Unsmoothed, Smoothing.Smoothed })
            {
                if (hemisphere.Smoothing != smoothing)
                    hemisphere.Smoothing = smoothing;
                Update();
                Assert.That(hemisphere.Smoothing, Is.EqualTo(smoothing));
                var normals = NormalsDrawn(hemisphere);
                Assert.That(normals, Is.Not.Empty);
                var seams = 0;
                foreach (var at in normals.Values)
                {
                    if (at.Count > 1)
                        seams++;
                }
                if (smoothing == Smoothing.Smoothed) Assert.That(seams, Is.Zero, "seams when smoothed");
                else                                 Assert.That(seams, Is.GreaterThan(0), "seams when not");
            }
        }

        // the buttons leave the base's smoothing group as it is
        [Test]
        public void SmoothingAHemisphere_LeavesItsBase([Values] SphereShape shape)
        {
            var hemisphere = Generator<ChiselHemisphereComponent>();
            hemisphere.Shape = shape;
            SmoothingGroup Base() => hemisphere.surfaceArray.surfaces[0].surfaceDetails.smoothingGroup;
            Assert.That((uint)Base(), Is.Zero, "new");
            hemisphere.Smoothing = Smoothing.Unsmoothed;
            hemisphere.Smoothing = Smoothing.Smoothed;
            Assert.That((uint)Base(), Is.Zero, "smoothed");
            SetGroups(hemisphere.surfaceArray, 8);
            hemisphere.Smoothing = Smoothing.Unsmoothed;
            Assert.That((uint)Base(), Is.EqualTo(8), "unsmoothed");
        }

        // smoothed, the rim is still an edge
        [Test]
        public void ASmoothedHemispheresBase_StaysFlat([Values] SphereShape shape)
        {
            var hemisphere = Generator<ChiselHemisphereComponent>();
            hemisphere.Shape = shape;
            SetGroups(hemisphere.surfaceArray, 1, 1);
            hemisphere.Smoothing = Smoothing.Smoothed;
            Update();
            var checkedRim = 0;
            foreach (var renderable in hemisphere.GetComponentInParent<ChiselModelComponent>().generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                var mesh = renderable.sharedMesh;
                var vertices = mesh.vertices; var meshNormals = mesh.normals; var triangles = mesh.triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    var flat = true;
                    for (int c = 0; c < 3; c++)
                        flat &= math.abs(vertices[triangles[t + c]].y) < 1e-4f;
                    for (int c = 0; flat && c < 3; c++, checkedRim++)
                        Assert.That(meshNormals[triangles[t + c]].y, Is.EqualTo(-1).Within(1e-3f), "the base's normal");
                }
            }
            Assert.That(checkedRim, Is.GreaterThan(0));
        }
    }
}
