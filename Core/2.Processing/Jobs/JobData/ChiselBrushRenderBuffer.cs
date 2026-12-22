using System;

using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using Unity.Burst;

using Debug = UnityEngine.Debug;

namespace Chisel.Core
{
    // How a surface's texture coordinates, tangents and lightmap coordinates follow from where its vertices are. They are
    // worked out whenever its buffer is stored (ChiselSurfaceRenderBuffer.Store), after the CSG, the weld, the hotspot cut
    // and the cleanup have put its vertices where they are, so what moves or adds a vertex only deals with positions.
    internal struct SurfaceTexturing
    {
        [Flags]
        enum Kind : int
        {
            OwnUVs  = 0,    // its uvs and tangents are as given: a hotspot tile's cells, a decal's own projection
            Mapped  = 1,    // its uvs are its mapping's
            Turns   = 2,    // a vertex drawn turned round has its u negated (MeshAlgorithms.TurnUVs)
        }

        // uv0 = (dot(u, (p, 1)), dot(v, (p, 1))) at a position p in the tree, the texture's scale in it
        public float4 u, v;
        // its plane's normal, which its lightmap coordinates and tangents lie along; zero leaves its lightmap coordinates
        // as given
        public float3 planeNormal;
        // the side its texture is seen from: a vertex whose normal faces away from it is drawn turned round
        public float3 frontNormal;
        Kind kind;
        // what its mapping does to a position before it is mapped, in the tree; none for most
        FaceStraightening straightening;

        public static SurfaceTexturing Of(float4x4 uvMatrix, bool turns, float3 planeNormal, float3 frontNormal, FaceStraightening straightening = default)
        {
            var rows = math.transpose(uvMatrix);
            return new SurfaceTexturing { u = rows.c0, v = rows.c1, planeNormal = planeNormal, frontNormal = frontNormal,
                                          kind = Kind.Mapped | (turns ? Kind.Turns : 0), straightening = straightening };
        }

        public static SurfaceTexturing OwnUVs(float3 planeNormal)
        {
            return new SurfaceTexturing { planeNormal = planeNormal, frontNormal = planeNormal, kind = Kind.OwnUVs };
        }

        // the same with its own uvs and tangents, its lightmap still following its plane
        public readonly SurfaceTexturing WithOwnUVs() => OwnUVs(planeNormal);

        // the back of a double sided surface: drawn with the front's uvs, seen from the other side
        public readonly SurfaceTexturing Back()
        {
            var back = this;
            back.frontNormal = -frontNormal;
            return back;
        }

        public readonly float4x4 Matrix => math.transpose(new float4x4(u, v, float4.zero, float4.zero));

        public readonly void Apply(NativeList<RenderVertex> vertices)
        {
            if ((kind & Kind.Mapped) != 0)
            {
                var matrix = Matrix;
                var turns  = (kind & Kind.Turns) != 0;
                if (straightening.IsNone)
                    MeshAlgorithms.ComputeUVs(vertices, matrix);
                else
                    MeshAlgorithms.ComputeUVs(vertices, matrix, in straightening);
                if (turns)
                    MeshAlgorithms.TurnUVs(vertices, frontNormal);
                MeshAlgorithms.ComputeTangents(vertices, planeNormal, matrix, turns ? MeshAlgorithms.TurnedUVMatrix(matrix) : matrix, frontNormal);
            }
            if (math.any(planeNormal != 0))
                MeshAlgorithms.ComputeLightmapCoordinates(vertices, planeNormal);
        }
    }

    internal struct ChiselSurfaceRenderBuffer
    {
        public int                          surfaceIndex;
        public int                          baseSurfaceIndex;
        // The decal drawn in this surface, which clicking it selects; 0 for the brush's own surfaces
        public ulong                        decalEntityID;
        // a transparent decal's piece: where its decal stacks (1 the lowest), which its mesh draws it in; 0 otherwise
        public int                          decalStack;
        // a transparent decal's piece that fades (DecalVolume.Fades): its mesh is its decal's own
        public bool                         decalFades;
        // an opaque decal's piece that the hotspot mapping of its surface draws no border round (ChiselDecalSettings.hotspotBorder)
        public bool                         decalHidesBorder;
        // a painted surface's index, which its paint is found by with its brush's entity (ChiselPaintLookup); -1 without
        public int                          paintSurface;
        // Its smoothing groups, as bits (0 for none): its normals are smoothed with the surfaces of the same entity around it
        // that share a bit with it, or have its smoothing key, from the triangles that are drawn (OutputSmoothNormals)
        public uint                         smoothingGroup;
        public uint                         smoothingKey;
		public SurfaceDestinationFlags      destinationFlags;
		public SurfaceDestinationParameters destinationParameters;
		// How many lightmap texels the surface gets (SurfaceOutputFlags.NoLightmap, SingleLightmapTexel)
		public SurfaceOutputFlags           outputFlags;
        // How its uvs, tangents and lightmap coordinates follow from its vertices' positions (Store)
        public SurfaceTexturing             texturing;

