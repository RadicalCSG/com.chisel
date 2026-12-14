using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	// A brush given another texture mapping, and nothing else, keeps what the CSG made of it and of the brushes it touches:
	// only its surfaces are made again (NodeStatusFlags.SurfaceModified), and they are what building the scene afresh gives
	[TestFixture]
	[Category("Contents")]
	public class SurfaceOnlyUpdateTests
	{
		// a brush on the floor, the floor under it, one cut out of it, water, and one intersecting a composite
		static readonly string[] kBrushes = { "post 1 0", "floor", "hole", "water", "keeps" };

		static readonly UVMatrix kOtherUVs = new UVMatrix(new float4(0.5f, 0.25f, 0, 0.3f), new float4(-0.25f, 0.5f, 0, 0.7f));

		static int Stat(ExactCSGStat stat) => CompactHierarchyManager.TreeUpdate.s_LastExactCSGStats[(int)stat];

		static ContentsSceneNode Named(ContentsTreeHarness harness, string name)
		{
			var found = ExactFaceReplayTests.Find(harness.Scene.roots, name);
			Assert.That(found, Is.Not.Null, name);
			return found;
		}

		static List<ContentsTreeHarness.CapturedTriangle> TrianglesOf(ContentsTreeHarness harness, ContentsSceneNode brush)
		{
			var result = new List<ContentsTreeHarness.CapturedTriangle>();
			foreach (var triangle in harness.Triangles)
			{
				if (harness.NodeOf(triangle.brushID) == brush)
					result.Add(triangle);
			}
			return result;
		}

		// all of a triangle, by its brush's name, but its brush's node id, which another tree gives another, and the section
		// it is in and its lightmap coordinates: an update puts the brushes it builds in sections of their own, each with a
		// lightmap of its own, so those depend on the updates before
		static string KeyOf(ContentsTreeHarness harness, ContentsTreeHarness.CapturedTriangle t)
		{
			static string Bits(float4 v) => $"{math.asuint(v.x):x8}{math.asuint(v.y):x8}{math.asuint(v.z):x8}{math.asuint(v.w):x8}";
			return $"{harness.NodeOf(t.brushID)?.name} {Bits(new float4(t.a, 0))}{Bits(new float4(t.b, 0))}{Bits(new float4(t.c, 0))} " +
				   $"{Bits(new float4(t.surfaceNormal, 0))} {t.material} {t.selectedEntityID} " +
				   $"uv {Bits(new float4(t.uvA, t.uvB))}{Bits(new float4(t.uvC, 0, 0))} " +
				   $"normal {Bits(new float4(t.normalA, 0))}{Bits(new float4(t.normalB, 0))}{Bits(new float4(t.normalC, 0))} " +
				   $"tangent {Bits(t.tangentA)}{Bits(t.tangentB)}{Bits(t.tangentC)}";
		}

		static List<string> KeysOf(ContentsTreeHarness harness)
		{
			var keys = new List<string>(harness.Triangles.Count);
			foreach (var triangle in harness.Triangles)
				keys.Add(KeyOf(harness, triangle));
			keys.Sort(System.StringComparer.Ordinal);
			return keys;
		}

		// the triangles of the harness, in any order, are the ones building its scene as it is now gives (after prepare,
		// for what the scene doesn't hold); the harness is disposed
		static void AssertTrianglesAsBuiltAfresh(ContentsTreeHarness harness, string what, Action<ContentsTreeHarness> prepare = null)
		{
			var kept  = KeysOf(harness);
			var scene = harness.Scene;
			harness.Dispose();
			using var fresh = ContentsTreeHarness.Build(scene, captureExact: false);
			prepare?.Invoke(fresh);
			fresh.Update();
			var built = KeysOf(fresh);
			Assert.That(kept.Count, Is.EqualTo(built.Count), $"{what}: triangles");
			for (int i = 0; i < built.Count; i++)
				Assert.That(kept[i], Is.EqualTo(built[i]), $"{what}: triangle {i} of the sorted ones differs from building afresh");
		}

		[Test]
		public void ABrushGivenOtherUVs_OnlyHasItsSurfacesMadeAgain([ValueSource(nameof(kBrushes))] string name)
		{
			var harness = ContentsTreeHarness.Build(ExactFaceReplayTests.Scene(), captureExact: false);
			try
			{
				harness.Update();
				var brush  = Named(harness, name);
				var before = TrianglesOf(harness, brush);
				Assume.That(before, Is.Not.Empty, "the brush has triangles");

				harness.SetUV0(brush, kOtherUVs);
				harness.Update();
				Assert.That(Stat(ExactCSGStat.InputBrushes), Is.Zero, "brushes whose exact input was built again");
				Assert.That(Stat(ExactCSGStat.IndirectBrushes), Is.Zero, "brushes touching it searched again");
				Assert.That(Stat(ExactCSGStat.Brushes), Is.EqualTo(1), "brushes whose faces were written: only its own");

				var after   = TrianglesOf(harness, brush);
				var changed = false;
				for (int i = 0; i < after.Count && !changed; i++)
					changed = !math.all(after[i].uvA == before[i].uvA);
				Assert.That(changed, Is.True, "its uvs changed");
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTrianglesAsBuiltAfresh(harness, name);
		}

		// the brushes it touches are still known after an update that only made its surfaces again: moved afterwards, they
		// are built again with it
		[Test]
		public void ABrushGivenOtherUVs_AndThenMoved_UpdatesWhatItTouches([ValueSource(nameof(kBrushes))] string name)
		{
			var harness = ContentsTreeHarness.Build(ExactFaceReplayTests.Scene(), captureExact: false);
			try
			{
				harness.Update();
				var brush = Named(harness, name);
				harness.SetUV0(brush, kOtherUVs);
				harness.Update();
				harness.SetLocalToTree(brush, math.mul(float4x4.Translate(new float3(0.25f, 0, 0)), brush.localToTree));
				harness.Update();
				Assert.That(Stat(ExactCSGStat.Brushes), Is.GreaterThan(1), "brushes whose faces were written: the ones it touches too");
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTrianglesAsBuiltAfresh(harness, $"{name} moved");
		}

		const ulong kPaintedEntity = 77;

		// a grid of paint on the top of post 1 0, (2, 0, 0) to (3.5, 2, 2), finer than its corners
		static void PaintTheTopOfThePost(ContentsTreeHarness harness)
		{
			NativeArray<ChiselPaintLayer> layers;
			using var _layers = layers = new NativeArray<ChiselPaintLayer>(1, Allocator.Temp);
			layers[0] = new ChiselPaintLayer { entityID = kPaintedEntity, surfaceIndex = 3, attribute = ChiselPaintAttribute.Color,
											   components = ChiselPaintComponents.XYZW, origin = new float3(2, 2, 0),
											   cellU = new float3(0.5f, 0, 0), cellV = new float3(0, 0, 0.5f), resolution = new int2(4, 5) };
			NativeArray<float> values;
			using var _values = values = new NativeArray<float>(layers[0].ValueCount, Allocator.Temp);
			for (int i = 0; i < values.Length; i++)
				values[i] = (i % 7) / 7.0f;
			Assert.That(harness.Tree.SetPaint(kPaintedEntity, layers, values), Is.EqualTo(ChiselPaintChange.Grids));
		}

		// paint on a new grid needs the brush's surfaces made again (CSGTreeNode.SetSurfacesDirty), not its CSG
		[Test]
		public void ABrushPaintedOnANewGrid_OnlyHasItsSurfacesMadeAgain()
		{
			var scene = ExactFaceReplayTests.Scene();
			ExactFaceReplayTests.Find(scene.roots, "post 1 0").entityID = kPaintedEntity;
			var harness = ContentsTreeHarness.Build(scene, captureExact: false);
			try
			{
				harness.Update();
				var brush  = Named(harness, "post 1 0");
				var before = TrianglesOf(harness, brush).Count;

				PaintTheTopOfThePost(harness);
				((CSGTreeNode)harness.TreeNodeOf(brush)).SetSurfacesDirty();
				harness.Update();
				Assert.That(Stat(ExactCSGStat.InputBrushes), Is.Zero, "brushes whose exact input was built again");
				Assert.That(Stat(ExactCSGStat.IndirectBrushes), Is.Zero, "brushes touching it searched again");
				Assert.That(Stat(ExactCSGStat.Brushes), Is.EqualTo(1), "brushes whose faces were written: only its own");
				Assert.That(TrianglesOf(harness, brush).Count, Is.GreaterThan(before), "its top cut at the paint's grid points");
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTrianglesAsBuiltAfresh(harness, "painted", PaintTheTopOfThePost);
		}

		// what an update that only makes surfaces again replaces is let go
		[Test]
		public void UpdatesThatOnlyMakeSurfacesAgain_LeaveNothingBehind()
		{
			static void Round()
			{
				using var harness = ContentsTreeHarness.Build(ExactFaceReplayTests.Scene(), captureExact: false);
				harness.Update();
				for (int step = 0; step < 3; step++)
				{
					foreach (var name in kBrushes)
						harness.SetUV0(Named(harness, name), new UVMatrix(new float4(0.5f, 0, 0, step), new float4(0, 0.5f, 0, step)));
					harness.Update();
					Assert.That(Stat(ExactCSGStat.InputBrushes), Is.Zero, "brushes whose exact input was built again");
				}
			}

			// the caches that grow once are made first
			Round();
			Round();
			Unity.Collections.LowLevel.Unsafe.UnsafeUtility.CheckForLeaks();
			Round();
			Assert.That(Unity.Collections.LowLevel.Unsafe.UnsafeUtility.CheckForLeaks(), Is.Zero, "a destroyed tree left allocations behind");
		}

		// Between two updates a brush is given another mapping, letting its mesh go, and then a third mapping that a hash
		// collision gives the id of the mesh it had: the brush's mesh is looked up again, not taken from the last update
		[Test]
		public void ABrushGivenItsOldMeshIDWithOtherUVs_UsesItsNewMesh()
		{
			var harness = ContentsTreeHarness.Build(ExactFaceReplayTests.Scene(), captureExact: false);
			try
			{
				harness.Update();
				var brush     = Named(harness, "post 1 0");
				var treeBrush = (CSGTreeBrush)harness.TreeNodeOf(brush);
				var oldID     = treeBrush.BrushMesh.brushMeshHash;
				harness.SetUV0(brush, kOtherUVs);
				Assume.That(BrushMeshManager.IsBrushMeshIDValid(oldID), Is.False, "the mesh it had is let go");
				harness.SetUV0(brush, new UVMatrix(new float4(0, 0.5f, 0, 0.1f), new float4(0.5f, 0, 0, 0.2f)), meshID: oldID);
				Assume.That(treeBrush.BrushMesh.brushMeshHash, Is.EqualTo(oldID));
				harness.Update();
				Assert.That(Stat(ExactCSGStat.InputBrushes), Is.Zero, "brushes whose exact input was built again");
				Assert.That(Stat(ExactCSGStat.MeshesLookedUp), Is.EqualTo(1), "meshes looked up again");
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTrianglesAsBuiltAfresh(harness, "its old mesh id");
		}

		// another mapping and another shape before one update: the shape is built again, and the brushes it touches
		[Test]
		public void ABrushGivenOtherUVsAndAnotherShape_IsBuiltAgain()
		{
			var harness = ContentsTreeHarness.Build(ExactFaceReplayTests.Scene(), captureExact: false);
			try
			{
				harness.Update();
				var brush = Named(harness, "post 1 0");
				harness.SetPlanes(brush, ContentsScene.BoxPlanes(new float3(2, 0, 0), new float3(3.5f, 2.5f, 2)));
				harness.SetUV0(brush, kOtherUVs);
				harness.Update();
				Assert.That(Stat(ExactCSGStat.InputBrushes), Is.EqualTo(1), "brushes whose exact input was built again");
				Assert.That(Stat(ExactCSGStat.Brushes), Is.GreaterThan(1), "brushes whose faces were written: the ones it touches too");
			}
			catch
			{
				harness.Dispose();
				throw;
			}
			AssertTrianglesAsBuiltAfresh(harness, "another shape");
		}
	}
}
