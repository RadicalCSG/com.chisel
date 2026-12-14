using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // What the CSG made of a generator's brushes: whether a cutting one touches anything it can cut, and whether anything
    // of an adding one is left
    [TestFixture]
    public sealed class ChiselBrushEffectTests
    {
        readonly List<GameObject> roots = new();
        ChiselModelComponent model;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            var root = new GameObject("brush effect test");
            roots.Add(root);
            model = root.AddComponent<ChiselModelComponent>();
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

        void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            if (model && model.Node.Valid && ChiselTreeLookup.Value.HasTree(model.Node))
                ChiselTreeLookup.Value[model.Node].lastJobHandle.Complete();
        }

        // in the editor its transform is watched; here the move is told
        static void Move(ChiselNodeComponent node, Vector3 position)
        {
            node.transform.localPosition = position;
            ChiselNodeHierarchyManager.NotifyTransformationChanged(new HashSet<ChiselNodeComponent> { node });
        }

        // a box from position to position + size on each axis
        ChiselBoxComponent Box(string name, Vector3 position, CSGOperationType operation, float size = 1)
        {
            var go = new GameObject(name);
            go.transform.SetParent(model.transform, false);
            go.transform.localPosition = position;
            go.transform.localScale    = Vector3.one * size;
            var box = go.AddComponent<ChiselBoxComponent>();
            box.Operation = operation;
            return box;
        }

        [TestCase(CSGOperationType.Subtractive)]
        [TestCase(CSGOperationType.Intersecting)]
        public void ACuttingBrushAwayFromEverything_TouchesNoEarlierBrush(CSGOperationType operation)
        {
            Box("additive", Vector3.zero, CSGOperationType.Additive);
            var cutting = Box("cutting", new Vector3(10, 0, 0), operation);
            Update();
            Assert.That(ChiselBrushEffect.TouchesNoEarlierBrush(cutting.TopTreeNode), Is.True);

            Move(cutting, new Vector3(0.5f, 0, 0));
            Update();
            Assert.That(ChiselBrushEffect.TouchesNoEarlierBrush(cutting.TopTreeNode), Is.False, "moved into the additive box");
        }

        // a brush after it doesn't count: a cutting brush only cuts what comes before it
        [Test]
        public void ACuttingBrushTouchingOnlyALaterBrush_TouchesNoEarlierBrush()
        {
            var cutting = Box("cutting", Vector3.zero, CSGOperationType.Subtractive);
            Box("additive", Vector3.zero, CSGOperationType.Additive);
            Update();
            Assert.That(ChiselBrushEffect.TouchesNoEarlierBrush(cutting.TopTreeNode), Is.True);
        }

        sealed class Warnings : IChiselMessageHandler
        {
            public readonly List<string> messages = new();
            public MessageDestination Destination => MessageDestination.Hierarchy;
            public void SetTitle(string name, Object reference) { }
            public void Warning(string message, System.Action buttonAction, string buttonText) { messages.Add(message); }
            public void Warning(string message) { messages.Add(message); }
        }

        static List<string> WarningsOf(ChiselGeneratorComponent generator)
        {
            var warnings = new Warnings();
            generator.GetMessages(warnings);
            return warnings.messages;
        }

        // A generator that does nothing says so: covered, or cutting nothing
        [Test]
        public void AGeneratorThatDoesNothing_SaysWhy()
        {
            var covered     = Box("covered", Vector3.zero, CSGOperationType.Additive);
            var covering    = Box("covering", Vector3.one * -0.5f, CSGOperationType.Additive, size: 2);
            var subtracting = Box("subtracting", new Vector3(10, 0, 0), CSGOperationType.Subtractive);
            Update();

            Assert.That(covered.Problem,     Is.EqualTo(ChiselShapeProblem.NothingLeft));
            Assert.That(covering.Problem,    Is.EqualTo(ChiselShapeProblem.None));
            Assert.That(subtracting.Problem, Is.EqualTo(ChiselShapeProblem.CutsNothing));

            Assert.That(WarningsOf(covered),     Has.Some.Contains("Nothing of this shape is left"));
            Assert.That(WarningsOf(covering),    Is.Empty);
            Assert.That(WarningsOf(subtracting), Has.Some.Contains("cuts nothing"));
        }

        // An intersecting generator that touches nothing removes everything before it, which then says it is gone
        [Test]
        public void AnIntersectingGeneratorThatTouchesNothing_SaysItRemovesEverything()
        {
            var removed      = Box("removed", Vector3.zero, CSGOperationType.Additive);
            var intersecting = Box("intersecting", new Vector3(10, 0, 0), CSGOperationType.Intersecting);
            Update();

            Assert.That(intersecting.Problem, Is.EqualTo(ChiselShapeProblem.RemovesAllBefore));
            Assert.That(WarningsOf(intersecting), Has.Some.Contains("removes every shape before it"));
            Assert.That(removed.Problem, Is.EqualTo(ChiselShapeProblem.NothingLeft));
        }

        [Test]
        public void ABrushCutAwayByALargerOne_LeftNothing()
        {
            var inside = Box("inside", Vector3.zero, CSGOperationType.Additive);
            Box("cutting", Vector3.one * -0.5f, CSGOperationType.Subtractive, size: 2);
            Update();
            Assert.That(ChiselBrushEffect.LeftNothing(inside.TopTreeNode), Is.True);
        }

        [Test]
        public void ABrushInsideALaterAdditiveOne_LeftNothing()
        {
            var inside = Box("inside", Vector3.zero, CSGOperationType.Additive);
            var outside = Box("covering", Vector3.one * -0.5f, CSGOperationType.Additive, size: 2);
            Update();
            Assert.That(ChiselBrushEffect.LeftNothing(inside.TopTreeNode), Is.True);
            Assert.That(ChiselBrushEffect.LeftNothing(outside.TopTreeNode), Is.False);

            Move(inside, new Vector3(1, 0, 0));
            Update();
            Assert.That(ChiselBrushEffect.LeftNothing(inside.TopTreeNode), Is.False, "partly outside the covering box");
        }
    }
}
