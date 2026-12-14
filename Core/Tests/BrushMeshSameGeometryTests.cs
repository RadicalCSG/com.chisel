using System;
using NUnit.Framework;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
	// Which mesh changes keep what the CSG made (BrushMeshBlob.SameGeometry): only the texture mapping of surfaces not on
	// a hotspot layout, and how textures straighten
	[TestFixture]
	public class BrushMeshSameGeometryTests
	{
		static readonly UVMatrix kOtherUVs = new UVMatrix(new float4(0.5f, 0.25f, 0, 0.3f), new float4(-0.25f, 0.5f, 0, 0.7f));

		static BlobAssetReference<BrushMeshBlob> Box(float3 min, float3 max)
		{
			Assert.That(ExactBrushOutline.FromPlanes(ContentsScene.BoxPlanes(min, max), out var brushMesh, out _), Is.True);
			var surfaceArray = new ChiselSurfaceArray();
			surfaceArray.EnsureSize(brushMesh.polygons.Length);
			for (int i = 0; i < surfaceArray.surfaces.Length; i++)
				surfaceArray.surfaces[i] = new ChiselSurface();
			var blob = BrushMeshManager.ConvertToBrushMeshBlob(brushMesh, in surfaceArray);
			Assert.That(blob.IsCreated, Is.True);
			return blob;
		}

		delegate void SurfaceChange(ref InternalChiselSurface surface);

		// whether a box is the same geometry as the box with the change made to the surface of its face 2
		static bool SameAfter(SurfaceChange change, SurfaceChange both = null)
		{
			var a = Box(new float3(0), new float3(1));
			var b = Box(new float3(0), new float3(1));
			try
			{
				if (both != null)
				{
					both(ref a.Value.polygons[2].surface);
					both(ref b.Value.polygons[2].surface);
				}
				change(ref b.Value.polygons[2].surface);
				Assert.That(BrushMeshBlob.SameContent(ref a.Value, ref b.Value), Is.False, "the change made the meshes differ");
				var same = BrushMeshBlob.SameGeometry(ref a.Value, ref b.Value);
				Assert.That(BrushMeshBlob.SameGeometry(ref b.Value, ref a.Value), Is.EqualTo(same), "both ways");
				return same;
			}
			finally
			{
				a.Dispose();
				b.Dispose();
			}
		}

		[Test]
		public void TheSameMesh_IsTheSameGeometry()
		{
			var a = Box(new float3(0), new float3(1));
			var b = Box(new float3(0), new float3(1));
			try
			{
				Assert.That(BrushMeshBlob.SameGeometry(ref a.Value, ref b.Value), Is.True);
			}
			finally
			{
				a.Dispose();
				b.Dispose();
			}
		}

		[Test]
		public void AnotherShape_IsNotTheSameGeometry()
		{
			var a = Box(new float3(0), new float3(1));
			var b = Box(new float3(0), new float3(1, 2, 1));
			try
			{
				Assert.That(BrushMeshBlob.SameGeometry(ref a.Value, ref b.Value), Is.False);
			}
			finally
			{
				a.Dispose();
				b.Dispose();
			}
		}

		[Test]
		public void AnotherMapping_IsTheSameGeometry()
		{
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.details.UV0 = kOtherUVs), Is.True, "uv0");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.textureScale = new float2(2, 3)), Is.True, "texture scale");
		}

		// a hotspot layout maps by the faces the CSG makes, so the layout's own mapping is not just this brush's
		[Test]
		public void AnotherMappingOnAHotspotSurface_IsNotTheSameGeometry()
		{
			static void OnALayout(ref InternalChiselSurface s) => s.hotspotLayout = 1;
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.details.UV0 = kOtherUVs, OnALayout), Is.False, "uv0");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.textureScale = new float2(2, 3), OnALayout), Is.False, "texture scale");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.hotspotLayout = 1), Is.False, "put on a layout");
		}

		// what the CSG, the brushes it touches or the faces' normals use
		[Test]
		public void AnythingElseOnASurface_IsNotTheSameGeometry()
		{
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.details.smoothingGroup = (SmoothingGroup)1u), Is.False, "smoothing group");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.details.detailFlags = (SurfaceDetailFlags)1), Is.False, "detail flags");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.details.hotspot.seed = 7), Is.False, "hotspot");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.destinationFlags = SurfaceDestinationFlags.None), Is.False, "destination flags");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.outputFlags = (SurfaceOutputFlags)(~(int)s.outputFlags)), Is.False, "output flags");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.hiddenBy = 1), Is.False, "hidden by");
			Assert.That(SameAfter((ref InternalChiselSurface s) => s.parameters.parameter1 = 12345), Is.False, "material");
		}

		// a brush given a mesh that only maps its surfaces another way is flagged for its surfaces, not its shape
		[Test]
		public void SetBrushMeshID_WithAnotherMapping_FlagsOnlyItsSurfaces()
		{
			var scene = new ContentsScene()
				.Add(ContentsSceneNode.Brush(ContentsScene.BoxPlanes(new float3(0), new float3(2)), name: "a"))
				.Add(ContentsSceneNode.Brush(ContentsScene.BoxPlanes(new float3(1), new float3(3)), name: "b"));
			using var harness = ContentsTreeHarness.Build(scene);
			Assert.That(harness.Update(), Is.True, "the CSG update did not run");
			var brush   = scene.roots[0];
			var brushID = ((CSGTreeBrush)harness.TreeNodeOf(brush)).CompactNodeID;
			ref var hierarchy = ref CompactHierarchyManager.GetHierarchy(brushID);

			harness.SetUV0(brush, kOtherUVs);
			Assert.That(hierarchy.StatusFlagsOf(brushID), Is.EqualTo(NodeStatusFlags.SurfaceModified), "another mapping");
			Assert.That(harness.Update(), Is.True, "the CSG update did not run");
			Assert.That(hierarchy.IsAnyStatusFlagSet(brushID), Is.False, "the update left flags on the brush");

			harness.SetPlanes(brush, ContentsScene.BoxPlanes(new float3(0), new float3(2.5f)));
			Assert.That(hierarchy.StatusFlagsOf(brushID), Is.EqualTo(NodeStatusFlags.ShapeModified | NodeStatusFlags.NeedAllTouchingUpdated), "another shape");
		}
	}
}
