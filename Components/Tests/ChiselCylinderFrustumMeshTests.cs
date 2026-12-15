using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // Conical frustums built in a model: the mesh is closed, and is the caps and sides, also of a warped one, made of
    // overlapping convex brushes, with nothing of the faces between them
    [TestFixture]
    public class ChiselCylinderFrustumMeshTests
    {
        readonly List<GameObject> roots = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
                if (root) Object.DestroyImmediate(root);
            roots.Clear();
            Update();
            SceneLeftClean.Restore(remembered);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static double Area(float3 a, float3 b, float3 c) => math.length(math.cross((double3)(b - a), (double3)(c - a))) * 0.5;

        [Test]
        public void AWarpedFrustumsMesh_IsItsCapsAndSides([Values(3, 7, 16)] int sides)
        {
            var model = new GameObject("model").AddComponent<ChiselModelComponent>();
            roots.Add(model.gameObject);
            var cylinder = new GameObject("cylinder").AddComponent<ChiselCylinderComponent>();
            cylinder.transform.SetParent(model.transform, false);
            cylinder.Type            = CylinderShapeType.ConicalFrustum;
            cylinder.IsElliptical    = true;
            cylinder.Sides           = sides;
            cylinder.Height          = 2;
            cylinder.TopDiameterX    = 2;
            cylinder.TopDiameterZ    = 0.5f;
            cylinder.BottomDiameterX = 0.5f;
            cylinder.BottomDiameterZ = 2;
            Update();

            AssertDrawsItsBrushes(model, cylinder, sides);
        }

        // A cone's mesh is its base and sides, however many meet at its tip
        [Test]
        public void AConesMesh_IsItsBaseAndSides([Values(CylinderShapeType.Cone, CylinderShapeType.ConicalFrustum)] CylinderShapeType type,
                                                 [Values(16, 128)] int sides)
        {
            var (model, cylinder) = Pointed(type, false, sides);
            AssertDrawsItsBrushes(model, cylinder, 1);
        }

        [Test]
        public void AnEllipticalConesMesh_IsItsBaseAndSides([Values(16, 128)] int sides)
        {
            var (model, cylinder) = Pointed(CylinderShapeType.Cone, true, sides);
            AssertDrawsItsBrushes(model, cylinder, 1);
        }

        // Set to 0 one after the other, the top's diameters stop at the smallest size: it is a warped frustum
        [Test]
        public void AnEllipticalFrustumsMesh_WithItsTopSetTo0_IsItsCapsAndSides([Values(16, 64)] int sides)
        {
            var (model, cylinder) = Pointed(CylinderShapeType.ConicalFrustum, true, sides);
            AssertDrawsItsBrushes(model, cylinder, sides);
        }

        (ChiselModelComponent, ChiselCylinderComponent) Pointed(CylinderShapeType type, bool elliptical, int sides)
        {
            var model = new GameObject("model").AddComponent<ChiselModelComponent>();
            roots.Add(model.gameObject);
            var cylinder = new GameObject("cylinder").AddComponent<ChiselCylinderComponent>();
            cylinder.transform.SetParent(model.transform, false);
            cylinder.Type            = type;
            cylinder.IsElliptical    = elliptical;
            cylinder.Sides           = sides;
            cylinder.Height          = 2;
            cylinder.TopDiameterX    = 0;
            cylinder.TopDiameterZ    = 0;
            cylinder.BottomDiameterX = 2;
            cylinder.BottomDiameterZ = elliptical ? 1 : 2;
            Update();
            return (model, cylinder);
        }

        static void AssertDrawsItsBrushes(ChiselModelComponent model, ChiselCylinderComponent cylinder, int brushCount)
        {
            // what it should be: the faces of its brushes that are output
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(cylinder, brushes);
            Assert.That(brushes.Count, Is.EqualTo(brushCount), "its brushes");
            double expected = 0;
            foreach (var brush in brushes)
            {
                ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
                for (int p = 0; p < mesh.polygons.Length; p++)
                {
                    ref var polygon = ref mesh.polygons[p];
                    if (polygon.surface.destinationFlags == SurfaceDestinationFlags.None)
                        continue;
                    var first = mesh.localVertices[mesh.halfEdges[polygon.firstEdge].vertexIndex];
                    for (int e = 1; e + 1 < polygon.edgeCount; e++)
                        expected += Area(first, mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e].vertexIndex],
                                                mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e + 1].vertexIndex]);
                }
            }

            // what it is: the triangles drawn
            double drawn = 0;
            var corners = new List<float3>();
            var indices = new List<int>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || !renderable.HasGeometry ||
                    (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var mesh = renderable.sharedMesh;
                var vertices = mesh.vertices;
                var triangles = mesh.triangles;
                foreach (var index in triangles)
                    indices.Add(corners.Count + index);
                foreach (var vertex in vertices)
                    corners.Add(vertex);
                for (int t = 0; t < triangles.Length; t += 3)
                    drawn += Area(vertices[triangles[t]], vertices[triangles[t + 1]], vertices[triangles[t + 2]]);
            }
            Assert.That(expected, Is.GreaterThan(0), "its brushes have no faces");
            Assert.That(drawn, Is.EqualTo(expected).Within(expected * 1e-4), "the drawn mesh isn't its caps and sides");

            using var cornerArray = new NativeArray<float3>(corners.ToArray(), Allocator.Temp);
            using var indexArray  = new NativeArray<int>(indices.ToArray(), Allocator.Temp);
            var report = MeshManifoldValidation.Classify(cornerArray, indexArray, 0);
            Assert.That(report.boundaryEdgeCount, Is.Zero, "the drawn mesh has holes");
            Assert.That(report.nonManifoldEdgeCount, Is.Zero, "edges drawn by more than two triangles");
        }
    }
}
