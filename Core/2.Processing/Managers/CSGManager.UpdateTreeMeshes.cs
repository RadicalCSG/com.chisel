using Unity.Jobs;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Profiling;
using Unity.Entities;
using System.Buffers;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

namespace Chisel.Core
{
    public struct ModelSettings
    {
        public bool SubtractiveWorkflow;
        public bool NormalSmoothing;
        public float NormalSmoothingAngle;
        /// <summary>The lightmap texels a unit of the model gets (LightmapUVSettings.texelsPerUnit); 0 for the default</summary>
        public float LightmapTexelsPerUnit;
        /// <summary>The lightmap texels between two charts (LightmapUVSettings.paddingTexels)</summary>
        public float LightmapPaddingTexels;
        /// <summary>The largest lightmap a renderer may ask for, in texels; 0 when the model doesn't bake lightmaps</summary>
        public int LightmapMaxSize;
    }
     
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ModelSettingsStore
    {
        static readonly Dictionary<ulong, ModelSettings> s_Settings = new();
        static readonly object s_Lock = new();

        public static void Set(ulong entityID, ModelSettings settings)
        {
            lock (s_Lock)
            {
                s_Settings[entityID] = settings;
            }
        }

        public static bool TryGet(ulong entityID, out ModelSettings settings)
        {
            lock (s_Lock)
            {
                return s_Settings.TryGetValue(entityID, out settings);
            }
        }

        public static void Remove(ulong entityID)
        {
            lock (s_Lock)
            {
                s_Settings.Remove(entityID);
            }
        }
    }

	static partial class CompactHierarchyManager
	{
		const bool runInParallelDefault = true;


        public static int LastUpdateModifiedBrushCount { get; private set; }

        // The debug visualization meshes an update makes (bit i: AssignMeshesJob.kGeneratedDebugRendererFlags[i]); one
        // added makes every tree's meshes again at the next update, without building any brush again
        public static int DebugVisualizations
        {
            get => s_DebugVisualizations;
            set
            {
                if ((value & ~s_DebugVisualizations) != 0)
                    s_RebuildMeshes = true;
                // what the CSG removed, and the surfaces the user hid, are only built while they are shown: every brush is
                // built again
                const int kBuiltWhileShown = (1 << AssignMeshesJob.kDiscardedVisualization) | (1 << AssignMeshesJob.kUserHiddenVisualization);
                if (((value ^ s_DebugVisualizations) & kBuiltWhileShown) != 0)
                    s_RebuildBrushes = s_RebuildMeshes = true;
                s_DebugVisualizations = value;
            }
        }
        static int  s_DebugVisualizations;
        static bool s_RebuildMeshes;
        static bool s_RebuildBrushes;

        // the update that runs now makes every tree's meshes again (DebugVisualizations)
        internal static bool RebuildsEveryMesh => TreeUpdate.s_RebuildAll;

        // the Discarded debug visualization is shown (ExactCSGJob.collectDiscarded)
        static bool CollectDiscarded => (s_DebugVisualizations & (1 << AssignMeshesJob.kDiscardedVisualization)) != 0;
        // the User Hidden debug visualization is shown (ExactCSGJob.collectHidden)
        static bool CollectHidden => (s_DebugVisualizations & (1 << AssignMeshesJob.kUserHiddenVisualization)) != 0;

        // ExactCSGJob builds every face, rather than writing a face from the last update when nothing that can reach it
        // changed (ExactFaceCache)
        internal static bool BuildEveryFace;
        // ExactCSGJob builds every face it replays too, and counts ExactCSGStat.ReplayMismatch where the two differ
        internal static bool VerifyReplayedFaces;

        // CreateRoutingTableJob reuses a brush's routing table when the tree and the brushes it touches are the same as when
        // the table was built
        internal static bool ReuseRoutingTables = true;
        // CreateRoutingTableJob builds every table it reuses too, and counts ExactCSGStat.RoutingTableMismatch where the two
        // differ
        internal static bool VerifyReusedRoutingTables;

        // BuildCompactTreeJob reuses the last update's compact tree while the hierarchy's structure and the number of
        // contents are the same
        internal static bool ReuseCompactTree = true;
        // BuildCompactTreeJob builds the tree it reuses too, and counts ExactCSGStat.CompactTreeMismatch where the two differ
        internal static bool VerifyReusedCompactTree;

        #region Update / Rebuild

        static readonly ProfilerMarker kUpdateTreeMeshesProfilerMarker = new("UpdateTreeMeshes");

		internal static bool UpdateAllTreeMeshes(FinishMeshUpdate finishMeshUpdates, out JobHandle allTrees)
        {
            return UpdateAllTreeMeshes(finishMeshUpdates, null, out allTrees);
        }

		internal static bool UpdateAllTreeMeshes(FinishMeshUpdate finishMeshUpdates, CanSkipTreeUpdate canSkipTreeUpdate, out JobHandle allTrees)
        {
            allTrees = default;

			if (instance.defaultHierarchyID == CompactHierarchyID.Invalid)
				instance.Initialize();

			CompactHierarchyManager.GetAllTrees(instance.allTrees);
            // Check if we have a tree that needs updates
            instance.updatedTrees.Clear();
            TreeUpdate.s_RebuildAll = s_RebuildMeshes;
            s_RebuildMeshes = false;
            if (s_RebuildBrushes)
            {
                s_RebuildBrushes = false;
                for (int t = 0; t < instance.allTrees.Length; t++)
                {
                    var tree = instance.allTrees[t];
                    if (!tree.Valid)
                        continue;
                    var treeCompactNodeID = CompactHierarchyManager.GetCompactNodeID(tree);
                    ref var hierarchy = ref CompactHierarchyManager.GetHierarchy(treeCompactNodeID);
                    hierarchy.SetBrushesDirty(treeCompactNodeID);
                }
            }
            CompactHierarchyManager.GetTreesNeedingUpdate(instance.allTrees, TreeUpdate.s_RebuildAll, instance.updatedTrees);
            if (instance.updatedTrees.Length == 0)
                return false;

            using (kUpdateTreeMeshesProfilerMarker.Auto())
            {
                TreeUpdate.s_ModifiedBrushCount   = 0;
                System.Array.Clear(TreeUpdate.s_LastExactCSGStats, 0, TreeUpdate.s_LastExactCSGStats.Length);
				allTrees = TreeUpdate.ScheduleTreeMeshJobs(finishMeshUpdates, instance.updatedTrees, canSkipTreeUpdate);
                TreeUpdate.s_RebuildAll = false;

                LastUpdateModifiedBrushCount = TreeUpdate.s_ModifiedBrushCount;
                ReportExactCSGFailures();
				return true;
            }
        }
        #endregion

        static string s_LastExactCSGFailureReport;

        static void ReportExactCSGFailures()
        {
            string report = null;
            var stats = TreeUpdate.s_LastExactCSGStats;
            for (int i = (int)ExactCSGStat.InvalidPlane; i < (int)ExactCSGStat.Count; i++)
            {
                if (stats[i] == 0)
                    continue;
                report = (report == null ? string.Empty : report + ", ") + (ExactCSGStat)i + " " + stats[i];
            }
            if (report == s_LastExactCSGFailureReport)
                return;
            s_LastExactCSGFailureReport = report;
            if (report != null)
                UnityEngine.Debug.LogFormat(UnityEngine.LogType.Warning, UnityEngine.LogOption.NoStacktrace, null,
                                            "Chisel's exact CSG left out what it could not build: {0}", report);
        }

        const Allocator defaultAllocator = Allocator.TempJob;
        // what a tree's update works in, kept for its next update (ChiselTreeLookup.Data.updateTemporaries)
        const Allocator persistentAllocator = Allocator.Persistent;

#if UNITY_6000_7_OR_NEWER
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
        internal struct TreeUpdate
        {
            // this round makes every tree's meshes again (DebugVisualizations)
            internal static bool s_RebuildAll;
            internal static int  s_ModifiedBrushCount;


            // What the exact CSG counted in the last UpdateAllTreeMeshes call (indexed by ExactCSGStat), summed over trees.
            internal static readonly int[] s_LastExactCSGStats = new int[(int)ExactCSGStat.Count];

            // ExactCSGCapture is on for this update: ExactCSGJob writes its exact output into Temporaries.exactCapture, and
            // PreMeshUpdateDispose stores it with every brush's exact planes.
            public bool          captureExact;

            public CSGTree       tree;
            public CompactNodeID treeCompactNodeID;
            public int           brushCount;
            public int           maxNodeOrder;
            public int           updateCount;
            public bool          brushListChanged;
            // only paint values changed: the meshes are copied again from the brushes' buffers (ChiselPaintStore)
            public bool          paintValuesChanged;
            // RunMeshUpdateJobs ran for this update (RunMeshCopyJobs follows)
            public bool          ranMeshUpdate;
            public bool          subtractiveWorkflow;
            public float         normalSmoothingAngle;
            public LightmapUVSettings lightmapUVSettings;
            // the lightmap area a render chunk may have before it is split (PrepareSubSections.LightmapSplit); 0: never
            public float         lightmapAreaBudget;

            public JobHandle     dependencies;
            // the frees PreMeshUpdateDispose scheduled: FreeTemporaries hands them to the tree's next update
            JobHandle            scheduledFrees;

            #region All Native Collection Temporaries
            internal struct TemporariesStruct
            { 
                public UnityEngine.Mesh.MeshDataArray       meshDataArray;
                public NativeList<UnityEngine.Mesh.MeshData> meshDatas;

                public NativeList<NodeOrderNodeID>          transformTreeBrushIndicesList;

                public NativeList<CompactNodeID>            brushes;
                public NativeList<CompactNodeID>            nodes;

                public NativeList<IndexOrder>               allTreeBrushIndexOrders;
                public NativeList<IndexOrder>               rebuildTreeBrushIndexOrders;
                // the brushes that only map their surfaces another way (FindModifiedBrushesJob) or that a changed
                // decal reaches (FindDecalAffectedBrushesJob)
                public NativeList<IndexOrder>               surfaceOnlyBrushIndexOrders;
                public NativeList<IndexOrder>               allUpdateBrushIndexOrders;
                public NativeArray<int>                     allBrushMeshIDs;
            
                public NativeArray<MeshQuery>               meshQueries;
                public int                                  meshQueriesLength;

                public NativeArray<UnsafeList<BrushIntersectWith>> brushBrushIntersections;
                // Counters written by ExactCSGJob (ExactCSGStat); always allocated, a job cannot be scheduled without it.
                public NativeArray<int>                     exactCSGStats;
                // The ExactBrush entries this update replaced (ExactInputJob), disposed once the update is done
                public NativeList<BlobAssetReference<ExactBrush>> exactBrushDisposeList;
                // The brushes whose planes the merge across brushes changed (ExactPlaneMergeJob), and their new planes, by
                // merged brush at mergedPlaneOffsets
                public NativeList<IndexOrder>               mergedBrushIndexOrders;
                public NativeList<ExactPlane>               mergedPlanes;
                public NativeList<int>                      mergedPlaneOffsets;
                // ExactCSGJob's exact output when captureExact is set (see ExactCSGCapture); minimal otherwise, since a job
                // cannot be scheduled without it. Only created when ExactCSGJob is scheduled.
                public NativeStream                         exactCapture;
                public NativeList<BrushIntersectWith>       brushIntersectionsWith;
                public NativeArray<int2>                    brushIntersectionsWithRange;
                public NativeList<IndexOrder>               brushesThatNeedIndirectUpdate;
                public NativeParallelHashSet<IndexOrder>    brushesThatNeedIndirectUpdateHashMap;

                public NativeArray<BlobAssetReference<BrushMeshBlob>> brushMeshLookup;

                public NativeReference<int>                 surfaceCountRef;
                public NativeReference<BlobAssetReference<CompactTree>> compactTreeRef;
                public NativeReference<bool>                needRemappingRef;

                public VertexBufferContents                 vertexBufferContents;

                public NativeList<int>                      nodeIDValueToNodeOrder;
                public NativeReference<int>                 nodeIDValueToNodeOrderOffsetRef;

                public NativeList<BrushData>                brushRenderData;
                // The copies of brush buffers the weld across the model changed (OutputModelWeld), written with brushRenderData
                public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>> patchedRenderBuffers;
                // The model's hotspot groups and the brushes left to cut, written with brushRenderData
                public HotspotCutState                      hotspotCut;
                // The brushes the cleanup works on, written with brushRenderData (OutputMeshCleanup)
                public NativeList<MeshCleanupWork>          meshCleanup;
                public NativeList<TransparentCutWork>       transparentCutWork;
                public NativeList<int>                      meshCleanupNeighbors;
                public NativeList<int>                      meshCleanupOutlineBrushes;
                public NativeList<OutputMeshCleanup.BrushOutlines> meshCleanupOutlines;
                // The surfaces the weld changed and the brushes to store again, written with brushRenderData
                public WeldState                            weld;
                // The model's hotspot groups before they are matched, written with brushRenderData
                public FindState                            hotspotFind;
                public NativeList<SubMeshDescriptions>      subMeshDescriptions;
                public NativeArray<UnsafeList<SubMeshSurface>> subMeshSurfaces;

                public NativeList<ChiselMeshUpdate>         meshUpdatesColliders;
                public NativeList<ChiselMeshUpdate>         meshUpdatesRenderables;
                public NativeList<ChiselMeshUpdate>         meshUpdatesReused;
                public NativeList<ChiselMeshUpdate>         meshUpdatesReusedColliders;
                public NativeList<ChiselMeshUpdate>         meshUpdatesReusedDebugVisualizations;
                public NativeArray<bool>                    reusedSections;
                public NativeArray<uint>                    sectionLightmapHashes;
                public NativeList<ChiselMeshUpdate>         meshUpdatesDebugVisualizations;
                // where each surface of the render meshes goes (PrepareRenderCopiesJob)
                public NativeList<RenderCopyRange>          renderCopyRanges;
                public NativeList<int2>                     renderCopyChunks;
                // the tree's contents volume (ContentsVolume), handed over with the meshes
                public NativeList<ContentsVolumeNode>       contentsVolumeNodes;
                public NativeList<float4>                   contentsVolumePlanes;

                public NativeList<BlobAssetReference<BasePolygonsBlob>>           basePolygonDisposeList;
                public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>> treeSpaceVerticesDisposeList;
                public NativeList<BlobAssetReference<BrushesTouchedByBrush>>      brushesTouchedByBrushDisposeList;
                public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>    brushRenderBufferDisposeList;

                // Where the tree's decals changed since the last update (ChiselDecalStore)
                public NativeArray<MinMaxAABB>              changedDecalBounds;

                // Hotspot layouts (ChiselHotspotStore), as they are this update
                public NativeArray<HotspotTileData>         hotspotTiles;
                public NativeArray<HotspotLayoutData>       hotspotLayouts;
                public NativeArray<float4>                  hotspotTileSides;
                public NativeArray<ulong>                   hotspotVariants;
                // the layouts (by id) edited since the tree's last update
                public NativeArray<bool>                    changedHotspotLayouts;
                // and the surfaces connected or disconnected by hand (ChiselHotspotLinkStore)
                public NativeArray<HotspotLink>             hotspotLinks;
                public ChiselPaintLookup                    paint;

