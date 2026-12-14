using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // Brushes that touch each other in corners, along edges and over faces, in the mesh their model makes
    [TestFixture]
    public class ChiselTouchingBrushesTests
    {
        const int kSize = 6;

        readonly List<GameObject> created = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in created)
                if (root) Object.DestroyImmediate(root);
            created.Clear();
            Update();
            SceneLeftClean.Restore(remembered);
        }

        static void Update()
        {
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
        }

        ChiselModelComponent Model()
        {
            var model = new GameObject("Touching Brushes Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            return model;
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, float3 min, float3 max, CSGOperationType operation = CSGOperationType.Additive)
        {
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.Max = max;
            box.Min = min;
            box.Operation = operation;
            return box;
        }

        static void Move(ChiselBoxComponent box, float3 to)
        {
            box.transform.localPosition = to;
            ChiselNodeHierarchyManager.NotifyTransformationChanged(new HashSet<ChiselNodeComponent> { box });
            Update();
        }

        // The volume inside the model's mesh, its area, and how many of its edges have more triangles one way round than the other,
        // which a corner of one triangle in the middle of another's edge makes as well
        static (double volume, double area, int open) Measure(ChiselModelComponent model)
        {
            double volume = 0, area = 0;
            var edges  = new Dictionary<(Vector3, Vector3), int>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || !renderable.HasGeometry || (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var vertices = renderable.sharedMesh.vertices;
                var indices  = renderable.sharedMesh.triangles;
                for (int t = 0; t < indices.Length; t += 3)
                {
                    double3 a = (float3)vertices[indices[t]], b = (float3)vertices[indices[t + 1]], c = (float3)vertices[indices[t + 2]];
                    volume += math.dot(a, math.cross(b, c)) / 6;
                    area   += math.length(math.cross(b - a, c - a)) / 2;
                    for (int e = 0; e < 3; e++)
                    {
                        var from = vertices[indices[t + e]];
                        var to   = vertices[indices[t + (e + 1) % 3]];
                        edges.TryGetValue((from, to), out var forward);
                        edges[(from, to)] = forward + 1;
                        edges.TryGetValue((to, from), out var backward);
                        edges[(to, from)] = backward - 1;
                    }
                }
            }
            int open = 0;
            foreach (var count in edges.Values)
                open += count > 0 ? 1 : 0;
            return (volume, area, open);
        }

        static void Check(ChiselModelComponent model, int expectedVolume, int expectedArea, string when = "")
        {
            var (volume, area, open) = Measure(model);
            Assert.That(volume, Is.EqualTo(expectedVolume).Within(1e-3), $"its volume {when}");
            Assert.That(area, Is.EqualTo(expectedArea).Within(1e-3), $"its area {when}");
            Assert.That(open, Is.Zero, $"open edges {when}");
        }

        // The whole meters that boxes on them fill, and how many sides of those have nothing next to them
        static (int volume, int area) Filled(List<(int3 min, int3 max, CSGOperationType operation)> boxes)
        {
            bool IsFilled(int3 at)
            {
                bool filled = false;
                foreach (var (min, max, operation) in boxes)
                {
                    bool inside = math.all(at >= min) && math.all(at < max);
                    filled = operation == CSGOperationType.Additive ? filled || inside : operation == CSGOperationType.Subtractive ? filled && !inside : filled && inside;
                }
                return filled;
            }

            int volume = 0, area = 0;
            for (int z = -kSize; z < kSize * 2; z++)
            for (int y = -kSize; y < kSize * 2; y++)
            for (int x = -kSize; x < kSize * 2; x++)
            {
                var at = new int3(x, y, z);
                if (!IsFilled(at))
                    continue;
                volume++;
                for (int axis = 0; axis < 3; axis++)
                {
                    var next = int3.zero;
                    next[axis] = 1;
                    area += (IsFilled(at + next) ? 0 : 1) + (IsFilled(at - next) ? 0 : 1);
                }
            }
            return (volume, area);
        }

        [Test]
        public void BoxesOnAGrid_MakeTheRightMesh_AlsoAsTheyMove([NUnit.Framework.Range(1, 30)] int seed)
        {
            var random = new Unity.Mathematics.Random((uint)seed * 7919);
            var model = Model();
            var boxes = new List<(int3 min, int3 max, CSGOperationType operation)>();
            var components = new List<ChiselBoxComponent>();
            for (int i = random.NextInt(5, 25); i > 0; i--)
            {
                var min = random.NextInt3(0, kSize - 2);
                var max = min + random.NextInt3(1, 3);
                var pick = random.NextInt(0, 12);
                var operation = boxes.Count == 0 || pick < 9 ? CSGOperationType.Additive : pick < 11 ? CSGOperationType.Subtractive : CSGOperationType.Intersecting;
                boxes.Add((min, max, operation));
                components.Add(Box(model, min, max, operation));
            }
            Update();
            for (int step = 0; step < 6; step++)
            {
                if (step > 0)
                {
                    int moved = random.NextInt(0, boxes.Count);
                    var by = random.NextInt3(-1, 2);
                    boxes[moved] = (boxes[moved].min + by, boxes[moved].max + by, boxes[moved].operation);
                    Move(components[moved], (float3)components[moved].transform.localPosition + by);
                }
                var (volume, area) = Filled(boxes);
                Check(model, volume, area, $"after {step} moves");
            }
        }

        // The long box's edge runs past the one it touches there, with the gap between them filled under both
        [Test]
        public void ABoxAgainstAPartOfAnEdge_LeavesNoCornerInTheMiddleOfAnother()
        {
            var model = Model();
            Box(model, new float3(0, 0, 0), new float3(1, 1, 10));
            Box(model, new float3(1, 1, 3), new float3(2, 2, 7));
            Box(model, new float3(1, 0, 0), new float3(2, 1, 10));
            Update();
            Check(model, 24, 74);
        }

        [Test]
        public void ABoxThatOnlyTouchedACorner_CutsWhenItMovesIn()
        {
            var model = Model();
            Box(model, 0, 2);
            var cut = Box(model, 2, 4, CSGOperationType.Subtractive);
            Update();
            Check(model, 8, 24, "at its corner");
            Move(cut, -1);
            Check(model, 7, 24, "inside it");
            Move(cut, new float3(0, 0, -2));
            Check(model, 8, 24, "along its edge");
        }
    }
}
