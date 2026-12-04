using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    [TestFixture]
    public class ChiselSceneQueryRayTests
    {
        readonly List<GameObject> roots = new();

        [SetUp]
        public void SetUp()
        {
            if (Object.FindObjectsByType<ChiselModelComponent>(FindObjectsInactive.Include).Length > 0)
                Assert.Ignore("A Chisel model is loaded; run these in a scene without one");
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

        // A grid of boxes, 3 apart, each 1 across
        ChiselModelComponent Grid(int size)
        {
            var root = new GameObject("rays");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            for (int x = 0; x < size; x++)
            {
                for (int z = 0; z < size; z++)
                {
                    var box = new GameObject($"box {x} {z}");
                    box.transform.SetParent(root.transform, false);
                    box.transform.localPosition = new Vector3(x * 3, 0, z * 3);
                    box.AddComponent<ChiselBoxComponent>();
                }
            }
            Update();
            return model;
        }

        static List<CompactNodeID> AlongRay(CSGTree tree, float3 start, float3 end)
        {
            using var brushes = new NativeList<CompactNodeID>(Allocator.Temp);
            CompactHierarchyTreeNodes.AlongRay(tree, start, end, brushes);
            var result = new List<CompactNodeID>();
            foreach (var brush in brushes)
                result.Add(brush);
            return result;
        }

        // What a raycast tries is only the brushes it can hit: every brush whose bounds the ray meets (as the raycast
        // tests them), in the tree's order, and none it can't reach
        [Test]
        public void ARay_TriesEveryBrushWhoseBoundsItMeets_InTheTreesOrder()
        {
            var model = Grid(6);
            var tree = model.Node;
            using var all = new NativeList<CompactNodeID>(Allocator.Temp);
            CompactHierarchyManager.GetHierarchy(tree).GetTreeNodes(default, all);
            Assert.That(all.Length, Is.EqualTo(36));

            var rays = new List<(float3 start, float3 end)>();
            var random = new Unity.Mathematics.Random(273);
            for (int i = 0; i < 300; i++)
                rays.Add((random.NextFloat3(new float3(-4), new float3(20)), random.NextFloat3(new float3(-4), new float3(20))));
            var bounds = CompactHierarchyManager.GetHierarchy(tree).GetChildRef(all[7]).bounds;
            // along faces, edges and through corners of a box, and from inside one
            rays.Add((new float3(-5, bounds.Max.y, bounds.Min.z), new float3(25, bounds.Max.y, bounds.Min.z)));
            rays.Add((new float3(bounds.Min.x, -5, bounds.Max.z), new float3(bounds.Min.x, 5, bounds.Max.z)));
            rays.Add((bounds.Min - 1, bounds.Max + 1));
            rays.Add((bounds.Max + new float3(1, 1, -1), bounds.Max));
            rays.Add(((bounds.Min + bounds.Max) / 2, (bounds.Min + bounds.Max) / 2 + new float3(0, 1, 0)));

            var tried = 0;
            foreach (var (start, end) in rays)
            {
                var along = AlongRay(tree, start, end);
                var ray = new Ray(start, end - start);
                var at = -1;
                foreach (var brush in along)
                {
                    var index = all.IndexOf(brush);
                    Assert.That(index, Is.GreaterThan(at), "in the tree's order");
                    at = index;
                }
                foreach (var brush in all)
                {
                    var b = CompactHierarchyManager.GetHierarchy(tree).GetChildRef(brush).bounds;
                    if (new Bounds((b.Max + b.Min) / 2, b.Max - b.Min).IntersectRay(ray))
                        Assert.That(along, Does.Contain(brush), $"a brush the ray from {start} to {end} meets");
                }
                tried += along.Count;
            }
            Assert.That(tried, Is.LessThan(rays.Count * all.Length / 4), "most brushes aren't tried");
            Assert.That(AlongRay(tree, new float3(-5, 10, -5), new float3(25, 10, 25)), Is.Empty, "a ray above them all");
        }

        // Bounds that aren't whole numbers: the raycast tests them by their centre and extents, which round differently
        // from their corners, so rays along their faces, and a float step outside them, are still tried when it meets them
        [Test]
        public void ARayAlongAFace_IsTriedAsTheRaycastTestsIt()
        {
            var root = new GameObject("faces");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            for (int i = 0; i < 24; i++)
            {
                var box = new GameObject($"box {i}");
                box.transform.SetParent(root.transform, false);
                box.transform.localPosition = new Vector3(i * 3.1f + 0.37f, 0.23f + i * 0.013f, i * 2.9f + 0.11f);
                box.transform.localScale    = new Vector3(1.37f + i * 0.07f, 0.91f, 1.13f);
                box.AddComponent<ChiselBoxComponent>();
            }
            Update();
            var tree = model.Node;
            using var all = new NativeList<CompactNodeID>(Allocator.Temp);
            CompactHierarchyManager.GetHierarchy(tree).GetTreeNodes(default, all);

            static float Step(float value, int steps) => math.asfloat(math.asint(value) + (value >= 0 ? steps : -steps));
            var checkedRays = 0;
            foreach (var brush in all)
            {
                var b = CompactHierarchyManager.GetHierarchy(tree).GetChildRef(brush).bounds;
                var unityBounds = new Bounds((b.Max + b.Min) / 2, b.Max - b.Min);
                var centre = (b.Min + b.Max) / 2;
                for (int axis = 0; axis < 3; axis++)
                {
                    var across = (axis + 1) % 3;
                    foreach (var face in new[] { b.Min[axis], b.Max[axis] })
                    {
                        for (int steps = -2; steps <= 2; steps++)
                        {
                            var start = centre; start[axis] = face > centre[axis] ? Step(face, steps) : Step(face, -steps);
                            start[across] -= 10;
                            var end = start; end[across] += 20;
                            if (!unityBounds.IntersectRay(new Ray(start, end - start)))
                                continue;
                            checkedRays++;
                            Assert.That(AlongRay(tree, start, end), Does.Contain(brush), $"a ray along a face, {steps} float steps out");
                        }
                    }
                }
            }
            Assert.That(checkedRays, Is.GreaterThan(0));
        }

        // A ray of no length crosses no plane, so a raycast finds nothing along it, inside a box or not, and tries no brush
        [Test]
        public void ARayOfNoLength_TriesNoBrush_AndFindsNothing()
        {
            var model = Grid(2);
            var box = model.transform.Find("box 1 1").GetComponent<ChiselBoxComponent>();
            var bounds = ((CSGTreeBrush)box.TopTreeNode).Bounds;
            foreach (var at in new[] { (bounds.Min + bounds.Max) / 2, bounds.Max, bounds.Min - 1 })
            {
                Assert.That(AlongRay(model.Node, at, at), Is.Empty);
                var found = new List<ChiselIntersection>();
                Assert.That(ChiselSceneQuery.FindFirstWorldIntersection(found, model.transform.TransformPoint(at), model.transform.TransformPoint(at)), Is.False);
            }
        }

        // A raycast finds the box under it, and only it
        [Test]
        public void ARaycastDown_FindsTheBoxUnderIt()
        {
            var model = Grid(4);
            var found = new List<ChiselIntersection>();
            var box = model.transform.Find("box 2 1").GetComponent<ChiselBoxComponent>();
            var bounds = ((CSGTreeBrush)box.TopTreeNode).Bounds;
            var at = model.transform.TransformPoint((bounds.Min + bounds.Max) / 2);
            Assert.That(ChiselSceneQuery.FindFirstWorldIntersection(found, at + Vector3.up * 5, at + Vector3.down * 5), Is.True);
            Assert.That(found.Count, Is.GreaterThan(0));
            foreach (var intersection in found)
                Assert.That(intersection.treeNode.name, Is.EqualTo("box 2 1"));
        }
    }
}