        public int    vertexCount;
        public int    indexCount;

        public uint   geometryHashValue;
        public uint   surfaceHashValue;
        // The geometry as the CSG and the weld made it, before a hotspot cut (geometryHashValue when it is not cut): what
        // the collider and the lightmap layout follow
        public uint   shapeHashValue;

        public MinMaxAABB aabb;  
        // The rectangle the surface's lightmap coordinates (RenderVertex.uv1) span in its plane: the lowest in xy, the highest in zw
        public float4 lightmapChart;

        public BlobArray<Int32>		   indices;
        public BlobArray<RenderVertex> renderVertices;
		public BlobArray<SelectVertex> selectVertices;
		public BlobArray<float3>	   colliderVertices;
		// The triangles of three distinct float positions on one line the weld left (OutputWeld.FindNeedles), by index:
		// what the weld across a model starts from (OutputModelWeld)
		public BlobArray<Int32>		   needles;
		// When what is drawn is cut into hotspot sections (after the model's weld): the collider's triangles, uncut
		public BlobArray<Int32>		   physicsIndices;
		public BlobArray<float3>	   physicsVertices;
		// The input the hotspot sections are built from after the model's weld (count 0: not cut)
		public HotspotSectionInput     sectionInput;
		// What hotspot mapping chose for the surface (the diagnostic view)
		public HotspotSurfaceInfo      hotspot;
		// What matching it again together with its coplanar neighbours takes (HotspotGroups)
		public HotspotSurfaceSource    hotspotSource;

		// What the surface is, as opposed to its triangles and vertices
		public void CopyDescription(ref ChiselSurfaceRenderBuffer from)
		{
			surfaceIndex          = from.surfaceIndex;
			baseSurfaceIndex      = from.baseSurfaceIndex;
			decalEntityID         = from.decalEntityID;
			decalStack            = from.decalStack;
			decalFades            = from.decalFades;
			decalHidesBorder      = from.decalHidesBorder;
			paintSurface          = from.paintSurface;
			smoothingGroup        = from.smoothingGroup;
			smoothingKey          = from.smoothingKey;
			destinationFlags      = from.destinationFlags;
			destinationParameters = from.destinationParameters;
			outputFlags           = from.outputFlags;
			texturing             = from.texturing;
		}

		public void CopySections(BlobBuilder builder, ref ChiselSurfaceRenderBuffer from)
		{
			sectionInput  = from.sectionInput;
			hotspot       = from.hotspot;
			hotspotSource = from.hotspotSource;
		}

		// The sections and the uncut collider triangles, as they are
		public void CopyHotspot(BlobBuilder builder, ref ChiselSurfaceRenderBuffer from)
		{
			CopySections(builder, ref from);
			builder.Construct(ref physicsIndices,  ref from.physicsIndices);
			builder.Construct(ref physicsVertices, ref from.physicsVertices);
		}

		// The triangles, vertices and what is derived from them, as they are
		public void CopyGeometry(BlobBuilder builder, ref ChiselSurfaceRenderBuffer from)
		{
			vertexCount       = from.vertexCount;
			indexCount        = from.indexCount;
			geometryHashValue = from.geometryHashValue;
			surfaceHashValue  = from.surfaceHashValue;
			shapeHashValue    = from.shapeHashValue;
			aabb              = from.aabb;
			lightmapChart     = from.lightmapChart;
			builder.Construct(ref indices,          ref from.indices);
			builder.Construct(ref renderVertices,   ref from.renderVertices);
			builder.Construct(ref selectVertices,   ref from.selectVertices);
			builder.Construct(ref colliderVertices, ref from.colliderVertices);
			builder.Construct(ref needles,          ref from.needles);
		}
		
