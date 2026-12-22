using System.Collections.Generic;
using System.Text;
using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	// The pairs of brushes that touch are searched again for the brushes that changed, and for the brushes that didn't but
	// touch one that did (FindAllIndirectBrushIntersectionPairsJob); what an update keeps is what building it afresh gives
	[TestFixture]
	[Category("Contents")]
	public class IndirectPairSearchTests
	{
		static ContentsSceneNode Box(float3 min, float3 max, string name)
			=> ContentsSceneNode.Brush(ContentsScene.BoxPlanes(min, max), 0, CSGOperationType.Additive, name: name);

		// boxes in a row along x, each touching the next, and one lying across the first three
		static ContentsScene Row()
		{
			var scene = new ContentsScene();
			for (int i = 0; i < 6; i++)
				scene.Add(Box(new float3(i, 0, 0), new float3(i + 1, 1, 1), $"box {i}"));
			scene.Add(Box(new float3(0.5f, 1, 0), new float3(2.5f, 2, 1), "across"));
			return scene;
		}

		static int Stat(ExactCSGStat stat) => CompactHierarchyManager.TreeUpdate.s_LastExactCSGStats[(int)stat];

		static ContentsSceneNode Named(ContentsScene scene, string name)
		{
			foreach (var node in scene.roots)
				if (node.name == name)
					return node;
			Assert.Fail(name);
			return null;
		}

		static void Shift(ContentsTreeHarness harness, string name, float3 offset)
		{
			var node = Named(harness.Scene, name);
			harness.SetLocalToTree(node, math.mul(float4x4.Translate(offset), node.localToTree));
		}

		// every brush's touching brushes, by node order, as the update kept them
		static string[] TouchingLists(ContentsTreeHarness harness)
		{
			var data  = ChiselTreeLookup.Value[harness.Tree];
			int count = data.brushIDValues.Length;
			var lists = new string[count];
			for (int k = 0; k < count; k++)
			{
				var touching = data.brushesTouchedByBrushCache[k];
				var text = new StringBuilder();
				if (touching.IsCreated)
				{
					ref var intersections = ref touching.Value.brushIntersections;
					for (int i = 0; i < intersections.Length; i++)
						text.Append($"{intersections[i].nodeIndexOrder.nodeOrder}:{intersections[i].type} ");
				}
				lists[k] = text.ToString();
			}
			return lists;
		}

		// the touching lists the update kept are the ones building the scene as it is now gives; the harness is disposed
		static void AssertTouchingListsAsBuiltAfresh(ContentsTreeHarness harness, string what)
		{
			var incremental  = TouchingLists(harness);
			var scene = harness.Scene;
			harness.Dispose();
			using var fresh = ContentsTreeHarness.Build(scene, captureExact: false);
			fresh.Update();
			var built = TouchingLists(fresh);
			Assert.That(incremental.Length, Is.EqualTo(built.Length), $"{what}: brushes");
			for (int k = 0; k < built.Length; k++)
				Assert.That(incremental[k], Is.EqualTo(built[k]), $"{what}: brush {k} touching [{incremental[k]}] incrementally, building afresh gives [{built[k]}]");
		}

		[Test]
		public void TwoTouchingBoxesMoved_OnlyTheirUnchangedNeighborsAreSearchedAgain()
		{
			using var harness = ContentsTreeHarness.Build(Row(), captureExact: false);
			harness.Update();
			Shift(harness, "box 3", new float3(0, 0.25f, 0));
			Shift(harness, "box 4", new float3(0, 0.25f, 0));
			harness.Update();
			Assert.That(Stat(ExactCSGStat.InputBrushes), Is.EqualTo(2), "brushes changed");
			// box 2 and box 5: the two moved boxes touch each other, and are searched as changed brushes only
			Assert.That(Stat(ExactCSGStat.IndirectBrushes), Is.EqualTo(2), "unchanged brushes searched again");
		}

		[TestCase("box 1")]
		[TestCase("box 3")]
		[TestCase("across")]
		public void BoxesMoved_KeepTheTouchingListsBuildingAfreshGives(string moved)
		{
			var harness = ContentsTreeHarness.Build(Row(), captureExact: false);
			try
			{
				harness.Update();
				Shift(harness, moved, new float3(0, 0.25f, 0));
				Shift(harness, "box 4", new float3(0, 0.25f, 0));
				harness.Update();
				Shift(harness, moved, new float3(0.25f, 0, 0));
				harness.Update();
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTouchingListsAsBuiltAfresh(harness, $"{moved} and box 4 moved");
		}
	}
}