                // Everything they hold, and the containers: none of them may be in use by a job
                internal static void Dispose(ref TemporariesStruct t)
                {
                    if (t.transformTreeBrushIndicesList.IsCreated)  t.transformTreeBrushIndicesList.Dispose();
                    if (t.nodes.IsCreated)                          t.nodes.Dispose();
                    if (t.brushes.IsCreated)                        t.brushes.Dispose();
                    if (t.meshDatas.IsCreated)                      t.meshDatas.Dispose();
                    if (t.brushesThatNeedIndirectUpdateHashMap.IsCreated) t.brushesThatNeedIndirectUpdateHashMap.Dispose();
                    if (t.brushesThatNeedIndirectUpdate.IsCreated)  t.brushesThatNeedIndirectUpdate.Dispose();
                    if (t.brushIntersectionsWith.IsCreated)         t.brushIntersectionsWith.Dispose();
                    if (t.nodeIDValueToNodeOrderOffsetRef.IsCreated) t.nodeIDValueToNodeOrderOffsetRef.Dispose();
                    if (t.surfaceCountRef.IsCreated)                t.surfaceCountRef.Dispose();
                    if (t.compactTreeRef.IsCreated)                 t.compactTreeRef.Dispose();
                    if (t.needRemappingRef.IsCreated)               t.needRemappingRef.Dispose();
                    if (t.rebuildTreeBrushIndexOrders.IsCreated)    t.rebuildTreeBrushIndexOrders.Dispose();
                    if (t.surfaceOnlyBrushIndexOrders.IsCreated)    t.surfaceOnlyBrushIndexOrders.Dispose();
                    if (t.allUpdateBrushIndexOrders.IsCreated)      t.allUpdateBrushIndexOrders.Dispose();
                    if (t.allBrushMeshIDs.IsCreated)                t.allBrushMeshIDs.Dispose();
                    if (t.brushRenderData.IsCreated)                t.brushRenderData.Dispose();
                    if (t.allTreeBrushIndexOrders.IsCreated)        t.allTreeBrushIndexOrders.Dispose();
                    if (t.brushIntersectionsWithRange.IsCreated)    t.brushIntersectionsWithRange.Dispose();
                    if (t.nodeIDValueToNodeOrder.IsCreated)         t.nodeIDValueToNodeOrder.Dispose();
                    if (t.brushMeshLookup.IsCreated)                t.brushMeshLookup.Dispose();
                    if (t.brushBrushIntersections.IsCreated)        t.brushBrushIntersections.Dispose();
                    if (t.exactCSGStats.IsCreated)                  t.exactCSGStats.Dispose();
                    if (t.mergedBrushIndexOrders.IsCreated)         t.mergedBrushIndexOrders.Dispose();
                    if (t.mergedPlanes.IsCreated)                   t.mergedPlanes.Dispose();
                    if (t.mergedPlaneOffsets.IsCreated)             t.mergedPlaneOffsets.Dispose();
                    if (t.changedDecalBounds.IsCreated)             t.changedDecalBounds.Dispose();
                    if (t.changedHotspotLayouts.IsCreated)          t.changedHotspotLayouts.Dispose();
                    if (t.hotspotTiles.IsCreated)                   t.hotspotTiles.Dispose();
                    if (t.hotspotLayouts.IsCreated)                 t.hotspotLayouts.Dispose();
                    if (t.hotspotTileSides.IsCreated)               t.hotspotTileSides.Dispose();
                    if (t.hotspotVariants.IsCreated)                t.hotspotVariants.Dispose();
                    if (t.hotspotLinks.IsCreated)                   t.hotspotLinks.Dispose();
                    if (t.subMeshDescriptions.IsCreated)            t.subMeshDescriptions.Dispose();
                    if (t.meshUpdatesColliders.IsCreated)           t.meshUpdatesColliders.Dispose();
                    if (t.meshUpdatesRenderables.IsCreated)         t.meshUpdatesRenderables.Dispose();
                    if (t.meshUpdatesReused.IsCreated)              t.meshUpdatesReused.Dispose();
                    if (t.meshUpdatesReusedColliders.IsCreated)     t.meshUpdatesReusedColliders.Dispose();
                    if (t.meshUpdatesReusedDebugVisualizations.IsCreated) t.meshUpdatesReusedDebugVisualizations.Dispose();
                    if (t.meshUpdatesDebugVisualizations.IsCreated) t.meshUpdatesDebugVisualizations.Dispose();
                    if (t.renderCopyRanges.IsCreated)               t.renderCopyRanges.Dispose();
                    if (t.renderCopyChunks.IsCreated)               t.renderCopyChunks.Dispose();
                    t.vertexBufferContents.Dispose(default).Complete();
                    if (t.meshQueries.IsCreated)                    t.meshQueries.Dispose();
                    if (t.subMeshSurfaces.IsCreated)                t.subMeshSurfaces.Dispose();
                    if (t.patchedRenderBuffers.IsCreated)           t.patchedRenderBuffers.Dispose();
                    t.hotspotCut.Dispose();
                    if (t.meshCleanup.IsCreated)                    t.meshCleanup.Dispose();
                    if (t.transparentCutWork.IsCreated)                       t.transparentCutWork.Dispose();
                    if (t.meshCleanupNeighbors.IsCreated)          t.meshCleanupNeighbors.Dispose();
                    if (t.meshCleanupOutlineBrushes.IsCreated)      t.meshCleanupOutlineBrushes.Dispose();
                    if (t.contentsVolumeNodes.IsCreated)            t.contentsVolumeNodes.Dispose();
                    if (t.contentsVolumePlanes.IsCreated)           t.contentsVolumePlanes.Dispose();
                    if (t.meshCleanupOutlines.IsCreated)
                    {
                        for (int i = 0; i < t.meshCleanupOutlines.Length; i++)
                            t.meshCleanupOutlines[i].Dispose();
                        t.meshCleanupOutlines.Dispose();
                    }
                    t.weld.Dispose();
                    t.hotspotFind.Dispose();
                    if (t.basePolygonDisposeList.IsCreated)         t.basePolygonDisposeList.Dispose();
                    if (t.treeSpaceVerticesDisposeList.IsCreated)   t.treeSpaceVerticesDisposeList.Dispose();
                    if (t.brushesTouchedByBrushDisposeList.IsCreated) t.brushesTouchedByBrushDisposeList.Dispose();
                    if (t.brushRenderBufferDisposeList.IsCreated)   t.brushRenderBufferDisposeList.Dispose();
                    if (t.exactBrushDisposeList.IsCreated)          t.exactBrushDisposeList.Dispose();
                    if (t.reusedSections.IsCreated)                 t.reusedSections.Dispose();
                    if (t.sectionLightmapHashes.IsCreated)          t.sectionLightmapHashes.Dispose();
                    if (t.exactCapture.IsCreated)                   t.exactCapture.Dispose();
                    t = default;
                }
            }
            internal TemporariesStruct Temporaries;

            // What the CSG's containers hold that this update let go of: the blobs the caches replaced, each brush's
            // intersections and the compact tree. The containers themselves are kept (FreeTemporaries).
            [Unity.Burst.BurstCompile]
            struct FreeCSGLeftoversJob : IJob
            {
                public NativeList<BlobAssetReference<ExactBrush>>                 exactBrushes;
                public NativeList<BlobAssetReference<BasePolygonsBlob>>           basePolygons;
                public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>    renderBuffers;
                public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>> treeSpaceVertices;
                public NativeList<BlobAssetReference<BrushesTouchedByBrush>>      brushesTouchedByBrush;
                public NativeArray<UnsafeList<BrushIntersectWith>>                brushBrushIntersections;

                public void Execute()
                {
                    new DisposeListChildrenBlobAssetReferenceJob<ExactBrush>                 { list = exactBrushes }.Execute();
                    new DisposeListChildrenBlobAssetReferenceJob<BasePolygonsBlob>           { list = basePolygons }.Execute();
                    new DisposeListChildrenBlobAssetReferenceJob<ChiselBrushRenderBuffer>    { list = renderBuffers }.Execute();
                    new DisposeListChildrenBlobAssetReferenceJob<BrushTreeSpaceVerticesBlob> { list = treeSpaceVertices }.Execute();
                    new DisposeListChildrenBlobAssetReferenceJob<BrushesTouchedByBrush>      { list = brushesTouchedByBrush }.Execute();
                    new DisposeArrayChildrenJob<UnsafeList<BrushIntersectWith>>              { array = brushBrushIntersections }.Execute();
                }
            }

            // What the mesh containers hold that this update let go of, for the tree's next update to find them empty
            [Unity.Burst.BurstCompile]
            struct FreeMeshLeftoversJob : IJob
            {
                public NativeArray<UnsafeList<SubMeshSurface>>                    subMeshSurfaces;
                // the meshes read the weld's copies through subMeshSurfaces (and brushRenderData before it)
                public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>    patchedRenderBuffers;
                // what the outlines held, the finishing job let go of
                public NativeList<OutputMeshCleanup.BrushOutlines>                meshCleanupOutlines;
                public FindState                                                  hotspotFind;
                public VertexBufferContents                                       vertexBufferContents;

                public void Execute()
                {
                    new DisposeArrayChildrenJob<UnsafeList<SubMeshSurface>>               { array = subMeshSurfaces }.Execute();
                    new DisposeListChildrenBlobAssetReferenceJob<ChiselBrushRenderBuffer> { list = patchedRenderBuffers }.Execute();
                    meshCleanupOutlines.Clear();
                    hotspotFind.Clear();
                    vertexBufferContents.FreeLookupsAndClear();
                }
            }
            #endregion

            #region Sub tasks JobHandles
            internal enum JobHandleType
            {
                transformTreeBrushIndicesListJobHandle,
                brushesJobHandle,
                nodesJobHandle,
                allBrushMeshIDsJobHandle,
                allTreeBrushIndexOrdersJobHandle,
                allUpdateBrushIndexOrdersJobHandle,
                brushIDValuesJobHandle,
                basePolygonCacheJobHandle,
                brushBrushIntersectionsJobHandle,
                brushBoundsSweepJobHandle,
                brushesTouchedByBrushCacheJobHandle,
                brushRenderBufferCacheJobHandle,
                brushRenderDataJobHandle,
                brushMeshBlobsLookupJobHandle,
                hierarchyIDJobHandle,
                hierarchyListJobHandle,
                brushMeshLookupJobHandle,
                brushIntersectionsWithJobHandle,
                brushIntersectionsWithRangeJobHandle,
                brushesThatNeedIndirectUpdateHashMapJobHandle,
                brushesThatNeedIndirectUpdateJobHandle,
                brushTreeSpaceBoundCacheJobHandle,
                dataStream2JobHandle,
                meshQueriesJobHandle,
                nodeIDValueToNodeOrderArrayJobHandle,
                routingTableCacheJobHandle,
                rebuildTreeBrushIndexOrdersJobHandle,
                surfaceOnlyBrushIndexOrdersJobHandle,
                sectionsJobHandle,
                surfaceCountRefJobHandle,
                compactTreeRefJobHandle,
                compactHierarchyJobHandle,
                needRemappingRefJobHandle,
                nodeIDValueToNodeOrderOffsetRefJobHandle,
                subMeshSurfacesJobHandle,
                subMeshDescriptionsJobHandle,
                treeSpaceVerticesCacheJobHandle,
                transformationCacheJobHandle,
                contentsVolumeJobHandle,
                vertexBufferContents_renderDescriptorsJobHandle,
                vertexBufferContents_colliderDescriptorsJobHandle,
                vertexBufferContents_subMeshSectionsJobHandle,
                vertexBufferContents_meshesJobHandle,
                meshUpdatesJobHandle,
                colliderMeshUpdatesJobHandle,
                debugHelperMeshesJobHandle,
                renderMeshesJobHandle,
                vertexBufferContents_triangleBrushIndicesJobHandle,
                vertexBufferContents_meshDescriptionsJobHandle,
                meshDatasJobHandle,
                storeToCacheJobHandle,
                preMeshUpdateCombinedJobHandle,
                brushOutlineManagerJobHandle,
                decalVolumesJobHandle,
                exactBrushCacheJobHandle,
                exactFaceCacheJobHandle,
                Count
            }

            internal struct JobHandlesStruct
            {
                DualJobHandle[] m_Handles;
                // node id -> scheduled job handle, for the sparse dependency graph (see DualJobHandle / JobExtensions).
                System.Collections.Generic.List<JobHandle> m_NodeHandles;

                // Allocated once per TreeUpdate (pooled) and cleared on reuse.
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public void Reset()
                {
                    if (m_Handles == null || m_Handles.Length != (int)JobHandleType.Count)
                        m_Handles = new DualJobHandle[(int)JobHandleType.Count];
                    else
                        System.Array.Clear(m_Handles, 0, m_Handles.Length);
                    if (m_NodeHandles == null)
                        m_NodeHandles = new System.Collections.Generic.List<JobHandle>(256);
                    else
                        m_NodeHandles.Clear();
                }

                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public void SeedResourceWriter(JobHandleType type, JobHandle handle)
                {
                    m_NodeHandles.Add(handle);
                    m_Handles[(int)type].MergeExternalWriter(m_NodeHandles.Count - 1, handle);
                }

