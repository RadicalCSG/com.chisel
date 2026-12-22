using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;

namespace Chisel.Core
{
    struct SubMeshDescriptions
    {
        public MeshQuery meshQuery;
        public int meshQueryIndex;
        public int subMeshQueryIndex;
        public ulong surfaceParameter;
        public uint  chunk;
        // a collider's layer (SurfaceDestinationParameters.colliderLayer); 0 for the others
        public byte  colliderLayer;
        // a chunk's transparent decals (ChiselDecalMeshes.kTransparentDecals): its descriptions are one mesh's sub-meshes
        public bool  transparentDecals;

        public int surfacesOffset;
        public int surfacesCount;
            
        public int vertexCount;
        public int indexCount;
            
        public uint geometryHashValue;  // used to detect changes in vertex positions  
        public uint surfaceHashValue;   // used to detect changes in color, normal, tangent or uv (doesn't effect lighting)
    }

	struct SubMeshSurface
	{
		public CompactNodeID brushNodeID;
		public int surfaceIndex;
		public ulong surfaceParameter;
		public uint  chunk;
		public byte  colliderLayer;
		// a transparent decal's piece: where its decal stacks (ChiselSurfaceRenderBuffer.decalStack); 0 otherwise
		public int   decalStack;

		public int vertexCount;
		public int indexCount;

		public uint geometryHashValue;
		public uint surfaceHashValue;
		public BlobAssetReference<ChiselBrushRenderBuffer> brushRenderBuffer;
	}

	// What a query's surfaces are grouped by: their parameter, and for a collider its layer and the chunk of space its
	// brush is in
	struct SurfaceGroupKey : IComparable<SurfaceGroupKey>, IEquatable<SurfaceGroupKey>
	{
		public ulong parameter;
		public uint  chunk;
		public byte  layer;
		public int CompareTo(SurfaceGroupKey other)
		{
			if (parameter != other.parameter) return parameter < other.parameter ? -1 : 1;
			if (layer != other.layer) return layer < other.layer ? -1 : 1;
			if (chunk != other.chunk) return chunk < other.chunk ? -1 : 1;
			return 0;
		}
		public bool Equals(SurfaceGroupKey other) => parameter == other.parameter && chunk == other.chunk && layer == other.layer;
		public override int GetHashCode() => (int)math.hash(new uint4((uint)parameter, (uint)(parameter >> 32), chunk, layer));
	}

	struct BrushData
	{
		public IndexOrder brushIndexOrder;
		public int brushSurfaceOffset;
		public int brushSurfaceCount;

		public BlobAssetReference<ChiselBrushRenderBuffer> brushRenderBuffer;
	}


    // A brush's render buffer as an update read it: the buffer, and its surfaces' offset and count
    struct BrushRenderEntry
    {
        public BlobAssetReference<ChiselBrushRenderBuffer> buffer;
        public int surfaceOffset;
        public int surfaceCount;
    }

    [BurstCompile(CompileSynchronously = true)]
    struct FindBrushRenderBuffersJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public int meshQueryLength;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                                  allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> brushRenderBufferCache;
        // the brushes whose buffers this update made again
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                                  allUpdateBrushIndexOrders;
        // a brush was added, removed or moved to another order since the last update (CacheRemappingJob)
        [NoAlias, ReadOnly] public bool                                                    brushListChanged;

        // Read/Write
        // each brush's buffer as the last update read it, by node order: a brush's buffer is only replaced when this update
        // makes it again (GenerateSurfaceTrianglesJob, after the invalidation that clears it) or the brush list changes;
        // painting changes a buffer in place, not its surfaces' offset or count
        [NoAlias] public NativeList<BrushRenderEntry> renderEntries;
        [NoAlias] public NativeArray<int>             stats;

        // Write
        [NoAlias] public NativeList<BrushData> brushRenderData;

        [NoAlias] public NativeReference<int> surfaceCountRef;
        // what the weld did at the last update, kept with the tree
        [NoAlias] public WeldMemory weldMemory;
        // where the weld's last step moved the corners it moved (OutputModelWeld.WeldModel), kept with the tree
        [NoAlias] public NativeList<float3x2> collapseMoves;
        // the surfaces the weld changed and the brushes to store again (CopyWeldedBrushesJob)
        [NoAlias] public WeldState weld;

        void Read(int nodeOrder)
        {
            var buffer = brushRenderBufferCache[nodeOrder];
            var entry  = new BrushRenderEntry { buffer = buffer };
            if (buffer.IsCreated)
            {
                entry.surfaceOffset = buffer.Value.surfaceOffset;
                entry.surfaceCount  = buffer.Value.surfaceCount;
            }
            renderEntries[nodeOrder] = entry;
        }

