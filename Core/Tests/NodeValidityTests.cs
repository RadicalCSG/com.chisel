using System.Collections.Generic;
using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // CompactHierarchyManager.IsValidNodeID, which every node's Valid asks, for nodes in each state they can be in
    [TestFixture]
    public sealed class NodeValidityTests
    {
        readonly List<CSGTree> trees = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var tree in trees)
            {
                if (tree.Valid)
                    tree.Destroy();
            }
            trees.Clear();
        }

        CSGTree Tree()
        {
            var tree = CSGTree.Create(default(UnityEngine.EntityId));
            trees.Add(tree);
            return tree;
        }

        static CSGTreeBrush BrushIn(CSGTree tree)
        {
            var brush = CSGTreeBrush.Create();
            Assert.That(tree.Add(brush), Is.True);
            return brush;
        }

        [Test]
        public void NodesThatExist_AreValid_AndTheInvalidNodeIsNot()
        {
            var tree   = Tree();
            var branch = CSGTreeBranch.Create();
            Assert.That(tree.Add(branch), Is.True);
            var brush  = BrushIn(tree);
            var loose  = CSGTreeBrush.Create();
            try
            {
                Assert.That(CompactHierarchyManager.IsValidNodeID(tree.NodeID), Is.True, "tree");
                Assert.That(CompactHierarchyManager.IsValidNodeID(branch.NodeID), Is.True, "branch");
                Assert.That(CompactHierarchyManager.IsValidNodeID(brush.NodeID), Is.True, "brush");
                Assert.That(CompactHierarchyManager.IsValidNodeID(loose.NodeID), Is.True, "brush in no tree");
                Assert.That(CompactHierarchyManager.IsValidNodeID(NodeID.Invalid), Is.False, "the invalid node");
            }
            finally
            {
                if (loose.Valid)
                    loose.Destroy();
            }
        }

        [Test]
        public void ADestroyedBrush_IsNotValid_AndItsSiblingStillIs()
        {
            var tree      = Tree();
            var destroyed = BrushIn(tree);
            var sibling   = BrushIn(tree);
            var id        = destroyed.NodeID;
            Assert.That(destroyed.Destroy(), Is.True);

            Assert.That(CompactHierarchyManager.IsValidNodeID(id), Is.False, "destroyed");
            Assert.That(CompactHierarchyManager.IsValidNodeID(sibling.NodeID), Is.True, "sibling");
            Assert.That(CompactHierarchyManager.IsValidNodeID(tree.NodeID), Is.True, "tree");
        }

        // A brush made after one is destroyed may get its slot again, with another generation: the old id stays invalid
        [Test]
        public void TheIdOfADestroyedBrush_StaysInvalid_WhenItsSlotIsUsedAgain()
        {
            var tree      = Tree();
            var destroyed = BrushIn(tree);
            var id        = destroyed.NodeID;
            Assert.That(destroyed.Destroy(), Is.True);

            var made = new List<NodeID>();
            for (int i = 0; i < 8; i++)
                made.Add(BrushIn(tree).NodeID);

            Assert.That(made.Exists(other => other.slotIndex.index == id.slotIndex.index), Is.True, "the slot was used again");
            Assert.That(CompactHierarchyManager.IsValidNodeID(id), Is.False, "the old id");
            foreach (var other in made)
                Assert.That(CompactHierarchyManager.IsValidNodeID(other), Is.True, "a new brush");
        }

        // A destroyed tree's hierarchy is gone; the brushes it held are kept, outside any tree
        [Test]
        public void ADestroyedTree_IsNotValid_AndAnotherTreeStillIs()
        {
            var gone       = Tree();
            var goneBrush  = BrushIn(gone);
            var remaining       = Tree();
            var remainingBrush  = BrushIn(remaining);
            var goneTreeID = gone.NodeID;
            try
            {
                Assert.That(gone.Destroy(), Is.True);

                Assert.That(CompactHierarchyManager.IsValidNodeID(goneTreeID), Is.False, "destroyed tree");
                Assert.That(CompactHierarchyManager.IsValidNodeID(remaining.NodeID), Is.True, "other tree");
                Assert.That(CompactHierarchyManager.IsValidNodeID(remainingBrush.NodeID), Is.True, "brush of the other tree");
            }
            finally
            {
                if (goneBrush.Valid)
                    goneBrush.Destroy();
            }
        }
    }
}