		public readonly void FixUpOrdering(NativeList<Int32>		indices,
										   NativeList<float3>		colliderVertices,
										   NativeList<SelectVertex>	selectVertices,
										   NativeList<RenderVertex>	renderVertices)
		{
			UnityEngine.Debug.Assert(colliderVertices.Length == selectVertices.Length);
			UnityEngine.Debug.Assert(renderVertices.Length == selectVertices.Length);
			
			var indexRemap = new NativeList<int>(colliderVertices.Length, Allocator.TempJob);
			indexRemap.Resize(colliderVertices.Length, NativeArrayOptions.ClearMemory);
			for (int i = 0; i < colliderVertices.Length; i++)
			{
				indexRemap[i] = i;
			}

			for (int i = 0; i < colliderVertices.Length - 1; i++)
			{
				uint i_hash = math.hash(colliderVertices[i]);
				for (int j = i + 1; j < colliderVertices.Length; j++)
				{
					uint j_hash = math.hash(colliderVertices[j]);
					if (i_hash >= j_hash)
						continue;

					var index_i = indexRemap[i];
					var index_j = indexRemap[j];

					(colliderVertices[index_i], colliderVertices[index_j]) = (colliderVertices[index_j], colliderVertices[index_i]);
					(selectVertices[index_i], selectVertices[index_j]) = (selectVertices[index_j], selectVertices[index_i]);
					(renderVertices[index_i], renderVertices[index_j]) = (renderVertices[index_j], renderVertices[index_i]);
					(indexRemap[i], indexRemap[j]) = (indexRemap[j], indexRemap[i]);
					(i_hash, _) = (j_hash, i_hash);

					Debug.Assert(indexRemap[i] >= 0 && indexRemap[i] < colliderVertices.Length);
					Debug.Assert(indexRemap[j] >= 0 && indexRemap[j] < colliderVertices.Length);
				}
			}
			
			for (int i = 0; i < indices.Length; i+=3)
			{
				var a = indexRemap[indices[i + 0]];
				var b = indexRemap[indices[i + 1]];
				var c = indexRemap[indices[i + 2]];
				if (a < b && a < c)
				{
					indices[i + 0] = a;
					indices[i + 1] = b;
					indices[i + 2] = c;
				} else
				if (b < a && b < c)
				{
					indices[i + 0] = b;
					indices[i + 1] = c;
					indices[i + 2] = a;
				} else
				{
					indices[i + 0] = c;
					indices[i + 1] = a;
					indices[i + 2] = b;
				}
			}

			indexRemap.Dispose();


			for (int i = 0; i < indices.Length - 3; i += 3)
			{
				uint i_hash = math.hash(new int3(indices[i+0], indices[i + 1], indices[i + 2]));
				for (int j = i + 3; j < indices.Length; j += 3)
				{
					uint j_hash = math.hash(new int3(indices[j + 0], indices[j + 1], indices[j + 2]));
					if (i_hash >= j_hash)
						continue;

					(indices[i + 0], indices[j + 0]) = (indices[j + 0], indices[i + 0]);
					(indices[i + 1], indices[j + 1]) = (indices[j + 1], indices[i + 1]);
					(indices[i + 2], indices[j + 2]) = (indices[j + 2], indices[i + 2]);
					(i_hash, _) = (j_hash, i_hash);
				}
			}
		}

		[BurstDiscard]
		static void LogInconsistentVertexStreams(int surfaceIndex, int colliderCount, int selectCount, int renderCount, int indexCount)
		{
			Debug.LogError($"Chisel surface {surfaceIndex} produced mismatched vertex streams " +
						   $"(collider={colliderCount}, select={selectCount}, render={renderCount}, indices={indexCount}). " +
						   $"Dropping the surface to avoid generating out-of-range mesh indices.");
		}