        public void Execute()
        {
            int count = allTreeBrushIndexOrders.Length;
            if (renderEntries.Length < count)
                renderEntries.Resize(count, NativeArrayOptions.ClearMemory);
            int read = 0;
            if (brushListChanged)
            {
                for (int b = 0; b < count; b++)
                    Read(allTreeBrushIndexOrders[b].nodeOrder);
                read = count;
            } else
            {
                for (int u = 0; u < allUpdateBrushIndexOrders.Length; u++)
                    Read(allUpdateBrushIndexOrders[u].nodeOrder);
                read = allUpdateBrushIndexOrders.Length;
            }
            stats[(int)ExactCSGStat.RenderBuffersRead] += read;

            var totalSurfaceCount = 0;
            for (int b = 0; b < count; b++)
            {
                var brushIndexOrder = allTreeBrushIndexOrders[b];
                var entry           = renderEntries[brushIndexOrder.nodeOrder];
                if (!entry.buffer.IsCreated || entry.surfaceCount == 0)
                    continue;

                totalSurfaceCount += entry.surfaceCount;
                brushRenderData.AddNoResize(new BrushData{
                    brushIndexOrder     = brushIndexOrder,
                    brushSurfaceOffset  = entry.surfaceOffset,
                    brushSurfaceCount   = entry.surfaceCount,
                    brushRenderBuffer   = entry.buffer
                });
            }
            if (surfaceCountRef.Value < totalSurfaceCount)
                surfaceCountRef.Value = totalSurfaceCount;

            // The weld at the very end across the whole model: needles that close a seam go with the triangle across them
            // (its collapse runs brush by brush in the jobs after this one; the brushes it changed are stored again by
            // CopyWeldedBrushesJob)
            OutputModelWeld.PrepareIncremental(brushRenderData, allUpdateBrushIndexOrders.AsArray(), ref weldMemory, ref weld);
            do
                OutputModelWeld.PlanWeldBeforeCollapse(brushRenderData, ref weld, out _, out _, collapseMoves);
            while (OutputModelWeld.TakeInSplitSurfaces(brushRenderData, ref weldMemory, ref weld));
            OutputModelWeld.RecordRounds(brushRenderData, ref weldMemory, ref weld);
        }
    }

    // The collapse of the weld, brush by brush: each brush's short edges counted (write false), then written where
    // OffsetShortEdges puts them
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct ShortEdgesJob : IJobParallelForDefer
    {
        public bool write;
        [NoAlias, ReadOnly] public NativeArray<BrushData>              brushRenderData;
        [NoAlias, ReadOnly] public NativeList<OutputModelWeld.Working> work;
        [NoAlias, ReadOnly] public NativeParallelHashMap<long, int>    workIndex;
        [NoAlias, ReadOnly] public NativeArray<int2>                   edgeOffsets;
        [NoAlias, ReadOnly] public WeldScope                           scope;

        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<int2>     edgeCounts;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<float3x2> shortPairs;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<float3>   pinnedCorners;

        public void Execute(int b)
        {
            if (!write)
            {
                edgeCounts[b] = OutputModelWeld.ShortEdgesOf(b, brushRenderData, work, workIndex, scope, null, null);
                return;
            }
            OutputModelWeld.ShortEdgesOf(b, brushRenderData, work, workIndex, scope,
                                         (float3x2*)shortPairs.GetUnsafePtr() + edgeOffsets[b].x, (float3*)pinnedCorners.GetUnsafePtr() + edgeOffsets[b].y);
        }
    }

    // The collapse's steps that see the whole model: 0 where each brush's short edges go, 1 the clusters, 2 where each
    // brush's decisions go, 3 the decisions carried out, and what the weld did kept (OutputModelWeld.RecordIncremental),
    // 4 the brushes RebuildWeldedBrushesJob made again taken in
    [BurstCompile(CompileSynchronously = true)]
    struct CollapseStepJob : IJob
    {
        public int step;
        [NoAlias] public NativeList<BrushData>  brushRenderData;
        [NoAlias] public NativeList<float3x2>   collapseMoves;
        [NoAlias] public WeldState              weld;
        [NoAlias] public WeldMemory             weldMemory;

        public void Execute()
        {
            switch (step)
            {
                case 0: OutputModelWeld.OffsetShortEdges(ref weld); break;
                case 1: OutputModelWeld.ClusterShortEdges(brushRenderData.AsArray(), ref weld, collapseMoves); break;
                case 2: OutputModelWeld.OffsetDecisions(ref weld); break;
                case 3:
                    OutputModelWeld.ApplyCollapse(brushRenderData, ref weld);
                    OutputModelWeld.RecordIncremental(brushRenderData, ref weldMemory, ref weld, collapseMoves);
                    break;
                case 4: OutputModelWeld.FinishRebuild(ref weldMemory, ref weld); break;
            }
        }
    }

    // The brushes the incremental weld makes again, each on its own (OutputModelWeld.RebuildBrush)
    [BurstCompile(CompileSynchronously = true)]
    struct RebuildWeldedBrushesJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public WeldMemory             weldMemory;
        [NoAlias, ReadOnly] public NativeArray<int>       rebuild;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeArray<OutputModelWeld.Rebuilt> rebuilt;

        public void Execute(int r)
        {
            OutputModelWeld.RebuildBrush(r, brushRenderData, in weldMemory, rebuild, rebuilt);
        }
    }

    // What the collapse does to each brush's surfaces, counted (write false), then written where OffsetDecisions puts it
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct DecideCollapseJob : IJobParallelForDefer
    {
        public bool write;
        [NoAlias, ReadOnly] public NativeArray<BrushData>                 brushRenderData;
        [NoAlias, ReadOnly] public NativeList<OutputModelWeld.Working>    work;
        [NoAlias, ReadOnly] public NativeParallelHashMap<long, int>       workIndex;
        [NoAlias, ReadOnly] public NativeParallelHashMap<float3, float3>  movedTo;
        [NoAlias, ReadOnly] public NativeArray<int>                       decisionOffsets;
        [NoAlias, ReadOnly] public WeldScope                              scope;

        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<int>                              decisionCounts;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<OutputModelWeld.CollapseDecision> decisions;

        public void Execute(int b)
        {
            if (!write)
            {
                decisionCounts[b] = OutputModelWeld.DecideCollapse(b, brushRenderData, work, workIndex, scope, movedTo, null);
                return;
            }
            OutputModelWeld.DecideCollapse(b, brushRenderData, work, workIndex, scope, movedTo,
                                           (OutputModelWeld.CollapseDecision*)decisions.GetUnsafePtr() + decisionOffsets[b]);
        }
    }

    // Marks the sections whose mesh is made from the same as last time (reusedSections), remembers what each was made from,
    // and gives each render mesh the hash of what its lightmap layout is made from (sectionLightmapHashes); kept: how
    // many are kept. Render, shadow-only, collider and shown debug visualization meshes are kept. Section by section, in
    // parallel, what each is made from (sectionHashes, FindReusedSectionHashesJob), then FindReusedSectionsJob. A section whose
    // descriptions all start at final groups of the MeshSectionMemory that did not change since an earlier update has
    // the hashes it had then (memory.sectionHashes, by its quick hash), and its surfaces are not read again
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct FindReusedSectionHashesJob : IJobParallelFor
    {
        [NoAlias, ReadOnly] public NativeList<SubMeshSection>                sections;
        [NoAlias, ReadOnly] public NativeList<SubMeshDescriptions>           descriptions;
        [NoAlias, ReadOnly] public NativeArray<UnsafeList<SubMeshSurface>>   subMeshSurfaces;
        public LightmapUVSettings lightmapUVSettings;
        public bool hasPreviousHashes;
        // the debug visualizations made (AssignMeshesJob.debugVisualizations): one that isn't leaves no hash behind
        public int debugVisualizations;
        // the groups the lists were made of, and the hashes of the sections of earlier updates
        [NoAlias, ReadOnly] public NativeArray<MeshSectionMemory.Query>                          queries;
        [NoAlias, ReadOnly] public NativeParallelHashMap<uint4, MeshSectionMemory.SectionHashes> remembered;
        // the remembered hashes are made again too, and a difference is logged as an error
        public bool verify;

        [NoAlias] public NativeArray<uint>   sectionLightmapHashes;
        // what a section that can be kept is made from (hashed: true)
        [NoAlias] public NativeArray<uint4>  sectionHashes;
        [NoAlias] public NativeArray<bool>   hashed;
        // what each section's surfaces are, to remember its hashes by (quickHashed: true)
        [NoAlias] public NativeArray<uint4>  quickHashes;
        [NoAlias] public NativeArray<bool>   quickHashed;
        // with verify: the remembered hashes differ from those made of the section's surfaces
        [NoAlias] public NativeArray<bool>   differs;

        public void Execute(int i)
        {
            var buffer = new UnsafeAppendBuffer(256, 16, Allocator.Temp);
            try
            {
                var section = sections[i];
                quickHashed[i] = QuickHash(section, ref buffer, out var quick);
                quickHashes[i] = quick;
                if (quickHashed[i] && remembered.TryGetValue(quick, out var known))
                {
                    sectionLightmapHashes[i] = known.lightmap;
                    sectionHashes[i]         = known.section;
                    hashed[i]                = known.hashed;
                    if (!verify)
                        return;
                }
                Hash(section, ref buffer, out var made);
                if (quickHashed[i] && remembered.TryGetValue(quick, out known))
                {
                    differs[i] = known.lightmap != made.lightmap || known.hashed != made.hashed || (made.hashed && !known.section.Equals(made.section));
                    return;
                }
                sectionLightmapHashes[i] = made.lightmap;
                sectionHashes[i]         = made.section;
                hashed[i]                = made.hashed;
            }
            finally
            {
                buffer.Dispose();
            }
        }

        // What a section's surfaces are: the final group each of its descriptions starts at, with its version, and the
        // settings the hashes are made with. A chunk's transparent decals are one final group, which the section's first
        // description starts at; how they are ordered follows from its surfaces. None for a description that doesn't start
        // at a final group.
        bool QuickHash(SubMeshSection section, ref UnsafeAppendBuffer buffer, out uint4 quick)
        {
            quick = default;
            buffer.Reset();
            buffer.Add(lightmapUVSettings);
            buffer.Add(hasPreviousHashes);
            buffer.Add(debugVisualizations);
            buffer.Add(section.startIndex - section.endIndex);
            // a collider's section is the one description it starts at
            var end = descriptions[section.startIndex].transparentDecals ? section.startIndex + 1 : math.max(section.endIndex, section.startIndex + 1);
            for (int d = section.startIndex; d < end; d++)
            {
                var description = descriptions[d];
                if (description.meshQueryIndex >= queries.Length)
                    return false;
                var query = queries[description.meshQueryIndex];
                var at    = query.AssembledAt(description.surfacesOffset);
                if (at < 0)
                    return false;
                buffer.Add(description.meshQueryIndex);
                buffer.Add(description.surfacesCount);
                buffer.Add(query.assembled[at].yz);
            }
            quick = buffer.Hash128();
            return true;
        }

        // What a section is made from, read from its surfaces
        void Hash(SubMeshSection section, ref UnsafeAppendBuffer buffer, out MeshSectionMemory.SectionHashes made)
        {
            made = default;
            var collider = section.meshQuery.LayerParameterIndex == SurfaceParameterIndex.PhysicsMaterial;
            var render   = section.meshQuery.LayerParameterIndex == SurfaceParameterIndex.RenderMaterial;
            var debug    = section.meshQuery.LayerParameterIndex == SurfaceParameterIndex.None;
            if (render)
                made.lightmap = LightmapHash(section, ref buffer);
            if (!hasPreviousHashes ||
                !(collider || debug || GatherSurfacesJob.OneMeshPerMaterial(section.meshQuery) || PrepareSubSections.OneMaterial(section.meshQuery)) ||
                ((render || debug) && section.endIndex - section.startIndex != 1 && !descriptions[section.startIndex].transparentDecals) ||
                (debug && AssignMeshesJob.HiddenDebugVisualization(section.meshQuery, debugVisualizations)))
                return;
            // a collider's section is the one description it starts at
            buffer.Reset();
            // only transparent decals have more than one description: the mesh's sub-meshes, in the order they are drawn
            var end = math.max(section.endIndex, section.startIndex + 1);
            for (int d = section.startIndex; d < end; d++)
            {
                var description = descriptions[d];
                if (description.transparentDecals)
                    buffer.Add(description.surfaceParameter);
                if (render || debug)
                {
                    buffer.Add(description.geometryHashValue);
                    buffer.Add(description.surfaceHashValue);
                    buffer.Add(description.vertexCount);
                    buffer.Add(description.indexCount);
                    buffer.Add(lightmapUVSettings);
                }
                var surfaces = subMeshSurfaces[description.meshQueryIndex];
                for (int s = description.surfacesOffset; s < description.surfacesOffset + description.surfacesCount && s < surfaces.Length; s++)
                {
                    buffer.Add(surfaces[s].brushNodeID);
                    buffer.Add(surfaces[s].surfaceIndex);
                    // a collider is the shape as the weld left it, before any hotspot cut
                    if (collider && surfaces[s].brushRenderBuffer.IsCreated)
                        buffer.Add(surfaces[s].brushRenderBuffer.Value.surfaces[surfaces[s].surfaceIndex].shapeHashValue);
                }
            }
            made.section = buffer.Hash128();
            made.hashed  = true;
        }

        // What a render mesh's lightmap layout is made from (ChiselOutputRenderable): each surface's chart, which the
        // CSG made before any hotspot cut, and the layout settings
        uint LightmapHash(SubMeshSection section, ref UnsafeAppendBuffer buffer)
        {
            buffer.Reset();
            buffer.Add(lightmapUVSettings);
            for (int d = section.startIndex; d < section.endIndex; d++)
            {
                var description = descriptions[d];
                var surfaces    = subMeshSurfaces[description.meshQueryIndex];
                for (int s = description.surfacesOffset; s < description.surfacesOffset + description.surfacesCount && s < surfaces.Length; s++)
                {
                    if (!surfaces[s].brushRenderBuffer.IsCreated)
                        continue;
                    ref var surface = ref surfaces[s].brushRenderBuffer.Value.surfaces[surfaces[s].surfaceIndex];
                    var drawn = surface.indices.Length > 0 && surface.renderVertices.Length > 0;
                    buffer.Add(surface.lightmapChart);
                    buffer.Add(drawn ? (int)LightmapUVLayout.ModeOf(surface.outputFlags) : -1);
                    buffer.Add(surface.shapeHashValue);
                    buffer.Add(surfaces[s].surfaceIndex);
                }
            }
            return buffer.Hash64().x;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct FindReusedSectionsJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<SubMeshSection>                sections;
        [NoAlias, ReadOnly] public NativeList<SubMeshDescriptions>           descriptions;
        [NoAlias, ReadOnly] public NativeArray<uint4>  sectionHashes;
        [NoAlias, ReadOnly] public NativeArray<bool>   hashed;

        [NoAlias] public NativeParallelHashMap<RenderMeshKey, uint4> hashes;
        [NoAlias] public NativeArray<bool>   reusedSections;
        [NoAlias] public NativeReference<int> reusedCount;

        public void Execute()
        {
            var seen  = new NativeParallelHashSet<RenderMeshKey>(math.max(1, sections.Length), Allocator.Temp);
            var count = 0;
            for (int i = 0; i < sections.Length; i++)
            {
                if (!hashed[i])
                    continue;
                var section     = sections[i];
                var description = descriptions[section.startIndex];
                var hash = sectionHashes[i];
                var key  = RenderMeshKey.Of(section.meshQuery, description);
                if (!seen.Add(key))
                    continue;
                if (hashes.TryGetValue(key, out var last) && last.Equals(hash))
                {
                    reusedSections[i] = true;
                    count++;
                }
                hashes[key] = hash;
            }
            if (hashes.IsCreated)
            {
                // the meshes this update does not have any more
                using var keys = hashes.GetKeyArray(Allocator.Temp);
                for (int k = 0; k < keys.Length; k++)
                {
                    if (!seen.Contains(keys[k]))
                        hashes.Remove(keys[k]);
                }
            }
            seen.Dispose();
            reusedCount.Value = count;
        }
    }

    // The hashes of this update's sections remembered by their quick hashes (FindReusedSectionHashesJob), the others
    // forgotten; remembered hashes the verify found wrong are logged as an error
    [BurstCompile(CompileSynchronously = true)]
    struct RememberSectionHashesJob : IJob
    {
        [NoAlias, ReadOnly] public NativeArray<uint>  sectionLightmapHashes;
        [NoAlias, ReadOnly] public NativeArray<uint4> sectionHashes;
        [NoAlias, ReadOnly] public NativeArray<bool>  hashed;
        [NoAlias, ReadOnly] public NativeArray<uint4> quickHashes;
        [NoAlias, ReadOnly] public NativeArray<bool>  quickHashed;
        [NoAlias, ReadOnly] public NativeArray<bool>  differs;
        public int sectionCount;

        [NoAlias] public NativeParallelHashMap<uint4, MeshSectionMemory.SectionHashes> remembered;

        public void Execute()
        {
            var wrong = -1;
            var wrongCount = 0;
            for (int i = 0; i < sectionCount; i++)
            {
                if (!differs[i])
                    continue;
                if (wrong < 0)
                    wrong = i;
                wrongCount++;
            }
            if (wrongCount > 0)
                Debug.LogError($"The remembered hashes of {wrongCount} sections differ from those made of their surfaces, the first section {wrong}");
            remembered.Clear();
            if (remembered.Capacity < sectionCount)
                remembered.Capacity = sectionCount;
            for (int i = 0; i < sectionCount; i++)
            {
                if (!quickHashed[i])
                    continue;
                remembered.TryAdd(quickHashes[i], new MeshSectionMemory.SectionHashes
                {
                    section  = sectionHashes[i],
                    lightmap = sectionLightmapHashes[i],
                    hashed   = hashed[i]
                });
            }
        }
    }

    // Each brush the weld changed, stored again on its own
    [BurstCompile(CompileSynchronously = true)]
    struct CopyWeldedBrushesJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData>              brushRenderData;
        [NoAlias, ReadOnly] public NativeList<OutputModelWeld.Working> work;
        [NoAlias, ReadOnly] public NativeParallelHashMap<long, int>    workIndex;
        [NoAlias, ReadOnly] public NativeList<OutputModelWeld.CollapseDecision> collapseDecisions;

        [NoAlias] public NativeArray<WeldCopy> copies;

        public void Execute(int index)
        {
            copies[index] = OutputModelWeld.CopyPlanned(copies[index], brushRenderData, work, workIndex, collapseDecisions, default);
        }
    }

    // Who is grouped with whom (MatchHotspotGroupsJob), once the weld's copies are handed out (FinishWeldJob)
    [BurstCompile(CompileSynchronously = true)]
    struct PrepareHotspotGroupsJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<HotspotTileData>   hotspotTiles;
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias, ReadOnly] public NativeArray<HotspotLink>       hotspotLinks;
        [NoAlias, ReadOnly] public NativeArray<float4>            hotspotTileSides;

        // Write
        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public HotspotCutState hotspotCut;
        [NoAlias] public FindState       hotspotFind;
        // what the last update's grouping found, kept with the tree
        [NoAlias] public HotspotGroupMemory hotspotGroupMemory;
        // each brush's kinds (SurfaceKindsJob), and the brushes whose kinds were kept
        [NoAlias] public HotspotStageMemory hotspotStageMemory;

        public void Execute()
        {
            hotspotStageMemory.CountKinds();
            HotspotGroups.Borders(brushRenderData, hotspotLinks, ref hotspotCut.bordersOf);
            HotspotGroups.PrepareIncremental(brushRenderData, hotspotTiles, hotspotLayouts, hotspotLinks, ref hotspotFind, ref hotspotGroupMemory,
                                             hotspotStageMemory.unchangedKinds.AsArray(), hotspotStageMemory.Kinds);
            hotspotFind.inputs.Value = HotspotGroups.InputsKey(hotspotTiles, hotspotLayouts, hotspotTileSides);
        }
    }

    // The weld's copies handed to their brushes (each brush's own buffer kept first), and which brushes' surface kinds
    // are made again (HotspotStageMemory.Prepare)
    [BurstCompile(CompileSynchronously = true)]
    struct FinishWeldJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<WeldCopy> weldCopies;

        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patchedRenderBuffers;
        [NoAlias] public HotspotCutState hotspotCut;
        [NoAlias] public WeldMemory      weldMemory;
        [NoAlias, ReadOnly] public NativeList<float3x2> collapseMoves;
        public bool verify;
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias] public HotspotStageMemory hotspotStageMemory;

        public void Execute()
        {
            // each brush's own buffer, before the weld's copies: told the hotspot group each surface was mapped with
            hotspotCut.ownBuffers.Clear();
            for (int i = 0; i < brushRenderData.Length; i++)
                hotspotCut.ownBuffers.Add(brushRenderData[i].brushRenderBuffer);
            OutputModelWeld.FinishIncremental(brushRenderData, weldCopies, ref weldMemory, verify, collapseMoves);
            hotspotStageMemory.Prepare(brushRenderData, hotspotLayouts, weldMemory.sameBuffer);
        }
    }

    // The surfaces' parts in the hotspot groups made again (HotspotStageMemory.MakeKinds), brush by brush, for the brushes
    // whose kinds are not kept (HotspotStageMemory.redo)
    [BurstCompile(CompileSynchronously = true)]
    struct SurfaceKindsJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData>         brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias, ReadOnly] public NativeArray<int>               redo;
        // what is kept of each brush (HotspotStageMemory): its slot, the slots; each brush writes only its own slot
        [NoAlias, ReadOnly] public NativeArray<int>  slotOfBrush;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<HotspotStageBrush> stageBrushes;

        public void Execute(int index)
        {
            HotspotStageMemory.MakeKinds(redo[index], brushRenderData, hotspotLayouts, slotOfBrush, stageBrushes);
        }
    }

    // Each group of hotspot surfaces matched on its own
    [BurstCompile(CompileSynchronously = true)]
    struct MatchHotspotGroupsJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData>         brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<HotspotTileData>   hotspotTiles;
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias, ReadOnly] public NativeArray<float4>            hotspotTileSides;
        [NoAlias, ReadOnly] public UnsafeParallelMultiHashMap<int2, HotspotBorderCorner> bordersOf;
        [NoAlias, ReadOnly] public NativeList<int2>     candidates;
        [NoAlias, ReadOnly] public NativeList<float4x4> unfold;
        [NoAlias, ReadOnly] public NativeList<int>      memberStart;
        [NoAlias, ReadOnly] public NativeList<int>      memberOf;
        [NoAlias, ReadOnly] public NativeList<int>      leads;
        [NoAlias, ReadOnly] public NativeReference<uint4> inputs;
        // what each group was matched with before, kept with the tree
        [NoAlias, ReadOnly] public NativeParallelHashMap<uint4, GroupMatchEntry> hotspotMatchCache;

        [NoAlias] public NativeArray<GroupMatch> matches;

        public void Execute(int index)
        {
            var state = new FindState { candidates = candidates, unfold = unfold, memberStart = memberStart, memberOf = memberOf, leads = leads };
            matches[index] = HotspotGroups.Match(leads[index], brushRenderData, hotspotTiles, hotspotLayouts, hotspotTileSides, bordersOf, state,
                                                 hotspotMatchCache, inputs.Value);
        }
    }

    // The groups put together in the model's order, then the hotspot cut planned (CutHotspotBrushesJob)
    [BurstCompile(CompileSynchronously = true)]
    struct PlanHotspotCutJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias, ReadOnly] public NativeArray<float4>            hotspotTileSides;
        [NoAlias, ReadOnly] public NativeArray<ulong>             hotspotVariants;

        // Write
        [NoAlias] public NativeList<BrushData> brushRenderData;
        // what the hotspot cut made of each brush, kept with the tree
        [NoAlias] public NativeParallelHashMap<CompactNodeID, HotspotCutEntry> hotspotCutCache;
        // what each group was matched with, kept with the tree
        [NoAlias] public NativeParallelHashMap<uint4, GroupMatchEntry> hotspotMatchCache;
        // the model's hotspot groups and the brushes left to cut (CutHotspotBrushesJob)
        [NoAlias] public HotspotCutState hotspotCut;
        [NoAlias] public FindState       hotspotFind;
        // the brushes' own buffers holding group ids, kept with the tree
        [NoAlias] public NativeParallelHashSet<BlobAssetReference<ChiselBrushRenderBuffer>> groupedBuffers;

        public void Execute()
        {
            HotspotGroups.Assemble(ref hotspotFind, ref hotspotCut.GroupOf, ref hotspotCut.UnfoldOf, hotspotCut.groups, hotspotCut.lines, hotspotCut.halfPlanes, hotspotCut.cells,
                                   hotspotMatchCache);
            // Then what is drawn of hotspot surfaces is cut into its sections; the collider stays as welded (each brush's key
            // in HotspotCutKeysJob, the brushes to cut in FinishHotspotCutKeysJob)
            OutputHotspotSections.StartCutKeys(brushRenderData, hotspotLayouts, hotspotTileSides, hotspotCut.ownBuffers.AsArray(), hotspotVariants, hotspotCutCache.IsCreated,
                                               ref hotspotCut, groupedBuffers);
        }
    }

    // What the hotspot cut reads of each brush (OutputHotspotSections.BrushCutKey), brush by brush
    [BurstCompile(CompileSynchronously = true)]
    struct HotspotCutKeysJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeReference<UnsafeHashMap<int2, int>>      groupOf;
        [NoAlias, ReadOnly] public NativeReference<UnsafeHashMap<int2, float4x4>> unfoldOf;
        [NoAlias, ReadOnly] public UnsafeParallelMultiHashMap<int2, HotspotBorderCorner> bordersOf;
        [NoAlias, ReadOnly] public NativeArray<uint4> groupKeys;
        [NoAlias, ReadOnly] public NativeReference<uint4> globalKey;
        public bool cached;

        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<uint4> brushKeys;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<byte>  brushCuts;
        // each brush's content hash, kept while its buffer stays (HotspotStageMemory)
        [NoAlias, ReadOnly] public NativeArray<int>  slotOfBrush;
        [NoAlias, ReadOnly] public NativeArray<bool> unchangedContent;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<HotspotStageBrush> stageBrushes;
        // how many surfaces of the model have sections (HotspotStageMemory): with none and no groups no brush is cut
        [NoAlias, ReadOnly] public NativeReference<int> sectionedSurfaces;

        public void Execute(int b)
        {
            if (sectionedSurfaces.Value == 0 && groupOf.Value.IsEmpty)
            {
                brushCuts[b] = 0;
                brushKeys[b] = default;
                return;
            }
            var slot    = slotOfBrush[b];
            var stageBrush    = stageBrushes[slot];
            var content = stageBrush.content;
            brushCuts[b] = OutputHotspotSections.BrushCutKey(b, brushRenderData, groupOf.Value, unfoldOf.Value, bordersOf, groupKeys, globalKey.Value, cached,
                                                             unchangedContent[b], stageBrush.sections, ref content, out var key, out var made);
            brushKeys[b] = key;
            if (made)
            {
                stageBrush.content    = content;
                stageBrush.hasContent = true;
                stageBrushes[slot] = stageBrush;
            }
        }
    }

    // The brushes left to cut, and the cache's cuts handed to the others (OutputHotspotSections.FinishCutKeys)
    [BurstCompile(CompileSynchronously = true)]
    struct FinishHotspotCutKeysJob : IJob
    {
        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeParallelHashMap<CompactNodeID, HotspotCutEntry> hotspotCutCache;
        [NoAlias] public HotspotCutState hotspotCut;

        public void Execute()
        {
            OutputHotspotSections.FinishCutKeys(brushRenderData, hotspotCutCache, ref hotspotCut);
        }
    }

    // Each brush FindBrushRenderBuffersJob left to cut, cut on its own
    [BurstCompile(CompileSynchronously = true)]
    struct CutHotspotBrushesJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData>         brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<HotspotLayoutData> hotspotLayouts;
        [NoAlias, ReadOnly] public NativeArray<float4>            hotspotTileSides;
        [NoAlias, ReadOnly] public NativeArray<ulong>             hotspotVariants;
        [NoAlias, ReadOnly] public NativeReference<UnsafeHashMap<int2, int>>      groupOf;
        [NoAlias, ReadOnly] public NativeReference<UnsafeHashMap<int2, float4x4>> unfoldOf;
        [NoAlias, ReadOnly] public UnsafeParallelMultiHashMap<int2, HotspotBorderCorner> bordersOf;
        [NoAlias, ReadOnly] public NativeList<HotspotGroups.Group>      groups;
        [NoAlias, ReadOnly] public NativeList<HotspotSectionLine>      lines;
        [NoAlias, ReadOnly] public NativeList<HotspotSectionHalfPlane> halfPlanes;
        [NoAlias, ReadOnly] public NativeList<HotspotSectionCell>      cells;

        [NoAlias] public NativeArray<HotspotCutWork> work;

        public void Execute(int index)
        {
            work[index] = OutputHotspotSections.CutPlanned(work[index], brushRenderData, groupOf.Value, unfoldOf.Value, bordersOf, groups, lines, halfPlanes, cells,
                                                           hotspotTileSides, hotspotLayouts, hotspotVariants);
        }
    }

    // The cuts handed to the brushes and the cache
    [BurstCompile(CompileSynchronously = true)]
    struct FinishHotspotCutJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<HotspotCutWork> work;

        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patchedRenderBuffers;
        [NoAlias] public NativeParallelHashMap<CompactNodeID, HotspotCutEntry> hotspotCutCache;

        public void Execute()
        {
            OutputHotspotSections.FinishCut(brushRenderData, patchedRenderBuffers, work, hotspotCutCache);
        }
    }

    // The jobs that plan the mesh cleanup with the tree's memory (OutputMeshCleanup.PrepareFromMemory): the key and bounds
    // of each brush whose buffer changed, in parallel; the brushes those touch, compared with all the others in parallel, or
    // every brush swept in parallel when all were measured again; then the plan, with the cache's results handed to the
    // brushes it kept
    static class MeshCleanupPlanJobs
    {
        // Disposes what it made itself with the handle it returns
        public static JobHandle Schedule(bool runInParallel, NativeList<BrushData> brushRenderData, NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> meshCleanupCache,
                                         MeshCleanupPlanMemory memory, NativeList<MeshCleanupWork> work, NativeList<int> neighbors, NativeList<int> outlineBrushes,
                                         NativeList<OutputMeshCleanup.BrushOutlines> outlines, bool record, JobHandle dependsOn)
        {
            var keys        = new NativeList<ulong>(Allocator.TempJob);
            var boxes       = new NativeList<MinMaxAABB>(Allocator.TempJob);
            var slotOfBrush = new NativeList<int>(Allocator.TempJob);
            var measured    = new NativeList<bool>(Allocator.TempJob);
            var measure     = new NativeList<int>(Allocator.TempJob);
            var order       = new NativeList<int>(Allocator.TempJob);
            var probe       = new NativeList<int>(Allocator.TempJob);
            var handle = new PrepareMeshCleanupPlanJob
            {
                brushRenderData = brushRenderData,
                memory          = memory,
                keys            = keys,
                boxes           = boxes,
                slotOfBrush     = slotOfBrush,
                measured        = measured,
                measure         = measure
            }.Schedule(runInParallel, dependsOn);
            handle = new MeasureMeshCleanupJob
            {
                brushRenderData = brushRenderData.AsDeferredJobArray(),
                measure         = measure.AsDeferredJobArray(),
                keys            = keys.AsDeferredJobArray(),
                boxes           = boxes.AsDeferredJobArray()
            }.Schedule(runInParallel, measure, 8, handle);
            handle = new SortMeshCleanupJob { full = memory.lastFull, boxes = boxes, measure = measure, order = order, probe = probe }.Schedule(runInParallel, handle);
            handle = NativeCollection.ScheduleConstruct(runInParallel, out var swept, order, Allocator.TempJob, handle);
            handle = NativeCollection.ScheduleConstruct(runInParallel, out var probed, probe, Allocator.TempJob, handle);
            handle = new MeshCleanupTouchingJob
            {
                brushRenderData = brushRenderData.AsDeferredJobArray(),
                boxes           = boxes.AsDeferredJobArray(),
                order           = order.AsDeferredJobArray(),
                touching        = swept.AsWriter()
            }.Schedule(runInParallel, order, 8, handle);
            handle = new MeshCleanupProbeJob
            {
                brushRenderData = brushRenderData.AsDeferredJobArray(),
                boxes           = boxes.AsDeferredJobArray(),
                measured        = measured.AsDeferredJobArray(),
                probe           = probe.AsDeferredJobArray(),
                touching        = probed.AsWriter()
            }.Schedule(runInParallel, probe, 1, handle);
            handle = new PlanMeshCleanupJob
            {
                keys             = keys,
                boxes            = boxes,
                slotOfBrush      = slotOfBrush,
                measure          = measure,
                order            = order,
                swept            = swept.AsReader(),
                probe            = probe,
                probed           = probed.AsReader(),
                memory           = memory,
                brushRenderData  = brushRenderData,
                meshCleanupCache = meshCleanupCache,
                work             = work,
                neighbors       = neighbors,
                outlineBrushes   = outlineBrushes,
                outlines         = outlines,
                record           = record
            }.Schedule(runInParallel, handle);
            var disposed = new NativeArray<JobHandle>(9, Allocator.Temp);
            disposed[0] = keys.Dispose(handle);
            disposed[1] = boxes.Dispose(handle);
            disposed[2] = slotOfBrush.Dispose(handle);
            disposed[3] = measured.Dispose(handle);
            disposed[4] = measure.Dispose(handle);
            disposed[5] = order.Dispose(handle);
            disposed[6] = probe.Dispose(handle);
            disposed[7] = swept.Dispose(handle);
            disposed[8] = probed.Dispose(handle);
            var all = JobHandle.CombineDependencies(disposed);
            disposed.Dispose();
            return all;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct PrepareMeshCleanupPlanJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<BrushData> brushRenderData;
        public MeshCleanupPlanMemory memory;
        [NoAlias] public NativeList<ulong> keys;
        [NoAlias] public NativeList<MinMaxAABB> boxes;
        [NoAlias] public NativeList<int> slotOfBrush;
        [NoAlias] public NativeList<bool> measured;
        [NoAlias] public NativeList<int> measure;

        public void Execute()
        {
            OutputMeshCleanup.PrepareFromMemory(brushRenderData, ref memory, keys, boxes, slotOfBrush, measured, measure);
        }
    }

    // The key and bounds of each brush in measure
    [BurstCompile(CompileSynchronously = true)]
    struct MeasureMeshCleanupJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<int> measure;
        // each brush is measured once, by its own index
        [NoAlias, NativeDisableParallelForRestriction] public NativeArray<ulong> keys;
        [NoAlias, NativeDisableParallelForRestriction] public NativeArray<MinMaxAABB> boxes;

        public void Execute(int index)
        {
            OutputMeshCleanup.Measure(brushRenderData, measure[index], keys, boxes);
        }
    }

    // With every brush measured again, all of them by their bounds to sweep; otherwise the measured ones to compare with
    // all the others
    [BurstCompile(CompileSynchronously = true)]
    struct SortMeshCleanupJob : IJob
    {
        [NoAlias, ReadOnly] public NativeReference<bool> full;
        [NoAlias, ReadOnly] public NativeList<MinMaxAABB> boxes;
        [NoAlias, ReadOnly] public NativeList<int> measure;
        [NoAlias] public NativeList<int> order;
        [NoAlias] public NativeList<int> probe;

        public void Execute()
        {
            order.Clear();
            probe.Clear();
            if (full.Value)
                OutputMeshCleanup.SortByMinX(boxes.AsArray(), order);
            else
                probe.AddRange(measure.AsArray());
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct MeshCleanupTouchingJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<MinMaxAABB> boxes;
        [NoAlias, ReadOnly] public NativeArray<int> order;
        [NoAlias] public NativeStream.Writer touching;

        public void Execute(int index)
        {
            OutputMeshCleanup.TouchingAfter(brushRenderData, boxes, order, index, ref touching);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct MeshCleanupProbeJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<MinMaxAABB> boxes;
        [NoAlias, ReadOnly] public NativeArray<bool> measured;
        [NoAlias, ReadOnly] public NativeArray<int> probe;
        [NoAlias] public NativeStream.Writer touching;

        public void Execute(int index)
        {
            OutputMeshCleanup.TouchingOf(brushRenderData, boxes, measured, probe, index, ref touching);
        }
    }

    // The brushes to clean up, and the cache's results handed to the others (OutputMeshCleanup.PlanFromMemory)
    [BurstCompile(CompileSynchronously = true)]
    struct PlanMeshCleanupJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<ulong> keys;
        [NoAlias, ReadOnly] public NativeList<MinMaxAABB> boxes;
        [NoAlias, ReadOnly] public NativeList<int> slotOfBrush;
        [NoAlias, ReadOnly] public NativeList<int> measure;
        [NoAlias, ReadOnly] public NativeList<int> order;
        [NoAlias, ReadOnly] public NativeStream.Reader swept;
        [NoAlias, ReadOnly] public NativeList<int> probe;
        [NoAlias, ReadOnly] public NativeStream.Reader probed;
        public MeshCleanupPlanMemory memory;
        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> meshCleanupCache;
        [NoAlias] public NativeList<MeshCleanupWork> work;
        [NoAlias] public NativeList<int> neighbors;
        [NoAlias] public NativeList<int> outlineBrushes;
        [NoAlias] public NativeList<OutputMeshCleanup.BrushOutlines> outlines;
        // the exact CSG is captured: the cleanup's changes are recorded too (MeshCleanupChange)
        [NoAlias, ReadOnly] public bool record;

        public void Execute()
        {
            OutputMeshCleanup.PlanFromMemory(brushRenderData, meshCleanupCache, ref memory, keys.AsArray(), boxes.AsArray(), slotOfBrush.AsArray(), measure.AsArray(),
                                             order.AsArray(), swept, probe.AsArray(), probed, work, neighbors, outlineBrushes, record);
            outlines.Resize(outlineBrushes.Length, NativeArrayOptions.ClearMemory);
        }
    }

    // The outlines of the brushes next to the ones cleaned up, each made once (OutputMeshCleanup.Outlines)
    [BurstCompile(CompileSynchronously = true)]
    struct MeshCleanupOutlinesJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<int> outlineBrushes;
        [NoAlias] public NativeArray<OutputMeshCleanup.BrushOutlines> outlines;

        public void Execute(int index)
        {
            outlines[index] = OutputMeshCleanup.Outlines(brushRenderData[outlineBrushes[index]].brushRenderBuffer);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct CleanMeshesJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias, ReadOnly] public NativeArray<int> neighbors;
        [NoAlias, ReadOnly] public NativeArray<OutputMeshCleanup.BrushOutlines> outlines;
        // what each brush was made into last time, and from what (MeshCleanupEntry.inputKey)
        [NoAlias, ReadOnly] public NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> meshCleanupCache;
        [NoAlias] public NativeArray<MeshCleanupWork> work;

        public void Execute(int index)
        {
            work[index] = OutputMeshCleanup.CleanPlanned(work[index], brushRenderData, neighbors, outlines, meshCleanupCache);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct FinishMeshCleanupJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<MeshCleanupWork> work;

        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patchedRenderBuffers;
        [NoAlias] public NativeParallelHashMap<CompactNodeID, MeshCleanupEntry> meshCleanupCache;
        [NoAlias] public NativeList<OutputMeshCleanup.BrushOutlines> outlines;
        // the plan's memory, kept with the tree: each result kept with its brush's slot
        public MeshCleanupPlanMemory memory;

        public void Execute()
        {
            OutputMeshCleanup.Finish(brushRenderData, patchedRenderBuffers, work, meshCleanupCache, memory);
            for (int i = 0; i < outlines.Length; i++)
                outlines[i].Dispose();
            outlines.Clear();
        }
    }

    // The normals of the smoothed surfaces, made from what is drawn (OutputSmoothNormals)
    [BurstCompile(CompileSynchronously = true)]
    struct SmoothNormalsJob : IJob
    {
        [NoAlias, ReadOnly] public float normalSmoothingAngle;

        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patchedRenderBuffers;

        public void Execute()
        {
            OutputSmoothNormals.Smooth(brushRenderData, patchedRenderBuffers, normalSmoothingAngle);
        }
    }

    // The decals that keep what they cut, drawn with the triangles of what is below them (OutputTransparentCuts)
    [BurstCompile(CompileSynchronously = true)]
    struct PrepareTransparentCutsJob : IJob
    {
        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeParallelHashMap<ulong, TransparentCutEntry> transparentCutCache;
        [NoAlias] public NativeList<TransparentCutWork> work;

        public void Execute()
        {
            OutputTransparentCuts.Prepare(brushRenderData, transparentCutCache, work);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct DrawTransparentCutsJob : IJobParallelForDefer
    {
        [NoAlias, ReadOnly] public NativeArray<MeshQuery> meshQueries;
        [NoAlias, ReadOnly] public NativeArray<BrushData> brushRenderData;
        [NoAlias] public NativeArray<TransparentCutWork> work;

        public void Execute(int index)
        {
            var item = work[index];
            item.result = OutputTransparentCuts.Drawn(brushRenderData[item.brush].brushRenderBuffer, meshQueries);
            work[index] = item;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct FinishTransparentCutsJob : IJob
    {
        [NoAlias] public NativeList<BrushData> brushRenderData;
        [NoAlias] public NativeParallelHashMap<ulong, TransparentCutEntry> transparentCutCache;
        [NoAlias] public NativeList<TransparentCutWork> work;

        public void Execute()
        {
            OutputTransparentCuts.Finish(brushRenderData, transparentCutCache, work);
        }
    }

    // Every query's surfaces grouped by key (SurfaceGroupKey): the groups in key order, brush order within a group. The
    // brushes in ranges (kRangeCount, in brush order), each range's buffers read once for all queries: its keys
    // (PrepareSubSectionKeysJob), where each range's part of a group goes (PrepareSubSectionsJob), its surfaces written there
    // (ScatterSubSectionsJob)
    static class PrepareSubSections
    {
        public const int kRangeCount = 8;

        // One range's surfaces of one query: its distinct keys, per key its surface count (then where its next surface
        // goes), per surface in brush order its key
        public struct RangeGroups
        {
            public UnsafeList<SurfaceGroupKey> keys;
            public UnsafeList<int> counts;
            public UnsafeList<int> groupOf;
            // A lightmap split query's keys are 8 m cells: each one's cell and lightmap area, and the group it goes to
            // (finalOf, into finalKeys and finalCounts, from PrepareSubSectionsJob). Otherwise a key is its own group,
            // and finalKeys and finalCounts are keys and counts.
            public UnsafeList<int3>  cells;
            public UnsafeList<float> areas;
            public UnsafeList<int>   finalOf;
            public UnsafeList<SurfaceGroupKey> finalKeys;
            public UnsafeList<int>   finalCounts;
        }

        public static void Range(int range, int brushCount, out int first, out int end)
        {
            first = (int)((long)range * brushCount / kRangeCount);
            end   = (int)((long)(range + 1) * brushCount / kRangeCount);
        }

        public static bool Chunked(MeshQuery query) => query.LayerParameterIndex == SurfaceParameterIndex.PhysicsMaterial;

        // A render query's meshes are chunked by surface: each surface is in the 32 m cell its center lies in
        // (Documentation~/Design/Chunking.md)
        public const float kSurfaceChunkSize = 32.0f;

        public static bool SurfaceChunked(MeshQuery query) => query.LayerParameterIndex == SurfaceParameterIndex.RenderMaterial ||
                                                              query.LayerParameterIndex == SurfaceParameterIndex.None;

        // A query drawn with one material of its own (shadow-only, a debug visualization): its surfaces' materials don't
        // split its meshes
        public static bool OneMaterial(MeshQuery query) => SurfaceChunked(query) && !GatherSurfacesJob.OneMeshPerMaterial(query);

        public static uint CellOf(MinMaxAABB aabb)
        {
            var cell = (int3)math.floor((aabb.Min + aabb.Max) * (0.5f / kSurfaceChunkSize));
            return math.hash(cell);
        }

        // The key a surface of a query is grouped by: its parameter, and its chunk
        public static SurfaceGroupKey KeyOf(ref ChiselBrushRenderBuffer buffer, ChiselQuerySurface surface, uint brushChunk, bool chunked, bool surfaceChunked, bool oneMaterial)
        {
            // a render query's transparent decals are one mesh per chunk, whatever their material; one that fades is a mesh
            // of its own
            ref var bufferSurface = ref buffer.surfaces[surface.surfaceIndex];
            var transparentDecal = surfaceChunked && !oneMaterial && bufferSurface.decalStack > 0;
            return new SurfaceGroupKey
            {
                parameter = oneMaterial ? 0 : transparentDecal ? ChiselDecalMeshes.kTransparentDecals : surface.surfaceParameter,
                layer     = (byte)surface.colliderLayer,
                chunk     = transparentDecal && bufferSurface.decalFades ? ChiselDecalMeshes.FadeChunkOf(bufferSurface.decalEntityID) :
                            chunked ? brushChunk : surfaceChunked ? CellOf(bufferSurface.aabb) : 0
            };
        }

        // A model that bakes lightmaps splits a render chunk whose lightmap would be larger than the lighting allows
        // (lightmapAreaBudget, in square units) into its 16 m cells, and those into 8 m ones (Chunking.md)
        public static bool LightmapSplit(MeshQuery query, float lightmapAreaBudget)
        {
            return lightmapAreaBudget > 0 && GatherSurfacesJob.OneMeshPerMaterial(query) &&
                   (query.LayerQuery & SurfaceDestinationFlags.ExcludedFromGlobalIllumination) == 0;
        }

        const float kFineChunkSize = kSurfaceChunkSize / 4;

        public static int3 FineCellOf(MinMaxAABB aabb)
        {
            return (int3)math.floor((aabb.Min + aabb.Max) * (0.5f / kFineChunkSize));
        }

        // The chunk of an 8 m cell's 32 m (level 0, the same as CellOf), 16 m (1) or 8 m (2) cell
        public static uint ChunkOfCell(int3 fineCell, int level)
        {
            if (level == 0)
                return math.hash(FloorDivide(fineCell, 4));
            if (level == 1)
                return math.hash(new int4(FloorDivide(fineCell, 2), 1));
            return math.hash(new int4(fineCell, 2));
        }

        static int3 FloorDivide(int3 value, int divisor)
        {
            var quotient = value / divisor;
            return quotient - math.select(int3.zero, new int3(1), (value % divisor != 0) & (value < 0));
        }

        // What a surface asks of the lightmap: its chart's rectangle
        public static float LightmapArea(ref ChiselBrushRenderBuffer buffer, ChiselQuerySurface surface)
        {
            var chart = buffer.surfaces[surface.surfaceIndex].lightmapChart;
            var size  = math.max(chart.zw - chart.xy, float2.zero);
            return size.x * size.y;
        }

        const float kChunkSize = 16.0f;

        // The cell of space a brush's output is centered in: a collider is a mesh per physics material and chunk, so a
        // change rebakes only the chunks it touched
        public static uint ChunkOf(ref ChiselBrushRenderBuffer brushRenderBuffer)
        {
            ref var surfaces = ref brushRenderBuffer.surfaces;
            var min = new float3(float.PositiveInfinity);
            var max = new float3(float.NegativeInfinity);
            for (int s = 0; s < surfaces.Length; s++)
            {
                if (surfaces[s].indexCount == 0)
                    continue;
                min = math.min(min, surfaces[s].aabb.Min);
                max = math.max(max, surfaces[s].aabb.Max);
            }
            if (math.any(min > max))
                return 0;
            var cell = (int3)math.floor((min + max) * (0.5f / kChunkSize));
            return math.hash(cell);
        }

        public unsafe struct ByGroupKey : System.Collections.Generic.IComparer<int>
        {
            [NativeDisableUnsafePtrRestriction] public SurfaceGroupKey* keys;
            public readonly int Compare(int x, int y) => keys[x].CompareTo(keys[y]);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct PrepareSubSectionKeysJob : IJobParallelFor
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<MeshQuery>   meshQueries;
        [NoAlias, ReadOnly] public NativeList<BrushData>    brushRenderData;

        // Write
        public Allocator allocator;
        // per range and query (range * queries + query)
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<PrepareSubSections.RangeGroups> ranges;
        // per range: its brushes' chunks
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<UnsafeList<uint>> rangeChunks;
        public float lightmapAreaBudget;

        public unsafe void Execute(int range)
        {
            var queryCount = meshQueries.Length;
            PrepareSubSections.Range(range, brushRenderData.Length, out var first, out var end);
            var anyChunked = false;
            var chunked = stackalloc bool[queryCount];
            var surfaceChunked = stackalloc bool[queryCount];
            var oneMaterial    = stackalloc bool[queryCount];
            var split          = stackalloc bool[queryCount];
            var ids     = stackalloc UnsafeHashMap<SurfaceGroupKey, int>[queryCount];
            var lastKey = stackalloc SurfaceGroupKey[queryCount];
            var lastId  = stackalloc int[queryCount];
            for (int t = 0; t < queryCount; t++)
            {
                chunked[t] = PrepareSubSections.Chunked(meshQueries[t]);
                surfaceChunked[t] = PrepareSubSections.SurfaceChunked(meshQueries[t]);
                oneMaterial[t]    = PrepareSubSections.OneMaterial(meshQueries[t]);
                split[t]          = PrepareSubSections.LightmapSplit(meshQueries[t], lightmapAreaBudget);
                anyChunked |= chunked[t];
                ids[t] = new UnsafeHashMap<SurfaceGroupKey, int>(16, Allocator.Temp);
                lastId[t] = -1;
                ranges[range * queryCount + t] = new PrepareSubSections.RangeGroups
                {
                    keys    = new UnsafeList<SurfaceGroupKey>(16, allocator),
                    counts  = new UnsafeList<int>(16, allocator),
                    groupOf = new UnsafeList<int>(64, allocator),
                    cells   = split[t] ? new UnsafeList<int3>(16, allocator) : default,
                    areas   = split[t] ? new UnsafeList<float>(16, allocator) : default
                };
            }
            var groups = (PrepareSubSections.RangeGroups*)ranges.GetUnsafePtr() + range * queryCount;
            var chunks = new UnsafeList<uint>(math.max(1, end - first), allocator);
            for (int b = first; b < end; b++)
            {
                ref var buffer = ref brushRenderData[b].brushRenderBuffer.Value;
                var chunk = anyChunked ? PrepareSubSections.ChunkOf(ref buffer) : 0;
                chunks.Add(chunk);
                ref var querySurfaces = ref buffer.querySurfaces;
                for (int t = 0; t < queryCount; t++)
                {
                    ref var surfaces = ref querySurfaces[t].surfaces;
                    if (surfaces.Length == 0)
                        continue;
                    ref var query = ref groups[t];
                    for (int s = 0; s < surfaces.Length; s++)
                    {
                        SurfaceGroupKey key;
                        var cell = int3.zero;
                        var splitHere = split[t] && buffer.surfaces[surfaces[s].surfaceIndex].decalStack == 0;
                        if (splitHere)
                        {
                            cell = PrepareSubSections.FineCellOf(buffer.surfaces[surfaces[s].surfaceIndex].aabb);
                            key  = new SurfaceGroupKey { parameter = surfaces[s].surfaceParameter, layer = (byte)surfaces[s].colliderLayer, chunk = PrepareSubSections.ChunkOfCell(cell, 2) };
                        } else
                            key = PrepareSubSections.KeyOf(ref buffer, surfaces[s], chunk, chunked[t], surfaceChunked[t], oneMaterial[t]);
                        if (lastId[t] < 0 || !key.Equals(lastKey[t]))
                        {
                            if (!ids[t].TryGetValue(key, out lastId[t]))
                            {
                                lastId[t] = query.keys.Length;
                                ids[t].Add(key, lastId[t]);
                                query.keys.Add(key);
                                query.counts.Add(0);
                                if (split[t])
                                {
                                    query.cells.Add(cell);
                                    query.areas.Add(0);
                                }
                            }
                            lastKey[t] = key;
                        }
                        query.counts[lastId[t]]++;
                        query.groupOf.Add(lastId[t]);
                        if (split[t])
                            query.areas[lastId[t]] += PrepareSubSections.LightmapArea(ref buffer, surfaces[s]);
                    }
                }
            }
            rangeChunks[range] = chunks;
            for (int t = 0; t < queryCount; t++)
                ids[t].Dispose();
        }
    }

    // A query's groups over all ranges: the distinct keys sorted, where each range's part of each group starts; the
    // query's list made
    [BurstCompile(CompileSynchronously = true)]
    struct PrepareSubSectionsJob : IJobParallelFor
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<MeshQuery>   meshQueries;
        public float lightmapAreaBudget;

        // Read, Write
        public Allocator allocator;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<PrepareSubSections.RangeGroups> ranges;
        [NoAlias] public NativeArray<UnsafeList<SubMeshSurface>> subMeshSurfaces;

        public unsafe void Execute(int t)
        {
            var queryCount = meshQueries.Length;
            if (subMeshSurfaces[t].IsCreated)
            {
                // should not happen
                subMeshSurfaces[t].Dispose();
                subMeshSurfaces[t] = default;
            }
            var parts = (PrepareSubSections.RangeGroups*)ranges.GetUnsafePtr();
            if (PrepareSubSections.LightmapSplit(meshQueries[t], lightmapAreaBudget))
                SplitForLightmaps(parts, queryCount, t);
            else
            {
                for (int r = 0; r < PrepareSubSections.kRangeCount; r++)
                {
                    ref var part = ref parts[r * queryCount + t];
                    part.finalKeys   = part.keys;
                    part.finalCounts = part.counts;
                }
            }
            var ids        = new UnsafeHashMap<SurfaceGroupKey, int>(16, Allocator.Temp);
            var keys       = new UnsafeList<SurfaceGroupKey>(16, Allocator.Temp);
            var totals     = new UnsafeList<int>(16, Allocator.Temp);
            var globalOf   = new UnsafeList<int>(64, Allocator.Temp);
            var surfaceCount = 0;
            for (int r = 0; r < PrepareSubSections.kRangeCount; r++)
            {
                var part = parts[r * queryCount + t];
                for (int l = 0; l < part.finalKeys.Length; l++)
                {
                    if (!ids.TryGetValue(part.finalKeys[l], out var g))
                    {
                        g = keys.Length;
                        ids.Add(part.finalKeys[l], g);
                        keys.Add(part.finalKeys[l]);
                        totals.Add(0);
                    }
                    totals[g] += part.finalCounts[l];
                    globalOf.Add(g);
                }
                surfaceCount += part.groupOf.Length;
            }

            var list = new UnsafeList<SubMeshSurface>(math.max(1, surfaceCount), allocator);
            list.Resize(surfaceCount, NativeArrayOptions.UninitializedMemory);
            subMeshSurfaces[t] = list;
            if (keys.Length > 0)
            {
                var order = new NativeArray<int>(keys.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int g = 0; g < order.Length; g++)
                    order[g] = g;
                order.Sort(new PrepareSubSections.ByGroupKey { keys = keys.Ptr });
                var next = new NativeArray<int>(keys.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int g = 0, offset = 0; g < order.Length; g++)
                {
                    next[order[g]] = offset;
                    offset += totals[order[g]];
                }
                // earlier ranges first: brush order within a group
                for (int r = 0, i = 0; r < PrepareSubSections.kRangeCount; r++)
                {
                    ref var part = ref parts[r * queryCount + t];
                    for (int l = 0; l < part.finalKeys.Length; l++, i++)
                    {
                        var g = globalOf[i];
                        var count = part.finalCounts[l];
                        part.finalCounts[l] = next[g];
                        next[g] += count;
                    }
                }
                next.Dispose();
                order.Dispose();
            }
            globalOf.Dispose(); totals.Dispose(); keys.Dispose(); ids.Dispose();
        }

        // Each 8 m key to its 32 m cell when that cell's lightmap fits, else its 16 m cell when that one fits, else its
        // own; a cell with one surface fits. Depends only on what is in the cell, so an edit changes only its own cells.
        unsafe void SplitForLightmaps(PrepareSubSections.RangeGroups* parts, int queryCount, int t)
        {
            // area and surface count of every 32 m and 16 m cell
            var sums = new UnsafeHashMap<SurfaceGroupKey, float2>(64, Allocator.Temp);
            for (int r = 0; r < PrepareSubSections.kRangeCount; r++)
            {
                ref var part = ref parts[r * queryCount + t];
                for (int l = 0; l < part.keys.Length; l++)
                {
                    for (int level = 0; level < 2; level++)
                    {
                        var key = new SurfaceGroupKey { parameter = part.keys[l].parameter, layer = part.keys[l].layer, chunk = PrepareSubSections.ChunkOfCell(part.cells[l], level) };
                        sums.TryGetValue(key, out var sum);
                        sums[key] = sum + new float2(part.areas[l], part.counts[l]);
                    }
                }
            }
            var local = new UnsafeHashMap<SurfaceGroupKey, int>(16, Allocator.Temp);
            for (int r = 0; r < PrepareSubSections.kRangeCount; r++)
            {
                ref var part = ref parts[r * queryCount + t];
                part.finalOf     = new UnsafeList<int>(math.max(1, part.keys.Length), allocator);
                part.finalKeys   = new UnsafeList<SurfaceGroupKey>(math.max(1, part.keys.Length), allocator);
                part.finalCounts = new UnsafeList<int>(math.max(1, part.keys.Length), allocator);
                local.Clear();
                for (int l = 0; l < part.keys.Length; l++)
                {
                    var level = 2;
                    for (int coarse = 0; coarse < 2; coarse++)
                    {
                        var key = new SurfaceGroupKey { parameter = part.keys[l].parameter, layer = part.keys[l].layer, chunk = PrepareSubSections.ChunkOfCell(part.cells[l], coarse) };
                        var sum = sums[key];
                        if (sum.x <= lightmapAreaBudget || sum.y <= 1)
                        {
                            level = coarse;
                            break;
                        }
                    }
                    var final = new SurfaceGroupKey { parameter = part.keys[l].parameter, layer = part.keys[l].layer, chunk = PrepareSubSections.ChunkOfCell(part.cells[l], level) };
                    if (!local.TryGetValue(final, out var f))
                    {
                        f = part.finalKeys.Length;
                        local.Add(final, f);
                        part.finalKeys.Add(final);
                        part.finalCounts.Add(0);
                    }
                    part.finalCounts[f] += part.counts[l];
                    part.finalOf.Add(f);
                }
            }
            local.Dispose();
            sums.Dispose();
        }
    }

    // A range's surfaces written where PrepareSubSectionsJob put them; its lists freed
    [BurstCompile(CompileSynchronously = true)]
    struct ScatterSubSectionsJob : IJobParallelFor
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<MeshQuery>   meshQueries;
        [NoAlias, ReadOnly] public NativeList<BrushData>    brushRenderData;
        // the lists' contents are written, each range its own elements
        [NoAlias, ReadOnly] public NativeArray<UnsafeList<SubMeshSurface>> subMeshSurfaces;

        // Read, Write
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<PrepareSubSections.RangeGroups> ranges;
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<UnsafeList<uint>> rangeChunks;

        public unsafe void Execute(int range)
        {
            var queryCount = meshQueries.Length;
            PrepareSubSections.Range(range, brushRenderData.Length, out var first, out var end);
            var groups = (PrepareSubSections.RangeGroups*)ranges.GetUnsafePtr() + range * queryCount;
            var next    = stackalloc int[queryCount];
            for (int t = 0; t < queryCount; t++)
                next[t] = 0;
            var chunks = rangeChunks[range];
            for (int b = first; b < end; b++)
            {
                var brushRenderBuffer = brushRenderData[b].brushRenderBuffer;
                ref var querySurfaces = ref brushRenderBuffer.Value.querySurfaces;
                for (int t = 0; t < queryCount; t++)
                {
                    ref var surfaces = ref querySurfaces[t].surfaces;
                    if (surfaces.Length == 0)
                        continue;
                    ref var query = ref groups[t];
                    var brushNodeID = querySurfaces[t].brushNodeID;
                    var list = subMeshSurfaces[t];
                    for (int s = 0; s < surfaces.Length; s++)
                    {
                        var localGroup = query.groupOf[next[t]++];
                        var group = query.finalOf.IsCreated ? query.finalOf[localGroup] : localGroup;
                        var key   = query.finalKeys[group];
                        var index = query.finalCounts[group]++;
                        var decals = key.parameter == ChiselDecalMeshes.kTransparentDecals;
                        list[index] = new SubMeshSurface
                        {
                            brushNodeID       = brushNodeID,
                            surfaceIndex      = surfaces[s].surfaceIndex,
                            surfaceParameter  = decals ? surfaces[s].surfaceParameter : key.parameter,
                            chunk             = key.chunk,
                            colliderLayer     = key.layer,
                            decalStack        = decals ? brushRenderBuffer.Value.surfaces[surfaces[s].surfaceIndex].decalStack : 0,
                            vertexCount       = surfaces[s].vertexCount,
                            indexCount        = surfaces[s].indexCount,
                            surfaceHashValue  = surfaces[s].surfaceHashValue,
                            geometryHashValue = surfaces[s].geometryHashValue,
                            brushRenderBuffer = brushRenderBuffer,
                        };
                    }
                }
            }
            for (int t = 0; t < queryCount; t++)
            {
                ref var query = ref groups[t];
                if (query.finalOf.IsCreated)
                {
                    query.finalOf.Dispose(); query.finalKeys.Dispose(); query.finalCounts.Dispose();
                }
                if (query.cells.IsCreated)
                {
                    query.cells.Dispose(); query.areas.Dispose();
                }
                query.keys.Dispose(); query.counts.Dispose(); query.groupOf.Dispose();
            }
            chunks.Dispose();
            rangeChunks[range] = default;
        }
    }

    // Each query's sub-meshes made on its own (SortSurfacesParallelJob), then put after each other in query order
    // (GatherSubMeshDescriptionsJob)
    static class SubMeshDescriptionJobs
    {
        // Disposes what it made itself with the handle it returns
        public static JobHandle Schedule(bool runInParallel, NativeArray<MeshQuery> meshQueries, NativeArray<UnsafeList<SubMeshSurface>> subMeshSurfaces,
                                         NativeList<SubMeshDescriptions> subMeshDescriptions, JobHandle dependsOn)
        {
            var perQuery = new NativeArray<UnsafeList<SubMeshDescriptions>>(meshQueries.Length, Allocator.TempJob);
            var handle = new SortSurfacesParallelJob
            {
                meshQueries     = meshQueries,
                subMeshSurfaces = subMeshSurfaces,
                perQuery        = perQuery
            }.Schedule(runInParallel, meshQueries.Length, 1, dependsOn);
            handle = new GatherSubMeshDescriptionsJob
            {
                perQuery            = perQuery,
                subMeshDescriptions = subMeshDescriptions
            }.Schedule(runInParallel, handle);
            return perQuery.Dispose(handle);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct SortSurfacesParallelJob : IJobParallelFor
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<MeshQuery>                  meshQueries;
        // each query's transparent decals are sorted in place, by the query's own index
        [NativeDisableParallelForRestriction] [NoAlias] public NativeArray<UnsafeList<SubMeshSurface>> subMeshSurfaces;

        // Write: each query's sub-meshes, by the query's own index
        [NoAlias] public NativeArray<UnsafeList<SubMeshDescriptions>> perQuery;

        public void Execute(int t)
        {
            var subMeshSurfaceList  = subMeshSurfaces[t];
            var surfaceCount        = subMeshSurfaceList.Length;
            if (surfaceCount == 0)
                return;

            var meshQuery       = meshQueries[t];
            SortTransparentDecals(subMeshSurfaceList);

			var sectionSubMeshCounts = new UnsafeList<SubMeshDescriptions>(surfaceCount, Allocator.Persistent);
            var currentSubMesh  = new SubMeshDescriptions
            {
                meshQueryIndex      = t,
                subMeshQueryIndex   = 0,
                meshQuery           = meshQuery,
                surfacesOffset      = 0,
                surfaceParameter    = subMeshSurfaceList[0].surfaceParameter,
                chunk               = subMeshSurfaceList[0].chunk,
                colliderLayer       = subMeshSurfaceList[0].colliderLayer,
                transparentDecals   = subMeshSurfaceList[0].decalStack > 0
            };
            for (int b = 0; b < surfaceCount; b++)
            {
                var subMeshSurface              = subMeshSurfaceList[b];
                var surfaceParameter            = subMeshSurface.surfaceParameter;
                var surfaceVertexCount          = subMeshSurface.vertexCount;
                var surfaceIndexCount           = subMeshSurface.indexCount;

                var transparentDecals = subMeshSurface.decalStack > 0;
                if (currentSubMesh.surfaceParameter != surfaceParameter || currentSubMesh.chunk != subMeshSurface.chunk ||
                    currentSubMesh.colliderLayer != subMeshSurface.colliderLayer ||
                    currentSubMesh.transparentDecals != transparentDecals)
                {
                    // Store the previous subMeshCount
                    if (currentSubMesh.indexCount > 0 && currentSubMesh.vertexCount > 0)
                        sectionSubMeshCounts.AddNoResize(currentSubMesh);
                        
                    // Create the new SubMeshCount
                    currentSubMesh.surfaceHashValue = 0;
                    currentSubMesh.geometryHashValue = 0;
                    
                    currentSubMesh.indexCount = 0;
                    currentSubMesh.vertexCount = 0;

					currentSubMesh.surfacesOffset += currentSubMesh.surfacesCount;
					currentSubMesh.surfacesCount = 0;
                    currentSubMesh.surfaceParameter = surfaceParameter;
                    currentSubMesh.chunk = subMeshSurface.chunk;
                    currentSubMesh.colliderLayer = subMeshSurface.colliderLayer;
                    currentSubMesh.transparentDecals = transparentDecals;
                    currentSubMesh.subMeshQueryIndex++;
                } 

                currentSubMesh.indexCount += surfaceIndexCount;
                currentSubMesh.vertexCount += surfaceVertexCount;
                currentSubMesh.surfaceHashValue  = math.hash(new uint2(currentSubMesh.surfaceHashValue,  subMeshSurface.surfaceHashValue));
                currentSubMesh.geometryHashValue = math.hash(new uint2(currentSubMesh.geometryHashValue, subMeshSurface.geometryHashValue));
                currentSubMesh.surfacesCount++;
            }

            // Store the last subMeshCount
            if (currentSubMesh.indexCount > 0 && currentSubMesh.vertexCount > 0)
                sectionSubMeshCounts.AddNoResize(currentSubMesh);

            perQuery[t] = sectionSubMeshCounts;
		}

        // A chunk's transparent decals (one group, contiguous) in the order their decals stack, and in brush order within one
        static void SortTransparentDecals(UnsafeList<SubMeshSurface> surfaces)
        {
            for (int start = 0; start < surfaces.Length; )
            {
                if (surfaces[start].decalStack == 0)
                {
                    start++;
                    continue;
                }
                var end = start + 1;
                while (end < surfaces.Length && surfaces[end].decalStack > 0 && surfaces[end].chunk == surfaces[start].chunk)
                    end++;
                if (end - start > 1)
                {
                    var order = new NativeArray<int2>(end - start, Allocator.Temp);
                    for (int i = start; i < end; i++)
                        order[i - start] = new int2(surfaces[i].decalStack, i);
                    order.Sort(new ByStackThenIndex());
                    var sorted = new NativeArray<SubMeshSurface>(end - start, Allocator.Temp);
                    for (int i = 0; i < order.Length; i++)
                        sorted[i] = surfaces[order[i].y];
                    for (int i = 0; i < sorted.Length; i++)
                        surfaces[start + i] = sorted[i];
                    sorted.Dispose();
                    order.Dispose();
                }
                start = end;
            }
        }

        struct ByStackThenIndex : System.Collections.Generic.IComparer<int2>
        {
            public int Compare(int2 x, int2 y) => x.x != y.x ? x.x.CompareTo(y.x) : x.y.CompareTo(y.y);
        }
    }

    // The queries' sub-meshes after each other in query order (the order the meshes are made in); each query's list freed
    [BurstCompile(CompileSynchronously = true)]
    struct GatherSubMeshDescriptionsJob : IJob
    {
        [NoAlias] public NativeArray<UnsafeList<SubMeshDescriptions>> perQuery;
        [NoAlias, WriteOnly] public NativeList<SubMeshDescriptions> subMeshDescriptions;

        public unsafe void Execute()
        {
            for (int t = 0; t < perQuery.Length; t++)
            {
                var list = perQuery[t];
                if (!list.IsCreated)
                    continue;
                subMeshDescriptions.AddRange(list.Ptr, list.Length);
                list.Dispose();
                perQuery[t] = default;
            }
        }
    }
    
    [BurstCompile(CompileSynchronously = true)]
    struct GatherSurfacesJob : IJob
    {
        // Read / Write
        [NoAlias] public NativeList<SubMeshDescriptions>              subMeshDescriptions;

        // Write
        [NoAlias, WriteOnly] public NativeList<SubMeshSection>  subMeshSections;
            
        // A query whose materials each get a mesh of their own: one that draws (a shadow-only one draws everything with
        // one material)
        internal static bool OneMeshPerMaterial(MeshQuery query)
        {
            return query.LayerParameterIndex == SurfaceParameterIndex.RenderMaterial &&
                   (query.LayerQuery & SurfaceDestinationFlags.Renderable) != 0;
        }

        public void Execute()
        {
            if (subMeshDescriptions.Length == 0)
                return;

            int descriptionIndex = 0;
            //var contentsIndex = 0;
            if (subMeshDescriptions[0].meshQuery.LayerParameterIndex == SurfaceParameterIndex.None ||
                subMeshDescriptions[0].meshQuery.LayerParameterIndex == SurfaceParameterIndex.RenderMaterial)
            {
                var prevQuery = subMeshDescriptions[0].meshQuery;
                var prevChunk = subMeshDescriptions[0].chunk;
                var startIndex = 0;
                for (; descriptionIndex < subMeshDescriptions.Length; descriptionIndex++)
                {
                    var subMeshCount = subMeshDescriptions[descriptionIndex];
                    // Exit when layerParameterIndex is no longer LayerParameter1/None
                    if (subMeshCount.meshQuery.LayerParameterIndex != SurfaceParameterIndex.None &&
                        subMeshCount.meshQuery.LayerParameterIndex != SurfaceParameterIndex.RenderMaterial)
                        break;

                    // a render query's materials each get a mesh of their own, so a mesh changes only with its material, and
                    // so does each chunk
                    var currQuery = subMeshCount.meshQuery;
                    if (descriptionIndex == startIndex ||
                        (prevQuery == currQuery && !OneMeshPerMaterial(currQuery) && prevChunk == subMeshCount.chunk) ||
                        (prevQuery == currQuery && prevChunk == subMeshCount.chunk &&
                         subMeshCount.transparentDecals && subMeshDescriptions[descriptionIndex - 1].transparentDecals))
                    {
                        continue;
                    }

                    int totalVertexCount = 0;
                    int totalIndexCount = 0;
                    for (int i = startIndex; i < descriptionIndex; i++)
                    {
                        totalVertexCount += subMeshDescriptions[i].vertexCount;
                        totalIndexCount += subMeshDescriptions[i].indexCount;
                    }

                    // Group by all subMeshCounts with same query
                    subMeshSections.Add(new SubMeshSection
                    {
                        meshQuery           = subMeshDescriptions[startIndex].meshQuery,
                        startIndex          = startIndex, 
                        endIndex            = descriptionIndex,
                        totalVertexCount    = totalVertexCount,
                        totalIndexCount     = totalIndexCount,
                    });

                    startIndex = descriptionIndex;
                    prevQuery = currQuery;
                    prevChunk = subMeshCount.chunk;
                }

                {
                    int totalVertexCount = 0;
                    int totalIndexCount = 0;
                    for (int i = startIndex; i < descriptionIndex; i++)
                    {
                        totalVertexCount += subMeshDescriptions[i].vertexCount;
                        totalIndexCount  += subMeshDescriptions[i].indexCount;
                    }

                    subMeshSections.Add(new SubMeshSection
                    {
                        meshQuery           = subMeshDescriptions[startIndex].meshQuery,
                        startIndex          = startIndex,
                        endIndex            = descriptionIndex,
                        totalVertexCount    = totalVertexCount,
                        totalIndexCount     = totalIndexCount
                    });
                }
            }
                

            if (descriptionIndex < subMeshDescriptions.Length &&
                subMeshDescriptions[descriptionIndex].meshQuery.LayerParameterIndex == SurfaceParameterIndex.PhysicsMaterial)
            {
                Debug.Assert(subMeshDescriptions[subMeshDescriptions.Length - 1].meshQuery.LayerParameterIndex == SurfaceParameterIndex.PhysicsMaterial);

                // Loop through all subMeshCounts with LayerParameter2, and create collider meshes from them
                for (int i = 0; descriptionIndex < subMeshDescriptions.Length; descriptionIndex++, i++)
                {
                    var subMeshCount = subMeshDescriptions[descriptionIndex];

                    // Exit when layerParameterIndex is no longer LayerParameter2
                    if (subMeshCount.meshQuery.LayerParameterIndex != SurfaceParameterIndex.PhysicsMaterial)
                        break;

                    subMeshSections.Add(new SubMeshSection
                    {
                        meshQuery           = subMeshCount.meshQuery,
                        startIndex          = descriptionIndex,
                        endIndex            = descriptionIndex,
                        totalVertexCount    = subMeshCount.vertexCount,
                        totalIndexCount     = subMeshCount.indexCount
                    });
                }
            }
        }
    }
    
    [BurstCompile(CompileSynchronously = true)]
    struct GenerateMeshDescriptionJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<SubMeshDescriptions> subMeshDescriptions;

        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<GeneratedMeshDescription> meshDescriptions;

        public void Execute()
        {
            if (meshDescriptions.Capacity < subMeshDescriptions.Length)
                meshDescriptions.Capacity = subMeshDescriptions.Length;

            for (int i = 0; i < subMeshDescriptions.Length; i++)
            {
                var subMesh = subMeshDescriptions[i];

                var description = new GeneratedMeshDescription
                {
                    meshQuery           = subMesh.meshQuery,
                    surfaceParameter    = subMesh.surfaceParameter,
                    chunk               = subMesh.chunk,
                    colliderLayer       = subMesh.colliderLayer,
                    transparentDecals   = subMesh.transparentDecals,
                    meshQueryIndex      = subMesh.meshQueryIndex,
                    subMeshQueryIndex   = subMesh.subMeshQueryIndex,

                    geometryHashValue   = subMesh.geometryHashValue,
                    surfaceHashValue    = subMesh.surfaceHashValue,

                    vertexCount         = subMesh.vertexCount,
                    indexCount          = subMesh.indexCount
                };

                meshDescriptions.Add(description);
            }
        }
    }    
}
