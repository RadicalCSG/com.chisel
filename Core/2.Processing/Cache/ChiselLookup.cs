using System.Collections.Generic;
using UnityEngine;
using Unity.Jobs;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    internal sealed class ChiselTreeLookup : ScriptableObject
    {
        public class Data
        {
            public JobHandle                            lastJobHandle;
            // goes up with every update of the tree's meshes
            public int                                  updateCount;

            public NativeList<CompactNodeID>            brushIDValues;

            public NativeList<BlobAssetReference<BasePolygonsBlob>>             basePolygonCache;
            public NativeList<BlobAssetReference<RoutingTable>>                 routingTableCache;
            // the tree's structure the routing tables were built from (TrackTreeStructureJob)
            public NativeReference<TreeStructureMemory>                         treeStructure;
            // the last update's compact tree, and what it was built from (BuildCompactTreeJob)
            public NativeReference<ReusedCompactTree>                           reusedCompactTree;
            public NativeList<NodeTransformations>                              transformationCache;

            public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>>   treeSpaceVerticesCache;
            public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>      brushRenderBufferCache;
            // each brush's render buffer as an update read it, by node order (FindBrushRenderBuffersJob)
            public NativeList<BrushRenderEntry>                                 brushRenderEntries;

            public NativeList<MinMaxAABB>                                       brushTreeSpaceBoundCache;
            public NativeList<BlobAssetReference<BrushesTouchedByBrush>>        brushesTouchedByBrushCache;
            // Each brush as the exact CSG sees it (ExactBrush: exact planes, corners, bounds), rebuilt when the brush
            // changes (ExactInputJob).
            public NativeList<BlobAssetReference<ExactBrush>>                   exactBrushCache;
            // each exact brush's bounds (ExactBrush.bounds), by node order: written with exactBrushCache
            public NativeList<MinMaxAABB>                                       exactBoundsCache;
            // the exact bounds sorted for the broad phase (BuildBrushBoundsSweepJob)
            public NativeList<BrushBoundsSweepEntry>                            boundsSweep;
            // each brush's mesh as an update looked it up, by node order (FillBrushMeshBlobLookupJob)
            public NativeList<BrushMeshLookupEntry>                             brushMeshLookupCache;
            // the last ExactBrush.generation given out in this tree (ExactBrushes.SetGeneration)
            public NativeReference<long>                                        exactBrushGenerations;
            // what ExactCSGJob built of each brush's faces, and from what, by node order (ExactFaceCache)
            public NativeList<ExactFaceCache>                                   exactFaceCache;
            // what the last plane merge found (ExactPlaneMerge.MergeAgain)
            public ExactPlaneMergeMemory                                        planeMergeMemory;
            // what the cleanup's last plan found for each brush (OutputMeshCleanup.PrepareFromMemory)
            public MeshCleanupPlanMemory                                        meshCleanupPlanMemory;
            // what the last update grouped each mesh query's surfaces into (MeshSections)
            public MeshSectionMemory                                            meshSectionMemory;

            public NativeList<ChiselDecalInstance>                              decalInstances;
            // where each decal was in the list SetDecals was given (ChiselDecalStore)
            public NativeList<int>                                              decalSequences;
            public NativeList<MinMaxAABB>                                       decalBounds;
            public NativeList<ChiselDecalTarget>                                decalTargets;
            public NativeList<DecalVolume>                                      decalVolumes;
            // the bounds of decalVolumes, in the same order: what every rebuilt brush is compared with
            public NativeList<MinMaxAABB>                                       decalVolumeBounds;
            // how many of decalVolumes keep what they cut (DecalVolume.IsTransparentCut)
            public int                                                          transparentCutDecals;
            public NativeList<ChiselDecalTarget>                                decalVolumeTargets;
            // the edges round what the polygon decals cover (ChiselDecalInstance.edgeStart), and their walls (DecalVolume.wallStart)
            public NativeList<float2x2>                                         decalShapeEdges;
            public NativeList<DecalWall>                                        decalVolumeWalls;
            public NativeList<MinMaxAABB>                                       changedDecalBounds;
            // The surfaces connected or disconnected by hand (ChiselHotspotLinkStore)
            public NativeList<HotspotLink>                                      hotspotLinks;
            // The painted surfaces' layers and their grids' values, and what an update looks up in them (ChiselPaintStore)
            public NativeList<ChiselPaintLayer>                                 paintLayers;
            public NativeList<uint>                                             paintLayerHashes;
            public NativeList<float>                                            paintValues;
            public int                                                          paintUnusedValues;
            public NativeParallelHashMap<ulong, uint>                           paintEntityHashes;
            public NativeParallelHashMap<ChiselPaintKey, ChiselPaintRange>      paintRanges;
            public NativeList<ChiselPaintMaterialSlot>                          paintMaterialSlots;
            public NativeParallelHashMap<ulong, ChiselPaintRange>               paintMaterials;
            public int                                                          paintMaterialsVersion = -1;
            // paint values changed in place: the meshes are copied again without building a brush
            public bool                                                         paintValuesChanged;

            public NativeParallelHashMap<CompactNodeID, BlobAssetReference<ChiselBrushRenderBuffer>> brushRenderBufferLookup;

            // What each hotspot layout was at the last update (ChiselHotspotStore.LayoutHashes, by id - 1)
            public NativeList<uint>                                             hotspotLayoutHashes;
            // Where the weld's last step moved the corners it moved at the last update (from, to; OutputModelWeld)
            public NativeList<float3x2>                                         collapseMoves;
            // What the hotspot cut made of each brush's surfaces, kept while its inputs stay the same (OutputHotspotSections.CutModel)
            public NativeParallelHashMap<CompactNodeID, HotspotCutEntry>        hotspotCutCache;

            // A brush's surfaces as its connected and cut hotspot surfaces are mapped; false for one without any
            public bool TryGetMappedBuffer(CompactNodeID nodeID, out BlobAssetReference<ChiselBrushRenderBuffer> buffer)
            {
                buffer = hotspotCutCache.IsCreated && hotspotCutCache.TryGetValue(nodeID, out var cut) ? cut.result : default;
                return buffer.IsCreated;
            }

            // What the cleanup made of each brush's buffer, kept while the buffer stays the same (OutputMeshCleanup)
            public NativeParallelHashMap<CompactNodeID, MeshCleanupEntry>       meshCleanupCache;
            // What each brush's buffer became with its transparent cuts drawn, by that buffer's serial (OutputTransparentCuts)
            public NativeParallelHashMap<ulong, TransparentCutEntry>            transparentCutCache;
            // the last update had decals that keep their cut
            public bool                                                         drewTransparentCuts;
            // what the weld did at the last update (OutputModelWeld.PrepareIncremental)
            public WeldMemory                                                   weldMemory;
            // what the hotspot stage found for each brush (HotspotStageMemory.Prepare)
            public HotspotStageMemory                                           hotspotStageMemory;
            // what the last update's hotspot grouping found (HotspotGroups.PrepareIncremental)
            public HotspotGroupMemory                                          hotspotGroupMemory;
            // What each group of hotspot surfaces was matched with, by what it was made from (HotspotGroups.Match)
            public NativeParallelHashMap<uint4, GroupMatchEntry>               hotspotMatchCache;
            // What each render mesh was last made from, by (query, material): a mesh made from the same is kept
            public NativeParallelHashMap<RenderMeshKey, uint4>                 renderMeshHashes;
            // the containers an update of the tree works in, kept for its next update (TreeUpdate.Initialize)
            internal CompactHierarchyManager.TreeUpdate.TemporariesStruct      updateTemporaries;

			internal void Initialize()
            {
                brushIDValues               = new NativeList<CompactNodeID>(1000, Allocator.Persistent); // Confirmed to get disposed

				brushRenderBufferLookup     = new NativeParallelHashMap<CompactNodeID, BlobAssetReference<ChiselBrushRenderBuffer>>(1000, Allocator.Persistent); // Confirmed to get disposed

				// brushIndex
				brushTreeSpaceBoundCache    = new NativeList<MinMaxAABB>(1000, Allocator.Persistent); // Confirmed to get disposed
				transformationCache         = new NativeList<NodeTransformations>(1000, Allocator.Persistent); // Confirmed to get disposed
				basePolygonCache            = new NativeList<BlobAssetReference<BasePolygonsBlob>>(1000, Allocator.Persistent); // Confirmed to get disposed
				treeSpaceVerticesCache      = new NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>>(1000, Allocator.Persistent); // Confirmed to get disposed
				routingTableCache           = new NativeList<BlobAssetReference<RoutingTable>>(1000, Allocator.Persistent); // Confirmed to get disposed
				treeStructure               = new NativeReference<TreeStructureMemory>(TreeStructureMemory.Create(Allocator.Persistent), Allocator.Persistent);
				reusedCompactTree           = new NativeReference<ReusedCompactTree>(Allocator.Persistent);
				brushesTouchedByBrushCache  = new NativeList<BlobAssetReference<BrushesTouchedByBrush>>(1000, Allocator.Persistent); // Confirmed to get disposed
				brushRenderBufferCache      = new NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>(1000, Allocator.Persistent); // Confirmed to get disposed
				brushRenderEntries          = new NativeList<BrushRenderEntry>(1000, Allocator.Persistent);
				exactBrushCache             = new NativeList<BlobAssetReference<ExactBrush>>(1000, Allocator.Persistent);
				exactBoundsCache            = new NativeList<MinMaxAABB>(1000, Allocator.Persistent);
				boundsSweep                 = new NativeList<BrushBoundsSweepEntry>(1000, Allocator.Persistent);
				brushMeshLookupCache        = new NativeList<BrushMeshLookupEntry>(1000, Allocator.Persistent);
				exactBrushGenerations       = new NativeReference<long>(Allocator.Persistent);
				exactFaceCache              = new NativeList<ExactFaceCache>(1000, Allocator.Persistent);
				planeMergeMemory            = ExactPlaneMergeMemory.Create(Allocator.Persistent);
				meshCleanupPlanMemory       = MeshCleanupPlanMemory.Create(Allocator.Persistent);
				meshSectionMemory           = MeshSectionMemory.Create(Allocator.Persistent);

				decalInstances              = new NativeList<ChiselDecalInstance>(16, Allocator.Persistent);
				decalSequences              = new NativeList<int>(16, Allocator.Persistent);
				decalBounds                 = new NativeList<MinMaxAABB>(16, Allocator.Persistent);
				decalVolumes                = new NativeList<DecalVolume>(16, Allocator.Persistent);
				decalVolumeBounds           = new NativeList<MinMaxAABB>(16, Allocator.Persistent);
				hotspotLinks                = new NativeList<HotspotLink>(4, Allocator.Persistent);
				paintLayers                 = new NativeList<ChiselPaintLayer>(4, Allocator.Persistent);
				paintLayerHashes            = new NativeList<uint>(4, Allocator.Persistent);
				paintValues                 = new NativeList<float>(64, Allocator.Persistent);
				paintEntityHashes           = new NativeParallelHashMap<ulong, uint>(4, Allocator.Persistent);
				paintRanges                 = new NativeParallelHashMap<ChiselPaintKey, ChiselPaintRange>(4, Allocator.Persistent);
				paintMaterialSlots          = new NativeList<ChiselPaintMaterialSlot>(4, Allocator.Persistent);
				paintMaterials              = new NativeParallelHashMap<ulong, ChiselPaintRange>(4, Allocator.Persistent);
				paintMaterialsVersion       = -1;
				hotspotLayoutHashes         = new NativeList<uint>(4, Allocator.Persistent);
				collapseMoves               = new NativeList<float3x2>(4, Allocator.Persistent);
				hotspotCutCache             = new NativeParallelHashMap<CompactNodeID, HotspotCutEntry>(16, Allocator.Persistent);
				meshCleanupCache            = new NativeParallelHashMap<CompactNodeID, MeshCleanupEntry>(16, Allocator.Persistent);
				transparentCutCache         = new NativeParallelHashMap<ulong, TransparentCutEntry>(16, Allocator.Persistent);
				weldMemory                  = WeldMemory.Create(Allocator.Persistent);
				hotspotStageMemory          = HotspotStageMemory.Create(Allocator.Persistent);
				hotspotGroupMemory          = HotspotGroupMemory.Create(Allocator.Persistent);
				hotspotMatchCache           = new NativeParallelHashMap<uint4, GroupMatchEntry>(16, Allocator.Persistent);
				renderMeshHashes            = new NativeParallelHashMap<RenderMeshKey, uint4>(16, Allocator.Persistent);
				decalTargets                = new NativeList<ChiselDecalTarget>(16, Allocator.Persistent);
				decalVolumeTargets          = new NativeList<ChiselDecalTarget>(16, Allocator.Persistent);
				decalShapeEdges             = new NativeList<float2x2>(16, Allocator.Persistent);
				decalVolumeWalls            = new NativeList<DecalWall>(16, Allocator.Persistent);
				changedDecalBounds          = new NativeList<MinMaxAABB>(16, Allocator.Persistent);
            }

            internal void EnsureCapacity(int brushCount)
            {
                if (brushRenderBufferLookup.Capacity < brushCount)
                    brushRenderBufferLookup.Capacity = brushCount;

                if (brushIDValues.Capacity < brushCount)
                    brushIDValues.Capacity = brushCount;

                if (basePolygonCache.Capacity < brushCount)
                    basePolygonCache.Capacity = brushCount;

                if (brushTreeSpaceBoundCache.Capacity < brushCount)
                    brushTreeSpaceBoundCache.Capacity = brushCount;

                if (treeSpaceVerticesCache.Capacity < brushCount)
                    treeSpaceVerticesCache.Capacity = brushCount;

                if (routingTableCache.Capacity < brushCount)
                    routingTableCache.Capacity = brushCount;


                if (brushesTouchedByBrushCache.Capacity < brushCount)
                    brushesTouchedByBrushCache.Capacity = brushCount;

                if (transformationCache.Capacity < brushCount)
                    transformationCache.Capacity = brushCount;

                if (brushRenderBufferCache.Capacity < brushCount)
                    brushRenderBufferCache.Capacity = brushCount;

                if (exactBrushCache.Capacity < brushCount)
                    exactBrushCache.Capacity = brushCount;

                if (exactBoundsCache.Capacity < brushCount)
                    exactBoundsCache.Capacity = brushCount;

                if (brushMeshLookupCache.Capacity < brushCount)
                    brushMeshLookupCache.Capacity = brushCount;
            }

            internal void Dispose()
            {
                // Confirmed to be called
                if (brushIDValues.IsCreated)
                    brushIDValues.Dispose();
                brushIDValues = default;
                if (basePolygonCache.IsCreated)
                {
                    // Confirmed to be called
                    for (int i = 0; i < basePolygonCache.Length; i++)
					{
						if (basePolygonCache[i].IsCreated)
							basePolygonCache[i].Dispose();
                        basePolygonCache[i] = default;
                    }
                    basePolygonCache.Clear(); 
                    basePolygonCache.Dispose();
                }
                basePolygonCache = default;
                if (brushTreeSpaceBoundCache.IsCreated)
                {
                    brushTreeSpaceBoundCache.Clear();
                    brushTreeSpaceBoundCache.Dispose();
                }
                brushTreeSpaceBoundCache = default;
                if (treeSpaceVerticesCache.IsCreated)
                {
					// Confirmed to be called
                    for (int i = 0; i < treeSpaceVerticesCache.Length; i++)
					{
						if (treeSpaceVerticesCache[i].IsCreated)
							treeSpaceVerticesCache[i].Dispose();
                        treeSpaceVerticesCache[i] = default;
                    }
                    treeSpaceVerticesCache.Clear();
                    treeSpaceVerticesCache.Dispose();
                }
                treeSpaceVerticesCache = default;
                if (routingTableCache.IsCreated)
				{
					// Confirmed to be called
					for (int i = 0; i < routingTableCache.Length; i++)
                    {
                        if (routingTableCache[i].IsCreated)
							routingTableCache[i].Dispose();
                        routingTableCache[i] = default;
                    }
                    routingTableCache.Clear();
                    routingTableCache.Dispose();
                }
                routingTableCache = default;
                if (treeStructure.IsCreated)
                {
                    treeStructure.Value.Dispose();
                    treeStructure.Dispose();
                }
                treeStructure = default;
                if (reusedCompactTree.IsCreated)
                {
                    reusedCompactTree.Value.Dispose();
                    reusedCompactTree.Dispose();
                }
                reusedCompactTree = default;
                if (brushesTouchedByBrushCache.IsCreated)
				{
                    // Confirmed to be called
					for (int i = 0; i < brushesTouchedByBrushCache.Length; i++)
                    {
                        if (brushesTouchedByBrushCache[i].IsCreated)
                            brushesTouchedByBrushCache[i].Dispose();
                        brushesTouchedByBrushCache[i] = default;
                    }
                    brushesTouchedByBrushCache.Clear();
                    brushesTouchedByBrushCache.Dispose();
                }
                brushesTouchedByBrushCache = default;
                if (transformationCache.IsCreated)
                {
                    transformationCache.Clear();
                    transformationCache.Dispose();
                }
                transformationCache = default;
                if (brushRenderBufferCache.IsCreated)
                {
					// Confirmed to be called
					for (int i = 0; i < brushRenderBufferCache.Length; i++)
                    {
                        if (brushRenderBufferCache[i].IsCreated)
                            brushRenderBufferCache[i].Dispose();
                        brushRenderBufferCache[i] = default;
                    }
                    brushRenderBufferCache.Clear();
                    brushRenderBufferCache.Dispose();
                }
                brushRenderBufferCache = default;
                // the buffers belong to brushRenderBufferCache
                if (brushRenderEntries.IsCreated)
                    brushRenderEntries.Dispose();
                brushRenderEntries = default;
                if (exactBrushCache.IsCreated)
                {
                    for (int i = 0; i < exactBrushCache.Length; i++)
                    {
                        if (exactBrushCache[i].IsCreated)
                            exactBrushCache[i].Dispose();
                        exactBrushCache[i] = default;
                    }
                    exactBrushCache.Clear();
                    exactBrushCache.Dispose();
                }
                exactBrushCache = default;
                if (exactBoundsCache.IsCreated)
                    exactBoundsCache.Dispose();
                exactBoundsCache = default;
                if (boundsSweep.IsCreated)
                    boundsSweep.Dispose();
                boundsSweep = default;
                // the blobs belong to the brush mesh registry (ChiselMeshLookup)
                if (brushMeshLookupCache.IsCreated)
                    brushMeshLookupCache.Dispose();
                brushMeshLookupCache = default;
                if (exactBrushGenerations.IsCreated)
                    exactBrushGenerations.Dispose();
                exactBrushGenerations = default;
                if (exactFaceCache.IsCreated)
                {
                    for (int i = 0; i < exactFaceCache.Length; i++)
                        exactFaceCache[i].Dispose();
                    exactFaceCache.Dispose();
                }
                exactFaceCache = default;
                planeMergeMemory.Dispose();
                planeMergeMemory = default;
                meshCleanupPlanMemory.Dispose();
                meshCleanupPlanMemory = default;
                meshSectionMemory.Dispose();
                meshSectionMemory = default;
                if (decalInstances.IsCreated)     decalInstances.Dispose();
                if (decalSequences.IsCreated)     decalSequences.Dispose();
                if (decalBounds.IsCreated)        decalBounds.Dispose();
                if (decalVolumes.IsCreated)       decalVolumes.Dispose();
                if (decalVolumeBounds.IsCreated)  decalVolumeBounds.Dispose();
                decalVolumeBounds = default;
                if (decalTargets.IsCreated)       decalTargets.Dispose();
                if (decalVolumeTargets.IsCreated) decalVolumeTargets.Dispose();
                decalTargets = default;
                decalVolumeTargets = default;
                if (decalShapeEdges.IsCreated)      decalShapeEdges.Dispose();
                if (decalVolumeWalls.IsCreated)   decalVolumeWalls.Dispose();
                decalShapeEdges = default;
                decalVolumeWalls = default;
                if (changedDecalBounds.IsCreated) changedDecalBounds.Dispose();
                if (hotspotLinks.IsCreated)       hotspotLinks.Dispose();
                hotspotLinks = default;
                if (paintLayers.IsCreated)        paintLayers.Dispose();
                paintLayers = default;
                if (paintValues.IsCreated)        paintValues.Dispose();
                paintValues = default;
                if (paintLayerHashes.IsCreated)   paintLayerHashes.Dispose();
                paintLayerHashes = default;
                if (paintEntityHashes.IsCreated)  paintEntityHashes.Dispose();
                paintEntityHashes = default;
                if (paintRanges.IsCreated)        paintRanges.Dispose();
                paintRanges = default;
                if (paintMaterialSlots.IsCreated) paintMaterialSlots.Dispose();
                paintMaterialSlots = default;
                if (paintMaterials.IsCreated)     paintMaterials.Dispose();
                paintMaterials = default;
                paintUnusedValues = 0;
                if (hotspotLayoutHashes.IsCreated) hotspotLayoutHashes.Dispose();
                hotspotLayoutHashes = default;
                if (collapseMoves.IsCreated) collapseMoves.Dispose();
                collapseMoves = default;
                if (hotspotCutCache.IsCreated)
                {
                    foreach (var entry in hotspotCutCache)
                    {
                        if (entry.Value.result.IsCreated)
                            entry.Value.result.Dispose();
                    }
                    hotspotCutCache.Dispose();
                }
                hotspotCutCache = default;
                if (meshCleanupCache.IsCreated)
                {
                    foreach (var entry in meshCleanupCache)
                        entry.Value.Dispose();
                    meshCleanupCache.Dispose();
                }
                meshCleanupCache = default;
                if (transparentCutCache.IsCreated)
                {
                    foreach (var entry in transparentCutCache)
                        entry.Value.result.Dispose();
                    transparentCutCache.Dispose();
                }
                transparentCutCache = default;
                drewTransparentCuts = false;
                weldMemory.Dispose();
                weldMemory = default;
                hotspotStageMemory.Dispose();
                hotspotStageMemory = default;
                hotspotGroupMemory.Dispose();
                hotspotGroupMemory = default;
                if (hotspotMatchCache.IsCreated)
                {
                    foreach (var entry in hotspotMatchCache)
                        entry.Value.match.Dispose();
                    hotspotMatchCache.Dispose();
                }
                hotspotMatchCache = default;
                if (renderMeshHashes.IsCreated) renderMeshHashes.Dispose();
                renderMeshHashes = default;
                CompactHierarchyManager.TreeUpdate.TemporariesStruct.Dispose(ref updateTemporaries);
                decalInstances = default;
                decalSequences = default;
                decalBounds = default;
                decalVolumes = default;
                changedDecalBounds = default;
                if (brushRenderBufferLookup.IsCreated)
                    brushRenderBufferLookup.Dispose();
                brushRenderBufferLookup = default;
            }
        }

        static ChiselTreeLookup _singleton;

        static void UpdateValue()
        {
            if (_singleton == null)
            {
                _singleton = ScriptableObject.CreateInstance<ChiselTreeLookup>();
                _singleton.hideFlags = HideFlags.HideAndDontSave;
            }
        }

        public static ChiselTreeLookup Value
        {
            get
            {
                if (_singleton == null)
                    UpdateValue();
                return _singleton;
            }
        }

        public Data this[CSGTree treeNode]
        {
            get
            {
                if (!chiselTreeData.TryGetValue(treeNode, out var data))
                {
                    data = new Data();
                    data.Initialize();
                    chiselTreeData[treeNode] = data;
                }
                return data;
            }
        }

        readonly Dictionary<CSGTree, Data> chiselTreeData = new();

        internal bool HasTree(CSGTree treeNode) => chiselTreeData.ContainsKey(treeNode);

        /// <summary>Releases the caches of a tree that is being destroyed.</summary>
        internal static void ReleaseTree(CSGTree treeNode)
        {
            if (_singleton == null || !_singleton.chiselTreeData.TryGetValue(treeNode, out var data))
                return;
            _singleton.chiselTreeData.Remove(treeNode);
            data.lastJobHandle.Complete();
            data.Dispose();
            ChiselDecalStore.DecalsChanged();
        }

        /// <summary>Releases the caches of every tree, for when all trees go at once.</summary>
        internal static void ReleaseAllTrees()
        {
            if (_singleton != null)
                _singleton.DisposeAllTrees();
        }

        void DisposeAllTrees()
        {
            foreach (var data in chiselTreeData.Values)
            {
                if (data == null)
                    continue;
                data.lastJobHandle.Complete();
                data.Dispose();
            }
            chiselTreeData.Clear();
            ChiselDecalStore.DecalsChanged();
        }

        void Dispose()
		{
			// Confirmed to be called
			DisposeAllTrees();
			if (_singleton == this)
				_singleton = null;
		}

        internal void OnDisable()
        {
			Dispose();
        }

		private void OnDestroy()
		{
			Dispose();
		}
	}
}