                public readonly ref DualJobHandle this[JobHandleType type]
                {
                    [MethodImpl(MethodImplOptions.AggressiveInlining)]
					get => ref m_Handles[(int)type];
                }

                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9, JobHandleType t10) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); r.Add((int)t10); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly ReadJobHandles Read(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9, JobHandleType t10, JobHandleType t11) { var r = ReadJobHandles.Create(m_Handles, m_NodeHandles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); r.Add((int)t10); r.Add((int)t11); return r; }

                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9, JobHandleType t10) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); r.Add((int)t10); return r; }
                [MethodImpl(MethodImplOptions.AggressiveInlining)]
                public readonly WriteJobHandles Write(JobHandleType t0, JobHandleType t1, JobHandleType t2, JobHandleType t3, JobHandleType t4, JobHandleType t5, JobHandleType t6, JobHandleType t7, JobHandleType t8, JobHandleType t9, JobHandleType t10, JobHandleType t11) { var r = WriteJobHandles.Create(m_Handles); r.Add((int)t0); r.Add((int)t1); r.Add((int)t2); r.Add((int)t3); r.Add((int)t4); r.Add((int)t5); r.Add((int)t6); r.Add((int)t7); r.Add((int)t8); r.Add((int)t9); r.Add((int)t10); r.Add((int)t11); return r; }
            }
            
            internal JobHandlesStruct JobHandles;
            #endregion
            
            #region MeshQueryComparer - Sort mesh mesh queries to help ensure consistency
            struct MeshQueryComparer : System.Collections.Generic.IComparer<MeshQuery>
            {
                public int Compare(MeshQuery x, MeshQuery y)
                {
                    if (x.LayerParameterIndex != y.LayerParameterIndex) return ((int)x.LayerParameterIndex) - ((int)y.LayerParameterIndex);
                    if (x.LayerQuery != y.LayerQuery) return ((int)x.LayerQuery) - ((int)y.LayerQuery);
                    return 0;
                }
            }

			readonly static MeshQueryComparer kMeshQueryComparer = new();
			#endregion

			#region Initialize Temporaries
			public void Initialize()
            {
                var chiselLookupValues = ChiselTreeLookup.Value[this.tree];

                // Make sure that if we, somehow, run this while parts of the previous update is still running, we wait for the previous run to complete
                chiselLookupValues.lastJobHandle.Complete();
                chiselLookupValues.lastJobHandle = default;

                // Reset everything; the containers are the ones the tree's last update worked in (FreeTemporaries)
                JobHandles.Reset();
                Temporaries = chiselLookupValues.updateTemporaries;
                chiselLookupValues.updateTemporaries = default;
                subtractiveWorkflow = false;
                normalSmoothingAngle = -1f; // -1 means no smoothing
                lightmapUVSettings = LightmapUVSettings.Default;
                lightmapAreaBudget = 0;

                if (ModelSettingsStore.TryGet(UnityEngine.EntityId.ToULong(tree.EntityId), out var modelSettings))
                {
                    subtractiveWorkflow = modelSettings.SubtractiveWorkflow;
                    normalSmoothingAngle = modelSettings.NormalSmoothing ? math.clamp(modelSettings.NormalSmoothingAngle, 0.0f, 180.0f) : 0.0f;
                    lightmapUVSettings = new LightmapUVSettings { texelsPerUnit = modelSettings.LightmapTexelsPerUnit, paddingTexels = modelSettings.LightmapPaddingTexels }.Usable;
                    if (modelSettings.LightmapMaxSize > 0)
                    {
                        var side = modelSettings.LightmapMaxSize / lightmapUVSettings.texelsPerUnit;
                        lightmapAreaBudget = side * side;
                    }
                }

                ref var compactHierarchy = ref CompactHierarchyManager.GetHierarchy(this.treeCompactNodeID);

                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.transformTreeBrushIndicesList, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.nodes, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.brushes, persistentAllocator);

                unsafe
                {
                    fixed (CompactHierarchy* hierarchy = &compactHierarchy)
                    fixed (NativeList<CompactNodeID>* nodes = &Temporaries.nodes, brushes = &Temporaries.brushes)
                        CompactHierarchyTreeNodes.Get(hierarchy, nodes, brushes);
                }
                var newBrushCount = Temporaries.brushes.Length;
                this.brushCount   = newBrushCount;

                #region Allocations/Resize
                chiselLookupValues.EnsureCapacity(newBrushCount);

                this.maxNodeOrder = this.brushCount;

                Temporaries.meshDataArray   = default;
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshDatas, persistentAllocator);

                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushesThatNeedIndirectUpdateHashMap, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushesThatNeedIndirectUpdate, brushCount, persistentAllocator);

                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushIntersectionsWith, brushCount, persistentAllocator);

                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.nodeIDValueToNodeOrderOffsetRef, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.surfaceCountRef, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.compactTreeRef, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.needRemappingRef, persistentAllocator);

                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.rebuildTreeBrushIndexOrders, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.surfaceOnlyBrushIndexOrders, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.allUpdateBrushIndexOrders, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.allBrushMeshIDs, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushRenderData, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.allTreeBrushIndexOrders, brushCount, persistentAllocator);
                Temporaries.allTreeBrushIndexOrders.Resize(brushCount, NativeArrayOptions.ClearMemory);

                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.brushIntersectionsWithRange, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.nodeIDValueToNodeOrder, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.brushMeshLookup, brushCount, persistentAllocator);

                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.brushBrushIntersections, brushCount, persistentAllocator);
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.exactCSGStats, (int)ExactCSGStat.Count, persistentAllocator);
                this.captureExact                           = ExactCSGCapture.Enabled;
                // written by one job (ExactPlaneMergeJob), as large as the merge needs
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.mergedBrushIndexOrders, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.mergedPlanes, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.mergedPlaneOffsets, persistentAllocator);

                // Where the decals changed since the last update. The next update starts from here. The decals themselves are
                // read where the tree keeps them: every job that does is done before the update is, so they can't change meanwhile
                NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.changedDecalBounds, chiselLookupValues.changedDecalBounds.AsArray(), persistentAllocator);
                chiselLookupValues.changedDecalBounds.Clear();

                // The hotspot layouts; the brushes drawn on one edited since the last update are mapped again
                // (FindHotspotAffectedBrushesJob)
                {
                    using var hotspotTiles     = new NativeList<HotspotTileData>(Allocator.Temp);
                    using var hotspotLayouts   = new NativeList<HotspotLayoutData>(Allocator.Temp);
                    using var hotspotTileSides = new NativeList<float4>(Allocator.Temp);
                    using var hotspotVariants  = new NativeList<ulong>(Allocator.Temp);
                    using var layoutHashes     = new NativeList<uint>(Allocator.Temp);
                    ChiselHotspotStore.Gather(hotspotTiles, hotspotLayouts, hotspotTileSides, hotspotVariants);
                    ChiselHotspotStore.LayoutHashes(layoutHashes);
                    var previous = chiselLookupValues.hotspotLayoutHashes;
                    NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.changedHotspotLayouts, layoutHashes.Length + 1, persistentAllocator);
                    for (int i = 0; i < layoutHashes.Length; i++)
                        Temporaries.changedHotspotLayouts[i + 1] = i >= previous.Length || previous[i] != layoutHashes[i];
                    previous.Clear();
                    previous.AddRange(layoutHashes.AsArray());
                    NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.hotspotTiles, hotspotTiles.AsArray(), persistentAllocator);
                    NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.hotspotLayouts, hotspotLayouts.AsArray(), persistentAllocator);
                    NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.hotspotTileSides, hotspotTileSides.AsArray(), persistentAllocator);
                    NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.hotspotVariants, hotspotVariants.AsArray(), persistentAllocator);
                    NativeCollectionHelpers.EnsureCopyOf(ref Temporaries.hotspotLinks, chiselLookupValues.hotspotLinks.AsArray(), persistentAllocator);
                    ChiselPaintStore.UpdateMaterials(chiselLookupValues);
                    Temporaries.paint          = ChiselPaintLookup.Of(chiselLookupValues);
                }

                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.subMeshDescriptions, persistentAllocator);

                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesColliders, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesRenderables, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesReused, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesReusedColliders, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesReusedDebugVisualizations, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshUpdatesDebugVisualizations, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.renderCopyRanges, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.renderCopyChunks, persistentAllocator);

                Temporaries.vertexBufferContents.EnsureInitialized();

                #region MeshQueries
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.meshQueries, MeshQuery.DefaultQueries.Length, persistentAllocator);
                Temporaries.meshQueries.CopyFrom(MeshQuery.DefaultQueries);
                Temporaries.meshQueriesLength   = Temporaries.meshQueries.Length;
                Temporaries.meshQueries.Sort(kMeshQueryComparer);
                #endregion

                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.subMeshSurfaces, Temporaries.meshQueriesLength, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.patchedRenderBuffers, persistentAllocator);
                if (Temporaries.hotspotCut.groups.IsCreated)
                    Temporaries.hotspotCut.Clear();
                else
                    Temporaries.hotspotCut = HotspotCutState.Create(persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshCleanup, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.transparentCutWork, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshCleanupNeighbors, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshCleanupOutlineBrushes, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.meshCleanupOutlines, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.contentsVolumeNodes, persistentAllocator);
                NativeCollectionHelpers.EnsureCreatedAndClear(ref Temporaries.contentsVolumePlanes, persistentAllocator);
                // the weld and the hotspot groups were cleared as the last update finished (FreeTemporaries)
                if (!Temporaries.weld.work.IsCreated)
                    Temporaries.weld = WeldState.Create(persistentAllocator);
                if (!Temporaries.hotspotFind.matches.IsCreated)
                    Temporaries.hotspotFind = FindState.Create(persistentAllocator);

                if (chiselLookupValues.basePolygonCache.Length < newBrushCount)
                    chiselLookupValues.basePolygonCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.routingTableCache.Length < newBrushCount)
                    chiselLookupValues.routingTableCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.transformationCache.Length < newBrushCount)
                    chiselLookupValues.transformationCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.brushRenderBufferCache.Length < newBrushCount)
                    chiselLookupValues.brushRenderBufferCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.treeSpaceVerticesCache.Length < newBrushCount)
                    chiselLookupValues.treeSpaceVerticesCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.brushTreeSpaceBoundCache.Length < newBrushCount)
                    chiselLookupValues.brushTreeSpaceBoundCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.brushesTouchedByBrushCache.Length < newBrushCount)
                    chiselLookupValues.brushesTouchedByBrushCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.exactBrushCache.Length < newBrushCount)
                    chiselLookupValues.exactBrushCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.exactBoundsCache.Length < chiselLookupValues.exactBrushCache.Length)
                    chiselLookupValues.exactBoundsCache.Resize(chiselLookupValues.exactBrushCache.Length, NativeArrayOptions.ClearMemory);
                if (chiselLookupValues.exactFaceCache.Length < newBrushCount)
                    chiselLookupValues.exactFaceCache.Resize(newBrushCount, NativeArrayOptions.ClearMemory);

                // the blobs the caches let go of, written in parallel: room for one of each brush
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.basePolygonDisposeList, chiselLookupValues.basePolygonCache.Length, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.treeSpaceVerticesDisposeList, chiselLookupValues.treeSpaceVerticesCache.Length, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushesTouchedByBrushDisposeList, chiselLookupValues.brushesTouchedByBrushCache.Length, persistentAllocator);
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.brushRenderBufferDisposeList, chiselLookupValues.brushRenderBufferCache.Length, persistentAllocator);
                // a brush can be replaced twice: built again (ExactInputJob), then with merged planes (ExactMergedRebuildJob)
                NativeCollectionHelpers.EnsureCapacityAndClear(ref Temporaries.exactBrushDisposeList, math.max(1, 2 * math.max(brushCount, chiselLookupValues.exactBrushCache.Length)), persistentAllocator);

                #endregion
            }

            // Initialize threw partway: nothing has been scheduled yet, so whatever it took is freed right away
            void DisposeAfterFailedInitialize()
            {
                TemporariesStruct.Dispose(ref Temporaries);
            }

            // Initializes every tree; when one fails, the trees before it give back their temporaries as usual
            static void InitializeAll(TreeUpdate[] treeUpdates, int treeUpdateLength, ref JobHandle finalJobHandle)
            {
                for (int t = 0; t < treeUpdateLength; t++)
                {
                    try
                    {
                        treeUpdates[t].Initialize();
                    }
                    catch
                    {
                        treeUpdates[t].DisposeAfterFailedInitialize();
                        for (int i = 0; i < t; i++)
                        {
                            ref var treeUpdate = ref treeUpdates[i];
                            treeUpdate.PreMeshUpdateDispose();
                            treeUpdate.FreeTemporaries(ref finalJobHandle);
                            treeUpdate.Temporaries = default;
                        }
                        GeneratorJobPoolManager.Clear();
                        throw;
                    }
                }
            }
            #endregion


            readonly static ProfilerMarker kScheduleGeneratorJobPoolProfilerMarker = new("CSG_ScheduleGeneratorJobPool");
			readonly static ProfilerMarker kTreeUpdateAllocateProfilerMarker = new("CSG_TreeUpdate_Allocate");
			readonly static ProfilerMarker kTreeUpdateInitializeProfilerMarker = new("CSG_TreeUpdate_Initialize");
			readonly static ProfilerMarker kRunMeshInitJobsProfilerMarker = new("CSG_RunMeshInitJobs");
			readonly static ProfilerMarker kRunMeshUpdateJobsProfilerMarker = new("CSG_RunMeshUpdateJobs");
			readonly static ProfilerMarker kClearFlagsProfilerMarker = new("CSG_ClearFlags");
			readonly static ProfilerMarker kFinishMeshUpdatesProfilerMarker = new("CSG_FinishMeshUpdates");
			readonly static ProfilerMarker kPreMeshUpdateDisposeProfilerMarker = new("CSG_PreMeshUpdateDispose");
			readonly static ProfilerMarker kFreeTemporariesProfilerMarker = new("CSG_FreeTemporaries");
			readonly static ProfilerMarker kJobBuildLookupTablesJobProfilerMarker = new("Job_BuildLookupTablesJob");
			readonly static ProfilerMarker kJobCacheRemappingJobProfilerMarker = new("Job_CacheRemappingJob");
			readonly static ProfilerMarker kJobUpdateBrushIDValuesJobProfilerMarker = new("Job_UpdateBrushIDValuesJob");
			readonly static ProfilerMarker kJobFindModifiedBrushesJobProfilerMarker = new("Job_FindModifiedBrushesJob");
			readonly static ProfilerMarker kJobInvalidateBrushesJobProfilerMarker = new("Job_InvalidateBrushesJob");
			readonly static ProfilerMarker kJobFindDecalAffectedBrushesJobProfilerMarker = new("Job_FindDecalAffectedBrushesJob");
			readonly static ProfilerMarker kJobFindHotspotAffectedBrushesJobProfilerMarker = new("Job_FindHotspotAffectedBrushesJob");
			readonly static ProfilerMarker kJobUpdateBrushMeshIDsJobProfilerMarker = new("Job_UpdateBrushMeshIDsJob");
			readonly static ProfilerMarker kJob_UpdateTransformationsJobProfilerMarker = new("Job_UpdateTransformationsJob");
			readonly static ProfilerMarker kJob_BuildCompactTreeJobProfilerMarker = new("Job_BuildCompactTreeJob");
			readonly static ProfilerMarker kJob_FillBrushMeshBlobLookupJobProfilerMarker = new("Job_FillBrushMeshBlobLookupJob");
			readonly static ProfilerMarker kJob_InvalidateBrushCacheJobProfilerMarker = new("Job_InvalidateBrushCacheJob");
			readonly static ProfilerMarker kJob_FixupBrushCacheIndicesJobProfilerMarker = new("Job_FixupBrushCacheIndicesJob");
			readonly static ProfilerMarker kJob_CreateTreeSpaceVerticesAndBoundsJobProfilerMarker = new("Job_CreateTreeSpaceVerticesAndBoundsJob");
			readonly static ProfilerMarker kJob_BuildBrushBoundsSweepProfilerMarker = new("Job_BuildBrushBoundsSweep");
			readonly static ProfilerMarker kJob_FindAllBrushIntersectionPairsProfilerMarker = new("Job_FindAllBrushIntersectionPairs");
			readonly static ProfilerMarker kJob_FindUniqueIndirectBrushIntersectionsProfilerMarker = new("Job_FindUniqueIndirectBrushIntersections");
			readonly static ProfilerMarker kJob_InvalidateBrushCache_IndirectProfilerMarker = new("Job_InvalidateBrushCache_Indirect");
			readonly static ProfilerMarker kJob_CreateTreeSpaceVerticesAndBounds_IndirectProfilerMarker = new("Job_CreateTreeSpaceVerticesAndBounds_Indirect");
			readonly static ProfilerMarker kJob_FindAllBrushIntersectionPairs_IndirectProfilerMarker = new("Job_FindAllBrushIntersectionPairs_Indirect");
			readonly static ProfilerMarker kJob_AddIndirectUpdatedBrushesToListAndSortProfilerMarker = new("Job_AddIndirectUpdatedBrushesToListAndSort");
			readonly static ProfilerMarker kJob_GatherAndStoreBrushIntersectionsProfilerMarker = new("Job_GatherAndStoreBrushIntersections");
			readonly static ProfilerMarker kJob_GenerateBasePolygonLoopsProfilerMarker = new("Job_GenerateBasePolygonLoops");
			readonly static ProfilerMarker kJob_UpdateBrushCategorizationTablesProfilerMarker = new("Job_UpdateBrushCategorizationTables");
			readonly static ProfilerMarker kJob_PerformCSGProfilerMarker = new("Job_PerformCSG");
			readonly static ProfilerMarker kJob_GenerateSurfaceTrianglesProfilerMarker = new("Job_GenerateSurfaceTriangles");
			readonly static ProfilerMarker kJob_FindBrushRenderBuffersProfilerMarker = new("Job_FindBrushRenderBuffers");
			readonly static ProfilerMarker kJob_PrepareSubSectionsProfilerMarker = new("Job_PrepareSubSections");
			readonly static ProfilerMarker kJob_SortSurfacesProfilerMarker = new("Job_SortSurfaces");
			readonly static ProfilerMarker kJob_GenerateMeshDescriptionProfilerMarker = new("Job_GenerateMeshDescription");
			readonly static ProfilerMarker kMesh_AllocateWritableMeshDataProfilerMarker = new("Mesh.AllocateWritableMeshData");
			readonly static ProfilerMarker kJob_CopyToMeshesProfilerMarker = new("Job_CopyToMeshes");
			readonly static ProfilerMarker kJob_StoreToCacheProfilerMarker = new("Job_StoreToCache");


			public static JobHandle ScheduleTreeMeshJobs(FinishMeshUpdate finishMeshUpdates, NativeList<CSGTree> trees, CanSkipTreeUpdate canSkipTreeUpdate = null)
            {
                var finalJobHandle = default(JobHandle);

                //
                // Schedule all the jobs that create new meshes based on our CSG trees
                //
                #region Schedule Generator Jobs
                var generatorPoolJobHandle = default(JobHandle);
                using (kScheduleGeneratorJobPoolProfilerMarker.Auto())
                { 
                    var runInParallel = runInParallelDefault;
                    generatorPoolJobHandle = GeneratorJobPoolManager.ScheduleJobs(runInParallel);
                }
                #endregion

                generatorPoolJobHandle.Complete();

				var treeUpdateLength = 0;
				var treeUpdates = ArrayPool<TreeUpdate>.Shared.Rent(trees.Length);
				try
                { 

				    //
				    // Make a list of valid modified trees
				    //
				    #region Find all modified, valid trees
                    using (kTreeUpdateAllocateProfilerMarker.Auto())
                    {
                        if (treeUpdates == null || treeUpdates.Length < trees.Length)
                            treeUpdates = new TreeUpdate[trees.Length];
                        for (int t = 0; t < trees.Length; t++)
                        {
                            var tree = trees[t];
                            var treeCompactNodeID = CompactHierarchyManager.GetCompactNodeID(tree);
                            ref var compactHierarchy = ref CompactHierarchyManager.GetHierarchy(treeCompactNodeID);

                            // Skip invalid trees since they wouldn't work anyway
                            if (!compactHierarchy.IsValidCompactNodeID(treeCompactNodeID))
                                continue;

                            if (!compactHierarchy.IsNodeDirty(treeCompactNodeID) && !s_RebuildAll)
                                continue;

                            // Asked after the generators ran, so every brush has its mesh. A tree whose output is still
                            // what its input builds isn't built (see Flush(FinishMeshUpdate, CanSkipTreeUpdate)).
                            if (canSkipTreeUpdate != null && canSkipTreeUpdate(tree))
                            {
                                SkipTreeUpdate(tree, treeCompactNodeID);
                                continue;
                            }
                            s_SkippedTrees.Remove(tree.NodeID);

                            ref var treeUpdate = ref treeUpdates[treeUpdateLength];
                            treeUpdate.tree = tree;
                            treeUpdate.treeCompactNodeID = treeCompactNodeID;
                            treeUpdate.ranMeshUpdate = false;
                            treeUpdate.brushListChanged = false;
                            var lookup = ChiselTreeLookup.Value[tree];
                            treeUpdate.paintValuesChanged = lookup.paintValuesChanged;
                            lookup.paintValuesChanged = false;
                            treeUpdateLength++;
                        }

                        if (treeUpdateLength == 0)
                        {
                            return finalJobHandle;
                        }
                    }
                    #endregion

                    //
                    // Initialize our data structures
                    //
                    #region Initialize temporaries
                    using (kTreeUpdateInitializeProfilerMarker.Auto())
                    {
                        InitializeAll(treeUpdates, treeUpdateLength, ref finalJobHandle);
                    }
                    #endregion

					try
                    {
                        try
                        {
                            //
                            // Preprocess the data we need to perform CSG, figure what needs to be updated in the tree (might be nothing)
                            //
                            #region Schedule cache update jobs
                            using (kRunMeshInitJobsProfilerMarker.Auto())
                            {
                                for (int t = 0; t < treeUpdateLength; t++)
                                {
                                    treeUpdates[t].RunMeshInitJobs(generatorPoolJobHandle);
                                }
                            }
                            #endregion

                            //
                            // Schedule chain of jobs that will generate our surface meshes 
                            // At this point we need previously scheduled jobs to be completed so we know what actually needs to be updated, if anything
                            //
                            #region Schedule CSG jobs
                            using (kRunMeshUpdateJobsProfilerMarker.Auto())
                            {
                                // Reverse order since we sorted the trees from big to small & small trees are more likely to have already completed

                                JobHandle sharedCompactHierarchy = default;
                                for (int t = 0; t < treeUpdateLength; t++)
                                {
                                    ref var initialized = ref treeUpdates[t];
                                    sharedCompactHierarchy = JobHandle.CombineDependencies(
                                        sharedCompactHierarchy,
                                        initialized.JobHandles[JobHandleType.compactHierarchyJobHandle].readWriteBarrier);
                                }
                                for (int t = treeUpdateLength - 1; t >= 0; t--)
                                {
                                    ref var treeUpdate = ref treeUpdates[t];
                                    treeUpdate.JobHandles[JobHandleType.transformTreeBrushIndicesListJobHandle].readWriteBarrier.Complete();
                                    treeUpdate.JobHandles[JobHandleType.rebuildTreeBrushIndexOrdersJobHandle].writeBarrier.Complete();
                                    treeUpdate.JobHandles[JobHandleType.surfaceOnlyBrushIndexOrdersJobHandle].writeBarrier.Complete();
                                    treeUpdate.JobHandles[JobHandleType.needRemappingRefJobHandle].writeBarrier.Complete();
                                    treeUpdate.updateCount = treeUpdate.Temporaries.rebuildTreeBrushIndexOrders.Length +
                                                             treeUpdate.Temporaries.surfaceOnlyBrushIndexOrders.Length;
                                    // An empty tree has nothing to rebuild, and gets its meshes cleared below
                                    treeUpdate.brushListChanged = treeUpdate.brushCount > 0 && treeUpdate.Temporaries.needRemappingRef.Value;

                                    if (treeUpdate.updateCount <= 0 &&
                                        !treeUpdate.brushListChanged &&
                                        !(treeUpdate.paintValuesChanged && treeUpdate.brushCount > 0) &&
                                        !(s_RebuildAll && treeUpdate.brushCount > 0))
                                        continue;

                                    treeUpdate.JobHandles.SeedResourceWriter(JobHandleType.compactHierarchyJobHandle, sharedCompactHierarchy);

                                    treeUpdate.RunMeshUpdateJobs();
                                    treeUpdate.ranMeshUpdate = true;

                                    // Carry this tree's accumulated hierarchy access forward so the next tree depends on it.
                                    sharedCompactHierarchy = treeUpdate.JobHandles[JobHandleType.compactHierarchyJobHandle].readWriteBarrier;
                                }
                                // then each tree's meshes, as soon as its own sections are known (the other trees' CSG keeps running)
                                for (int t = treeUpdateLength - 1; t >= 0; t--)
                                {
                                    ref var treeUpdate = ref treeUpdates[t];
                                    if (!treeUpdate.ranMeshUpdate)
                                        continue;
                                    treeUpdate.JobHandles.SeedResourceWriter(JobHandleType.compactHierarchyJobHandle, sharedCompactHierarchy);
                                    treeUpdate.RunMeshCopyJobs();
                                    sharedCompactHierarchy = treeUpdate.JobHandles[JobHandleType.compactHierarchyJobHandle].readWriteBarrier;
                                }
                            }
                            #endregion
                        }
                        finally
                        {
						    //
						    // Dispose temporaries that we don't need anymore
						    //
						    #region Cleanup
						    using (kPreMeshUpdateDisposeProfilerMarker.Auto())
						    {
						        for (int t = 0; t < treeUpdateLength; t++)
                                {
                                    ref var treeUpdate = ref treeUpdates[t];
                                    treeUpdate.PreMeshUpdateDispose();
                                }
						    }
						    #endregion
					    }

					    //
					    // Wait for our scheduled mesh update jobs to finish, ensure our components are setup correctly, and upload our mesh data to the meshes
					    //

					    for (int t = 0; t < treeUpdateLength; t++)
                        {
                            ref var treeUpdate = ref treeUpdates[t];
                            treeUpdate.dependencies = JobHandleExtensions.CombineDependencies(treeUpdate.JobHandles[JobHandleType.compactHierarchyJobHandle].readWriteBarrier,
																						      treeUpdate.JobHandles[JobHandleType.meshDatasJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.meshUpdatesJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.colliderMeshUpdatesJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.debugHelperMeshesJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.renderMeshesJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle].writeBarrier,
                                                                                              treeUpdate.JobHandles[JobHandleType.vertexBufferContents_meshesJobHandle].writeBarrier);

                            // the contents volume reads the hierarchy, and nothing else waits for it
                            treeUpdate.JobHandles[JobHandleType.contentsVolumeJobHandle].writeBarrier.Complete();

                            #region Clear tree/brush status flags
                            ref var compactHierarchy = ref CompactHierarchyManager.GetHierarchy(treeUpdate.treeCompactNodeID);
                            using (kClearFlagsProfilerMarker.Auto())
                            {
                                unsafe
                                {
                                    fixed (CompactHierarchy* hierarchy = &compactHierarchy)
                                    fixed (NativeList<IndexOrder>* brushes = &treeUpdate.Temporaries.allTreeBrushIndexOrders)
                                        CompactHierarchyTreeNodes.ClearStatusFlags(hierarchy, treeUpdate.treeCompactNodeID, brushes, treeUpdate.brushCount);
                                }
                            }
                            #endregion

                            if (treeUpdate.updateCount <= 0 &&
                                !treeUpdate.brushListChanged &&
                                !treeUpdate.paintValuesChanged &&
                                treeUpdate.brushCount > 0 &&
                                !s_RebuildAll)
                                continue;

                            //
                            // Call delegate to convert the generated meshes in whatever we need 
                            //  For example, it could create/update Meshes/MeshRenderers/MeshFilters/Gameobjects etc.
                            //  But it could eventually, optionally, output entities instead at some point
                            //
                            #region Finish Mesh Updates
                            if (finishMeshUpdates != null)
                            {
                                using (kFinishMeshUpdatesProfilerMarker.Auto())
                                {
                                    var meshUpdates = new ChiselMeshUpdates()
                                    {
									    vertexBufferContents            = treeUpdate.Temporaries.vertexBufferContents,
									    meshDataArray                   = treeUpdate.Temporaries.meshDataArray,
									    meshUpdatesColliders            = treeUpdate.Temporaries.meshUpdatesColliders,
									    meshUpdatesRenderables          = treeUpdate.Temporaries.meshUpdatesRenderables,
									    meshUpdatesDebugVisualizations  = treeUpdate.Temporaries.meshUpdatesDebugVisualizations,
									    meshUpdatesReused               = treeUpdate.Temporaries.meshUpdatesReused,
									    meshUpdatesReusedColliders      = treeUpdate.Temporaries.meshUpdatesReusedColliders,
									    meshUpdatesReusedDebugVisualizations = treeUpdate.Temporaries.meshUpdatesReusedDebugVisualizations,
									    contentsVolumeNodes             = treeUpdate.Temporaries.contentsVolumeNodes,
									    contentsVolumePlanes            = treeUpdate.Temporaries.contentsVolumePlanes
                                    };
								    var usedMeshCount = finishMeshUpdates(treeUpdate.tree, meshUpdates, treeUpdate.dependencies);
                                    treeUpdate.Temporaries.meshDataArray = default;
							    }
                            }
                            #endregion
                        }
                    }
                    finally
                    {
                        #region Ensure meshes are cleaned up
                        for (int t = 0; t < treeUpdateLength; t++)
                        {
                            ref var treeUpdate = ref treeUpdates[t];

                            // Error or not, our jobs need to be completed at this point
                            treeUpdate.dependencies.Complete();

                            s_ModifiedBrushCount += treeUpdate.updateCount;
                            if (ChiselTreeLookup.Value.HasTree(treeUpdate.tree))
                                ChiselTreeLookup.Value[treeUpdate.tree].updateCount++;

                            // Ensure our meshDataArray ends up being disposed, even if we had errors
                            if (treeUpdate.Temporaries.meshDataArray.Length > 0)
                            {
                                try { treeUpdate.Temporaries.meshDataArray.Dispose(); } catch { }
                            }
                            treeUpdate.Temporaries.meshDataArray = default;
                        }
                        #endregion

                        #region Free temporaries
                        using (kFreeTemporariesProfilerMarker.Auto())
                        {
                            using var freeJobs = new JobHandleAccumulator(treeUpdateLength, Allocator.Temp);
                            for (int t = 0; t < treeUpdateLength; t++)
                            {
                                ref var treeUpdate = ref treeUpdates[t];
								freeJobs.Add(treeUpdate.FreeTemporaries(ref finalJobHandle));
                                treeUpdate.Temporaries = default;
                            }
                            GeneratorJobPoolManager.Clear();
                            freeJobs.Combine().Complete();
						}
                        #endregion
                    }
                    return finalJobHandle;
				}
				catch (System.Exception exception)
				{
					// The update failed partway through. The outer finally marks the affected tree(s) clean so we
					// don't retry the same failure every frame; surface the cause here instead of silently dropping it.
					UnityEngine.Debug.LogException(exception);
					UnityEngine.Debug.LogError($"CSG mesh update failed for {treeUpdateLength} tree(s); they were marked as no longer needing an update to avoid retrying the same failure every frame.");
					return finalJobHandle;
				}
				finally
				{
					for (int t = 0; t < treeUpdateLength; t++)
					{
					    try
					    {
					        var treeCompactNodeID = treeUpdates[t].treeCompactNodeID;
					        ref var compactHierarchy = ref CompactHierarchyManager.GetHierarchy(treeCompactNodeID);
					        compactHierarchy.ClearAllStatusFlags(treeCompactNodeID);
					    }
					    catch { } // Preserve the original exception.
					}

					ArrayPool<TreeUpdate>.Shared.Return(treeUpdates);
				}
			}

            public void RunMeshInitJobs(JobHandle dependsOn)
			{
				dependsOn.Complete(); // <-- Initialize has code that depends on the current state of the tree
				dependsOn = default;

				var chiselLookupValues = ChiselTreeLookup.Value[this.tree];
                ref var brushMeshBlobs = ref ChiselMeshLookup.Value.brushMeshBlobCache;
                {
                    #region Build Lookup Tables
                    using (kJobBuildLookupTablesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var buildLookupTablesJob = new BuildLookupTablesJob
                        {
                            // Read
                            brushes                         = Temporaries.brushes,
                            brushCount                      = this.brushCount,

                            // Read/Write
                            nodeIDValueToNodeOrder          = Temporaries.nodeIDValueToNodeOrder,

                            // Write
                            nodeIDValueToNodeOrderOffsetRef = Temporaries.nodeIDValueToNodeOrderOffsetRef,
                            allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders
                        };
                        buildLookupTablesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.brushesJobHandle),
                            JobHandles.Write(
                                JobHandleType.nodeIDValueToNodeOrderArrayJobHandle,
                                JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle,
                                JobHandleType.allTreeBrushIndexOrdersJobHandle));
                    }
                    #endregion

                    #region CacheRemapping
                    using (kJobCacheRemappingJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = false;// runInParallelDefault;
                        var cacheRemappingJob = new CacheRemappingJob
                        {
                            // Read
                            nodeIDValueToNodeOrder          = Temporaries.nodeIDValueToNodeOrder,
                            nodeIDValueToNodeOrderOffsetRef = Temporaries.nodeIDValueToNodeOrderOffsetRef,
                            brushes                         = Temporaries.brushes,
                            brushCount                      = this.brushCount,
                            allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                            brushIDValues                   = chiselLookupValues.brushIDValues,
							compactHierarchy                = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),
							
							// Read/Write
							basePolygonCache                = chiselLookupValues.basePolygonCache,
                            routingTableCache               = chiselLookupValues.routingTableCache,
                            transformationCache             = chiselLookupValues.transformationCache,
                            brushRenderBufferCache          = chiselLookupValues.brushRenderBufferCache,
                            treeSpaceVerticesCache          = chiselLookupValues.treeSpaceVerticesCache,
                            brushTreeSpaceBoundCache        = chiselLookupValues.brushTreeSpaceBoundCache,
                            brushesTouchedByBrushCache      = chiselLookupValues.brushesTouchedByBrushCache,
                            exactBrushCache                 = chiselLookupValues.exactBrushCache,
                            exactBoundsCache                = chiselLookupValues.exactBoundsCache,
                            exactFaceCache                  = chiselLookupValues.exactFaceCache,

                            // Write
                            brushesThatNeedIndirectUpdateHashMap    = Temporaries.brushesThatNeedIndirectUpdateHashMap,
                            needRemappingRef                        = Temporaries.needRemappingRef
                        };
                        cacheRemappingJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.nodeIDValueToNodeOrderArrayJobHandle,
                                JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle,
                                JobHandleType.brushesJobHandle,
                                JobHandleType.allTreeBrushIndexOrdersJobHandle,
                                JobHandleType.brushIDValuesJobHandle),
                            JobHandles.Write(
                                JobHandleType.basePolygonCacheJobHandle,
                                JobHandleType.routingTableCacheJobHandle,
                                JobHandleType.transformationCacheJobHandle,
                                JobHandleType.brushRenderBufferCacheJobHandle,
                                JobHandleType.treeSpaceVerticesCacheJobHandle,
                                JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                                JobHandleType.brushesTouchedByBrushCacheJobHandle,
                                JobHandleType.exactBrushCacheJobHandle,
                                JobHandleType.exactFaceCacheJobHandle,
                                JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle,
                                JobHandleType.needRemappingRefJobHandle));
                    }
                    #endregion

                    #region Update BrushID Values
                    using (kJobUpdateBrushIDValuesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var updateBrushIDValuesJob = new UpdateBrushIDValuesJob
                        {
                            // Read
                            brushes         = Temporaries.brushes,
                            brushCount      = this.brushCount,

                            // Read/Write
                            brushIDValues   = chiselLookupValues.brushIDValues
                        };
                        updateBrushIDValuesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.brushesJobHandle),
                            JobHandles.Write(
                                JobHandleType.brushIDValuesJobHandle));
                    }
                    #endregion

                    #region Find Modified Brushes
                    using (kJobFindModifiedBrushesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        Temporaries.transformTreeBrushIndicesList.Clear();
                        if (Temporaries.transformTreeBrushIndicesList.Capacity < this.brushCount)
                            Temporaries.transformTreeBrushIndicesList.SetCapacity(this.brushCount);
                        var findModifiedBrushesJob = new FindModifiedBrushesJob
                        {
                            // Read
                            brushes                       = Temporaries.brushes,
                            brushCount                    = this.brushCount,
                            allTreeBrushIndexOrders       = Temporaries.allTreeBrushIndexOrders,
                            compactHierarchy              = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),

                            // Read/Write
                            rebuildTreeBrushIndexOrders   = Temporaries.rebuildTreeBrushIndexOrders,
                            surfaceOnlyBrushIndexOrders   = Temporaries.surfaceOnlyBrushIndexOrders,

                            // Write
                            transformTreeBrushIndicesList = Temporaries.transformTreeBrushIndicesList.AsParallelWriter()
                        };
                        var handle = findModifiedBrushesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.brushesJobHandle,
                                JobHandleType.allTreeBrushIndexOrdersJobHandle),
                            JobHandles.Write(
                                JobHandleType.compactHierarchyJobHandle,
                                JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                                JobHandleType.surfaceOnlyBrushIndexOrdersJobHandle,
                                JobHandleType.transformTreeBrushIndicesListJobHandle));
                        //handle.Complete();
                    }
                    #endregion

                    #region Find Decal Affected Brushes
                    using (kJobFindDecalAffectedBrushesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var findDecalAffectedBrushesJob = new FindDecalAffectedBrushesJob
                        {
                            // Read
                            changedDecalBounds          = Temporaries.changedDecalBounds,
                            brushTreeSpaceBoundCache    = chiselLookupValues.brushTreeSpaceBoundCache,
                            allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                            rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,
                            brushCount                  = this.brushCount,

                            // Read/Write
                            surfaceOnlyBrushIndexOrders = Temporaries.surfaceOnlyBrushIndexOrders
                        };
                        findDecalAffectedBrushesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.decalVolumesJobHandle,
                                JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                                JobHandleType.allTreeBrushIndexOrdersJobHandle,
                                JobHandleType.rebuildTreeBrushIndexOrdersJobHandle),
                            JobHandles.Write(
                                JobHandleType.surfaceOnlyBrushIndexOrdersJobHandle));
                    }
                    #endregion

                    #region Find Hotspot Affected Brushes
                    using (kJobFindHotspotAffectedBrushesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var findHotspotAffectedBrushesJob = new FindHotspotAffectedBrushesJob
                        {
                            // Read
                            changedLayouts              = Temporaries.changedHotspotLayouts,
                            basePolygonCache            = chiselLookupValues.basePolygonCache,
                            allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                            brushCount                  = this.brushCount,

                            // Read/Write
                            rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders
                        };
                        findHotspotAffectedBrushesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.decalVolumesJobHandle,
                                JobHandleType.basePolygonCacheJobHandle,
                                JobHandleType.allTreeBrushIndexOrdersJobHandle),
                            JobHandles.Write(
                                JobHandleType.rebuildTreeBrushIndexOrdersJobHandle));
                    }
                    #endregion

                    #region Invalidate Brushes
                    using (kJobInvalidateBrushesJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var invalidateBrushesJob = new InvalidateBrushesJob
                        {
                            // Read
                            needRemappingRef                = Temporaries.needRemappingRef,
                            rebuildTreeBrushIndexOrders     = Temporaries.rebuildTreeBrushIndexOrders,
                            brushesTouchedByBrushCache      = chiselLookupValues.brushesTouchedByBrushCache,
                            brushes                         = Temporaries.brushes,
                            brushCount                      = this.brushCount,
                            nodeIDValueToNodeOrder          = Temporaries.nodeIDValueToNodeOrder,
                            nodeIDValueToNodeOrderOffsetRef = Temporaries.nodeIDValueToNodeOrderOffsetRef,
                            compactHierarchy                = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),

                            // Write
                            brushesThatNeedIndirectUpdateHashMap = Temporaries.brushesThatNeedIndirectUpdateHashMap
                        };
                        var jobHandle = invalidateBrushesJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.needRemappingRefJobHandle,
                                JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                                JobHandleType.brushesTouchedByBrushCacheJobHandle,
                                JobHandleType.brushesJobHandle,
                                JobHandleType.nodeIDValueToNodeOrderArrayJobHandle,
                                JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle,
								JobHandleType.compactHierarchyJobHandle),
                            JobHandles.Write(
                                JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle));
                        jobHandle.Complete();

					}
                    #endregion

                    #region Update BrushMesh IDs
                    using (kJobUpdateBrushMeshIDsJobProfilerMarker.Auto())
                    {
                        const bool runInParallel = runInParallelDefault;
                        var updateBrushMeshIDsJob = new UpdateBrushMeshIDsJob
                        {
                            // Read
                            brushCount               = this.brushCount,
                            brushes                  = Temporaries.brushes,
                            compactHierarchy         = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),

                            // Write
                            allBrushMeshIDs          = Temporaries.allBrushMeshIDs
                        };
                        var jobHandle = updateBrushMeshIDsJob.Schedule(runInParallel,
                            JobHandles.Read(
                                JobHandleType.brushesJobHandle,
								JobHandleType.compactHierarchyJobHandle),
                            JobHandles.Write(
                                JobHandleType.allBrushMeshIDsJobHandle));
                        //jobHandle.Complete();
					}
                    #endregion
                }
            }

            public void RunMeshUpdateJobs()
			{
				var chiselLookupValues = ChiselTreeLookup.Value[this.tree];
                ref var brushMeshBlobs = ref ChiselMeshLookup.Value.brushMeshBlobCache;

                #region Perform CSG

                #region Prepare

                #region Update Transformations
                using (kJob_UpdateTransformationsJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var updateTransformationsJob = new UpdateTransformationsJob
                    {
                        // Read
                        transformTreeBrushIndicesList   = Temporaries.transformTreeBrushIndicesList,
                        compactHierarchy                = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),

                        // Write
                        transformationCache             = chiselLookupValues.transformationCache
                    };
                    updateTransformationsJob.Schedule(runInParallel, Temporaries.transformTreeBrushIndicesList, 8,
                        JobHandles.Read(
                            JobHandleType.transformTreeBrushIndicesListJobHandle,
							JobHandleType.compactHierarchyJobHandle),
                        JobHandles.Write(
                            JobHandleType.transformationCacheJobHandle));
                }
                #endregion

                #region Build CSG Tree
                using (kJob_BuildCompactTreeJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var buildCompactTreeJob = new BuildCompactTreeJob
                    {
                        // Read
                        treeCompactNodeID   = this.treeCompactNodeID,
                        contentsCount       = CompactHierarchyManager.ContentsCount,
                        brushes             = Temporaries.brushes,
                        nodes               = Temporaries.nodes,
                        compactHierarchy    = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),
                        reuseTree            = ReuseCompactTree,
                        verifyReusedTree    = VerifyReusedCompactTree,

                        // Read / Write
                        reusedTree          = chiselLookupValues.reusedCompactTree,
                        stats               = Temporaries.exactCSGStats,

                        // Write
                        compactTreeRef      = Temporaries.compactTreeRef
                    };
                    var jobHandle = buildCompactTreeJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.brushesJobHandle,
                            JobHandleType.nodesJobHandle,
                            JobHandleType.compactHierarchyJobHandle),
                        JobHandles.Write(
                            JobHandleType.compactTreeRefJobHandle));
                    //jobHandle.Complete();
				}
                #endregion

                #region Update BrushMeshBlob Lookup table
                // Create lookup table for all brushMeshBlobs, based on the node order in the tree
                using (kJob_FillBrushMeshBlobLookupJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var fillBrushMeshBlobLookupJob = new FillBrushMeshBlobLookupJob
                    {
                        // Read
                        brushMeshBlobs              = brushMeshBlobs,
                        allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                        allBrushMeshIDs             = Temporaries.allBrushMeshIDs,
                        rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,
                        surfaceOnlyBrushIndexOrders = Temporaries.surfaceOnlyBrushIndexOrders,
                        brushListChanged            = this.brushListChanged,

                        // Read / Write
                        cache                       = chiselLookupValues.brushMeshLookupCache,
                        stats                       = Temporaries.exactCSGStats,

                        // Write
                        brushMeshLookup             = Temporaries.brushMeshLookup,
                        surfaceCountRef             = Temporaries.surfaceCountRef
                    };
                    // the cache and the stats are only written here and by the exact input below, which waits for this
                    fillBrushMeshBlobLookupJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.brushMeshBlobsLookupJobHandle,
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.allBrushMeshIDsJobHandle,
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.surfaceOnlyBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.surfaceCountRefJobHandle));
                }
                #endregion

                #region Exact input
                unsafe
                {
                    // every brush built again takes its generation from here (ExactBrushes.SetGeneration); the jobs that
                    // do are ordered by exactBrushCacheJobHandle
                    var generationCounter = (long*)chiselLookupValues.exactBrushGenerations.GetUnsafePtr();
                    const bool runInParallel = runInParallelDefault;
                    var exactInputJob = new ExactInputJob
                    {
                        // Read
                        rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,
                        brushMeshLookup             = Temporaries.brushMeshLookup,
                        transformationCache         = chiselLookupValues.transformationCache,

                        // Read / Write
                        stats                       = Temporaries.exactCSGStats,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,
                        generationCounter           = generationCounter,

                        // Write
                        disposeList                 = Temporaries.exactBrushDisposeList.AsParallelWriter()
                    };
                    exactInputJob.Schedule(runInParallel, Temporaries.rebuildTreeBrushIndexOrders, 1,
                        JobHandles.Read(
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.transformationCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.exactBrushCacheJobHandle));

                    var exactMissingBrushesJob = new ExactMissingBrushesJob
                    {
                        // Read
                        allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                        brushMeshLookup             = Temporaries.brushMeshLookup,
                        transformationCache         = chiselLookupValues.transformationCache,

                        // Read / Write
                        stats                       = Temporaries.exactCSGStats,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,
                        exactBoundsCache            = chiselLookupValues.exactBoundsCache,
                        generationCounter           = generationCounter
                    };
                    exactMissingBrushesJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.transformationCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.exactBrushCacheJobHandle));

                    // faces of different brushes that are one plane take one plane; the brushes that changes are built
                    // again, and from here on count as rebuilt
                    var exactPlaneMergeJob = new ExactPlaneMergeJob
                    {
                        // Read
                        allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,
                        brushListChanged            = this.brushListChanged,

                        // Read / Write
                        rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,
                        memory                      = chiselLookupValues.planeMergeMemory,

                        // Write
                        mergedBrushIndexOrders      = Temporaries.mergedBrushIndexOrders,
                        mergedPlanes                = Temporaries.mergedPlanes,
                        mergedPlaneOffsets          = Temporaries.mergedPlaneOffsets
                    };
                    exactPlaneMergeJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.exactBrushCacheJobHandle));

                    var exactMergedRebuildJob = new ExactMergedRebuildJob
                    {
                        // Read
                        mergedBrushIndexOrders      = Temporaries.mergedBrushIndexOrders,
                        mergedPlanes                = Temporaries.mergedPlanes,
                        mergedPlaneOffsets          = Temporaries.mergedPlaneOffsets,

                        // Read / Write
                        stats                       = Temporaries.exactCSGStats,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,
                        generationCounter           = generationCounter,

                        // Write
                        disposeList                 = Temporaries.exactBrushDisposeList.AsParallelWriter()
                    };
                    exactMergedRebuildJob.Schedule(runInParallel, Temporaries.mergedBrushIndexOrders, 1,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.exactBrushCacheJobHandle));

                    // the bounds of the brushes built again (exactBoundsCache goes with exactBrushCache)
                    var exactBoundsJob = new ExactBoundsJob
                    {
                        // Read
                        rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,

                        // Read / Write
                        stats                       = Temporaries.exactCSGStats,
                        exactBoundsCache            = chiselLookupValues.exactBoundsCache
                    };
                    exactBoundsJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.exactBrushCacheJobHandle));
                }
                #endregion

                #region Invalidate outdated caches
                // Invalidate outdated caches for all modified brushes
                using (kJob_InvalidateBrushCacheJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var invalidateBrushCacheJob = new InvalidateBrushCacheJob
                    {
                        // Read
                        rebuildTreeBrushIndexOrders = Temporaries.rebuildTreeBrushIndexOrders,

                        // Read/Write
                        basePolygonCache            = chiselLookupValues.basePolygonCache,
                        treeSpaceVerticesCache      = chiselLookupValues.treeSpaceVerticesCache,
                        brushesTouchedByBrushCache  = chiselLookupValues.brushesTouchedByBrushCache,
                        brushRenderBufferCache      = chiselLookupValues.brushRenderBufferCache,

                        // Write
                        basePolygonDisposeList           = Temporaries.basePolygonDisposeList.AsParallelWriter(),
                        brushRenderBufferDisposeList     = Temporaries.brushRenderBufferDisposeList.AsParallelWriter(),
                        treeSpaceVerticesDisposeList     = Temporaries.treeSpaceVerticesDisposeList.AsParallelWriter(),
                        brushesTouchedByBrushDisposeList = Temporaries.brushesTouchedByBrushDisposeList.AsParallelWriter()
                    };
                    invalidateBrushCacheJob.Schedule(runInParallel, Temporaries.rebuildTreeBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.basePolygonCacheJobHandle,
                            JobHandleType.treeSpaceVerticesCacheJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle,
                            JobHandleType.brushRenderBufferCacheJobHandle));
				}
                #endregion

                #region Fixup brush cache data order
                // Fix up brush order index in cache data (ordering of brushes may have changed); when no brush was removed
                // or moved (CacheRemappingJob), every cached order is what it is, and every touched-by list is sorted
                if (brushListChanged)
                using (kJob_FixupBrushCacheIndicesJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var fixupBrushCacheIndicesJob = new FixupBrushCacheIndicesJob
                    {
                        // Read
                        allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                        nodeIDValueToNodeOrder          = Temporaries.nodeIDValueToNodeOrder,
                        nodeIDValueToNodeOrderOffsetRef = Temporaries.nodeIDValueToNodeOrderOffsetRef,

                        // Read Write
                        basePolygonCache                = chiselLookupValues.basePolygonCache,
                        brushesTouchedByBrushCache      = chiselLookupValues.brushesTouchedByBrushCache
                    };
                    fixupBrushCacheIndicesJob.Schedule(runInParallel, Temporaries.allTreeBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.nodeIDValueToNodeOrderArrayJobHandle,
                            JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle),
                        JobHandles.Write(
                            JobHandleType.basePolygonCacheJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle));
                }
                #endregion

                #region Update brush tree space vertices and bounds
                // Create tree space vertices from local vertices + transformations & an AABB for each brush that has been modified
                using (kJob_CreateTreeSpaceVerticesAndBoundsJobProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var createTreeSpaceVerticesAndBoundsJob = new CreateTreeSpaceVerticesAndBoundsJob
                    {
                        // Read
                        rebuildTreeBrushIndexOrders     = Temporaries.rebuildTreeBrushIndexOrders,
                        transformationCache             = chiselLookupValues.transformationCache,
                        brushMeshLookup                 = Temporaries.brushMeshLookup,

						// Read / Write
						compactHierarchyManager         = CompactHierarchyManager.AsReadWrite(),

                        // Write
                        brushTreeSpaceBounds            = chiselLookupValues.brushTreeSpaceBoundCache,
                        treeSpaceVerticesCache          = chiselLookupValues.treeSpaceVerticesCache
                    };
                    var jobHandle = createTreeSpaceVerticesAndBoundsJob.Schedule(runInParallel, Temporaries.rebuildTreeBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.transformationCacheJobHandle,
							JobHandleType.brushMeshLookupJobHandle,
							//JobHandleType.brushMeshBlobsLookupJobHandle,
							JobHandleType.compactHierarchyJobHandle),
                        JobHandles.Write(
							JobHandleType.compactHierarchyJobHandle,
							JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.treeSpaceVerticesCacheJobHandle));
					//jobHandle.Complete();
				}
                #endregion

                #region Build the bounds broad-phase
                // Sort-and-sweep over every brush's tree-space bounds, so the intersection-pair jobs below
                // only test the brushes whose bounds can actually overlap instead of every brush in the tree.
                using (kJob_BuildBrushBoundsSweepProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var buildBrushBoundsSweepJob = new BuildBrushBoundsSweepJob
                    {
                        // Read (the exact CSG sweeps the bounds of the brushes as their exact planes make them)
                        allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                        brushTreeSpaceBounds            = chiselLookupValues.exactBoundsCache,
                        rebuildTreeBrushIndexOrders     = Temporaries.rebuildTreeBrushIndexOrders,
                        brushListChanged                = this.brushListChanged,

                        // Read / Write (kept with the tree; the stats are written after the exact input's)
                        sweepEntries                    = chiselLookupValues.boundsSweep,
                        stats                           = Temporaries.exactCSGStats
                    };
                    buildBrushBoundsSweepJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.exactBrushCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushBoundsSweepJobHandle));
                }
                #endregion

                #region Update intersection pairs
                // Find all pairs of brushes that intersect, for those brushes that have been modified
                using (kJob_FindAllBrushIntersectionPairsProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var findAllBrushIntersectionPairsJob = new FindAllBrushIntersectionPairsJob
                    {
                        // Read
                        allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                        brushTreeSpaceBounds            = chiselLookupValues.exactBoundsCache,
                        rebuildTreeBrushIndexOrders     = Temporaries.rebuildTreeBrushIndexOrders,
                        brushBoundsSweep                = chiselLookupValues.boundsSweep,
                        exactBrushCache                 = chiselLookupValues.exactBrushCache,

                        // Read / Write
                        allocator                       = defaultAllocator,
                        brushBrushIntersections         = Temporaries.brushBrushIntersections,

                        // Write
                        brushesThatNeedIndirectUpdateHashMap = Temporaries.brushesThatNeedIndirectUpdateHashMap.AsParallelWriter()
                    };
                    findAllBrushIntersectionPairsJob.Schedule(runInParallel, Temporaries.rebuildTreeBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.transformationCacheJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushBoundsSweepJobHandle,
                            JobHandleType.exactBrushCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushBrushIntersectionsJobHandle,
                            JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle));
                }
                #endregion

                #region Update list of brushes that touch brushes
                // Find all brushes that touch the brushes that have been modified
                using (kJob_FindUniqueIndirectBrushIntersectionsProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var findUniqueIndirectBrushIntersectionsJob = new FindUniqueIndirectBrushIntersectionsJob
                    {
                        // Read
                        brushesThatNeedIndirectUpdateHashMap = Temporaries.brushesThatNeedIndirectUpdateHashMap,
                        allTreeBrushIndexOrders              = Temporaries.allTreeBrushIndexOrders,
                        rebuildTreeBrushIndexOrders          = Temporaries.rebuildTreeBrushIndexOrders,

                        // Read / Write
                        brushesThatNeedIndirectUpdate = Temporaries.brushesThatNeedIndirectUpdate,
                        stats                         = Temporaries.exactCSGStats
                    };
                    findUniqueIndirectBrushIntersectionsJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle,
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle));
                }
                #endregion

                #region Invalidate indirectly outdated caches (when brush touches a brush that has changed)
                // Invalidate the cache for the brushes that have been indirectly modified (touch a brush that has changed)
                using (kJob_InvalidateBrushCache_IndirectProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var invalidateIndirectBrushCacheJob = new InvalidateIndirectBrushCacheJob
                    {
                        // Read
                        brushesThatNeedIndirectUpdate = Temporaries.brushesThatNeedIndirectUpdate,

                        // Read/Write
                        basePolygonCache            = chiselLookupValues.basePolygonCache,
                        treeSpaceVerticesCache      = chiselLookupValues.treeSpaceVerticesCache,
                        brushesTouchedByBrushCache  = chiselLookupValues.brushesTouchedByBrushCache,
                        brushRenderBufferCache      = chiselLookupValues.brushRenderBufferCache
                    };
                    invalidateIndirectBrushCacheJob.Schedule(runInParallel, Temporaries.brushesThatNeedIndirectUpdate, 16,
                        JobHandles.Read(
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle),
                        JobHandles.Write(
                            JobHandleType.basePolygonCacheJobHandle,
                            JobHandleType.treeSpaceVerticesCacheJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle,
                            JobHandleType.brushRenderBufferCacheJobHandle));
                }
                #endregion

                #region Fixup indirectly brush cache data order (when brush touches a brush that has changed)
                // Create tree space vertices from local vertices + transformations & an AABB for each brush that has been indirectly modified
                using (kJob_CreateTreeSpaceVerticesAndBounds_IndirectProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var createTreeSpaceVerticesAndBoundsJob = new CreateTreeSpaceVerticesAndBoundsJob
                    {
                        // Read
                        rebuildTreeBrushIndexOrders = Temporaries.brushesThatNeedIndirectUpdate,
                        transformationCache         = chiselLookupValues.transformationCache,
                        brushMeshLookup             = Temporaries.brushMeshLookup,

                        // Read / Write
						compactHierarchyManager     = CompactHierarchyManager.AsReadWrite(),

                        // Write
                        brushTreeSpaceBounds        = chiselLookupValues.brushTreeSpaceBoundCache,
                        treeSpaceVerticesCache      = chiselLookupValues.treeSpaceVerticesCache,
                    };
                    var jobHandle = createTreeSpaceVerticesAndBoundsJob.Schedule(runInParallel, Temporaries.brushesThatNeedIndirectUpdate, 16,
                        JobHandles.Read(                            
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle, //JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.transformationCacheJobHandle,
							JobHandleType.brushMeshLookupJobHandle,
							//JobHandleType.brushMeshBlobsLookupJobHandle,
							JobHandleType.compactHierarchyJobHandle),
                        JobHandles.Write(
                            JobHandleType.compactHierarchyJobHandle,
							JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.treeSpaceVerticesCacheJobHandle));
                    //jobHandle.Complete(); 
				} 
                #endregion

                #region Contents volume
                // the tree's contents volume needs only the hierarchy and the brush meshes: it is built while the CSG runs.
                // Scheduled after the last job that writes the hierarchy (the brushes' bounds, which it doesn't read), so
                // none waits for it
                {
                    const bool runInParallel = runInParallelDefault;
                    ContentsVolume.JobFor(treeCompactNodeID, Temporaries.contentsVolumeNodes, Temporaries.contentsVolumePlanes).Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.brushMeshBlobsLookupJobHandle,
                            JobHandleType.compactHierarchyJobHandle),
                        JobHandles.Write(
                            JobHandleType.contentsVolumeJobHandle));
                }
                #endregion

                #region Update intersection pairs (when brush touches a brush that has changed)
                // Find all pairs of brushes that intersect, for those brushes that have been indirectly modified
                using (kJob_FindAllBrushIntersectionPairs_IndirectProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var findAllIndirectBrushIntersectionPairsJob = new FindAllIndirectBrushIntersectionPairsJob
                    {
                        // Read
                        allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                        brushTreeSpaceBounds            = chiselLookupValues.exactBoundsCache,
                        brushesThatNeedIndirectUpdate   = Temporaries.brushesThatNeedIndirectUpdate,
                        brushBoundsSweep                = chiselLookupValues.boundsSweep,
                        exactBrushCache                 = chiselLookupValues.exactBrushCache,

                        // Read / Write
                        allocator                       = defaultAllocator,
                        brushBrushIntersections         = Temporaries.brushBrushIntersections
                    };
                    findAllIndirectBrushIntersectionPairsJob.Schedule(runInParallel, Temporaries.brushesThatNeedIndirectUpdate, 1,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.transformationCacheJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle,
                            JobHandleType.brushBoundsSweepJobHandle,
                            JobHandleType.exactBrushCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushBrushIntersectionsJobHandle));
                }
                #endregion

                #region Update list of brushes that touch brushes (when brush touches a brush that has changed)
                // Add brushes that need to be indirectly updated to our list of brushes that need updates
                using (kJob_AddIndirectUpdatedBrushesToListAndSortProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var addIndirectUpdatedBrushesToListAndSortJob = new AddIndirectUpdatedBrushesToListAndSortJob
                    {
                        // Read
                        allTreeBrushIndexOrders         = Temporaries.allTreeBrushIndexOrders,
                        brushesThatNeedIndirectUpdate   = Temporaries.brushesThatNeedIndirectUpdate,
                        rebuildTreeBrushIndexOrders     = Temporaries.rebuildTreeBrushIndexOrders,
                        surfaceOnlyBrushIndexOrders     = Temporaries.surfaceOnlyBrushIndexOrders,

                        // Read/Write
                        basePolygonCache                = chiselLookupValues.basePolygonCache,
                        brushRenderBufferCache          = chiselLookupValues.brushRenderBufferCache,

                        // Write
                        allUpdateBrushIndexOrders       = Temporaries.allUpdateBrushIndexOrders.AsParallelWriter(),
                    };
                    addIndirectUpdatedBrushesToListAndSortJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushesThatNeedIndirectUpdateJobHandle,
                            JobHandleType.rebuildTreeBrushIndexOrdersJobHandle,
                            JobHandleType.surfaceOnlyBrushIndexOrdersJobHandle),
                        JobHandles.Write(
                            JobHandleType.basePolygonCacheJobHandle,
                            JobHandleType.brushRenderBufferCacheJobHandle,
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle));
                }
                #endregion

                #region Gather all brush intersections
                // Gather all found pairs of brushes that intersect with each other and cache them
                using (kJob_GatherAndStoreBrushIntersectionsProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var gatherBrushIntersectionsJob = new GatherBrushIntersectionPairsJob
                    {
                        // Read
                        brushBrushIntersections     = Temporaries.brushBrushIntersections,

                        // Write
                        brushIntersectionsWithRange = Temporaries.brushIntersectionsWithRange,

                        // Read / Write
                        brushIntersectionsWith      = Temporaries.brushIntersectionsWith
                    };
                    gatherBrushIntersectionsJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.brushBrushIntersectionsJobHandle,
                            JobHandleType.brushIntersectionsWithJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushIntersectionsWithJobHandle,
                            JobHandleType.brushIntersectionsWithRangeJobHandle));

                    var storeBrushIntersectionsJob = new StoreBrushIntersectionsJob
                    {
                        // Read
                        treeCompactNodeID           = treeCompactNodeID,
                        compactTreeRef              = Temporaries.compactTreeRef,
                        allTreeBrushIndexOrders     = Temporaries.allTreeBrushIndexOrders,
                        allUpdateBrushIndexOrders   = Temporaries.allUpdateBrushIndexOrders,

                        brushIntersectionsWith      = Temporaries.brushIntersectionsWith,
                        brushIntersectionsWithRange = Temporaries.brushIntersectionsWithRange,

                        // Write
                        brushesTouchedByBrushCache = chiselLookupValues.brushesTouchedByBrushCache
                    };
                    storeBrushIntersectionsJob.Schedule(runInParallel, Temporaries.allUpdateBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.compactTreeRefJobHandle,
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.brushIntersectionsWithJobHandle,
                            JobHandleType.brushIntersectionsWithRangeJobHandle),
                        JobHandles.Write(
                            JobHandleType.brushesTouchedByBrushCacheJobHandle));
                }
                #endregion

                #endregion

                //
                // Determine all surfaces and intersections
                //

				#region Determine Intersection Surfaces
				// Find all pairs of brush intersections for each brush

                using (kJob_GenerateBasePolygonLoopsProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var createBlobPolygonsBlobs = new CreateBlobPolygonsBlobsJob
                    {
                        // Read
                        allUpdateBrushIndexOrders   = Temporaries.allUpdateBrushIndexOrders,
                        brushMeshLookup             = Temporaries.brushMeshLookup,
                        treeSpaceVerticesCache      = chiselLookupValues.treeSpaceVerticesCache,

                        // Write
                        basePolygonCache            = chiselLookupValues.basePolygonCache
                    };
                    createBlobPolygonsBlobs.Schedule(runInParallel, Temporaries.allUpdateBrushIndexOrders, 16,
                        JobHandles.Read(
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.treeSpaceVerticesCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.basePolygonCacheJobHandle));
                }


                
                #endregion



                //
                // Perform CSG on prepared surfaces, giving each surface a categorization
                //

                #region Perform CSG 
                using (kJob_UpdateBrushCategorizationTablesProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    // the tree's structure, which a kept routing table was built from too
                    var trackTreeStructureJob = new TrackTreeStructureJob
                    {
                        // Read
                        compactTreeRef            = Temporaries.compactTreeRef,

                        // Read / Write
                        treeStructure             = chiselLookupValues.treeStructure
                    };
                    trackTreeStructureJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.compactTreeRefJobHandle),
                        JobHandles.Write(JobHandleType.routingTableCacheJobHandle));

                    var createRoutingTableJob = new CreateRoutingTableJob // Build categorization trees for brushes
                    {
                        // Read
                        allUpdateBrushIndexOrders = Temporaries.allUpdateBrushIndexOrders,
                        brushesTouchedByBrushes   = chiselLookupValues.brushesTouchedByBrushCache,
                        compactTreeRef            = Temporaries.compactTreeRef,
                        treeStructure             = chiselLookupValues.treeStructure,
                        reuseTables                = ReuseRoutingTables,
                        verifyReusedTables        = VerifyReusedRoutingTables,

                        // Read / Write
                        routingTableLookup        = chiselLookupValues.routingTableCache,
                        stats                     = Temporaries.exactCSGStats
                    };
                    createRoutingTableJob.Schedule(runInParallel, Temporaries.allUpdateBrushIndexOrders, 1,
                        JobHandles.Read(
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle,
                            JobHandleType.compactTreeRefJobHandle),
                        JobHandles.Write(JobHandleType.routingTableCacheJobHandle));
                }


				NativeStream dataStream2;
                using (kJob_PerformCSGProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    NativeCollection.ScheduleConstruct(runInParallel, out dataStream2, Temporaries.allUpdateBrushIndexOrders,
                                                        JobHandles.Read(
                                                            JobHandleType.allUpdateBrushIndexOrdersJobHandle
                                                            ),
                                                        JobHandles.Write(
                                                            JobHandleType.dataStream2JobHandle
                                                            ),
                                                        defaultAllocator);

                    // What a test judges exactly (ExactCSGCapture), written beside the output
                    if (captureExact)
                        NativeCollection.ScheduleConstruct(runInParallel, out Temporaries.exactCapture, Temporaries.allUpdateBrushIndexOrders,
                                                            JobHandles.Read(
                                                                JobHandleType.allUpdateBrushIndexOrdersJobHandle
                                                                ),
                                                            JobHandles.Write(
                                                                JobHandleType.dataStream2JobHandle
                                                                ),
                                                            defaultAllocator);
                    else
                        Temporaries.exactCapture = new NativeStream(1, defaultAllocator);

                    // Every face decided exactly, from the brushes' planes and the routing table, and triangulated
                    var exactCSGJob = new ExactCSGJob
                    {
                        // Read
                        allUpdateBrushIndexOrders   = Temporaries.allUpdateBrushIndexOrders,
                        brushMeshLookup             = Temporaries.brushMeshLookup,
                        exactBrushCache             = chiselLookupValues.exactBrushCache,
                        brushesTouchedByBrushCache  = chiselLookupValues.brushesTouchedByBrushCache,
                        routingTableCache           = chiselLookupValues.routingTableCache,
                        compactTreeRef              = Temporaries.compactTreeRef,
                        captureExact                = captureExact,
                        collectDiscarded            = CollectDiscarded,
                        collectHidden               = CollectHidden,
                        replayFaces                 = !BuildEveryFace,
                        verifyReplayedFaces         = VerifyReplayedFaces,

                        // Read / Write
                        faceCache                   = chiselLookupValues.exactFaceCache,

                        // Write
                        stats                       = Temporaries.exactCSGStats,
                        output                      = dataStream2.AsWriter(),
                        capture                     = Temporaries.exactCapture.AsWriter(),
                    };
                    exactCSGJob.Schedule(runInParallel, Temporaries.allUpdateBrushIndexOrders, 1,
                        JobHandles.Read(
                            JobHandleType.compactTreeRefJobHandle,
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.brushMeshLookupJobHandle,
                            JobHandleType.exactBrushCacheJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle,
                            JobHandleType.routingTableCacheJobHandle),
                        JobHandles.Write(
                            JobHandleType.exactFaceCacheJobHandle,
                            JobHandleType.dataStream2JobHandle));
                }
				#endregion

				//
				// Triangulate the surfaces and update the geometry cache
				//

				#region Triangulate Surfaces 
				using (kJob_GenerateSurfaceTrianglesProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var generateSurfaceTrianglesJob = new GenerateSurfaceTrianglesJob
                    {
                        // Read
                        allUpdateBrushIndexOrders = Temporaries.allUpdateBrushIndexOrders,
                        basePolygonCache          = chiselLookupValues.basePolygonCache,
                        transformationCache       = chiselLookupValues.transformationCache,
                        brushTreeSpaceBounds      = chiselLookupValues.brushTreeSpaceBoundCache,
                        brushesTouchedByBrushCache = chiselLookupValues.brushesTouchedByBrushCache,
                        exactFaceCache            = chiselLookupValues.exactFaceCache,
                        input                     = dataStream2.AsReader(),
                        meshQueries               = Temporaries.meshQueries,
						entityIDLookup            = GetReadOnlyEntityIDLookup(),
                        subtractiveWorkflow       = subtractiveWorkflow,
                        normalSmoothingAngle      = normalSmoothingAngle,
                        decalVolumes              = chiselLookupValues.decalVolumes.AsArray(),
                        decalVolumeBounds         = chiselLookupValues.decalVolumeBounds.AsArray(),
                        decalTargets              = chiselLookupValues.decalVolumeTargets.AsArray(),
                        decalParts                = chiselLookupValues.decalVolumeParts.AsArray(),
                        hotspotTiles              = Temporaries.hotspotTiles,
                        hotspotLayouts            = Temporaries.hotspotLayouts,
                        hotspotVariants           = Temporaries.hotspotVariants,
                        paint                     = Temporaries.paint,

						// Write
						brushRenderBufferCache    = chiselLookupValues.brushRenderBufferCache
                    };
                    var readHandles = JobHandles.Read(
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.basePolygonCacheJobHandle,
                            JobHandleType.transformationCacheJobHandle,
                            JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.brushesTouchedByBrushCacheJobHandle,
                            JobHandleType.exactFaceCacheJobHandle,
                            JobHandleType.dataStream2JobHandle,
                            JobHandleType.meshQueriesJobHandle,
                            JobHandleType.decalVolumesJobHandle,
                            JobHandleType.compactHierarchyJobHandle);   // entityIDLookup reads every hierarchy
                    var writeHandles = JobHandles.Write(JobHandleType.brushRenderBufferCacheJobHandle);
                    var currentJobHandle = generateSurfaceTrianglesJob.Schedule(runInParallel, Temporaries.allUpdateBrushIndexOrders, 1, readHandles, writeHandles);

					NativeCollection.ScheduleDispose(runInParallel, ref dataStream2, currentJobHandle);
                }
                #endregion

				#endregion

				// The CSG jobs are on the critical path: hand them to the workers now, instead of when the main thread
				// first waits after scheduling the jobs that store the results
				JobHandle.ScheduleBatchedJobs();


				#region Store Results

				//
				// Create meshes from all cached surfaces (which already contains the updated surfaces)
				//

				#region Find all generated brush specific geometry
				using (kJob_FindBrushRenderBuffersProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    NativeCollection.ScheduleEnsureCapacity(runInParallel, ref Temporaries.brushRenderData, Temporaries.allTreeBrushIndexOrders,
                                                        JobHandles.Read(JobHandleType.allTreeBrushIndexOrdersJobHandle),
                                                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle),
                                                        defaultAllocator);

                    var findBrushRenderBuffersJob = new FindBrushRenderBuffersJob
                    {
                        // Read
                        meshQueryLength         = Temporaries.meshQueriesLength,
                        allTreeBrushIndexOrders = Temporaries.allTreeBrushIndexOrders,
                        brushRenderBufferCache  = chiselLookupValues.brushRenderBufferCache,
                        allUpdateBrushIndexOrders = Temporaries.allUpdateBrushIndexOrders,
                        brushListChanged        = this.brushListChanged,

                        // Write
                        brushRenderData      = Temporaries.brushRenderData,

                        // Read/Write (the stats are written after the exact CSG's)
                        renderEntries   = chiselLookupValues.brushRenderEntries,
                        stats           = Temporaries.exactCSGStats,
                        surfaceCountRef = Temporaries.surfaceCountRef,
                        collapseMoves   = chiselLookupValues.collapseMoves,
                        weld            = Temporaries.weld,
                        weldMemory      = chiselLookupValues.weldMemory
                    };
                    findBrushRenderBuffersJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.meshQueriesJobHandle,
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.allUpdateBrushIndexOrdersJobHandle,
                            JobHandleType.brushRenderBufferCacheJobHandle,
                            JobHandleType.decalVolumesJobHandle),   // the hotspot tiles and layouts are disposed with the decals
                        JobHandles.Write(
                            JobHandleType.brushRenderDataJobHandle,
                            JobHandleType.surfaceCountRefJobHandle));

                    // the weld's collapse, brush by brush where it can be
                    {
                        var weld = Temporaries.weld;
                        for (int pass = 0; pass < 2; pass++)
                        {
                            var shortEdgesJob = new ShortEdgesJob
                            {
                                write           = pass == 1,
                                brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                                work            = weld.work,
                                workIndex       = weld.workIndex,
                                edgeOffsets     = weld.edgeOffsets.AsDeferredJobArray(),
                                scope           = weld.scope,
                                edgeCounts      = weld.edgeCounts.AsDeferredJobArray(),
                                shortPairs      = weld.shortPairs.AsDeferredJobArray(),
                                pinnedCorners   = weld.pinnedCorners.AsDeferredJobArray()
                            };
                            shortEdgesJob.Schedule(runInParallel, Temporaries.brushRenderData, 16,
                                JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                                JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                            var stepJob = new CollapseStepJob { step = pass, brushRenderData = Temporaries.brushRenderData, collapseMoves = chiselLookupValues.collapseMoves, weld = weld, weldMemory = chiselLookupValues.weldMemory };
                            stepJob.Schedule(runInParallel,
                                JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                                JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                        }
                        for (int pass = 0; pass < 2; pass++)
                        {
                            var decideJob = new DecideCollapseJob
                            {
                                write           = pass == 1,
                                brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                                work            = weld.work,
                                workIndex       = weld.workIndex,
                                movedTo         = weld.movedTo,
                                decisionOffsets = weld.decisionOffsets.AsDeferredJobArray(),
                                scope           = weld.scope,
                                decisionCounts  = weld.decisionCounts.AsDeferredJobArray(),
                                decisions       = weld.decisions.AsDeferredJobArray()
                            };
                            decideJob.Schedule(runInParallel, Temporaries.brushRenderData, 16,
                                JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                                JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                            var stepJob = new CollapseStepJob { step = 2 + pass, brushRenderData = Temporaries.brushRenderData, collapseMoves = chiselLookupValues.collapseMoves, weld = weld, weldMemory = chiselLookupValues.weldMemory };
                            stepJob.Schedule(runInParallel,
                                JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                                JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                        }
                        // the brushes the incremental weld makes again, apart, then taken in
                        var rebuildJob = new RebuildWeldedBrushesJob
                        {
                            brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                            weldMemory      = chiselLookupValues.weldMemory,
                            rebuild         = weld.rebuild.AsDeferredJobArray(),
                            rebuilt         = weld.rebuilt.AsDeferredJobArray()
                        };
                        rebuildJob.Schedule(runInParallel, weld.rebuild, 1,
                            JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                            JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                        var finishJob = new CollapseStepJob { step = 4, brushRenderData = Temporaries.brushRenderData, collapseMoves = chiselLookupValues.collapseMoves, weld = weld, weldMemory = chiselLookupValues.weldMemory };
                        finishJob.Schedule(runInParallel,
                            JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                            JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                    }

                    var copyWeldedBrushesJob = new CopyWeldedBrushesJob
                    {
                        // Read
                        brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                        work            = Temporaries.weld.work,
                        workIndex       = Temporaries.weld.workIndex,
                        collapseDecisions = Temporaries.weld.decisions,

                        // Write
                        copies          = Temporaries.weld.copies.AsDeferredJobArray()
                    };
                    copyWeldedBrushesJob.Schedule(runInParallel, Temporaries.weld.copies, 1,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var finishWeldJob = new FinishWeldJob
                    {
                        // Read
                        weldCopies           = Temporaries.weld.copies,

                        // Write
                        brushRenderData      = Temporaries.brushRenderData,
                        patchedRenderBuffers = Temporaries.patchedRenderBuffers,
                        hotspotCut           = Temporaries.hotspotCut,
                        weldMemory           = chiselLookupValues.weldMemory,
                        collapseMoves        = chiselLookupValues.collapseMoves,
                        verify               = OutputModelWeld.VerifyIncremental,
                        hotspotLayouts       = Temporaries.hotspotLayouts,
                        hotspotStageMemory   = chiselLookupValues.hotspotStageMemory
                    };
                    finishWeldJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var surfaceKindsJob = new SurfaceKindsJob
                    {
                        brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                        hotspotLayouts  = Temporaries.hotspotLayouts,
                        redo            = chiselLookupValues.hotspotStageMemory.redo.AsDeferredJobArray(),
                        slotOfBrush     = chiselLookupValues.hotspotStageMemory.slotOfBrush.AsDeferredJobArray(),
                        stageBrushes    = chiselLookupValues.hotspotStageMemory.brushes.AsDeferredJobArray()
                    };
                    surfaceKindsJob.Schedule(runInParallel, chiselLookupValues.hotspotStageMemory.redo, 16,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var prepareHotspotGroupsJob = new PrepareHotspotGroupsJob
                    {
                        // Read
                        hotspotTiles   = Temporaries.hotspotTiles,
                        hotspotLayouts = Temporaries.hotspotLayouts,
                        hotspotLinks   = Temporaries.hotspotLinks,
                        hotspotTileSides = Temporaries.hotspotTileSides,

                        // Write
                        brushRenderData      = Temporaries.brushRenderData,
                        hotspotCut           = Temporaries.hotspotCut,
                        hotspotFind          = Temporaries.hotspotFind,
                        hotspotGroupMemory   = chiselLookupValues.hotspotGroupMemory,
                        hotspotStageMemory   = chiselLookupValues.hotspotStageMemory
                    };
                    prepareHotspotGroupsJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var matchHotspotGroupsJob = new MatchHotspotGroupsJob
                    {
                        // Read
                        brushRenderData  = Temporaries.brushRenderData.AsDeferredJobArray(),
                        hotspotTiles     = Temporaries.hotspotTiles,
                        hotspotLayouts   = Temporaries.hotspotLayouts,
                        hotspotTileSides = Temporaries.hotspotTileSides,
                        bordersOf        = Temporaries.hotspotCut.bordersOf,
                        candidates       = Temporaries.hotspotFind.candidates,
                        unfold           = Temporaries.hotspotFind.unfold,
                        memberStart      = Temporaries.hotspotFind.memberStart,
                        memberOf         = Temporaries.hotspotFind.memberOf,
                        leads            = Temporaries.hotspotFind.leads,
                        inputs           = Temporaries.hotspotFind.inputs,
                        hotspotMatchCache = chiselLookupValues.hotspotMatchCache,

                        // Write
                        matches          = Temporaries.hotspotFind.matches.AsDeferredJobArray()
                    };
                    matchHotspotGroupsJob.Schedule(runInParallel, Temporaries.hotspotFind.matches, 1,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var planHotspotCutJob = new PlanHotspotCutJob
                    {
                        // Read
                        hotspotLayouts   = Temporaries.hotspotLayouts,
                        hotspotTileSides = Temporaries.hotspotTileSides,
                        hotspotVariants  = Temporaries.hotspotVariants,

                        // Write
                        brushRenderData = Temporaries.brushRenderData,
                        hotspotCutCache = chiselLookupValues.hotspotCutCache,
                        hotspotMatchCache = chiselLookupValues.hotspotMatchCache,
                        hotspotCut      = Temporaries.hotspotCut,
                        hotspotFind     = Temporaries.hotspotFind,
                        groupedBuffers  = chiselLookupValues.hotspotStageMemory.groupedBuffers
                    };
                    planHotspotCutJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var hotspotCutKeysJob = new HotspotCutKeysJob
                    {
                        brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                        groupOf         = Temporaries.hotspotCut.groupOfRef,
                        unfoldOf        = Temporaries.hotspotCut.unfoldOfRef,
                        bordersOf       = Temporaries.hotspotCut.bordersOf,
                        groupKeys       = Temporaries.hotspotCut.groupKeys.AsDeferredJobArray(),
                        globalKey       = Temporaries.hotspotCut.globalKey,
                        cached          = chiselLookupValues.hotspotCutCache.IsCreated,
                        brushKeys       = Temporaries.hotspotCut.brushKeys.AsDeferredJobArray(),
                        brushCuts       = Temporaries.hotspotCut.brushCuts.AsDeferredJobArray(),
                        slotOfBrush     = chiselLookupValues.hotspotStageMemory.slotOfBrush.AsDeferredJobArray(),
                        unchangedContent = chiselLookupValues.hotspotStageMemory.unchangedContent.AsDeferredJobArray(),
                        stageBrushes    = chiselLookupValues.hotspotStageMemory.brushes.AsDeferredJobArray(),
                        sectionedSurfaces = chiselLookupValues.hotspotStageMemory.sectionedSurfaces
                    };
                    hotspotCutKeysJob.Schedule(runInParallel, Temporaries.brushRenderData, 16,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var finishHotspotCutKeysJob = new FinishHotspotCutKeysJob
                    {
                        brushRenderData = Temporaries.brushRenderData,
                        hotspotCutCache = chiselLookupValues.hotspotCutCache,
                        hotspotCut      = Temporaries.hotspotCut
                    };
                    finishHotspotCutKeysJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var cutHotspotBrushesJob = new CutHotspotBrushesJob
                    {
                        // Read
                        brushRenderData  = Temporaries.brushRenderData.AsDeferredJobArray(),
                        hotspotLayouts   = Temporaries.hotspotLayouts,
                        hotspotTileSides = Temporaries.hotspotTileSides,
                        hotspotVariants  = Temporaries.hotspotVariants,
                        groupOf          = Temporaries.hotspotCut.groupOfRef,
                        unfoldOf         = Temporaries.hotspotCut.unfoldOfRef,
                        bordersOf        = Temporaries.hotspotCut.bordersOf,
                        groups           = Temporaries.hotspotCut.groups,
                        lines            = Temporaries.hotspotCut.lines,
                        halfPlanes       = Temporaries.hotspotCut.halfPlanes,
                        cells            = Temporaries.hotspotCut.cells,

                        // Write
                        work             = Temporaries.hotspotCut.work.AsDeferredJobArray()
                    };
                    cutHotspotBrushesJob.Schedule(runInParallel, Temporaries.hotspotCut.work, 1,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var finishHotspotCutJob = new FinishHotspotCutJob
                    {
                        // Read
                        work                 = Temporaries.hotspotCut.work,

                        // Write
                        brushRenderData      = Temporaries.brushRenderData,
                        patchedRenderBuffers = Temporaries.patchedRenderBuffers,
                        hotspotCutCache      = chiselLookupValues.hotspotCutCache
                    };
                    finishHotspotCutJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    // what the cuts added that doesn't change how anything looks, taken out again
                    {
                        var planReads  = JobHandles.Read(JobHandleType.decalVolumesJobHandle);
                        var planWrites = JobHandles.Write(JobHandleType.brushRenderDataJobHandle);
                        var planDependencies = JobExtensions.ResolveDependencies(ref planReads, ref planWrites);
                        var planned = MeshCleanupPlanJobs.Schedule(runInParallel, Temporaries.brushRenderData, chiselLookupValues.meshCleanupCache,
                                                                   chiselLookupValues.meshCleanupPlanMemory, Temporaries.meshCleanup, Temporaries.meshCleanupNeighbors, Temporaries.meshCleanupOutlineBrushes,
                                                                   Temporaries.meshCleanupOutlines, captureExact, planDependencies);
                        JobExtensions.RegisterNode(ref planReads, ref planWrites, planned);
                    }

                    var meshCleanupOutlinesJob = new MeshCleanupOutlinesJob
                    {
                        brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                        outlineBrushes  = Temporaries.meshCleanupOutlineBrushes.AsDeferredJobArray(),
                        outlines        = Temporaries.meshCleanupOutlines.AsDeferredJobArray()
                    };
                    meshCleanupOutlinesJob.Schedule(runInParallel, Temporaries.meshCleanupOutlineBrushes, 4,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var cleanMeshesJob = new CleanMeshesJob
                    {
                        brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                        neighbors      = Temporaries.meshCleanupNeighbors.AsDeferredJobArray(),
                        outlines        = Temporaries.meshCleanupOutlines.AsDeferredJobArray(),
                        meshCleanupCache = chiselLookupValues.meshCleanupCache,
                        work            = Temporaries.meshCleanup.AsDeferredJobArray()
                    };
                    cleanMeshesJob.Schedule(runInParallel, Temporaries.meshCleanup, 1,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    var finishMeshCleanupJob = new FinishMeshCleanupJob
                    {
                        work                 = Temporaries.meshCleanup,
                        brushRenderData      = Temporaries.brushRenderData,
                        patchedRenderBuffers = Temporaries.patchedRenderBuffers,
                        meshCleanupCache     = chiselLookupValues.meshCleanupCache,
                        outlines             = Temporaries.meshCleanupOutlines,
                        memory               = chiselLookupValues.meshCleanupPlanMemory
                    };
                    finishMeshCleanupJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    // the smoothed surfaces' normals, from the triangles as they are drawn
                    var smoothNormalsJob = new SmoothNormalsJob
                    {
                        normalSmoothingAngle = normalSmoothingAngle,
                        brushRenderData      = Temporaries.brushRenderData,
                        patchedRenderBuffers = Temporaries.patchedRenderBuffers
                    };
                    smoothNormalsJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                        JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                    // last: it copies the finished triangles. Once more after the last such decal is gone, to free what it kept
                    var anyTransparentCuts = chiselLookupValues.transparentCutDecals > 0;
                    if (anyTransparentCuts || chiselLookupValues.drewTransparentCuts)
                    {
                        var prepareTransparentCutsJob = new PrepareTransparentCutsJob
                        {
                            brushRenderData = Temporaries.brushRenderData,
                            transparentCutCache = chiselLookupValues.transparentCutCache,
                            work            = Temporaries.transparentCutWork
                        };
                        prepareTransparentCutsJob.Schedule(runInParallel,
                            JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                            JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                        var drawTransparentCutsJob = new DrawTransparentCutsJob
                        {
                            meshQueries     = Temporaries.meshQueries,
                            brushRenderData = Temporaries.brushRenderData.AsDeferredJobArray(),
                            work            = Temporaries.transparentCutWork.AsDeferredJobArray()
                        };
                        drawTransparentCutsJob.Schedule(runInParallel, Temporaries.transparentCutWork, 4,
                            JobHandles.Read(JobHandleType.meshQueriesJobHandle, JobHandleType.decalVolumesJobHandle),
                            JobHandles.Write(JobHandleType.brushRenderDataJobHandle));

                        var finishTransparentCutsJob = new FinishTransparentCutsJob
                        {
                            brushRenderData = Temporaries.brushRenderData,
                            transparentCutCache = chiselLookupValues.transparentCutCache,
                            work            = Temporaries.transparentCutWork
                        };
                        finishTransparentCutsJob.Schedule(runInParallel,
                            JobHandles.Read(JobHandleType.decalVolumesJobHandle),
                            JobHandles.Write(JobHandleType.brushRenderDataJobHandle));
                        chiselLookupValues.drewTransparentCuts = anyTransparentCuts;
                    }
                }
                #endregion

                #region Prepare sub sections
                using (kJob_PrepareSubSectionsProfilerMarker.Auto())
                {
                    // grouped again only where the brushes' buffers changed since the last update
                    const bool runInParallel = runInParallelDefault;
                    var sectionReads  = JobHandles.Read(JobHandleType.meshQueriesJobHandle, JobHandleType.brushRenderDataJobHandle);
                    var sectionWrites = JobHandles.Write(JobHandleType.subMeshSurfacesJobHandle);
                    var sectionDependencies = JobExtensions.ResolveDependencies(ref sectionReads, ref sectionWrites);
                    var grouped = MeshSectionJobs.Schedule(runInParallel, Temporaries.meshQueries, Temporaries.brushRenderData, lightmapAreaBudget,
                                                           chiselLookupValues.meshSectionMemory, Temporaries.subMeshSurfaces, defaultAllocator, sectionDependencies);
                    JobExtensions.RegisterNode(ref sectionReads, ref sectionWrites, grouped);
                }
                #endregion

                #region Sort surfaces
                using (kJob_SortSurfacesProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    // each query on its own; its transparent decals are sorted in its list
                    var describeReads  = JobHandles.Read(JobHandleType.meshQueriesJobHandle);
                    var describeWrites = JobHandles.Write(JobHandleType.subMeshSurfacesJobHandle, JobHandleType.subMeshDescriptionsJobHandle);
                    var describeDependencies = JobExtensions.ResolveDependencies(ref describeReads, ref describeWrites);
                    var described = SubMeshDescriptionJobs.Schedule(runInParallel, Temporaries.meshQueries, Temporaries.subMeshSurfaces,
                                                                    Temporaries.subMeshDescriptions, describeDependencies);
                    JobExtensions.RegisterNode(ref describeReads, ref describeWrites, described);

                    var gatherSurfacesJob = new GatherSurfacesJob
                    {
                        // Read / Write
                        subMeshDescriptions = Temporaries.subMeshDescriptions,

                        // Write
                        subMeshSections = Temporaries.vertexBufferContents.subMeshSections,
                    };
                    gatherSurfacesJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.subMeshDescriptionsJobHandle),
                        JobHandles.Write(
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle));
                }
                #endregion
                
                #region Generate mesh descriptions
                using (kJob_GenerateMeshDescriptionProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var generateMeshDescriptionJob = new GenerateMeshDescriptionJob
                    {
                        // Read
                        subMeshDescriptions = Temporaries.subMeshDescriptions,

                        // Read Write
                        meshDescriptions    = Temporaries.vertexBufferContents.meshDescriptions
                    };
                    generateMeshDescriptionJob.Schedule(runInParallel,
                        JobHandles.Read(JobHandleType.subMeshDescriptionsJobHandle),
                        JobHandles.Write(JobHandleType.vertexBufferContents_meshDescriptionsJobHandle));
                }
				#endregion


                #endregion
            }

            // Marks the sections whose mesh is made from the same as last time (Temporaries.reusedSections), remembers what each
            // was made from, and gives each render mesh the hash of what its lightmap layout is made from
            // (Temporaries.sectionLightmapHashes); returns how many are kept (FindReusedSectionHashesJob says which).
            int FindReusedSections(NativeParallelHashMap<RenderMeshKey, uint4> hashes, MeshSectionMemory memory)
            {
                var sections = Temporaries.vertexBufferContents.subMeshSections;
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.reusedSections, math.max(1, sections.Length), persistentAllocator);
                NativeCollectionHelpers.EnsureExactSizeAndClear(ref Temporaries.sectionLightmapHashes, math.max(1, sections.Length), persistentAllocator);
                using var reusedCount = new NativeReference<int>(Allocator.TempJob);
                using var sectionHashes = new NativeArray<uint4>(math.max(1, sections.Length), Allocator.TempJob);
                using var hashed        = new NativeArray<bool>(math.max(1, sections.Length), Allocator.TempJob);
                using var quickHashes   = new NativeArray<uint4>(math.max(1, sections.Length), Allocator.TempJob);
                using var quickHashed   = new NativeArray<bool>(math.max(1, sections.Length), Allocator.TempJob);
                using var differs       = new NativeArray<bool>(math.max(1, sections.Length), Allocator.TempJob);
                var hashing = new FindReusedSectionHashesJob
                {
                    sections              = sections,
                    descriptions          = Temporaries.subMeshDescriptions,
                    subMeshSurfaces       = Temporaries.subMeshSurfaces,
                    lightmapUVSettings    = lightmapUVSettings,
                    hasPreviousHashes               = hashes.IsCreated,
                    debugVisualizations   = DebugVisualizations,
                    queries               = memory.queries.AsArray(),
                    remembered            = memory.sectionHashes,
                    verify                = MeshSectionMemory.Verify,
                    sectionLightmapHashes = Temporaries.sectionLightmapHashes,
                    sectionHashes         = sectionHashes,
                    hashed                = hashed,
                    quickHashes           = quickHashes,
                    quickHashed           = quickHashed,
                    differs               = differs
                }.Schedule(sections.Length, 1);
                var remembering = new RememberSectionHashesJob
                {
                    sectionLightmapHashes = Temporaries.sectionLightmapHashes,
                    sectionHashes         = sectionHashes,
                    hashed                = hashed,
                    quickHashes           = quickHashes,
                    quickHashed           = quickHashed,
                    differs               = differs,
                    sectionCount          = sections.Length,
                    remembered            = memory.sectionHashes
                }.Schedule(hashing);
                new FindReusedSectionsJob
                {
                    sections      = sections,
                    descriptions  = Temporaries.subMeshDescriptions,
                    sectionHashes = sectionHashes,
                    hashed        = hashed,
                    hashes        = hashes,
                    reusedSections = Temporaries.reusedSections,
                    reusedCount          = reusedCount
                }.Schedule(remembering).Complete();
                return reusedCount.Value;
            }

            // The meshes of this update, once its sections are known: one per section, so as many are allocated as are used
            public void RunMeshCopyJobs()
            {
                var chiselLookupValues = ChiselTreeLookup.Value[this.tree];
                ref var brushMeshBlobs = ref ChiselMeshLookup.Value.brushMeshBlobCache;

                #region Store Results
				#region Create Meshes
				using (kMesh_AllocateWritableMeshDataProfilerMarker.Auto())
                {
                    // every section is a mesh of its own: a debug visualization, a render query's material (or a
                    // shadow-only query) or a physics material
                    JobHandles[JobHandleType.vertexBufferContents_subMeshSectionsJobHandle].writeBarrier.Complete();
                    JobHandles[JobHandleType.subMeshDescriptionsJobHandle].writeBarrier.Complete();
                    JobHandles[JobHandleType.subMeshSurfacesJobHandle].writeBarrier.Complete();
                    // a render mesh made from the same as last time is kept as it is
                    var reusedCount = FindReusedSections(chiselLookupValues.renderMeshHashes, chiselLookupValues.meshSectionMemory);
                    // and a debug visualization no draw mode shows is not made
                    var hiddenCount = 0;
                    var sections = Temporaries.vertexBufferContents.subMeshSections;
                    for (int i = 0; i < sections.Length; i++)
                    {
                        if (AssignMeshesJob.HiddenDebugVisualization(sections[i].meshQuery, DebugVisualizations))
                            hiddenCount++;
                    }
                    var meshAllocations = sections.Length - reusedCount - hiddenCount;

                    Temporaries.meshDataArray = UnityEngine.Mesh.AllocateWritableMeshData(meshAllocations);

                    for (int i = 0; i < meshAllocations; i++)
                        Temporaries.meshDatas.Add(Temporaries.meshDataArray[i]);
                }

				using (kJob_CopyToMeshesProfilerMarker.Auto())
                {
                    const bool runInParallel = runInParallelDefault;
                    var assignMeshesJob = new AssignMeshesJob
                    {
                        // Read
                        meshDescriptions = Temporaries.vertexBufferContents.meshDescriptions,
                        subMeshSections  = Temporaries.vertexBufferContents.subMeshSections,
                        meshDatas        = Temporaries.meshDatas,
                        reusedSections   = Temporaries.reusedSections,
                        debugVisualizations = DebugVisualizations,
                        sectionLightmapHashes = Temporaries.sectionLightmapHashes,

                        // Write
                        meshes           = Temporaries.vertexBufferContents.meshes,

						// Read / Write (allocate)
						meshUpdatesColliders          = Temporaries.meshUpdatesColliders,
						meshUpdatesRenderable         = Temporaries.meshUpdatesRenderables,
						meshUpdatesDebugVisualization = Temporaries.meshUpdatesDebugVisualizations,
						meshUpdatesReused             = Temporaries.meshUpdatesReused,
						meshUpdatesReusedColliders    = Temporaries.meshUpdatesReusedColliders,
						meshUpdatesReusedDebugVisualization = Temporaries.meshUpdatesReusedDebugVisualizations,
                    };
                    assignMeshesJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_meshDescriptionsJobHandle,
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.meshDatasJobHandle),
                        JobHandles.Write(
                            JobHandleType.vertexBufferContents_meshesJobHandle,
                            JobHandleType.debugHelperMeshesJobHandle,
                            JobHandleType.renderMeshesJobHandle,
                            JobHandleType.meshUpdatesJobHandle,
                            JobHandleType.colliderMeshUpdatesJobHandle));
                    
					var subMeshSource = new SubMeshSource
                    { 
						subMeshSurfaces     = Temporaries.subMeshSurfaces,    // PrepareSubSectionsJob   -> meshQueries / brushRenderData (FindBrushRenderBuffersJob)
						subMeshDescriptions = Temporaries.subMeshDescriptions, // SortSurfacesParallelJob -> meshQueries / subMeshSurfaces (PrepareSubSectionsJob)
						lightmapUVSettings  = lightmapUVSettings,
						paint               = Temporaries.paint
					};

                    // the render meshes made ready, then every surface of them copied at once
                    var prepareRenderablesJob = new PrepareRenderCopiesJob
					{
                        // Read
                        subMeshSource = subMeshSource,
                        descriptors   = Temporaries.vertexBufferContents.renderDescriptors,
						meshUpdates   = Temporaries.meshUpdatesRenderables,

                        // Write
                        meshDataArray = Temporaries.meshDataArray,
                        ranges        = Temporaries.renderCopyRanges,
                        chunks        = Temporaries.renderCopyChunks
                    };
                    prepareRenderablesJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.vertexBufferContents_renderDescriptorsJobHandle,
                            JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle,
                            JobHandleType.meshUpdatesJobHandle),
                        JobHandles.Write(JobHandleType.vertexBufferContents_meshesJobHandle));
                    var copyRenderablesJob = new RenderCopyRangesJob
					{
                        ranges        = Temporaries.renderCopyRanges.AsDeferredJobArray(),
                        chunks        = Temporaries.renderCopyChunks.AsDeferredJobArray(),
                        meshDataArray = Temporaries.meshDataArray,
                    };
                    copyRenderablesJob.Schedule(runInParallel, Temporaries.renderCopyChunks, 1,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.vertexBufferContents_renderDescriptorsJobHandle,
                            JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle,
                            JobHandleType.meshUpdatesJobHandle),
                        JobHandles.Write(JobHandleType.vertexBufferContents_meshesJobHandle));

                    var copyCollidersJob = new OutputCopyJob<ChiselOutputCollidable>
					{
                        // Read
                        subMeshSource = subMeshSource,
						descriptors   = Temporaries.vertexBufferContents.colliderDescriptors,
						meshUpdates   = Temporaries.meshUpdatesColliders,

                        // Read/Write
                        meshDataArray = Temporaries.meshDataArray,
                    };
                    copyCollidersJob.Schedule(runInParallel, Temporaries.meshUpdatesColliders, 1,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.vertexBufferContents_renderDescriptorsJobHandle,
                            JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle,
                            JobHandleType.meshUpdatesJobHandle),
                        JobHandles.Write(JobHandleType.vertexBufferContents_meshesJobHandle));

                    var copyDebugVisualizationJob = new OutputCopyJob<ChiselOutputDebugVisualizer>
					{
                        // Read
                        subMeshSource = subMeshSource,
                        descriptors   = Temporaries.vertexBufferContents.renderDescriptors,
						meshUpdates   = Temporaries.meshUpdatesDebugVisualizations,

                        // Read / Write
                        meshDataArray = Temporaries.meshDataArray,
                    };
                    copyDebugVisualizationJob.Schedule(runInParallel, Temporaries.meshUpdatesDebugVisualizations, 1,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.vertexBufferContents_renderDescriptorsJobHandle,
                            JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle,
                            JobHandleType.meshUpdatesJobHandle),
                        JobHandles.Write(JobHandleType.vertexBufferContents_meshesJobHandle));


					// Wireframe rendering

					JobHandle jobHandle3;
					{
						//using var requiredAllocatedNodes = new NativeList<CompactNodeID>(Allocator.TempJob);
						//using var outlineCount = new NativeReference<int>(Allocator.TempJob);

						var updateBrushOutlineJob = new UpdateBrushWireframeJob
						{
							// Read
							allUpdateBrushIndexOrders = Temporaries.allUpdateBrushIndexOrders.AsDeferredJobArray(),
							compactHierarchy          = CompactHierarchyManager.GetReadOnlyHierarchy(treeCompactNodeID),
							brushMeshBlobs            = brushMeshBlobs,

							// Write
							brushWireframeManager     = CompactHierarchyManager.BrushOutlineManager
						};
						jobHandle3 = updateBrushOutlineJob.Schedule(runInParallel,
							JobHandles.Read(
								JobHandleType.compactHierarchyJobHandle,
								JobHandleType.allUpdateBrushIndexOrdersJobHandle,
								JobHandleType.brushMeshBlobsLookupJobHandle),
							JobHandles.Write(
								JobHandleType.brushOutlineManagerJobHandle));
					}

					// Triangle lookups / selection

					JobHandle jobHandle1, jobHandle2;
					{
						var allocateVertexBuffersJob = new AllocateVertexBuffersJob
						{
							// Read
							subMeshSections = Temporaries.vertexBufferContents.subMeshSections,

							// Read / Write (allocate)
							subMeshTriangleLookups = Temporaries.vertexBufferContents.subMeshTriangleLookups
						};
						allocateVertexBuffersJob.Schedule(runInParallel,
							JobHandles.Read(
								JobHandleType.vertexBufferContents_subMeshSectionsJobHandle),
							JobHandles.Write(
								JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle));

						var renderTriangleBrushIndicesJob1 = new FindTriangleBrushIndicesJob
                        {
                            // Read
                            subMeshDescriptions = Temporaries.subMeshDescriptions,
                            subMeshSurfaces     = Temporaries.subMeshSurfaces,
                            meshUpdates         = Temporaries.meshUpdatesRenderables,
						    entityIDLookup      = CompactHierarchyManager.GetReadOnlyEntityIDLookup(),

						    // Read / Write
						    subMeshTriangleLookups = Temporaries.vertexBufferContents.subMeshTriangleLookups
					    };
                        jobHandle1 = renderTriangleBrushIndicesJob1.Schedule(runInParallel, Temporaries.meshUpdatesRenderables, 1,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.renderMeshesJobHandle,
                            JobHandleType.compactHierarchyJobHandle),   // entityIDLookup reads every hierarchy
                        JobHandles.Write(JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle));
                    
					    var renderTriangleBrushIndicesJob2 = new FindTriangleBrushIndicesJob
                        {
                            // Read
                            subMeshDescriptions = Temporaries.subMeshDescriptions,
                            subMeshSurfaces     = Temporaries.subMeshSurfaces,
                            meshUpdates         = Temporaries.meshUpdatesDebugVisualizations,
						    entityIDLookup    = CompactHierarchyManager.GetReadOnlyEntityIDLookup(),

						    // Read / Write
						    subMeshTriangleLookups = Temporaries.vertexBufferContents.subMeshTriangleLookups
					    };
                        jobHandle2 = renderTriangleBrushIndicesJob2.Schedule(runInParallel, Temporaries.meshUpdatesDebugVisualizations, 1,
                        JobHandles.Read(
                            JobHandleType.vertexBufferContents_subMeshSectionsJobHandle,
                            JobHandleType.subMeshDescriptionsJobHandle,
                            JobHandleType.subMeshSurfacesJobHandle,
                            JobHandleType.renderMeshesJobHandle,
                            JobHandleType.compactHierarchyJobHandle),   // entityIDLookup reads every hierarchy
                        JobHandles.Write(JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle));
                    }
					JobHandle.CombineDependencies(jobHandle1, jobHandle2, jobHandle3).Complete();
				}
				#endregion


				#region Store cached values back into cache (by node Index)
				using (kJob_StoreToCacheProfilerMarker.Auto())//*
                {
                    const bool runInParallel = runInParallelDefault;
                    var storeToCacheJob = new StoreToCacheJob
                    {
                        // Read
                        allTreeBrushIndexOrders   = Temporaries.allTreeBrushIndexOrders,
                        brushTreeSpaceBoundCache  = chiselLookupValues.brushTreeSpaceBoundCache,
                        brushRenderBufferCache    = chiselLookupValues.brushRenderBufferCache,

                        // Read / Write
                        brushRenderBufferLookup   = chiselLookupValues.brushRenderBufferLookup
                    };
                    storeToCacheJob.Schedule(runInParallel,
                        JobHandles.Read(
                            JobHandleType.allTreeBrushIndexOrdersJobHandle,
                            JobHandleType.brushTreeSpaceBoundCacheJobHandle,
                            JobHandleType.brushRenderBufferCacheJobHandle),
                        JobHandles.Write(JobHandleType.storeToCacheJobHandle));
                }
                #endregion

                #endregion
            }
             

            // Test instrumentation (ExactCSGCapture): waits for the exact CSG of this update, then keeps every brush's exact
            // planes and the exact output of the brushes it rebuilt.
            void StoreExactCapture()
            {
                JobHandles[JobHandleType.exactBrushCacheJobHandle].readWriteBarrier.Complete();
                JobHandles[JobHandleType.dataStream2JobHandle].readWriteBarrier.Complete();
                JobHandles[JobHandleType.allTreeBrushIndexOrdersJobHandle].readWriteBarrier.Complete();
                JobHandles[JobHandleType.compactHierarchyJobHandle].readWriteBarrier.Complete();

                ref var compactHierarchy = ref CompactHierarchyManager.GetHierarchy(treeCompactNodeID);
                var allTreeBrushIndexOrders = Temporaries.allTreeBrushIndexOrders;
                var nodeIDs = new NodeID[allTreeBrushIndexOrders.Length];
                for (int b = 0; b < nodeIDs.Length; b++)
                    nodeIDs[b] = compactHierarchy.GetNodeID(allTreeBrushIndexOrders[b].compactNodeID);
                ExactCSGCapture.Store(allTreeBrushIndexOrders, nodeIDs, ChiselTreeLookup.Value[this.tree].exactBrushCache,
                                      ExactCSGCapture.ReadParts(Temporaries.exactCapture));
            }

            public JobHandle PreMeshUpdateDispose()
            {
                var dependencies = JobHandleExtensions.CombineDependencies(
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.allBrushMeshIDsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.allUpdateBrushIndexOrdersJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIDValuesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.basePolygonCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushBrushIntersectionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesTouchedByBrushCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushRenderBufferCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushRenderDataJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.brushMeshBlobsLookupJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.hierarchyIDJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.hierarchyListJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushMeshLookupJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIntersectionsWithJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIntersectionsWithRangeJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesThatNeedIndirectUpdateJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushTreeSpaceBoundCacheJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.dataStream2JobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.meshQueriesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodeIDValueToNodeOrderArrayJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.routingTableCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.rebuildTreeBrushIndexOrdersJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.sectionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.subMeshSurfacesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.subMeshDescriptionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.treeSpaceVerticesCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.transformationCacheJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.brushesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodesJobHandle].writeBarrier, 
                                                    JobHandles[JobHandleType.storeToCacheJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.surfaceCountRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.compactTreeRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.needRemappingRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.transformTreeBrushIndicesListJobHandle].writeBarrier)
                                            );

                var chiselLookupValues = ChiselTreeLookup.Value[this.tree];
                // The jobs that read and write what the CSG worked in: once they are done, the blobs the caches let go of
                // are freed, and the containers are left to the tree's next update (FreeTemporaries)
                using var done = new JobHandleAccumulator(32, Allocator.Temp);
                done.Add(dependencies);
                done.Add(JobHandles[JobHandleType.dataStream2JobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushIntersectionsWithRangeJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushIntersectionsWithJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushMeshLookupJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.nodesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.allBrushMeshIDsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushRenderDataJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.nodeIDValueToNodeOrderArrayJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.allUpdateBrushIndexOrdersJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.rebuildTreeBrushIndexOrdersJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushesThatNeedIndirectUpdateJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.transformTreeBrushIndicesListJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.decalVolumesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.meshQueriesJobHandle].readWriteBarrier);
                // the sweep is kept with the tree: the next update waits for the jobs that read it
                done.Add(JobHandles[JobHandleType.brushBoundsSweepJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.exactBrushCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushBrushIntersectionsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.basePolygonCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.routingTableCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushRenderBufferCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.treeSpaceVerticesCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushesTouchedByBrushCacheJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.compactTreeRefJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.surfaceCountRefJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.needRemappingRefJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle].readWriteBarrier);
                done.Combine().Complete();

                if (Temporaries.exactCapture.IsCreated)
                {
                    if (captureExact)
                        StoreExactCapture();
                    Temporaries.exactCapture.Dispose();
                    Temporaries.exactCapture = default;
                }

                // freed on a worker: nothing waits for it but the tree's next update (FreeTemporaries)
                if (Temporaries.exactBrushDisposeList.IsCreated)
                {
                    scheduledFrees = new FreeCSGLeftoversJob
                    {
                        exactBrushes            = Temporaries.exactBrushDisposeList,
                        basePolygons            = Temporaries.basePolygonDisposeList,
                        renderBuffers           = Temporaries.brushRenderBufferDisposeList,
                        treeSpaceVertices       = Temporaries.treeSpaceVerticesDisposeList,
                        brushesTouchedByBrush   = Temporaries.brushesTouchedByBrushDisposeList,
                        brushBrushIntersections = Temporaries.brushBrushIntersections
                    }.Schedule();
                }

                if (Temporaries.exactCSGStats.IsCreated)
                {
                    for (int i = 0; i < Temporaries.exactCSGStats.Length && i < s_LastExactCSGStats.Length; i++)
                        s_LastExactCSGStats[i] += Temporaries.exactCSGStats[i];
                    Temporaries.exactCSGStats.ClearValues();
                }

				chiselLookupValues.lastJobHandle = default;
                return default;
            }

			public JobHandle FreeTemporaries(ref JobHandle finalJobHandle)
            {
                // Combine all JobHandles of all jobs to ensure that we wait for ALL of them to finish 
                // before we dispose of our temporaries.
                var dependencies = JobHandleExtensions.CombineDependencies(
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.allBrushMeshIDsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.allUpdateBrushIndexOrdersJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIDValuesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.basePolygonCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushBrushIntersectionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesTouchedByBrushCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushRenderBufferCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushRenderDataJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.brushMeshBlobsLookupJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.hierarchyIDJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.hierarchyListJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushMeshLookupJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIntersectionsWithJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushIntersectionsWithRangeJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesThatNeedIndirectUpdateHashMapJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushesThatNeedIndirectUpdateJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.brushTreeSpaceBoundCacheJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.dataStream2JobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.meshQueriesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodeIDValueToNodeOrderArrayJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.routingTableCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.rebuildTreeBrushIndexOrdersJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.sectionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.subMeshSurfacesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.subMeshDescriptionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.treeSpaceVerticesCacheJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.transformationCacheJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.transformTreeBrushIndicesListJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodesJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.storeToCacheJobHandle].writeBarrier,

                                                    JobHandles[JobHandleType.allTreeBrushIndexOrdersJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.meshUpdatesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.colliderMeshUpdatesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.debugHelperMeshesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.renderMeshesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.surfaceCountRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.nodeIDValueToNodeOrderOffsetRefJobHandle].writeBarrier),
                                                JobHandleExtensions.CombineDependencies(
                                                    JobHandles[JobHandleType.vertexBufferContents_renderDescriptorsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.vertexBufferContents_subMeshSectionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.vertexBufferContents_meshDescriptionsJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.vertexBufferContents_meshesJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.compactTreeRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.needRemappingRefJobHandle].writeBarrier,
                                                    JobHandles[JobHandleType.meshDatasJobHandle].writeBarrier)
                                        );

                // Technically not necessary, but Unity will complain about memory leaks that aren't there (jobs just haven't finished yet)
                dependencies.Complete(); 
                                            

                // We let the final JobHandle dependend on the dependencies, but not on the disposal, 
                // because we do not need to wait for the disposal of native collections do use our generated data
                finalJobHandle.AddDependency(dependencies);


                var chiselLookupValues = ChiselTreeLookup.Value[this.tree];
                // the weld's working copies are freed on a worker: nothing waits for it but the tree's next update
                var weldCleared = Temporaries.weld.work.IsCreated
                                ? new ClearWeldJob { state = Temporaries.weld }.Schedule(JobHandles[JobHandleType.brushRenderDataJobHandle].readWriteBarrier)
                                : default;

                using var done = new JobHandleAccumulator(24, Allocator.Temp);
                done.Add(JobHandles[JobHandleType.subMeshSurfacesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.brushRenderDataJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.contentsVolumeJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.allTreeBrushIndexOrdersJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.dataStream2JobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.colliderMeshUpdatesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.debugHelperMeshesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.renderMeshesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.meshDatasJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.subMeshDescriptionsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_renderDescriptorsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_colliderDescriptorsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_subMeshSectionsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_triangleBrushIndicesJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_meshDescriptionsJobHandle].readWriteBarrier);
                done.Add(JobHandles[JobHandleType.vertexBufferContents_meshesJobHandle].readWriteBarrier);
                done.Add(dependencies);
                done.Combine().Complete();

                // what the containers hold that is freed by this update, on a worker: the next one finds them empty
                var meshesCleared = Temporaries.meshCleanupOutlines.IsCreated
                                  ? new FreeMeshLeftoversJob
                                    {
                                        subMeshSurfaces      = Temporaries.subMeshSurfaces,
                                        patchedRenderBuffers = Temporaries.patchedRenderBuffers,
                                        meshCleanupOutlines  = Temporaries.meshCleanupOutlines,
                                        hotspotFind          = Temporaries.hotspotFind,
                                        vertexBufferContents = Temporaries.vertexBufferContents
                                    }.Schedule()
                                  : default;

                chiselLookupValues.lastJobHandle = JobHandle.CombineDependencies(weldCleared, meshesCleared, scheduledFrees);
                scheduledFrees = default;
                chiselLookupValues.updateTemporaries = Temporaries;
                Temporaries = default;
                return default;
            }
        }
    }
}
