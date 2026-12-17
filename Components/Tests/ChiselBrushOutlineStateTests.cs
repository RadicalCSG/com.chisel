using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    [TestFixture]
    public class ChiselBrushOutlineStateTests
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

        static GameObject Child(Transform parent, string name, Vector3 position, Quaternion rotation, Vector3 scale)
        {
            var child = new GameObject(name);
            child.transform.SetParent(parent, false);
            child.transform.localPosition = position;
            child.transform.localRotation = rotation;
            child.transform.localScale    = scale;
            return child;
        }

        // Boxes at several depths under composites that are moved, turned and scaled, and one right under the model
        List<CSGTreeBrush> NestedBoxes()
        {
            var root = new GameObject("outline states");
            roots.Add(root);
            root.AddComponent<ChiselModelComponent>();
            var outer = Child(root.transform, "outer", new Vector3(1.25f, -0.5f, 3.75f), Quaternion.Euler(10, 33, -7), new Vector3(1.5f, 0.75f, 1.1f));
            outer.AddComponent<ChiselCompositeComponent>();
            var inner = Child(outer.transform, "inner", new Vector3(-2.3f, 0.7f, 0.1f), Quaternion.Euler(-45, 12, 80), new Vector3(0.9f, 1.3f, 2.0f));
            inner.AddComponent<ChiselCompositeComponent>();
            var boxes = new List<ChiselBoxComponent>
            {
                Child(root.transform,  "top",    new Vector3(5, 0, 0),        Quaternion.Euler(0, 15, 0),    Vector3.one).AddComponent<ChiselBoxComponent>(),
                Child(outer.transform, "middle", new Vector3(0.3f, 1, -2),    Quaternion.Euler(5, 0, 25),    new Vector3(2, 1, 1)).AddComponent<ChiselBoxComponent>(),
                Child(inner.transform, "deep 1", new Vector3(0.1f, 0.2f, 0.3f), Quaternion.Euler(70, 20, 10), new Vector3(1, 0.5f, 3)).AddComponent<ChiselBoxComponent>(),
                Child(inner.transform, "deep 2", new Vector3(-3, 4, 1),       Quaternion.identity,           Vector3.one).AddComponent<ChiselBoxComponent>(),
            };
            Update();
            var brushes = new List<CSGTreeBrush>();
            foreach (var box in boxes)
            {
                var brush = (CSGTreeBrush)box.TopTreeNode;
                Assert.That(brush.Valid, Is.True, box.name);
                brushes.Add(brush);
            }
            return brushes;
        }

        static BrushOutlineState[] States(IReadOnlyList<CSGTreeBrush> brushes)
        {
            var nodeIDs = new NodeID[brushes.Count];
            for (int i = 0; i < brushes.Count; i++)
                nodeIDs[i] = brushes[i].NodeID;
            using var ids    = new NativeArray<NodeID>(nodeIDs, Allocator.Temp);
            using var states = new NativeArray<BrushOutlineState>(brushes.Count, Allocator.Temp);
            CompactHierarchyManager.GetBrushOutlineStates(ids, states);
            return states.ToArray();
        }

        static bool SameBits(float4x4 a, float4x4 b)
        {
            return math.all(math.asint(a.c0) == math.asint(b.c0)) && math.all(math.asint(a.c1) == math.asint(b.c1)) &&
                   math.all(math.asint(a.c2) == math.asint(b.c2)) && math.all(math.asint(a.c3) == math.asint(b.c3));
        }

        // What the outline renderer needs of each brush, asked for all at once, is what asking each brush gives: the same
        // matrix to the bit, at any depth
        [Test]
        public void TheStatesOfBrushes_AreWhatEachBrushGives()
        {
            var brushes = NestedBoxes();
            foreach (var brush in brushes)
                Assert.That(brush.Outline.IsCreated, Is.True, "every box has an outline once asked for");

            var states = States(brushes);
            for (int i = 0; i < brushes.Count; i++)
            {
                var brush = brushes[i];
                Assert.That(states[i].valid, Is.True, $"brush {i}");
                Assert.That(states[i].hasMesh, Is.True, $"brush {i}");
                Assert.That(SameBits(states[i].nodeToTree, brush.NodeToTreeSpaceMatrix), Is.True,
                            $"brush {i}: {states[i].nodeToTree} is not {brush.NodeToTreeSpaceMatrix}");
                Assert.That(states[i].hasOutline, Is.True, $"brush {i}");
                Assert.That(states[i].outlineHash, Is.EqualTo(brush.Outline.Value.hash), $"brush {i}");
                Assert.That(states[i].outline == brush.Outline, Is.True, $"brush {i}: its own outline");
            }
            Assert.That(SameBits(states[0].nodeToTree, brushes[0].LocalTransformation), Is.True, "right under the model it's its own transformation");
        }

        static int[] Changed(NativeArray<NodeID> ids, NativeArray<BrushShapeState> states)
        {
            using var changed = new NativeArray<int>(ids.Length, Allocator.Temp);
            var count = CompactHierarchyManager.FindChangedBrushes(ids, states, changed);
            return changed.GetSubArray(0, count).ToArray();
        }

        // Each change of a brush's mesh or place in its tree is told once, of that brush only
        [Test]
        public void ChangedBrushes_AreFound_Once()
        {
            var brushes = NestedBoxes();
            using var ids    = new NativeArray<NodeID>(new[] { brushes[0].NodeID, brushes[1].NodeID, brushes[2].NodeID, brushes[3].NodeID, NodeID.Invalid }, Allocator.Temp);
            using var states = new NativeArray<BrushShapeState>(ids.Length, Allocator.Temp);
            Assert.That(Changed(ids, states), Is.SupersetOf(new[] { 0, 1, 2, 3 }), "never compared before");
            Assert.That(Changed(ids, states), Is.Empty, "nothing changed");

            var top = brushes[0];
            top.LocalTransformation = math.mul(float4x4.Translate(new float3(0, 1, 0)), top.LocalTransformation);
            Assert.That(Changed(ids, states), Is.EqualTo(new[] { 0 }), "moved");
            Assert.That(Changed(ids, states), Is.Empty, "moved, asked again");

            // the two deepest are in it
            var inner = (CSGTreeBranch)roots[0].transform.Find("outer/inner").GetComponent<ChiselCompositeComponent>().TopTreeNode;
            inner.LocalTransformation = math.mul(float4x4.Translate(new float3(0, 1, 0)), inner.LocalTransformation);
            Assert.That(Changed(ids, states), Is.EqualTo(new[] { 2, 3 }), "in a moved group");

            var resized = roots[0].transform.Find("outer/middle").GetComponent<ChiselBoxComponent>();
            resized.Size = new Vector3(3, 2, 1);
            Update();
            Assert.That(Changed(ids, states), Has.Member(1).And.No.Member(0), "another mesh");

            Object.DestroyImmediate(roots[0].transform.Find("outer/inner/deep 2").gameObject);
            Update();
            Assert.That(Changed(ids, states), Has.Member(3).And.No.Member(0), "gone");
            Assert.That(Changed(ids, states), Is.Empty, "gone, asked again");
        }

        // A brush whose outline wasn't asked for yet is said to have none, and isn't given one: that's left to CSGTreeBrush.Outline
        [Test]
        public void ABrushWithoutAnOutlineYet_HasNone_UntilItIsAskedFor()
        {
            var brushes = NestedBoxes();
            var brush = brushes[2];
            CompactHierarchyManager.BrushOutlineManager.FreeOutline(CompactHierarchyManager.GetCompactNodeID(brush.NodeID));
            var state = States(new[] { brush })[0];
            Assert.That(state.valid && state.hasMesh, Is.True);
            Assert.That(state.hasOutline, Is.False);
            Assert.That(state.outline.IsCreated, Is.False);
            Assert.That(States(new[] { brush })[0].hasOutline, Is.False, "asking for the state made no outline");

            var hash = brush.Outline.Value.hash;
            state = States(new[] { brush })[0];
            Assert.That(state.hasOutline, Is.True);
            Assert.That(state.outlineHash, Is.EqualTo(hash));
            Assert.That(state.outline == brush.Outline, Is.True);
        }

        // A destroyed brush and no brush at all are not valid, a brush without a mesh is but has none, and asking for them
        // is no error
        [Test]
        public void GoneBrushes_AreNotValid_AndBrushesWithoutAMesh_HaveNone()
        {
            var brushes = NestedBoxes();
            var gone = brushes[3];
            Object.DestroyImmediate(roots[0].transform.Find("outer/inner/deep 2").gameObject);
            Update();
            Assert.That(gone.Valid, Is.False);

            var noMesh = CSGTreeBrush.Create();
            try
            {
                Assert.That(noMesh.Valid, Is.True);
                Assert.That(noMesh.BrushMesh == BrushMeshInstance.InvalidInstance, Is.True);
                var states = States(new[] { brushes[0], gone, noMesh, default(CSGTreeBrush) });
                Assert.That(states[0].valid && states[0].hasMesh, Is.True);
                Assert.That(states[1].valid || states[1].hasMesh, Is.False, "destroyed");
                Assert.That(states[2].valid, Is.True, "without a mesh");
                Assert.That(states[2].hasMesh, Is.False, "without a mesh");
                Assert.That(states[3].valid || states[3].hasMesh, Is.False, "no brush");
            }
            finally
            {
                noMesh.Destroy();
            }
        }
    }
}