		[GenerateTestsForBurstCompatibility]
        public void Construct(BlobBuilder					builder,
							  NativeList<Int32>				indices,
							  NativeList<float3>			colliderVertices,
							  NativeList<SelectVertex>		selectVertices,
							  NativeList<RenderVertex>		renderVertices,
							  int							surfaceIndex,
							  int							baseSurfaceIndex,
                              SurfaceDestinationFlags		destinationFlags,
							  SurfaceDestinationParameters	destinationParameters,
							  SurfaceOutputFlags				outputFlags,
							  in SurfaceTexturing			texturing = default)
		{
			this.texturing = texturing;
			int colliderCount = colliderVertices.Length, selectCount = selectVertices.Length, renderCount = renderVertices.Length, indexCount = indices.Length;
			if (colliderCount != renderCount || colliderCount != selectCount)
			{
				LogInconsistentVertexStreams(surfaceIndex, colliderCount, selectCount, renderCount, indexCount);

				this.surfaceIndex = surfaceIndex;
				this.baseSurfaceIndex = baseSurfaceIndex;
				this.decalEntityID = 0;
				this.decalStack = 0;
				this.decalFades = false;
				this.decalHidesBorder = false;
				this.paintSurface = -1;
				this.smoothingGroup = 0;
				this.smoothingKey = 0;
				this.destinationFlags = destinationFlags;
				this.destinationParameters = destinationParameters;
				this.outputFlags = outputFlags;
				this.lightmapChart = float4.zero;
				this.vertexCount = 0;
				this.indexCount = 0;
				this.surfaceHashValue = 0;
				this.geometryHashValue = 0;
				this.aabb = default;
				builder.Allocate(ref this.indices, 0);
				builder.Allocate(ref this.colliderVertices, 0);
				builder.Allocate(ref this.renderVertices, 0);
				builder.Allocate(ref this.selectVertices, 0);
				builder.Allocate(ref this.needles, 0);
				return;
			}

			OutputWeld.WeldSurface(indices, colliderVertices, selectVertices, renderVertices);

			FixUpOrdering(indices, colliderVertices, selectVertices, renderVertices);

			this.surfaceIndex = surfaceIndex;
			this.baseSurfaceIndex = baseSurfaceIndex;
			this.decalEntityID = 0;
			this.decalStack = 0;
			this.decalFades = false;
			this.decalHidesBorder = false;
			this.paintSurface = -1;
			this.smoothingGroup = 0;
			this.smoothingKey = 0;

			this.destinationFlags = destinationFlags;
			this.destinationParameters = destinationParameters;
			this.outputFlags = outputFlags;

			Store(builder, indices, colliderVertices, selectVertices, renderVertices);
		}

		// What a vertex is drawn with besides its position, which is part of the geometry's hash
		struct DrawnVertex
		{
			public float3 normal;
			public float4 tangent;
			public float2 uv0;
		}

		[GenerateTestsForBurstCompatibility]
		public void Store(BlobBuilder					builder,
						  NativeList<Int32>				indices,
						  NativeList<float3>			colliderVertices,
						  NativeList<SelectVertex>		selectVertices,
						  NativeList<RenderVertex>		renderVertices)
		{
			texturing.Apply(renderVertices);

			var vertexHashValue   = colliderVertices.Hash();
			var indicesHashValue  = indices.Hash();
			var geometryHashValue = math.hash(new uint2(vertexHashValue, indicesHashValue));

			this.vertexCount = colliderVertices.Length;
			this.indexCount = indices.Length;

			// The lightmap texels it gets are part of how it is drawn
			uint surfaceHash = (uint)LightmapUVLayout.ModeOf(outputFlags);
			var chartMin = new float2(float.PositiveInfinity);
			var chartMax = new float2(float.NegativeInfinity);
			for (int i = 0; i < renderVertices.Length; i++)
			{
				var renderVertex = renderVertices[i];
				surfaceHash = HashExtensions.Append(surfaceHash, new DrawnVertex { normal = renderVertex.normal, tangent = renderVertex.tangent, uv0 = renderVertex.uv0 });
				chartMin = math.min(chartMin, renderVertex.uv1);
				chartMax = math.max(chartMax, renderVertex.uv1);
			}

			this.surfaceHashValue = surfaceHash;
			this.lightmapChart = (renderVertices.Length > 0) ? new float4(chartMin, chartMax) : float4.zero;
			this.geometryHashValue = geometryHashValue;
			this.shapeHashValue    = geometryHashValue;

			this.aabb = colliderVertices.GetMinMax();

			var outputIndices			= builder.Construct(ref this.indices, indices);
			var outputColliderVertices	= builder.Construct(ref this.colliderVertices, colliderVertices);
			var outputRenderVertices	= builder.Construct(ref this.renderVertices, renderVertices);
			var outputSelectVertices	= builder.Construct(ref this.selectVertices, selectVertices);
			using (var needles = new NativeList<Int32>(Allocator.Temp))
			{
				OutputWeld.FindNeedles(indices, colliderVertices, needles);
				builder.Construct(ref this.needles, needles);
			}

			UnityEngine.Debug.Assert(outputColliderVertices.Length == this.vertexCount);
			UnityEngine.Debug.Assert(outputRenderVertices.Length == this.vertexCount);
			UnityEngine.Debug.Assert(outputSelectVertices.Length == this.vertexCount);
			Debug.Assert(outputIndices.Length == this.indexCount);
		}
    };

	// No padding: buffers are compared byte for byte (OutputModelWeld.SameBuffer), and padding is never written
	[System.Runtime.InteropServices.StructLayout(System.Runtime.InteropServices.LayoutKind.Sequential, Pack = 4)]
	internal struct ChiselQuerySurface
    {
        public int	surfaceIndex;
        public ulong	surfaceParameter;
        // a collider query's: SurfaceDestinationParameters.colliderLayer; 0 for the others (an int: a byte would leave padding)
        public int	colliderLayer;

