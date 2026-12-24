using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using Unity.Entities;

namespace Chisel.Core
{
	[BurstCompile(FloatPrecision.High, FloatMode.Strict, CompileSynchronously = true)]
	struct GenerateSurfaceTrianglesJob : IJobParallelForDefer
	{
		// Read
		// 'Required' for scheduling with index count
		[NoAlias, ReadOnly] public NativeList<IndexOrder> allUpdateBrushIndexOrders;

		[NoAlias, ReadOnly] public NativeList<BlobAssetReference<BasePolygonsBlob>> basePolygonCache;
		[NoAlias, ReadOnly] public NativeList<NodeTransformations> transformationCache;
		[NoAlias, ReadOnly] public NativeList<MinMaxAABB> brushTreeSpaceBounds;    // by node order
		[NoAlias, ReadOnly] public NativeList<BlobAssetReference<BrushesTouchedByBrush>> brushesTouchedByBrushCache;
		[NoAlias, ReadOnly] public NativeList<ExactFaceCache> exactFaceCache;      // by node order

		[NoAlias, ReadOnly] public NativeStream.Reader input;
		[NoAlias, ReadOnly] public NativeArray<MeshQuery> meshQueries;
		[NoAlias, ReadOnly] public CompactHierarchyManagerInstance.ReadOnlyEntityIDLookup entityIDLookup;
		[NoAlias, ReadOnly] public bool subtractiveWorkflow;
		[NoAlias, ReadOnly] public float normalSmoothingAngle;
		// Decals, lowest first. Empty when the tree has none.
		[NoAlias, ReadOnly] public NativeArray<DecalVolume> decalVolumes;
		// their bounds, in the same order
		[NoAlias, ReadOnly] public NativeArray<MinMaxAABB>  decalVolumeBounds;
		// The surfaces decals are limited to (DecalVolume.targetStart/targetCount)
		[NoAlias, ReadOnly] public NativeArray<ChiselDecalTarget> decalTargets;
		// The polygon decals' walls (DecalVolume.wallStart/wallCount)
		[NoAlias, ReadOnly] public NativeArray<DecalWall> decalWalls;
		// Hotspot layouts (ChiselHotspotStore.Gather): every layout's tiles, and where a layout's are (by id - 1)
		[NoAlias, ReadOnly] public NativeArray<HotspotTileData>   hotspotTiles;
		[NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
		// the materials layouts with variants are drawn with (HotspotLayoutData.variantStart)
		[NoAlias, ReadOnly] public NativeArray<ulong>             hotspotVariants;
		// The tree's paint, by surface
		[NoAlias, ReadOnly] public ChiselPaintLookup              paint;

		// Write
		[NativeDisableParallelForRestriction]
		[NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> brushRenderBufferCache;

		internal struct CompareSortByBasePlaneIndex : System.Collections.Generic.IComparer<ChiselQuerySurface>
		{
			public readonly int Compare(ChiselQuerySurface x, ChiselQuerySurface y)
			{
				var diff = x.surfaceParameter.CompareTo(y.surfaceParameter);
				if (diff != 0)
					return diff;
				if (x.colliderLayer != y.colliderLayer)
					return x.colliderLayer - y.colliderLayer;
				return x.surfaceIndex - y.surfaceIndex;
			}
		}
		internal readonly static CompareSortByBasePlaneIndex kCompareSortByBasePlaneIndex = new();

		// faceNormal, or turned round when every registered vertex faces the other way (UniqueVertexMapper.RegisterVertices
		// turns a reverse aligned part's normal)
		static float3 DrawnNormal(NativeList<RenderVertex> vertices, float3 faceNormal)
		{
			if (vertices.Length == 0)
				return faceNormal;
			for (int v = 0; v < vertices.Length; v++)
			{
				if (math.dot(vertices[v].normal, faceNormal) >= 0)
					return faceNormal;
			}
			return -faceNormal;
		}

		// How a surface's mapping straightens it, in the tree
		FaceStraightening StraighteningOf(int surf, int brushNodeOrder)
		{
			ref var straightenings = ref basePolygonCache[brushNodeOrder].Value.straightenings;
			if (surf >= straightenings.Length || straightenings[surf].IsNone)
				return default;
			var transform = transformationCache[brushNodeOrder];
			return straightenings[surf].Transformed(transform.nodeToTree, transform.treeToNode);
		}

		// After a surface's triangles have been registered: normal smoothing, UVs, tangents, lightmap coordinates, the decals on
		// it and its render buffer.
		unsafe void FinishSurface(int surf, int brushNodeOrder, ulong entityID, ref BlobArray<BaseSurface> baseSurfaces, float4x4 treeToPlane, float4x4 nodeToTree, float3 finalFaceNormal,
						   NativeList<int> surfaceIndexList, ref UniqueVertexMapper uniqueVertexMapper,
						   BlobBuilder builder, BlobBuilderArray<ChiselSurfaceRenderBuffer> surfaceBuffers,
						   ref DecalSurfaceBuilder decalBuilder, NativeList<int> decalCandidates, NativeList<byte> decalTargeted,
						   NativeArray<int> decalCandidateStart, TransparentCuts transparentCuts, SlotLayout slots)
		{
			var baseSurfaceCount = slots.baseSurfaceCount;
			// the side the surface is drawn on: turned round from finalFaceNormal when all its parts are (a subtractive
			// brush's walls; a pillar in the subtractive workflow). Hotspot tiles are laid out as seen from there
			var drawnNormal = DrawnNormal(uniqueVertexMapper.surfaceRenderVertices, finalFaceNormal);
			// a painted surface gets its paint's grid points as vertices, before anything is worked out from them
			if (paint.TryGetRange(entityID, baseSurfaces[surf].descriptionIndex, out var subdivision))
				PaintSubdivision.Subdivide(surfaceIndexList, ref uniqueVertexMapper, finalFaceNormal, paint, subdivision);
			using var surfaceCorners = CornersOf(surf, brushNodeOrder, entityID, ref baseSurfaces, finalFaceNormal);
			surfaceCorners.ApplyNormals(uniqueVertexMapper.surfaceRenderVertices);

			var flags = baseSurfaces[surf].destinationFlags;
			var outputFlags = baseSurfaces[surf].outputFlags;
			var parms = baseSurfaces[surf].destinationParameters;
			var uvMat = UVMatrixOf(ref baseSurfaces, surf, treeToPlane);
			// A surface whose material has a hotspot layout takes its uvs from the tile that fits what it draws
			var hotspot = baseSurfaces[surf].hotspotLayout;
			var sectionInput  = default(HotspotSectionInput);
			var hotspotInfo   = default(HotspotSurfaceInfo);
			var hotspotSource = default(HotspotSurfaceSource);
			var hotspotMapped = false;
			if (hotspot > 0 && hotspot <= hotspotLayouts.Length && hotspotLayouts[hotspot - 1].tileCount > 0)
			{
				var layout  = hotspotLayouts[hotspot - 1];
				// the faces round a pole, close enough to a flat circle, take one radial tile together, as their first
				// face's settings ask
				using var capFaces   = new NativeList<int>(16, Allocator.Temp);
				using var capCorners = new NativeList<float3>(64, Allocator.Temp);
				var cap  = HotspotCaps.Find(ref basePolygonCache[brushNodeOrder].Value, surf, capFaces, capCorners, out var capNormal);
				var lead = cap ? capFaces[0] : surf;
				var hotspotRight = float3.zero; var hotspotUp = float3.zero; var shape = default(HotspotShape);
				// locked to the object, its units: how many of the brush's own units a unit of the tree is (its scale)
				var ownUnits = 1.0f;
				if (cap)
				{
					if (math.dot(capNormal, drawnNormal) < 0)
						capNormal = -capNormal;
					var localNormal = math.mul(math.transpose(new float3x3(nodeToTree)), capNormal);
					// locked to the object, in the brush's own space and units; otherwise the tree's
					if (baseSurfaces[lead].textureInWorld)
						HotspotMatcher.Frame(capNormal, baseSurfaces[lead].hotspotRotation, baseSurfaces[lead].hotspotMirror, out hotspotRight, out hotspotUp);
					else
					{
						HotspotMatcher.Frame(capNormal, localNormal, nodeToTree, baseSurfaces[lead].hotspotRotation, baseSurfaces[lead].hotspotMirror, out hotspotRight, out hotspotUp);
						ownUnits = HotspotMatcher.OwnUnits(capNormal, math.normalizesafe(localNormal), math.inverse(nodeToTree), baseSurfaces[lead].hotspotRotation, baseSurfaces[lead].hotspotMirror);
					}
					shape = HotspotMatcher.ShapeOf(capCorners.AsArray(), hotspotRight, hotspotUp);
					cap = shape.radial;
				}
				if (!cap)
				{
					lead = surf;
					if (baseSurfaces[surf].textureInWorld)
						HotspotMatcher.Frame(drawnNormal, baseSurfaces[surf].hotspotRotation, baseSurfaces[surf].hotspotMirror, out hotspotRight, out hotspotUp);
					else
					{
						// the brush's own normal, facing as the drawn face does
						var ownNormal = math.normalizesafe(baseSurfaces[surf].localPlane.xyz);
						var toTree = math.transpose(math.inverse(nodeToTree));
						if (math.dot(math.mul(toTree, new float4(ownNormal, 0)).xyz, drawnNormal) < 0)
							ownNormal = -ownNormal;
						HotspotMatcher.Frame(drawnNormal, baseSurfaces[surf].localPlane.xyz, nodeToTree, baseSurfaces[surf].hotspotRotation, baseSurfaces[surf].hotspotMirror, out hotspotRight, out hotspotUp);
						ownUnits = HotspotMatcher.OwnUnits(drawnNormal, ownNormal, math.inverse(nodeToTree), baseSurfaces[surf].hotspotRotation, baseSurfaces[surf].hotspotMirror);
					}
					shape = HotspotMatcher.ShapeOf(uniqueVertexMapper.surfaceColliderVertices.AsArray(), hotspotRight, hotspotUp);
					HotspotMatcher.MaskOf(ref shape, uniqueVertexMapper.surfaceColliderVertices.AsArray(), surfaceIndexList.AsArray(), hotspotRight, hotspotUp);
				}
				// measured in the brush's own units when locked: a scaled brush's texture scales with it
				var density = (baseSurfaces[lead].hotspotDensity > 0 ? baseSurfaces[lead].hotspotDensity : 1) * ownUnits;
				var seed   = HotspotSurface.MatchSeed(baseSurfaces[lead].hotspotSeed, baseSurfaces[lead].descriptionIndex);
				var choice = HotspotMatcher.Choose(hotspotTiles, layout, shape, seed, baseSurfaces[lead].hotspotPinned, density: density,
													pinnedSheet: baseSurfaces[lead].hotspotPinnedSheet);
				// coplanar neighbors with this layout and frame, of any brush, are matched again together (HotspotGroups)
				if (!cap)
					hotspotSource = new HotspotSurfaceSource { layout = hotspot, right = hotspotRight, up = hotspotUp, normal = drawnNormal, seed = seed,
															   pinned = baseSurfaces[surf].hotspotPinned, pinnedSheet = baseSurfaces[surf].hotspotPinnedSheet,
															   density = density, offset = baseSurfaces[surf].hotspotOffset,
															   world = baseSurfaces[surf].textureInWorld };
				if (choice.tile >= 0)
				{
					// the tile's own sheet (another sheet drawn with the layout, its own texture and material)
					var sheet = HotspotMatcher.SheetOf(hotspotTiles[choice.tile], hotspotLayouts, layout);
					var onOtherSheet = hotspotTiles[choice.tile].sheet > 0;
					layout = sheet;
					uvMat = HotspotMatcher.Mapping(hotspotTiles[choice.tile], layout, shape, choice, hotspotRight, hotspotUp);
					hotspotMapped = true;
					// a tile that repeats, has a border, or whose repeats are moved along (a cap is mapped whole): what is drawn is cut
					// where its sections meet, after the model's weld (OutputHotspotSections)
					if (!cap && (hotspotTiles[choice.tile].border > 0 || choice.Repeated || math.any(baseSurfaces[surf].hotspotOffset != 0) ||
								 (baseSurfaces[surf].textureInWorld && (hotspotTiles[choice.tile].flags & HotspotTileFlags.PartialRepeats) != 0)))
						sectionInput = HotspotSections.Input(hotspotTiles[choice.tile], layout, shape, choice, hotspotRight, hotspotUp, density, baseSurfaces[surf].hotspotOffset,
															 baseSurfaces[surf].textureInWorld);
					var pinnedId = baseSurfaces[lead].hotspotPinned;
					hotspotInfo = HotspotDiagnostics.Info(hotspotTiles[choice.tile], layout, choice, sectionInput,
														  pinnedId != 0 && hotspotTiles[choice.tile].id == pinnedId &&
														  hotspotTiles[choice.tile].sheetIndex == baseSurfaces[lead].hotspotPinnedSheet, density);
					// the other sheet's material, or one of the materials drawn on the layout, as the seed picked it
					if (onOtherSheet)
					{
						if (layout.material != 0)
							parms.parameter1 = layout.material;
					} else if (layout.variantCount > 1 && layout.variantStart + choice.variant < hotspotVariants.Length)
						parms.parameter1 = hotspotVariants[layout.variantStart + choice.variant];
				}
			}
			
			// the parts drawn turned round (a subtractive brush's walls; all of them in the subtractive workflow) are seen from
			// behind the brush's plane: their u runs the other way, so the texture reads as from the front. A hotspot tile is
			// laid out from the drawn side already
			var frontNormal = subtractiveWorkflow ? -finalFaceNormal : finalFaceNormal;
			var turnUVs     = !hotspotMapped;
			// its uvs, tangents and lightmap coordinates, worked out from its vertices' positions each time it is stored
			var texturing   = SurfaceTexturing.Of(uvMat, turnUVs, finalFaceNormal, frontNormal,
												  hotspotMapped ? default : StraighteningOf(surf, brushNodeOrder));

			// Decals on this surface, each in its own slot
			var candidateStart = decalCandidateStart[surf];
			var candidateCount = decalCandidateStart[surf + 1] - candidateStart;
			var decalCut = false;
			var regionStart = transparentCuts.regionStart[surf];
			var regionsOf   = transparentCuts.regions.AsArray().Slice(regionStart, transparentCuts.regionStart[surf + 1] - regionStart);
			if (candidateCount > 0)
			{
				var candidates = new UnsafeList<int>(decalCandidates.GetUnsafeReadOnlyPtr() + candidateStart, candidateCount);
				var targeted   = new UnsafeList<byte>(decalTargeted.GetUnsafeReadOnlyPtr() + candidateStart, candidateCount);
				var volumes    = decalVolumes;
				var anyOmni    = false;
				for (int k = 0; k < candidateCount && !anyOmni; k++)
					anyOmni = decalVolumes[candidates[k]].IsOmni;
				UnsafeList<DecalEdgeJoin> decalJoins = default;
				UnsafeList<int> decalJoinStart = default;
				FindDecalJoins(surf, brushNodeOrder, drawnNormal, surfaceIndexList, uniqueVertexMapper.surfaceRenderVertices,
							   candidates, targeted, ref decalJoins, ref decalJoinStart);
				NativeArray<DecalVolume> onSurface = default;
				UnsafeList<int> onSurfaceIndices = default;
				if (anyOmni && uniqueVertexMapper.surfaceRenderVertices.Length > 0)
				{
					// an omni-directional decal lies flat on this surface
					onSurface        = new NativeArray<DecalVolume>(candidateCount, Allocator.Temp);
					onSurfaceIndices = new UnsafeList<int>(candidateCount, Allocator.Temp);
					var pointOnPlane = (double3)uniqueVertexMapper.surfaceRenderVertices[0].position;
					for (int k = 0; k < candidateCount; k++)
					{
						var volume = decalVolumes[candidates[k]];
						onSurface[k] = volume.IsOmni ? volume.OnSurface(drawnNormal, pointOnPlane) : volume;
						onSurfaceIndices.Add(k);
					}
					volumes    = onSurface;
					candidates = onSurfaceIndices;
				}
				decalCut = decalBuilder.Build(surfaceIndexList, uniqueVertexMapper.surfaceRenderVertices,
											  uniqueVertexMapper.surfaceSelectVertices, volumes, decalWalls, candidates, targeted, flags, decalJoins, decalJoinStart, regionsOf);
				if (decalJoinStart.IsCreated)
				{
					decalJoins.Dispose();
					decalJoinStart.Dispose();
				}
				if (onSurfaceIndices.IsCreated)
					onSurfaceIndices.Dispose();
				if (decalCut)
				{
					// what is left of the surface, with its attributes before the decals next to it are cleaned against it
					var remaining = decalBuilder.surface;
					surfaceCorners.ApplyNormals(remaining.renderVertices);
					// before the decals' pieces are cleaned against it
					texturing.Apply(remaining.renderVertices);
				}
				for (int k = 0; k < candidateCount; k++)
				{
					var decalOutput = decalBuilder.decals[k];
					var volumeIndex = decalCandidates[candidateStart + k];
					var volume      = decalVolumes[volumeIndex];
					// one drawn on regions of the surface has no triangles of its own yet (OutputTransparentCuts)
					var transparentCut = HasTransparentCut(k, regionsOf, decalBuilder);
					if (decalOutput.IsEmpty && !transparentCut)
						continue;
					surfaceCorners.ApplyNormals(decalOutput.renderVertices);
					var pieceTexturing = TextureDecal(volume, decalOutput, texturing);
					// where the surface's triangles crossed the decal's outline, both have corners that change nothing
					if (decalCut && !volume.IsTransparent)
					{
						var remaining = decalBuilder.surface;
						OutputMeshCleanup.CleanSharedOutline(decalOutput.indices, decalOutput.colliderVertices, decalOutput.selectVertices, decalOutput.renderVertices,
															 remaining.indices, remaining.colliderVertices, remaining.selectVertices, remaining.renderVertices);
					}
					var slot = baseSurfaceCount + candidateStart + k;
					ConstructDecal(ref surfaceBuffers[slot], builder, decalOutput, volume, volumeIndex, slot, surf, flags, parms, outputFlags, pieceTexturing, ref baseSurfaces[surf]);
					if (transparentCut)
					{
						transparentCuts.decalOf[candidateStart + k] = transparentCuts.decals.Length;
						transparentCuts.decals.Add(new TransparentCutDecal
						{
							slot       = slot,
							surfaceUVs = volume.UsesSurfaceUVs ? 1 : 0,
							image      = DecalImage.Of(onSurface.IsCreated ? onSurface[k] : volume)
						});
					}
				}
				if (onSurface.IsCreated)
					onSurface.Dispose();
			}

			ref var buf = ref surfaceBuffers[surf];
			if (decalCut)
			{
				// An opaque decal took part of this surface: the rest of it is drawn instead
				var remaining = decalBuilder.surface;
				buf.Construct(builder, remaining.indices, remaining.colliderVertices,
							  remaining.selectVertices, remaining.renderVertices,
							  surf, surf, flags & ~SurfaceDestinationFlags.Collidable, parms, outputFlags, texturing);

				// and the collider keeps the whole surface, which the weld moves as it moves a decal's pieces
				if ((flags & SurfaceDestinationFlags.Collidable) != 0)
				{
					var copySlot = slots.FirstCopySlot + surf;
					ref var copy = ref surfaceBuffers[copySlot];
					copy.Construct(builder, surfaceIndexList,
								   uniqueVertexMapper.surfaceColliderVertices,
								   uniqueVertexMapper.surfaceSelectVertices,
								   uniqueVertexMapper.surfaceRenderVertices,
								   copySlot, surf, SurfaceDestinationFlags.Collidable, parms, outputFlags, texturing);
					copy.decalEntityID = CuttingDecal(decalCandidates, candidateStart, candidateCount);
				}
			} else
			buf.Construct(builder, surfaceIndexList,
						uniqueVertexMapper.surfaceColliderVertices,
						uniqueVertexMapper.surfaceSelectVertices,
						uniqueVertexMapper.surfaceRenderVertices,
						surf, surf, flags, parms, outputFlags, texturing);
			buf.smoothingGroup = baseSurfaces[surf].smoothingGroup;
			buf.smoothingKey   = baseSurfaces[surf].smoothingKey;
			buf.sectionInput = sectionInput;
			buf.hotspot       = hotspotInfo;
			buf.hotspotSource = hotspotSource;
			AddPaint(ref buf, entityID, baseSurfaces[surf].descriptionIndex, parms);

			for (int r = 0; r < regionsOf.Length; r++)
			{
				// also when only regions over it have triangles: they find the decals below them through it
				if (!HasTriangles(r, regionsOf, decalBuilder))
					continue;
				var region = regionsOf[r];
				var output = decalBuilder.regions[r];
				var slot   = slots.FirstRegionSlot + regionStart + r;
				ref var regionBuffer = ref surfaceBuffers[slot];
				surfaceCorners.ApplyNormals(output.renderVertices);
				if (region.owner < 0)
				{
					// the surface goes on there: the weld, the hotspot sections and the smoothing take it as they take the rest of it
					texturing.Apply(output.renderVertices);
					regionBuffer.Construct(builder, output.indices, output.colliderVertices, output.selectVertices, output.renderVertices,
										   slot, surf, flags & ~SurfaceDestinationFlags.Collidable, parms, outputFlags, texturing);
					regionBuffer.smoothingGroup = baseSurfaces[surf].smoothingGroup;
					regionBuffer.smoothingKey   = baseSurfaces[surf].smoothingKey;
					regionBuffer.sectionInput   = sectionInput;
					regionBuffer.hotspot        = hotspotInfo;
					regionBuffer.hotspotSource  = hotspotSource;
					AddPaint(ref regionBuffer, entityID, baseSurfaces[surf].descriptionIndex, parms);
				} else
				{
					var volumeIndex = decalCandidates[candidateStart + region.owner];
					var volume      = decalVolumes[volumeIndex];
					ConstructDecal(ref regionBuffer, builder, output, volume, volumeIndex, slot, surf, flags, parms, outputFlags,
								   TextureDecal(volume, output, texturing), ref baseSurfaces[surf]);
				}
				transparentCuts.regionOf[regionStart + r] = transparentCuts.regionSlots.Length;
				transparentCuts.regionSlots.Add(new TransparentCutRegion
				{
					slot   = slot,
					below  = region.owner < 0 ? surf : baseSurfaceCount + candidateStart + region.owner,
					decal  = transparentCuts.decalOf[candidateStart + region.candidate],
					parent = region.parent < 0 ? -1 : transparentCuts.regionOf[regionStart + region.parent]
				});
			}

			if (HasBackFace(flags, outputFlags))
				FinishBackFace(surf, entityID, flags, parms, outputFlags, texturing.Back(), surfaceIndexList, ref uniqueVertexMapper, builder, surfaceBuffers, slots);
		}

		// What the decals that keep their cut made of a brush's surfaces (DecalRegion): the regions each surface may have, and
		// those it has
		struct TransparentCuts
		{
			public NativeList<DecalRegion>   regions;
			public NativeArray<int>          regionStart;   // per surface, its first region; their count at the end
			public NativeArray<int>          regionOf;      // per region, its place in regionSlots
			public NativeArray<int>          decalOf;       // per candidate, its place in decals
			public NativeList<TransparentCutDecal> decals;
			public NativeList<TransparentCutRegion> regionSlots;
		}

		// Whether anything was cut out for a region, or for one with more decals over it
		static bool HasTriangles(int region, NativeSlice<DecalRegion> regionsOf, in DecalSurfaceBuilder builder)
		{
			if (!builder.regions[region].IsEmpty)
				return true;
			// the regions over it come after it
			for (int r = region + 1; r < regionsOf.Length; r++)
			{
				if (regionsOf[r].parent == region && HasTriangles(r, regionsOf, builder))
					return true;
			}
			return false;
		}

		// Whether a decal is drawn on a region
		static bool HasTransparentCut(int candidate, NativeSlice<DecalRegion> regionsOf, in DecalSurfaceBuilder builder)
		{
			for (int r = 0; r < regionsOf.Length; r++)
			{
				if (regionsOf[r].candidate == candidate && HasTriangles(r, regionsOf, builder))
					return true;
			}
			return false;
		}

		// A decal's pieces get the surface's uvs, or keep the decal's own projection as the builder gave it (perspective: no
		// one mapping)
		static SurfaceTexturing TextureDecal(in DecalVolume volume, in DecalSurfaceOutput output, in SurfaceTexturing texturing)
		{
			var pieceTexturing = volume.UsesSurfaceUVs ? texturing : texturing.WithOwnUVs();
			if (!volume.UsesSurfaceUVs)
				MeshAlgorithms.ComputeTangents(output.indices, output.renderVertices);
			pieceTexturing.Apply(output.renderVertices);
			return pieceTexturing;
		}

		static void ConstructDecal(ref ChiselSurfaceRenderBuffer buffer, BlobBuilder builder, in DecalSurfaceOutput output, in DecalVolume volume, int volumeIndex, int slot, int surf,
								   SurfaceDestinationFlags flags, SurfaceDestinationParameters parms, SurfaceOutputFlags outputFlags, in SurfaceTexturing texturing, ref BaseSurface baseSurface)
		{
			parms.parameter1 = volume.renderMaterial;
			if (volume.IsTransparent)
				parms.parameter2 = 0;
			buffer.Construct(builder, output.indices, output.colliderVertices, output.selectVertices, output.renderVertices,
							 slot, surf, volume.GetDestinationFlags(flags), parms, outputFlags, texturing);
			buffer.decalEntityID    = volume.entityID;
			buffer.smoothingGroup   = baseSurface.smoothingGroup;
			buffer.smoothingKey     = baseSurface.smoothingKey;
			buffer.decalHidesBorder = !volume.IsTransparent && !volume.HasHotspotBorder;
			// the volumes stack lowest first
			if (volume.IsTransparent)
				buffer.decalStack = volumeIndex + 1;
			buffer.decalFades = volume.Fades;
		}

		readonly void AddPaint(ref ChiselSurfaceRenderBuffer buffer, ulong entityID, int paintSurface, in SurfaceDestinationParameters parms)
		{
			// the attributes its material's shader takes paint in are in its mesh, painted or not
			if (paint.TryGetMaterial(parms.parameter1, out var materialRange))
				buffer.surfaceHashValue = math.hash(new uint2(buffer.surfaceHashValue, materialRange.hash));
			// paint is found by the brush's entity and the surface's index, when the surface's mesh is copied; its hash
			// goes in last, by xor, so new values can replace it in place (ChiselPaintStore.SetValues)
			if (paint.TryGetRange(entityID, paintSurface, out var paintRange))
			{
				buffer.paintSurface     = paintSurface;
				buffer.surfaceHashValue ^= paintRange.hash;
			}
		}

		static float2 TextureScaleOf(ref BlobArray<BaseSurface> baseSurfaces, int surf)
		{
			var scale = baseSurfaces[surf].textureScale;
			return math.select(scale, 1, scale <= 0);
		}

		// From the tree to a surface's own uvs, without a hotspot tile. A texture that isn't square is scaled along its short
		// axis; a hotspot tile maps the surface without it
		static float4x4 UVMatrixOf(ref BlobArray<BaseSurface> baseSurfaces, int surf, float4x4 treeToPlane)
		{
			var UV0 = baseSurfaces[surf].UV0.Scaled(TextureScaleOf(ref baseSurfaces, surf));
			return math.mul(UV0.ToFloat4x4(), treeToPlane);
		}

		// How far from a surface a vertex may be and still be on it, for smoothing
		const float kSmoothingDistance = 0.005f;

		struct SmoothingFace
		{
			public float3 normal;   // facing as drawn
			public int    brush;
			public ulong  entity;   // the brush's, shared by a generator's brushes
			public uint   group;    // its smoothing groups, as bits
			public uint   key;      // a displaced surface's columns are smoothed as one (BaseSurface.smoothingKey)

			// Faces are smoothed together when their smoothing groups have a bit in common, as in 3ds Max, or they have the
			// same key; within a brush, or its generator (all the brushes it made)
			public readonly bool InGroupWith(in SmoothingFace other)
			{
				var shared = (group & other.group) != 0 || (key != 0 && key == other.key);
				return shared && (brush == other.brush || (entity != 0 && entity == other.entity));
			}
		}

		ulong EntityOf(int brushNodeOrder)
		{
			ref var polygons = ref basePolygonCache[brushNodeOrder].Value.polygons;
			return polygons.Length > 0 ? entityIDLookup.SafeGetNodeEntityID(polygons[0].nodeIndexOrder.compactNodeID) : 0;
		}

		// A surface's normals as a function of where on it they are: their values at its brush polygon's corners, in
		// between them over the polygon. Whatever adds vertices to the surface (the CSG, paint, decals) takes them from it,
		// so the surface is shaded the same however it is cut, and two surfaces that share an edge agree along it.
		struct SurfaceCorners : System.IDisposable
		{
			// the normals are smoothed (else the face's)
			public bool        smooth;
			public float3      faceNormal;
			// the polygon's normal, the way its corners go round counterclockwise
			public float3      areaNormal;
			public NativeList<float3> corners;
			public NativeList<float3> normals;
			// how much each corner counts at a position
			public NativeList<float>  weights;

			// The corners' weights at a position: one corner, along an edge, or Wachspress coordinates inside
			public void Weigh(float3 position)
			{
				var count = corners.Length;
				weights.Clear();
				weights.Resize(count, NativeArrayOptions.ClearMemory);
				// at a corner (the CSG's vertex for it can be a little off where its planes meet at shallow angles)
				for (int i = 0; i < count; i++)
				{
					if (math.lengthsq(position - corners[i]) < kSmoothingDistance * kSmoothingDistance)
					{
						weights[i] = 1;
						return;
					}
				}
				// on an edge, or just outside the polygon: along the nearest edge
				var inside = float.MaxValue; var nearest = 0; var along = 0.0f;
				for (int i = 0; i < count; i++)
				{
					var from = corners[i];
					var edge = corners[(i + 1) % count] - from;
					var length = math.length(edge);
					if (!(length > 0)) continue;
					var side = math.dot(math.cross(edge, position - from), areaNormal) / length;
					if (side < inside)
					{
						inside  = side;
						nearest = i;
						along   = math.saturate(math.dot(position - from, edge) / (length * length));
					}
				}
				if (inside <= kSmoothingDistance)
				{
					weights[nearest] = 1 - along;
					weights[(nearest + 1) % count] = along;
					return;
				}
				var sum = 0.0f;
				for (int i = 0; i < count; i++)
				{
					var previous = corners[(i + count - 1) % count];
					var corner   = corners[i];
					var next     = corners[(i + 1) % count];
					var weight   = Area(previous, corner, next) / (Area(position, previous, corner) * Area(position, corner, next));
					weights[i] = weight;
					sum += weight;
				}
				for (int i = 0; i < count; i++)
					weights[i] /= sum;
			}

			readonly float Area(float3 a, float3 b, float3 c) => math.dot(math.cross(b - a, c - a), areaNormal);

			public void ApplyNormals(NativeList<RenderVertex> vertices)
			{
				if (!smooth)
					return;
				for (int v = 0; v < vertices.Length; v++)
				{
					var vertex = vertices[v];
					// a reverse aligned face (one of a subtractive brush) is drawn turned round, and so is its normal
					var reversed = math.dot(vertex.normal, faceNormal) < 0;
					Weigh(vertex.position);
					var normal = float3.zero;
					for (int i = 0; i < weights.Length; i++)
						normal += normals[i] * weights[i];
					vertex.normal = math.normalizesafe(normal, faceNormal);
					if (reversed)
						vertex.normal = -vertex.normal;
					vertices[v] = vertex;
				}
			}

			public void Dispose()
			{
				if (corners.IsCreated) corners.Dispose();
				if (normals.IsCreated) normals.Dispose();
				if (weights.IsCreated) weights.Dispose();
			}
		}

		// A corner's normal is shared by the surfaces around it that are smoothed together: two surfaces at the corner
		// are when they are in the same smoothing group (not 0) of the same brush or generator, or within the model's smoothing angle
		// of each other, and so are the surfaces joined to them that way, so a curved surface has no seams however
		// many faces turn round the corner. Every surface counts once, coplanar ones of different brushes included.
		SurfaceCorners CornersOf(int surf, int brushNodeOrder, ulong entityID, ref BlobArray<BaseSurface> baseSurfaces, float3 finalFaceNormal)
		{
			var result = new SurfaceCorners { faceNormal = finalFaceNormal };
			var smoothingGroup = baseSurfaces[surf].smoothingGroup;
			var smoothingKey   = baseSurfaces[surf].smoothingKey;
			var byAngle        = normalSmoothingAngle > 0.0001f;
			ref var blob = ref basePolygonCache[brushNodeOrder].Value;
			var wantsNormals   = byAngle || smoothingGroup != 0 || smoothingKey != 0;
			if (!wantsNormals)
				return result;

			ref var polygon = ref blob.polygons[surf];
			var cornerCount = polygon.endEdgeIndex - polygon.startEdgeIndex;
			if (cornerCount < 3)
				return result;
			result.corners = new NativeList<float3>(cornerCount, Allocator.Temp);
			result.weights = new NativeList<float>(cornerCount, Allocator.Temp);
			var newell = float3.zero;
			for (int e = polygon.startEdgeIndex; e < polygon.endEdgeIndex; e++)
			{
				result.corners.Add(blob.vertices[blob.edges[e].index1]);
				newell += math.cross(blob.vertices[blob.edges[e].index1], blob.vertices[blob.edges[e].index2]);
			}
			result.areaNormal = math.normalizesafe(newell, finalFaceNormal);
			result.normals = new NativeList<float3>(cornerCount, Allocator.Temp);
			var positions = result.corners;
			var smoothingCos   = byAngle ? math.cos(math.radians(normalSmoothingAngle)) : 2.0f;

			// the surfaces whose planes pass by this one's corners: (brush, surface), and the plane in the tree, normalized
			float3 min = positions[0], max = positions[0];
			for (int v = 1; v < positions.Length; v++) { min = math.min(min, positions[v]); max = math.max(max, positions[v]); }
			var center  = (min + max) * 0.5f;
			var extents = (max - min) * 0.5f + kSmoothingDistance;
			float3 reachMin = min - kSmoothingDistance, reachMax = max + kSmoothingDistance;
			using var nearby = new NativeList<int2>(64, Allocator.Temp);
			using var planes = new NativeList<float4>(64, Allocator.Temp);
			for (int otherBrushIdx = 0; otherBrushIdx < basePolygonCache.Length; otherBrushIdx++)
			{
				if (!basePolygonCache[otherBrushIdx].IsCreated) continue;
				var otherBounds = brushTreeSpaceBounds[otherBrushIdx];
				if (math.any(otherBounds.Min > reachMax) || math.any(otherBounds.Max < reachMin)) continue;
				// only the brush's own surfaces can be in its smoothing group
				if (!byAngle && otherBrushIdx != brushNodeOrder && (entityID == 0 || EntityOf(otherBrushIdx) != entityID)) continue;
				ref var otherSurfaces = ref basePolygonCache[otherBrushIdx].Value.surfaces;
				var otherNodeToTreeInvTrans = math.transpose(transformationCache[otherBrushIdx].treeToNode);
				for (int otherSurf = 0; otherSurf < otherSurfaces.Length; otherSurf++)
				{
					if (otherBrushIdx == brushNodeOrder && otherSurf == surf) continue;
					if (otherSurfaces[otherSurf].hidden) continue;
					var plane  = math.mul(otherNodeToTreeInvTrans, otherSurfaces[otherSurf].localPlane);
					var length = math.length(plane.xyz);
					if (!(length > 0)) continue;
					plane /= length;
					if (math.abs(math.dot(plane.xyz, center) + plane.w) > math.dot(math.abs(plane.xyz), extents)) continue;
					nearby.Add(new int2(otherBrushIdx, otherSurf));
					planes.Add(plane);
				}
			}

			using var faces  = new NativeList<SmoothingFace>(16, Allocator.Temp);
			NativeList<bool> joined;
			using var _joined = joined = new NativeList<bool>(16, Allocator.Temp);
			using var stack  = new NativeList<int>(16, Allocator.Temp);
			var anySmoothed = false;
			for (int v = 0; v < positions.Length; v++)
			{
				var position = positions[v];
				// the surfaces the vertex is on, this one first
				faces.Clear();
				faces.Add(new SmoothingFace { normal = finalFaceNormal, brush = brushNodeOrder, entity = entityID, group = smoothingGroup, key = smoothingKey });
				for (int a = 0; a < planes.Length; a++)
				{
					var plane = planes[a];
					if (math.abs(math.dot(plane.xyz, position) + plane.w) >= kSmoothingDistance)
						continue;
					// only a surface the vertex is on, not one whose plane goes through it somewhere else
					if (!OnPolygon(ref basePolygonCache[nearby[a].x].Value, nearby[a].y, plane.xyz, position))
						continue;
					// inwards against inwards in the subtractive workflow
					var normal = subtractiveWorkflow ? -plane.xyz : plane.xyz;
					var brush  = nearby[a].x;
					ref var otherSurface = ref basePolygonCache[brush].Value.surfaces[nearby[a].y];
					var other  = new SmoothingFace { normal = normal, brush = brush, entity = EntityOf(brush), group = otherSurface.smoothingGroup, key = otherSurface.smoothingKey };
					// a face of a subtractive brush is drawn turned round: one smoothed with this one that faces well away
					// from it is that (a wall between two brushes, across the surface, is not)
					if (faces[0].InGroupWith(other) && math.dot(normal, finalFaceNormal) < -0.5f)
						other.normal = normal = -normal;
					// a surface of another brush in the same plane, with the same smoothing, is the same surface; one with
					// other smoothing is not, or which of the two came first would decide what is smoothed
					var same   = false;
					for (int f = 0; f < faces.Length && !same; f++)
						same = faces[f].brush != brush && faces[f].group == other.group && faces[f].key == other.key && math.dot(faces[f].normal, normal) > 0.99999f;
					if (!same)
						faces.Add(other);
				}

				// the surfaces joined to this one, one after another
				joined.Clear();
				joined.Resize(faces.Length, NativeArrayOptions.ClearMemory);
				joined[0] = true;
				stack.Clear();
				stack.Add(0);
				var smoothedNormal = float3.zero;
				while (stack.Length > 0)
				{
					var f = stack[stack.Length - 1];
					stack.RemoveAt(stack.Length - 1);
					smoothedNormal += faces[f].normal;
					for (int o = 0; o < faces.Length; o++)
					{
						if (joined[o])
							continue;
						// by smoothing group only with this face, as in 3ds Max; by angle, on from face to face
						if (!faces[0].InGroupWith(faces[o]) && math.dot(faces[f].normal, faces[o].normal) < smoothingCos)
							continue;
						joined[o] = true;
						stack.Add(o);
					}
				}

				var cornerNormal = math.normalizesafe(smoothedNormal, finalFaceNormal);
				anySmoothed |= math.dot(cornerNormal, finalFaceNormal) < 0.99999f;
				result.normals.Add(cornerNormal);
			}
			// a surface no other is smoothed with is flat
			result.smooth = anySmoothed;
			return result;
		}

		// Whether a point on a polygon's plane is inside its outline (or on it), in the tree's space
		static bool OnPolygon(ref BasePolygonsBlob blob, int polygonIndex, float3 normal, float3 point)
		{
			ref var polygon = ref blob.polygons[polygonIndex];
			if (polygon.endEdgeIndex - polygon.startEdgeIndex < 3)
				return false;
			bool anyLeft = false, anyRight = false;
			for (int e = polygon.startEdgeIndex; e < polygon.endEdgeIndex; e++)
			{
				var from  = blob.vertices[blob.edges[e].index1];
				var to    = blob.vertices[blob.edges[e].index2];
				var along = to - from;
				var edgeLength = math.length(along);
				if (!(edgeLength > 0)) continue;
				// how far the point is from the edge's line, to one side or the other
				var side = math.dot(math.cross(along, point - from), normal) / edgeLength;
				if (side >  kSmoothingDistance) anyLeft  = true;
				if (side < -kSmoothingDistance) anyRight = true;
				if (anyLeft && anyRight)
					return false;
			}
			return true;
		}

		// A double sided surface that is drawn: its back is drawn too (SurfaceOutputFlags.DoubleSided)
		static bool HasBackFace(SurfaceDestinationFlags flags, SurfaceOutputFlags outputFlags)
		{
			return (outputFlags & SurfaceOutputFlags.DoubleSided) != 0 && (flags & SurfaceDestinationFlags.Renderable) != 0;
		}

		static bool AnyBackFaces(ref BlobArray<BaseSurface> baseSurfaces, int baseSurfaceCount)
		{
			for (int s = 0; s < baseSurfaceCount; s++)
			{
				if (HasBackFace(baseSurfaces[s].destinationFlags, baseSurfaces[s].outputFlags))
					return true;
			}
			return false;
		}

		// The back of a double sided surface, in its own slot: its triangles turned over, normal and tangent the other way.
		// It is only drawn, never collides. Marked with the brush's entity: like a decal's pieces it follows the surface
		// through the weld, and picking it picks the brush. It is drawn with the surface's own uvs (no decals, no hotspot).
		void FinishBackFace(int surf, ulong entityID, SurfaceDestinationFlags flags, SurfaceDestinationParameters parms, SurfaceOutputFlags outputFlags, in SurfaceTexturing texturing,
							NativeList<int> surfaceIndexList, ref UniqueVertexMapper uniqueVertexMapper, BlobBuilder builder,
							BlobBuilderArray<ChiselSurfaceRenderBuffer> surfaceBuffers, SlotLayout layout)
		{
			if (surfaceIndexList.Length < 3)
				return;
			using var indices          = new NativeList<int>(surfaceIndexList.Length, Allocator.Temp);
			using var colliderVertices = new NativeList<float3>(uniqueVertexMapper.surfaceColliderVertices.Length, Allocator.Temp);
			using var selectVertices   = new NativeList<SelectVertex>(uniqueVertexMapper.surfaceSelectVertices.Length, Allocator.Temp);
			using var renderVertices   = new NativeList<RenderVertex>(uniqueVertexMapper.surfaceRenderVertices.Length, Allocator.Temp);
			for (int i = 0; i + 2 < surfaceIndexList.Length; i += 3)
			{
				indices.Add(surfaceIndexList[i]);
				indices.Add(surfaceIndexList[i + 2]);
				indices.Add(surfaceIndexList[i + 1]);
			}
			colliderVertices.AddRange(uniqueVertexMapper.surfaceColliderVertices.AsArray());
			selectVertices.AddRange(uniqueVertexMapper.surfaceSelectVertices.AsArray());
			for (int v = 0; v < uniqueVertexMapper.surfaceRenderVertices.Length; v++)
			{
				var vertex = uniqueVertexMapper.surfaceRenderVertices[v];
				vertex.normal  = -vertex.normal;
				vertex.tangent = new float4(vertex.tangent.xyz, -vertex.tangent.w);
				renderVertices.Add(vertex);
			}
			var slot = layout.FirstBackSlot + surf;
			ref var back = ref surfaceBuffers[slot];
			back.Construct(builder, indices, colliderVertices, selectVertices, renderVertices,
						   slot, surf, flags & ~SurfaceDestinationFlags.Collidable, parms, outputFlags & ~SurfaceOutputFlags.DoubleSided, texturing);
			back.decalEntityID = entityID;
		}

		// A brush's slots: its surfaces, a slot per decal candidate, and when it has candidates, a slot per surface for
		// the uncut collider copy of a surface an opaque decal cut
		// and, while the Discarded debug visualization is shown and the CSG removed something, a slot per surface for that;
		// and with a double sided surface, a slot per surface for the back faces;
		// and a slot per region the decals that keep their cut may make
		struct SlotLayout
		{
			public int  baseSurfaceCount;
			public int  candidateCount;
			public bool discarded;
			public bool backFaces;
			public int  regionCount;

			public readonly int FirstCopySlot      => baseSurfaceCount + candidateCount;
			public readonly int FirstDiscardedSlot => FirstCopySlot + (candidateCount > 0 ? baseSurfaceCount : 0);
			public readonly int FirstBackSlot      => FirstDiscardedSlot + (discarded ? baseSurfaceCount : 0);
			public readonly int FirstRegionSlot    => FirstBackSlot + (backFaces ? baseSurfaceCount : 0);
			public readonly int Count              => FirstRegionSlot + regionCount;
		}

		// The category ExactCSGJob writes the removed part of a face with
		const CategoryIndex kDiscardedPart = CategoryIndex.Inside;

		// What the CSG removed of a surface, in its own slot, only for the Discarded debug visualization. Marked with the
		// brush's own entity: like a decal's pieces it is drawn over the output, so the weld and hotspot mapping leave it
		// alone, and picking it picks the brush. Textured by the surface's own uvs, as the other helper surfaces are.
		void FinishDiscarded(int surf, int brushNodeOrder, ref BlobArray<BaseSurface> baseSurfaces, float4x4 treeToPlane, NativeList<int4> parts, NativeList<int> partIndices,
							 UnsafeList<float3> vertices, float3 finalFaceNormal, ulong entityID, NativeList<int> surfaceIndexList,
							 ref UniqueVertexMapper uniqueVertexMapper, BlobBuilder builder,
							 BlobBuilderArray<ChiselSurfaceRenderBuffer> surfaceBuffers, SlotLayout layout)
		{
			for (int p = 0; p < parts.Length; p++)
			{
				var part = parts[p];
				if (part.x != surf || part.w < 3 || part.y != (int)kDiscardedPart)
					continue;
				var prevCount = surfaceIndexList.Length;
				for (int t = part.z; t + 2 < part.z + part.w; t += 3)
				{
					surfaceIndexList.Add(partIndices[t]);
					surfaceIndexList.Add(subtractiveWorkflow ? partIndices[t + 2] : partIndices[t + 1]);
					surfaceIndexList.Add(subtractiveWorkflow ? partIndices[t + 1] : partIndices[t + 2]);
				}
				uniqueVertexMapper.RegisterVertices(surfaceIndexList, prevCount, vertices, finalFaceNormal, entityID, CategoryIndex.ValidAligned);
			}
			if (surfaceIndexList.Length == 0)
				return;
			var frontNormal = subtractiveWorkflow ? -finalFaceNormal : finalFaceNormal;
			var texturing   = SurfaceTexturing.Of(UVMatrixOf(ref baseSurfaces, surf, treeToPlane), true, finalFaceNormal, frontNormal, StraighteningOf(surf, brushNodeOrder));
			var slot = layout.FirstDiscardedSlot + surf;
			ref var buffer = ref surfaceBuffers[slot];
			buffer.Construct(builder, surfaceIndexList,
							 uniqueVertexMapper.surfaceColliderVertices,
							 uniqueVertexMapper.surfaceSelectVertices,
							 uniqueVertexMapper.surfaceRenderVertices,
							 slot, surf, SurfaceDestinationFlags.Discarded, baseSurfaces[surf].destinationParameters, baseSurfaces[surf].outputFlags, texturing);
			buffer.decalEntityID = entityID;
		}

		// The topmost opaque decal on the surface: the collider copy is marked as the decal's, like its pieces
		ulong CuttingDecal(NativeList<int> decalCandidates, int candidateStart, int candidateCount)
		{
			for (int k = candidateCount - 1; k > 0; k--)
			{
				var volume = decalVolumes[decalCandidates[candidateStart + k]];
				if (!volume.IsTransparent)
					return volume.entityID;
			}
			return decalVolumes[decalCandidates[candidateStart]].entityID;
		}

		// A surface as a query lists it
		internal static ChiselQuerySurface QuerySurfaceOf(ref ChiselSurfaceRenderBuffer buffer, int slot, MeshQuery meshQuery)
		{
			var surfaceParameterIndex = (meshQuery.LayerParameterIndex >= SurfaceParameterIndex.Parameter1 &&
											meshQuery.LayerParameterIndex <= SurfaceParameterIndex.MaxParameterIndex) ?
											(int)meshQuery.LayerParameterIndex - 1 : -1;
			// colliders are split by their layer as well as by their physics material
			var byColliderLayer = meshQuery.LayerParameterIndex == SurfaceParameterIndex.PhysicsMaterial;
			return new ChiselQuerySurface
			{
				surfaceIndex      = slot,
				surfaceParameter  = surfaceParameterIndex < 0 ? 0 : buffer.destinationParameters.parameters[surfaceParameterIndex],
				colliderLayer     = byColliderLayer ? buffer.destinationParameters.colliderLayer : 0,
				vertexCount       = buffer.vertexCount,
				indexCount        = buffer.indexCount,
				surfaceHashValue  = buffer.surfaceHashValue,
				geometryHashValue = buffer.geometryHashValue
			};
		}

		// After every surface: the empty decal slots, the mesh queries, and the brush's render buffer in the cache.
		void FinishBrush(IndexOrder brushIndexOrder, int brushNodeOrder, BlobBuilder builder, ref ChiselBrushRenderBuffer root,
						 BlobBuilderArray<ChiselSurfaceRenderBuffer> surfaceBuffers, NativeArray<int> decalCandidateStart, TransparentCuts transparentCuts, SlotLayout layout)
		{
			var baseSurfaceCount = layout.baseSurfaceCount;
			// Decal slots nothing was drawn in still say which surface they belong to
			for (int s = 0; s < baseSurfaceCount; s++)
			{
				for (int c = decalCandidateStart[s]; c < decalCandidateStart[s + 1]; c++)
				{
					ref var emptySlot = ref surfaceBuffers[baseSurfaceCount + c];
					if (emptySlot.vertexCount != 0)
						continue;
					emptySlot.surfaceIndex     = baseSurfaceCount + c;
					emptySlot.baseSurfaceIndex = s;
				}
				for (int r = transparentCuts.regionStart[s]; r < transparentCuts.regionStart[s + 1]; r++)
				{
					surfaceBuffers[layout.FirstRegionSlot + r].surfaceIndex     = layout.FirstRegionSlot + r;
					surfaceBuffers[layout.FirstRegionSlot + r].baseSurfaceIndex = s;
				}
			}
			var firstCopySlot      = layout.FirstCopySlot;
			var firstDiscardedSlot = layout.FirstDiscardedSlot;
			var firstBackSlot      = layout.FirstBackSlot;
			for (int s = firstCopySlot; s < layout.FirstRegionSlot; s++)
			{
				ref var emptySlot = ref surfaceBuffers[s];
				if (emptySlot.vertexCount != 0)
					continue;
				emptySlot.surfaceIndex     = s;
				emptySlot.baseSurfaceIndex = (s - firstCopySlot) % baseSurfaceCount;
			}

			using var queryList = new NativeList<ChiselQuerySurface>(surfaceBuffers.Length, Allocator.Temp);
			var queryArr = builder.Allocate(ref root.querySurfaces, meshQueries.Length);
			for (int t = 0; t < meshQueries.Length; t++)
			{
				var meshQuery = meshQueries[t];
				var layerQueryMask = meshQuery.LayerQueryMask;
				var layerQuery = meshQuery.LayerQuery;
				// a collider copy only goes to colliders, and what the CSG removed only to the Discarded visualization, never
				// to the hidden surfaces
				var colliderQuery  = (layerQuery & SurfaceDestinationFlags.Collidable) != 0;
				var discardedQuery = (layerQuery & SurfaceDestinationFlags.Discarded) != 0;

				queryList.Clear();
				for (int s = 0; s < surfaceBuffers.Length; s++)
				{
					ref var buffer = ref surfaceBuffers[s];
					// A slot that has no triangles is left out: a surface that was skipped above was never
					// constructed, so its surfaceIndex is 0 and would make its entry read surface 0.
					if (buffer.vertexCount == 0 || buffer.indexCount == 0)
						continue;
					var destinationFlags = buffer.destinationFlags;
					if ((destinationFlags & layerQueryMask) != layerQuery)
						continue;
					if (s >= firstCopySlot && s < firstDiscardedSlot && !colliderQuery)
						continue;
					if (s >= firstDiscardedSlot && s < firstBackSlot && !discardedQuery)
						continue;

					queryList.AddNoResize(QuerySurfaceOf(ref buffer, s, meshQuery));
				}
				queryList.Sort(kCompareSortByBasePlaneIndex);

				builder.Construct(ref queryArr[t].surfaces, queryList);
				queryArr[t].brushNodeID = brushIndexOrder.compactNodeID;
			}


			builder.Construct(ref root.transparentCutDecals, transparentCuts.decals);
			builder.Construct(ref root.transparentCutRegions, transparentCuts.regionSlots);
			root.surfaceOffset = 0;
			root.surfaceCount = surfaceBuffers.Length;

			var brushRenderBuffer = builder.CreateBlobAssetReference<ChiselBrushRenderBuffer>(Allocator.Persistent);
			if (brushRenderBufferCache[brushNodeOrder].IsCreated)
			{
				brushRenderBufferCache[brushNodeOrder].Dispose();
				brushRenderBufferCache[brushNodeOrder] = default;
			}
			brushRenderBufferCache[brushNodeOrder] = brushRenderBuffer;
		}

		// The frame a surface is textured in, and the normal its vertices get.
		void SurfaceFrame(ref BlobArray<BaseSurface> baseSurfaces, int surf, float4x4 treeToNode, float4x4 nodeToTreeInvTrans,
						  out float4x4 treeToPlane, out float3 finalFaceNormal)
		{
			var plane = baseSurfaces[surf].localPlane;
			var planeNormalMap = math.mul(nodeToTreeInvTrans, plane);
			// uvs relative to the object (locked), or to the world: from the plane as it lies in the tree
			if (baseSurfaces[surf].textureInWorld)
			{
				var treePlane = planeNormalMap / math.length(planeNormalMap.xyz);
				treeToPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(treePlane);
			} else
			{
				var localToPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(plane);
				treeToPlane = math.mul(localToPlane, treeToNode);
			}
			var map3DTo2D = new Map3DTo2D(planeNormalMap.xyz);
			finalFaceNormal = map3DTo2D.normal;
			if (subtractiveWorkflow)
				finalFaceNormal = -finalFaceNormal;   // lighting for the "inside"
		}

		// Whether none of the brushes it touches comes before it in the tree: false when that isn't known
		bool TouchesNoEarlierBrush(int brushNodeOrder)
		{
			if (brushNodeOrder >= brushesTouchedByBrushCache.Length || !brushesTouchedByBrushCache[brushNodeOrder].IsCreated)
				return false;
			ref var touching = ref brushesTouchedByBrushCache[brushNodeOrder].Value.brushIntersections;
			for (int i = 0; i < touching.Length; i++)
			{
				if (touching[i].nodeIndexOrder.nodeOrder < brushNodeOrder)
					return false;
			}
			return true;
		}

		public unsafe void Execute(int index)
		{
			var count = input.BeginForEachIndex(index);
			if (count == 0)
				return;
			var brushIndexOrder = input.Read<IndexOrder>();
			var brushNodeOrder  = brushIndexOrder.nodeOrder;
			var surfaceCount    = input.Read<int>();

			// All parts of all surfaces: vertices concatenated, indices already offset into them.
			var vertices = new UnsafeList<float3>(64, Allocator.Temp);
			NativeList<int> partIndices;
			using var _partIndices = partIndices = new NativeList<int>(256, Allocator.Temp);
			NativeList<int4> parts;     // (surface, category, first index, index count)
			using var _parts = parts = new NativeList<int4>(surfaceCount * 2, Allocator.Temp);
			DecalSurfaceBuilder decalBuilder = default;
			try
			{
				for (int s = 0; s < surfaceCount; s++)
				{
					var partCount = input.Read<int>();
					if (partCount == 0)
						continue;
					// the face's vertices once, then each part's triangles into them; a part after the first gets a copy of
					// them, as its vertices take its own normal (UniqueVertexMapper.RegisterVertices)
					var vertexCount = input.Read<int>();
					var faceStart   = vertices.Length;
					for (int v = 0; v < vertexCount; v++)
						vertices.Add(input.Read<float3>());
					for (int p = 0; p < partCount; p++)
					{
						var vertexOffset = faceStart;
						if (p > 0)
						{
							vertexOffset = vertices.Length;
							for (int v = 0; v < vertexCount; v++)
								vertices.Add(vertices[faceStart + v]);
						}
						var category   = input.Read<int>();
						var indexCount = input.Read<int>();
						var first      = partIndices.Length;
						for (int i = 0; i < indexCount; i++)
							partIndices.Add(vertexOffset + input.Read<int>());
						parts.Add(new int4(s, category, first, indexCount));
					}
				}
				input.EndForEachIndex();

				if (!basePolygonCache[brushNodeOrder].IsCreated)
					return;

				ulong entityID = entityIDLookup.SafeGetNodeEntityID(brushIndexOrder.compactNodeID);
				ref var baseSurfaces = ref basePolygonCache[brushNodeOrder].Value.surfaces;
				var transform = transformationCache[brushNodeOrder];
				var treeToNode = transform.treeToNode;
				var nodeToTreeInvTrans = math.transpose(treeToNode);
				var baseSurfaceCount = math.min(surfaceCount, baseSurfaces.Length);

				NativeList<int> decalCandidates;
				using var _decalCandidates = decalCandidates = new NativeList<int>(16, Allocator.Temp);
				NativeList<byte> decalTargeted;
				using var _decalTargeted = decalTargeted = new NativeList<byte>(16, Allocator.Temp);
				NativeArray<int> decalCandidateStart;
				using var _decalCandidateStart = decalCandidateStart = new NativeArray<int>(baseSurfaceCount + 1, Allocator.Temp);
				float3 brushMin = float3.zero, brushMax = float3.zero;
				if (vertices.Length > 0)
				{
					brushMin = brushMax = vertices[0];
					for (int v = 1; v < vertices.Length; v++)
					{
						brushMin = math.min(brushMin, vertices[v]);
						brushMax = math.max(brushMax, vertices[v]);
					}
				}
				FindDecalCandidates(ref baseSurfaces, nodeToTreeInvTrans, vertices.Length > 0, brushMin, brushMax, entityID, parts, decalCandidates, decalTargeted, decalCandidateStart);
				if (decalCandidates.Length > 0)
					decalBuilder = DecalSurfaceBuilder.Create(Allocator.Temp);

				TransparentCuts transparentCuts;
				using var _regions     = transparentCuts.regions     = new NativeList<DecalRegion>(Allocator.Temp);
				using var _regionStart = transparentCuts.regionStart = new NativeArray<int>(baseSurfaceCount + 1, Allocator.Temp);
				using var _decalOf     = transparentCuts.decalOf     = new NativeArray<int>(decalCandidates.Length, Allocator.Temp);
				using var _decals      = transparentCuts.decals      = new NativeList<TransparentCutDecal>(Allocator.Temp);
				using var _regionSlots = transparentCuts.regionSlots = new NativeList<TransparentCutRegion>(Allocator.Temp);
				for (int s = 0; s < baseSurfaceCount && decalCandidates.Length > 0; s++)
				{
					var first = decalCandidateStart[s];
					var length = decalCandidateStart[s + 1] - first;
					DecalRegions.Find(decalVolumes, decalCandidates.AsArray().Slice(first, length), decalTargeted.AsArray().Slice(first, length), transparentCuts.regions);
					transparentCuts.regionStart[s + 1] = transparentCuts.regions.Length;
				}
				using var _regionOf    = transparentCuts.regionOf    = new NativeArray<int>(transparentCuts.regions.Length, Allocator.Temp);

				UniqueVertexMapper uniqueVertexMapper;
				using var _uniqueVertexMapper = uniqueVertexMapper = new()
				{
					indexRemap = new NativeArray<int>(math.max(1, vertices.Length), Allocator.Temp),
					surfaceColliderVertices = new NativeList<float3>(vertices.Length, Allocator.Temp),
					surfaceSelectVertices = new NativeList<SelectVertex>(vertices.Length, Allocator.Temp),
					surfaceRenderVertices = new NativeList<RenderVertex>(vertices.Length, Allocator.Temp)
				};

				NativeList<int> surfaceIndexList;
				using var _surfaceIndexList = surfaceIndexList = new NativeList<int>(partIndices.Length, Allocator.Temp);

				using var builder = new BlobBuilder(Allocator.Temp, 4096);
				ref var root = ref builder.ConstructRoot<ChiselBrushRenderBuffer>();
				// its surfaces take their smoothing groups from the brush's
				var noSmoothingGroups = true;
				for (int surf = 0; surf < baseSurfaceCount; surf++)
					noSmoothingGroups &= baseSurfaces[surf].smoothingGroup == 0 && baseSurfaces[surf].smoothingKey == 0;
				root.noSmoothingGroups = noSmoothingGroups;
				root.touchesNoEarlierBrush = TouchesNoEarlierBrush(brushNodeOrder);
				var anyDiscarded = false;
				for (int p = 0; p < parts.Length && !anyDiscarded; p++)
					anyDiscarded = parts[p].y == (int)kDiscardedPart;
				var layout = new SlotLayout { baseSurfaceCount = baseSurfaceCount, candidateCount = decalCandidates.Length, discarded = anyDiscarded,
											  backFaces = AnyBackFaces(ref baseSurfaces, baseSurfaceCount), regionCount = transparentCuts.regions.Length };
				var surfaceBuffers = builder.Allocate(ref root.surfaces, layout.Count);

				for (int surf = 0; surf < baseSurfaceCount; surf++)
				{
					uniqueVertexMapper.Reset();
					surfaceIndexList.Clear();
					SurfaceFrame(ref baseSurfaces, surf, treeToNode, nodeToTreeInvTrans, out var treeToPlane, out var finalFaceNormal);
					if (anyDiscarded)
					{
						FinishDiscarded(surf, brushNodeOrder, ref baseSurfaces, treeToPlane, parts, partIndices, vertices, finalFaceNormal, entityID, surfaceIndexList, ref uniqueVertexMapper,
										builder, surfaceBuffers, layout);
						uniqueVertexMapper.Reset();
						surfaceIndexList.Clear();
					}
					for (int p = 0; p < parts.Length; p++)
					{
						var part = parts[p];
						if (part.x != surf || part.w < 3 || part.y == (int)kDiscardedPart)
							continue;
						var interiorCat = (CategoryIndex)part.y;
						bool flip = (interiorCat == CategoryIndex.ValidAligned) == subtractiveWorkflow;
						var prevCount = surfaceIndexList.Length;
						for (int t = part.z; t + 2 < part.z + part.w; t += 3)
						{
							surfaceIndexList.Add(partIndices[t]);
							surfaceIndexList.Add(flip ? partIndices[t + 2] : partIndices[t + 1]);
							surfaceIndexList.Add(flip ? partIndices[t + 1] : partIndices[t + 2]);
						}
						uniqueVertexMapper.RegisterVertices(surfaceIndexList, prevCount, vertices, finalFaceNormal, entityID, interiorCat);
					}
					if (surfaceIndexList.Length == 0)
						continue;
					FinishSurface(surf, brushNodeOrder, entityID, ref baseSurfaces, treeToPlane, transform.nodeToTree, finalFaceNormal, surfaceIndexList, ref uniqueVertexMapper,
								  builder, surfaceBuffers, ref decalBuilder, decalCandidates, decalTargeted, decalCandidateStart, transparentCuts, layout);
				}
				root.entityID = entityID;
				root.serial   = RenderBufferSerial.Next();
				FinishBrush(brushIndexOrder, brushNodeOrder, builder, ref root, surfaceBuffers, decalCandidateStart, transparentCuts, layout);
			}
			finally
			{
				decalBuilder.Dispose();
				vertices.Dispose();
			}
		}

		// An omni-directional decal has an image of its own on each surface, and a trim says itself where its pieces meet
		static bool JoinsAtEdges(in DecalVolume volume, byte targeted)
		{
			return targeted != 0 && volume.IsTransparent && volume.surfaceOffset > 0 && !volume.IsOmni && !volume.HasJoins;
		}

		// For each candidate, where its pieces on this surface go on until they meet those on another (DecalSurfaceBuilder.Build).
		// Leaves the lists uncreated when there is nowhere.
		void FindDecalJoins(int surf, int brushNodeOrder, float3 drawnNormal, NativeList<int> surfaceIndexList, NativeList<RenderVertex> renderVertices,
							UnsafeList<int> candidates, UnsafeList<byte> targeted, ref UnsafeList<DecalEdgeJoin> joins, ref UnsafeList<int> joinStart)
		{
			if (renderVertices.Length == 0)
				return;
			BoundsOf(renderVertices, out var surfaceMin, out var surfaceMax);
			var box = new MinMaxAABB { Min = float.PositiveInfinity, Max = float.NegativeInfinity };
			for (int k = 0; k < candidates.Length; k++)
			{
				var volume = decalVolumes[candidates[k]];
				if (!JoinsAtEdges(volume, targeted[k]) || !volume.Overlaps(surfaceMin, surfaceMax))
					continue;
				box.Min = math.min(box.Min, volume.boundsMin);
				box.Max = math.max(box.Max, volume.boundsMax);
			}
			if (math.any(box.Min > box.Max))
				return;

			var finder = new DecalEdgeJoins
			{
				basePolygonCache           = basePolygonCache,
				transformationCache        = transformationCache,
				brushTreeSpaceBounds       = brushTreeSpaceBounds,
				brushesTouchedByBrushCache = brushesTouchedByBrushCache,
				faceCache                  = exactFaceCache,
				entityIDLookup             = entityIDLookup,
				subtractiveWorkflow        = subtractiveWorkflow
			};
			var found = new UnsafeList<DecalEdgeJoin>(8, Allocator.Temp);
			finder.Find(brushNodeOrder, surf, surfaceIndexList, renderVertices, math.normalizesafe((double3)drawnNormal), box, ref found);
			if (found.Length > 0)
			{
				joins     = new UnsafeList<DecalEdgeJoin>(found.Length, Allocator.Temp);
				joinStart = new UnsafeList<int>(candidates.Length + 1, Allocator.Temp);
				for (int k = 0; k < candidates.Length; k++)
				{
					joinStart.Add(joins.Length);
					var volume = decalVolumes[candidates[k]];
					if (!JoinsAtEdges(volume, targeted[k]))
						continue;
					for (int j = 0; j < found.Length; j++)
					{
						if (DecalEdgeJoins.Crosses(volume, decalWalls, decalTargets, found[j]))
							joins.Add(found[j]);
					}
				}
				joinStart.Add(joins.Length);
			}
			found.Dispose();
		}

		static void BoundsOf(NativeList<RenderVertex> vertices, out float3 min, out float3 max)
		{
			min = max = vertices[0].position;
			for (int v = 1; v < vertices.Length; v++)
			{
				min = math.min(min, vertices[v].position);
				max = math.max(max, vertices[v].position);
			}
		}

		static void BoundsOf(NativeArray<float3> vertices, out float3 min, out float3 max)
		{
			min = max = float3.zero;
			if (vertices.Length == 0)
				return;
			min = max = vertices[0];
			for (int v = 1; v < vertices.Length; v++)
			{
				min = math.min(min, vertices[v]);
				max = math.max(max, vertices[v]);
			}
		}

		// Whether every part of a surface the CSG kept is reverse aligned: drawn turned round from its face normal
		// (UniqueVertexMapper.RegisterVertices), as DrawnNormal finds from its vertices
		static bool PartsReversed(NativeList<int4> parts, int surf)
		{
			var any = false;
			for (int p = 0; p < parts.Length; p++)
			{
				var part = parts[p];
				if (part.x != surf || part.w < 3 || part.y == (int)kDiscardedPart)
					continue;
				if (part.y != (int)CategoryIndex.ReverseAligned && part.y != (int)CategoryIndex.ValidReverseAligned)
					return false;
				any = true;
			}
			return any;
		}

		unsafe void FindDecalCandidates(ref BlobArray<BaseSurface> baseSurfaces, float4x4 nodeToTreeInvTrans, bool hasVertices, float3 brushMin, float3 brushMax,
										ulong brushEntityID, NativeList<int4> parts, NativeList<int> candidates, NativeList<byte> targeted, NativeArray<int> start)
		{
			candidates.Clear();
			targeted.Clear();
			for (int s = 0; s < start.Length; s++)
				start[s] = 0;
			if (!decalVolumes.IsCreated || decalVolumes.Length == 0 || !hasVertices)
				return;

			var volumes = (DecalVolume*)decalVolumes.GetUnsafeReadOnlyPtr();

			// The decals near the brush, once for all of its surfaces. A map has thousands of decals, so only their bounds are
			// read for this
			var bounds = (MinMaxAABB*)decalVolumeBounds.GetUnsafeReadOnlyPtr();
			using var nearBrush = new NativeList<int>(math.min(decalVolumes.Length, 64), Allocator.Temp);
			for (int d = 0; d < decalVolumeBounds.Length; d++)
			{
				if (math.all(brushMax >= bounds[d].Min) && math.all(brushMin <= bounds[d].Max))
					nearBrush.Add(d);
			}
			if (nearBrush.Length == 0)
				return;

			var surfaceCount = start.Length - 1;
			for (int s = 0; s < surfaceCount; s++)
			{
				start[s] = candidates.Length;
				if (s >= baseSurfaces.Length ||
					(baseSurfaces[s].destinationFlags & SurfaceDestinationFlags.Renderable) == 0)
					continue;
				var plane  = (double4)math.mul(nodeToTreeInvTrans, baseSurfaces[s].localPlane);
				var length = math.length(plane.xyz);
				if (!(length > 0))
					continue;
				plane /= length;
				for (int i = 0; i < nearBrush.Length; i++)
				{
					var d = nearBrush[i];
					ref var volume = ref volumes[d];
					if (volume.IsOmni)
					{
						// the plane facing the side the surface is drawn on
						if (!volume.Reaches(subtractiveWorkflow != PartsReversed(parts, s) ? -plane : plane))
							continue;
					} else
					{
						// Does the surface's plane pass through the decal's bounds?
						var center   = ((double3)volume.boundsMin + (double3)volume.boundsMax) * 0.5;
						var extents  = ((double3)volume.boundsMax - (double3)volume.boundsMin) * 0.5;
						var distance = math.dot(plane.xyz, center) + plane.w;
						var reach    = math.dot(math.abs(plane.xyz), extents);
						if (math.abs(distance) > reach + DecalVolume.kPlaneEpsilon)
							continue;
					}
					var isTargeted = volume.Targets(decalTargets, brushEntityID, baseSurfaces[s].descriptionIndex);
					if (!isTargeted && volume.IsTransparent)
						continue;
					candidates.Add(d);
					targeted.Add(isTargeted ? (byte)1 : (byte)0);
				}
			}
			start[surfaceCount] = candidates.Length;
		}
	}
}
