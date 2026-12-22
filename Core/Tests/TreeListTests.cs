using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;

namespace Chisel.Core.Tests
{
    // The lists of trees each update starts from: every tree there is (CompactHierarchyManager.GetAllTrees), and those
    // of them that have to be built (CompactHierarchyManager.GetTreesNeedingUpdate)
    [TestFixture]
    public sealed class TreeListTests
    {
        readonly List<CSGTree> trees = new();
        NativeList<CSGTree> all, needing;

        [SetUp]
        public void SetUp()
        {
            all     = new NativeList<CSGTree>(Allocator.Persistent);
            needing = new NativeList<CSGTree>(Allocator.Persistent);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var tree in trees)
            {
                if (tree.Valid)
                    tree.Destroy();
            }
            trees.Clear();
            all.Dispose();
            needing.Dispose();
        }

        CSGTree Tree()
        {
            var tree = CSGTree.Create(default(UnityEngine.EntityId));
            trees.Add(tree);
            return tree;
        }

        // What asking each hierarchy for its tree gives
        static List<CSGTree> EveryHierarchyTree()
        {
            var result = new List<CSGTree>();
            var hierarchies = CompactHierarchyManager.HierarchyList;
            for (int i = 0; i < hierarchies.Length; i++)
            {
                if (!hierarchies[i].IsCreated)
                    continue;
                var tree = CSGTree.Find(hierarchies[i].RootID);
                if (tree.Valid)
                    result.Add(tree);
            }
            return result;
        }

        static void SetNeedsUpdate(CSGTree tree, bool needsUpdate)
        {
            var treeID = tree.CompactNodeID;
            ref var hierarchy = ref CompactHierarchyManager.GetHierarchy(treeID);
            if (needsUpdate)
                hierarchy.SetStatusFlag(treeID, NodeStatusFlags.TreeNeedsUpdate);
            else
                hierarchy.ClearStatusFlag(treeID, NodeStatusFlags.TreeNeedsUpdate);
        }

        [Test]
        public void EveryTree_IsListed_InTheOrderOfItsHierarchy_AndADestroyedOneIsNot()
        {
            var first     = Tree();
            var destroyed = Tree();
            var last      = Tree();
            var gone      = destroyed.NodeID;
            Assert.That(destroyed.Destroy(), Is.True);

            CompactHierarchyManager.GetAllTrees(all);

            var listed = new List<CSGTree>(all.AsArray());
            Assert.That(listed, Is.EqualTo(EveryHierarchyTree()));
            Assert.That(listed, Has.Member(first).And.Member(last));
            Assert.That(listed.Exists(tree => tree.NodeID == gone), Is.False, "the destroyed tree");
        }

        [Test]
        public void TheTreesThatNeedAnUpdate_AreListed_InTheirOrder()
        {
            var a = Tree(); var b = Tree(); var c = Tree();
            SetNeedsUpdate(a, true);
            SetNeedsUpdate(b, false);
            SetNeedsUpdate(c, true);
            all.Add(a); all.Add(b); all.Add(c);

            CompactHierarchyManager.GetTreesNeedingUpdate(all, rebuildAll: false, needing);

            Assert.That(new List<CSGTree>(needing.AsArray()), Is.EqualTo(new[] { a, c }));
        }

        [Test]
        public void RebuildingAll_GivesEveryTree_ButNotADestroyedOne()
        {
            var a = Tree(); var destroyed = Tree(); var c = Tree();
            SetNeedsUpdate(a, false);
            SetNeedsUpdate(c, false);
            all.Add(a); all.Add(destroyed); all.Add(c);
            Assert.That(destroyed.Destroy(), Is.True);

            CompactHierarchyManager.GetTreesNeedingUpdate(all, rebuildAll: true, needing);

            Assert.That(new List<CSGTree>(needing.AsArray()), Is.EqualTo(new[] { a, c }));
        }

        [Test]
        public void ADestroyedTree_IsNotListed_EvenWhenItWasFlagged()
        {
            var remaining = Tree(); var destroyed = Tree();
            SetNeedsUpdate(remaining, true);
            SetNeedsUpdate(destroyed, true);
            all.Add(remaining); all.Add(destroyed);
            Assert.That(destroyed.Destroy(), Is.True);

            CompactHierarchyManager.GetTreesNeedingUpdate(all, rebuildAll: false, needing);

            Assert.That(new List<CSGTree>(needing.AsArray()), Is.EqualTo(new[] { remaining }));
        }
    }
}
