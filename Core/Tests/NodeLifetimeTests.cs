using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
	[TestFixture]
	public class NodeLifetimeTests
	{
		static BrushMeshInstance Box()
		{
			BrushMeshFactory.CreateBox(new Vector3(0, 0, 0), new Vector3(1.25f, 1.5f, 1.75f), out var box);
			var surfaceArray = new ChiselSurfaceArray();
			surfaceArray.EnsureSize(box.polygons.Length);
			for (int i = 0; i < surfaceArray.surfaces.Length; i++)
				surfaceArray.surfaces[i] = new ChiselSurface();
			return BrushMeshInstance.Create(box, surfaceArray);
		}

		// Destroying a branch's children frees their ids too, all the way down
		[Test]
		public void DestroyedChildren_AreNoLongerValid()
		{
			var tree    = CSGTree.Create();
			var branch  = tree.CreateBranch();
			var inner   = CSGTreeBranch.Create();
			var brush   = CSGTreeBrush.Create();
			var nested  = CSGTreeBrush.Create();
			try
			{
				inner.Add(nested);
				branch.Add(brush);
				branch.Add(inner);
				branch.DestroyChildren();
				Assert.That(brush.Valid, Is.False, "a destroyed child kept its id");
				Assert.That(inner.Valid, Is.False, "a destroyed child branch kept its id");
				Assert.That(nested.Valid, Is.False, "a destroyed grandchild kept its id");
				Assert.That(branch.Valid, Is.True, "the parent went with its children");
			}
			finally
			{
				foreach (var node in new CSGTreeNode[] { nested, brush, inner })
					if (node.Valid) node.Destroy();
				tree.Destroy();
			}
		}

		// Several children taken out from between others: they, the children left and the nodes of another branch all stay
		// the nodes they were
		[Test]
		public void ChildrenTakenOutFromTheMiddle_LeaveEveryNodeAsItWas([Values(1, 2, 3)] int count)
		{
			const int kChildren = 6, kAt = 1;
			var tree = CSGTree.Create();
			try
			{
				var branch    = tree.CreateBranch();
				var neighbour = tree.CreateBranch();
				var children  = new CSGTreeNode[kChildren];
				var others    = new CSGTreeNode[kChildren];
				for (int i = 0; i < kChildren; i++) branch   .Add(children[i] = CSGTreeBrush.Create());
				for (int i = 0; i < kChildren; i++) neighbour.Add(others[i]   = CSGTreeBrush.Create());

				Assert.That(branch.RemoveRange(kAt, count), Is.True);

				for (int i = 0; i < kChildren; i++)
				{
					var taken = i >= kAt && i < kAt + count;
					Assert.That(children[i].Valid, Is.True, $"child {i}");
					Assert.That(children[i].Parent.NodeID, Is.EqualTo(taken ? NodeID.Invalid : branch.NodeID), $"the parent of child {i}");
					Assert.That(others[i].Valid, Is.True, $"child {i} of the other branch");
					Assert.That(neighbour[i], Is.EqualTo(others[i]), $"child {i} of the other branch");
				}
				Assert.That(branch.Count, Is.EqualTo(kChildren - count));
				for (int i = 0; i < branch.Count; i++)
					Assert.That(branch[i], Is.EqualTo(children[i < kAt ? i : i + count]), $"child {i} that is left");

				for (int i = kAt; i < kAt + count; i++)
					Assert.That(children[i].Destroy(), Is.True, $"destroying child {i}");
			}
			finally
			{
				tree.Destroy();
			}
		}

		// A destroyed tree hands its brushes to the default hierarchy, and their wireframes go with them
		[Test]
		public void ABrushOfADestroyedTree_KeepsItsWireframe()
		{
			var instance = Box();
			var tree     = CSGTree.Create();
			var brush    = tree.CreateBrush(brushMesh: instance);
			try
			{
				var before = CompactHierarchyManager.GetOutline(brush.NodeID);
				Assert.That(before.IsCreated, Is.True);
				tree.Destroy();
				var after = CompactHierarchyManager.GetOutline(brush.NodeID);
				Assert.That(after == before, Is.True, "the brush got a new wireframe and the old one was left behind");
			}
			finally
			{
				if (brush.Valid) brush.Destroy();
				if (tree.Valid) tree.Destroy();
				instance.Destroy();
			}
		}
	}
}