        public int	vertexCount;
        public int	indexCount;

        public uint	geometryHashValue;
        public uint	surfaceHashValue;
    }

    internal struct ChiselQuerySurfaces
    {
        public CompactNodeID                    brushNodeID;
		public BlobArray<ChiselQuerySurface>    surfaces;
    }

    // A decal drawn with the triangles of the parts of a surface it cut out and kept (TransparentCutRegion): its slot, which
    // OutputTransparentCuts fills
    internal struct TransparentCutDecal
    {
        public int        slot;
        public int        surfaceUVs;   // 1: the surface's texture coordinates instead of its image's
        public DecalImage image;
    }

    // A part of a surface that decals cut out and kept (DecalRegion), in a slot of its own until OutputTransparentCuts joins it
    // with the rest of what it was cut from
    internal struct TransparentCutRegion
    {
        public int slot;
        public int below;       // the slot of what it was cut from: the surface's, or an opaque decal's
        public int decal;       // the topmost decal over it, in transparentCutDecals
        public int parent;      // the region with the decals below that one, in transparentCutRegions; -1 for none
    }

    internal struct ChiselBrushRenderBuffer
    {
        // Given to the buffer when it is built (RenderBufferSerial.Next): a buffer is not changed once built, so two with
        // the same serial hold the same. 0 when it was built without one. Kept first, out of its contents (ContentBytes).
        public ulong serial;
        public BlobArray<ChiselSurfaceRenderBuffer> surfaces;
        public BlobArray<ChiselQuerySurfaces>       querySurfaces;
        // the node the brush was created with
        public ulong entityID;
        public int surfaceOffset;
        public int surfaceCount;
        // none of its surfaces has a smoothing group (OutputSmoothNormals): set where the CSG builds it, kept by its copies;
        // false when that is not known
        public bool noSmoothingGroups;
        // it touches no brush before it in the tree, so as a subtractive or intersecting brush it cuts nothing there: set
        // where the CSG builds it, kept by its copies; false when that is not known
        public bool touchesNoEarlierBrush;
        // the decals that keep what they cut, and the parts of the surfaces they cut out; empty for most brushes
        public BlobArray<TransparentCutDecal> transparentCutDecals;
        public BlobArray<TransparentCutRegion> transparentCutRegions;

        // What a buffer is of, as opposed to its surfaces
        public void CopyBrush(BlobBuilder builder, ref ChiselBrushRenderBuffer from)
        {
            entityID              = from.entityID;
            noSmoothingGroups     = from.noSmoothingGroups;
            touchesNoEarlierBrush = from.touchesNoEarlierBrush;
            builder.Construct(ref transparentCutDecals, ref from.transparentCutDecals);
            builder.Construct(ref transparentCutRegions, ref from.transparentCutRegions);
        }

        // The bytes of what a buffer holds, without its serial: a blob's arrays point at their elements relative to
        // themselves, so these bytes are the same for two buffers built the same. The size of a blob's data sits in the
        // header in front of it (Unity.Entities BlobAssetHeader, 32 bytes, Length at 8).
        public static unsafe bool ContentBytes(BlobAssetReference<ChiselBrushRenderBuffer> buffer, out byte* data, out int length)
        {
            data = null;
            length = 0;
            if (!buffer.IsCreated)
                return false;
            var blob = (byte*)buffer.GetUnsafePtr();
            var size = *(int*)(blob - 32 + 8);
            if (size <= sizeof(ulong) || size >= (1 << 30))
                return false;
            data   = blob + sizeof(ulong);
            length = size - sizeof(ulong);
            return true;
        }

        // A hash of what a buffer holds (ContentBytes); false when it holds nothing
        public static unsafe bool ContentHash128(BlobAssetReference<ChiselBrushRenderBuffer> buffer, out uint4 hash)
        {
            hash = default;
            if (!ContentBytes(buffer, out var data, out var length))
                return false;
            hash = xxHash3.Hash128(data, length);
            return true;
        }
    };

    // The serials of the render buffers built (ChiselBrushRenderBuffer.serial), from any job
    internal static class RenderBufferSerial
    {
        struct Key { }
        static readonly SharedStatic<long> s_Last = SharedStatic<long>.GetOrCreate<Key>();

        public static ulong Next() => (ulong)System.Threading.Interlocked.Increment(ref s_Last.Data);
    }
}
