using System;
using System.Linq;
using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Jobs;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using UnityEngine.Profiling;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;
using Unity.Entities;

namespace Chisel.Core
{
    public struct GeneratedNodeDefinition
    {
        public int              hierarchyIndex;         // index to the hierarchy (model) our node lives on
        public CompactNodeID    parentCompactNodeID;    // node ID of the parent of this node
        public int              siblingIndex;           // the sibling index of this node, relative to other children of our parent
        public CompactNodeID    compactNodeID;          // the node ID of this node

        public CSGOperationType operation;              // the type of CSG operation of this node
        public int              contents;               // the contents type of this node, when it is a brush
        public float4x4         transformation;         // the transformation of this node
        public int              brushMeshHash;          // the hash of the brush-mesh (which is also the ID we lookup meshes with) this node uses (if any)
        public int              geometryHash;           // its BrushMeshBlob.CalculateHashCodes geometryHash, when brushMeshHash is known
    }

    [BurstCompile(CompileSynchronously = true)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class GeneratorJobPoolManager : System.IDisposable
    {
        System.Collections.Generic.HashSet<IGeneratorJobPool> generatorPools = new();

        static GeneratorJobPoolManager s_Instance;
        public static GeneratorJobPoolManager Instance => (s_Instance ??= new GeneratorJobPoolManager());

        public static bool Register  (IGeneratorJobPool pool) { return Instance.generatorPools.Add(pool); }
        public static bool Unregister(IGeneratorJobPool pool) { return Instance.generatorPools.Remove(pool); }

#if UNITY_EDITOR
        [UnityEditor.InitializeOnLoadMethod]
        public static void Init()
        {
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload -= OnAssemblyReload;
            UnityEditor.AssemblyReloadEvents.beforeAssemblyReload += OnAssemblyReload;
            UnityEditor.EditorApplication.quitting -= OnAssemblyReload;
            UnityEditor.EditorApplication.quitting += OnAssemblyReload;
        }
         
        private static void OnAssemblyReload()
        {
            s_Instance?.Dispose();
            s_Instance = null;
        }
#endif

        [RuntimeInitializeOnLoadMethod(RuntimeInitializeLoadType.SubsystemRegistration)]
        static void ResetState()
        {
            if (s_Instance == null)
                return;
            foreach (var pool in s_Instance.generatorPools.ToArray())
            {
                pool.Dispose();
                Register(pool); // Dispose() unregistered it; registered again so the pool keeps running and its brushes get a mesh
                pool.AllocateOrClear();
            }
        }

        static JobHandle s_PreviousJobHandle = default;

        public static void Clear() 
        {
            s_PreviousJobHandle.Complete();
            var allGeneratorPools = Instance.generatorPools;
            foreach (var pool in allGeneratorPools)
                pool.AllocateOrClear();
        }

        [BurstCompile(CompileSynchronously = true)]
        struct ResizeTempListsJob : IJob
        {
            [NoAlias, ReadOnly] public NativeArray<int> totalCounts;

            [NoAlias, WriteOnly] public NativeList<GeneratedNodeDefinition>             generatedNodeDefinitions;
            [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushMeshBlob>>   brushMeshBlobs;

            public void Execute()
            {
                var totalCount = 0;
                for (int i = 0; i < totalCounts.Length; i++)
                    totalCount += totalCounts[i];
                generatedNodeDefinitions.Capacity = totalCount;
                brushMeshBlobs.Capacity = totalCount;
            }
        }

        const Allocator defaultAllocator = Allocator.TempJob;

		readonly static List<IGeneratorJobPool> s_GeneratorJobs = new List<IGeneratorJobPool>();

        public static JobHandle ScheduleJobs(bool runInParallel, JobHandle dependsOn = default)
        {
            var hierarchyList = CompactHierarchyManager.HierarchyList;

            var combinedJobHandle = (JobHandle)default;
            var allGeneratorPools = Instance.generatorPools;
            Profiler.BeginSample("GenPool_Generate");
            s_GeneratorJobs.Clear();
            foreach (var pool in allGeneratorPools)
            {
                if (pool.PrepareJobs())
                    s_GeneratorJobs.Add(pool);
            }
            // Flat depth-1 combine of each pool's generate handle, instead of a Combine(Combine(...)) chain
            // whose depth grew with the number of active generator pools.
            using var generateHandles = new JobHandleAccumulator(s_GeneratorJobs.Count, Allocator.Temp);
            foreach (var pool in s_GeneratorJobs)
                generateHandles.Add(pool.ScheduleGenerateJob(runInParallel, dependsOn));
            combinedJobHandle = generateHandles.Combine();
            Profiler.EndSample();

            NativeList<GeneratedNodeDefinition> generatedNodeDefinitions = default;
            NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshBlobs = default;
            NativeArray<int> totalCounts = default;
            var lastJobHandle = combinedJobHandle;
            var allocateJobHandle = default(JobHandle);
            try
            {
                Profiler.BeginSample("GenPool_UpdateHierarchy");
                totalCounts = new NativeArray<int>(s_GeneratorJobs.Count, defaultAllocator);
                int index = 0;
                foreach (var pool in s_GeneratorJobs)
                {
                    lastJobHandle = pool.ScheduleUpdateHierarchyJob(runInParallel, lastJobHandle, index, totalCounts);
                    index++;
                }
                Profiler.EndSample();

                Profiler.BeginSample("GenPool_Allocator"); 
                generatedNodeDefinitions    = new NativeList<GeneratedNodeDefinition>(defaultAllocator);
                brushMeshBlobs              = new NativeList<BlobAssetReference<BrushMeshBlob>>(defaultAllocator);
                var resizeTempLists = new ResizeTempListsJob
                {
                    // Read
                    totalCounts                 = totalCounts,

                    // Read / Write
                    generatedNodeDefinitions    = generatedNodeDefinitions,
                    brushMeshBlobs              = brushMeshBlobs
                };
                allocateJobHandle = resizeTempLists.Schedule(runInParallel, lastJobHandle);
                Profiler.EndSample();
            
                Profiler.BeginSample("GenPool_Complete");
                allocateJobHandle.Complete();
                Profiler.EndSample();

                Profiler.BeginSample("GenPool_Schedule");
                lastJobHandle = default;
                // Flat depth-1 combine of allocate + each pool's initialize handle.
                using var initHandles = new JobHandleAccumulator(s_GeneratorJobs.Count + 1, Allocator.Temp);
                initHandles.Add(allocateJobHandle);
                foreach (var pool in s_GeneratorJobs)
                {
                    var scheduleJobHandle = pool.ScheduleInitializeArraysJob(runInParallel, 
                                                                             // Read
                                                                             hierarchyList, 
                                                                             // Write
                                                                             generatedNodeDefinitions,
                                                                             brushMeshBlobs,
                                                                             // Dependency
                                                                             JobHandle.CombineDependencies(allocateJobHandle, lastJobHandle));
                    lastJobHandle = scheduleJobHandle;
                    initHandles.Add(scheduleJobHandle);
                }
                combinedJobHandle = initHandles.Combine();

                lastJobHandle = JobHandle.CombineDependencies(allocateJobHandle, combinedJobHandle);
                lastJobHandle = BrushMeshManager.ScheduleBrushRegistration(runInParallel, brushMeshBlobs, generatedNodeDefinitions, lastJobHandle);
                lastJobHandle = ScheduleAssignMeshesJob(runInParallel, hierarchyList, generatedNodeDefinitions, lastJobHandle);
                s_PreviousJobHandle = lastJobHandle;
                Profiler.EndSample();
            }
            finally
            {
                Profiler.BeginSample("GenPool_Dispose");
                var totalCountsDisposeJobHandle                 = totalCounts.Dispose(allocateJobHandle);
                totalCounts = default;
                
                var generatedNodeDefinitionsDisposeJobHandle    = generatedNodeDefinitions.Dispose(lastJobHandle);
                generatedNodeDefinitions = default;
                
                var brushMeshBlobsDisposeJobHandle              = brushMeshBlobs.Dispose(lastJobHandle);
                brushMeshBlobs = default;
                
                var allDisposes = JobHandle.CombineDependencies(totalCountsDisposeJobHandle,
                                                                generatedNodeDefinitionsDisposeJobHandle,
                                                                brushMeshBlobsDisposeJobHandle);
				lastJobHandle = JobHandle.CombineDependencies(allDisposes, lastJobHandle);
				s_PreviousJobHandle = lastJobHandle;

				Profiler.EndSample();
            }

            return lastJobHandle;
        }
        
        [BurstCompile(CompileSynchronously = true)]
        struct HierarchySortJob : IJob
        {
            [NoAlias] public NativeList<GeneratedNodeDefinition>    generatedNodeDefinitions;

            struct GeneratedNodeDefinitionSorter : IComparer<GeneratedNodeDefinition>
            {
                public readonly int Compare(GeneratedNodeDefinition x, GeneratedNodeDefinition y)
                {
                    var x_hierarchyID = x.hierarchyIndex;
                    var y_hierarchyID = y.hierarchyIndex;

                    if (x_hierarchyID != y_hierarchyID)
                        return x_hierarchyID - y_hierarchyID;
                    
                    var x_parentCompactNodeID = x.parentCompactNodeID.slotIndex.index;
                    var y_parentCompactNodeID = y.parentCompactNodeID.slotIndex.index;
                    if (x_parentCompactNodeID != y_parentCompactNodeID)
                        return x_parentCompactNodeID - y_parentCompactNodeID;

                    var x_siblingIndex = x.siblingIndex;
                    var y_siblingIndex = y.siblingIndex;
                    if (x_siblingIndex != y_siblingIndex)
                        return x_siblingIndex - y_siblingIndex;

                    var x_compactNodeID = x.compactNodeID.slotIndex.index;
                    var y_compactNodeID = y.compactNodeID.slotIndex.index;
                    if (x_compactNodeID != y_compactNodeID)
                        return x_compactNodeID - y_compactNodeID;
                    return 0;
                }
            }

			readonly static GeneratedNodeDefinitionSorter kGeneratedNodeDefinitionSorter = new();

            public void Execute()
            {
                generatedNodeDefinitions.Sort(kGeneratedNodeDefinitionSorter);
            }
        }


        [BurstCompile(CompileSynchronously = true)]
        unsafe struct AssignMeshesJob : IJob
        {          
            public void InitializeLookups()
            {
                hierarchyIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.HierarchyIDLookup);
                nodeIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.NodeIDLookup);
                nodesLookup = CompactHierarchyManager.Nodes;
            }

            // Read
            [NoAlias, ReadOnly] public NativeList<GeneratedNodeDefinition>      generatedNodeDefinitions;

            // Read/Write
            [NoAlias] public PointerReference<SlotIndexMap>                        hierarchyIDLookupRef;
            [NativeDisableUnsafePtrRestriction, NoAlias] public SlotIndexMap*      hierarchyIDLookupPtr;
            [NativeDisableUnsafePtrRestriction, NoAlias] public SlotIndexMap*      nodeIDLookupPtr;
            [NoAlias] public NativeList<CompactNodeID>                          nodesLookup;
            [NoAlias] public NativeList<CompactHierarchy>                       hierarchyList;
            [NativeDisableContainerSafetyRestriction]
            [NoAlias] public NativeParallelHashMap<int, RefCountedBrushMeshBlob>        brushMeshBlobCache;
             
            public void Execute()
            {
                if (!generatedNodeDefinitions.IsCreated)
                    return;

                ref var hierarchyIDLookup   = ref hierarchyIDLookupRef.Value;// UnsafeUtility.AsRef<IDManager>(hierarchyIDLookupPtr);
                //ref var hierarchyIDLookup   = ref UnsafeUtility.AsRef<IDManager>(hierarchyIDLookupPtr);
                ref var nodeIDLookup        = ref UnsafeUtility.AsRef<SlotIndexMap>(nodeIDLookupPtr);

                var hierarchyListPtr = (CompactHierarchy*)hierarchyList.GetUnsafePtr();
                for (int index = 0; index < generatedNodeDefinitions.Length; index++)
                {
                    if (index >= generatedNodeDefinitions.Length)
                        throw new Exception($"index {index} >= generatedNodeDefinitions.Length {generatedNodeDefinitions.Length}");

                    var hierarchyIndex  = generatedNodeDefinitions[index].hierarchyIndex;
                    var compactNodeID   = generatedNodeDefinitions[index].compactNodeID;
                    var transformation  = generatedNodeDefinitions[index].transformation;
                    var operation       = generatedNodeDefinitions[index].operation;
                    var contents        = generatedNodeDefinitions[index].contents;
                    var brushMeshHash   = generatedNodeDefinitions[index].brushMeshHash;

                    ref var compactHierarchy = ref hierarchyListPtr[hierarchyIndex];
                    compactHierarchy.SetState(compactNodeID, brushMeshBlobCache, brushMeshHash, operation, contents, transformation);
                    // the node holds its own reference now
                    BrushMeshManager.ReleaseReference(ref brushMeshBlobCache, brushMeshHash);
                    compactHierarchy.SetTreeDirty(); 
                } 

                // Reverse order so that we don't move nodes around when they're already in order (which is the fast path)
                for (int index = generatedNodeDefinitions.Length - 1; index >= 0; index--)
                {
                    if (index >= generatedNodeDefinitions.Length)
                        throw new Exception($"index {index} >= generatedNodeDefinitions.Length {generatedNodeDefinitions.Length}");

                    var hierarchyIndex      = generatedNodeDefinitions[index].hierarchyIndex;
                    var parentCompactNodeID = generatedNodeDefinitions[index].parentCompactNodeID; 
                    var compactNodeID       = generatedNodeDefinitions[index].compactNodeID;
                    var siblingIndex        = generatedNodeDefinitions[index].siblingIndex;
                    // a node not in the hierarchy yet (a brush made under an inactive object) has no place to keep
                    if (siblingIndex < 0)
                        continue;

                    ref var compactHierarchy = ref hierarchyListPtr[hierarchyIndex];
                    compactHierarchy.AttachToParentAt(ref hierarchyIDLookup, hierarchyList, ref nodeIDLookup, nodesLookup, parentCompactNodeID, siblingIndex, compactNodeID);
                }
            }
        }

        static JobHandle ScheduleAssignMeshesJob(bool                                runInParallel, 
                                                 NativeList<CompactHierarchy>        hierarchyList,
                                                 NativeList<GeneratedNodeDefinition> generatedNodeDefinitions,
                                                 JobHandle                           dependsOn)
        {
            var sortJob             = new HierarchySortJob { generatedNodeDefinitions = generatedNodeDefinitions };
            var sortJobHandle       = sortJob.Schedule(runInParallel, dependsOn);
            var brushMeshBlobCache  = ChiselMeshLookup.Value.brushMeshBlobCache;
            var assignJob = new AssignMeshesJob
            {
                // Read
                generatedNodeDefinitions = generatedNodeDefinitions,

                // Read/Write
                hierarchyIDLookupRef     = new PointerReference<SlotIndexMap>(ref CompactHierarchyManager.HierarchyIDLookup),
                hierarchyList            = hierarchyList,
                brushMeshBlobCache       = brushMeshBlobCache
            };
            assignJob.InitializeLookups(); 
            return assignJob.Schedule(runInParallel, sortJobHandle);
        }

        public void Dispose()
		{
			// Confirmed to be called
			if (generatorPools == null)
                return;

            var allGeneratorPools = generatorPools.ToArray();
            for (int i = allGeneratorPools.Length - 1; i >= 0; i--)
            { 
                try 
                { 
                    allGeneratorPools[i].Dispose(); 
                    allGeneratorPools[i] = default; 
                }
                catch (System.Exception ex)
                {
                    Debug.LogException(ex);
                }
            }
             
			generatorPools.Clear();
            generatorPools = null;
        }
    }

    public interface IGeneratorJobPool : System.IDisposable
    {
        void AllocateOrClear();
        /// <summary>Completes what it scheduled before and drops the generators whose nodes are gone: true when it has any
        /// left to build (ScheduleGenerateJob). Every pool does this before any schedules its jobs, which can read the
        /// hierarchy this reads</summary>
        bool PrepareJobs();
        JobHandle ScheduleGenerateJob(bool runInParallel, JobHandle dependsOn);
        JobHandle ScheduleUpdateHierarchyJob(bool runInParallel, JobHandle dependsOn, int index, NativeArray<int> totalCounts);
        JobHandle ScheduleInitializeArraysJob(bool runInParallel, 
                                              [NoAlias, ReadOnly] NativeList<CompactHierarchy>                    inHierarchyList, 
                                              [NoAlias, WriteOnly] NativeList<GeneratedNodeDefinition>            outGeneratedNodeDefinitions,
                                              [NoAlias, WriteOnly] NativeList<BlobAssetReference<BrushMeshBlob>>  outBrushMeshBlobs,
                                              JobHandle dependsOn);
    }

    [BurstCompile(CompileSynchronously = true)]
    struct CreateBrushesJob<Generator> : IJobParallelForDefer
        where Generator : unmanaged, IBrushGenerator
    {
        [NoAlias, ReadOnly] public NativeList<Generator> generators;
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<InternalChiselSurfaceArray>> surfaceArrays;

        [NativeDisableParallelForRestriction]
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes;

        public void Execute(int index)
        {
            if (!surfaceArrays.IsCreated ||
                !surfaceArrays[index].IsCreated)
            {
                brushMeshes[index] = default;
                return;
            }

            brushMeshes[index] = generators[index].GenerateMesh(surfaceArrays[index]);
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct UpdateHierarchyJob : IJob
    {
        [NoAlias, ReadOnly] public NativeList<NodeID> generatorNodes;
        [NoAlias, ReadOnly] public int index;
        [NoAlias, WriteOnly] public NativeArray<int> totalCounts;

        public void Execute()
        {
            totalCounts[index] = generatorNodes.Length;
        }
    }

    [BurstCompile(CompileSynchronously = true)] 
    unsafe struct InitializeArraysJob : IJob
    {
        public void InitializeLookups()
        {
            hierarchyIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.HierarchyIDLookup);
            nodeIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.NodeIDLookup);
            nodesLookup = CompactHierarchyManager.Nodes;
        }

        // Read
        [NativeDisableUnsafePtrRestriction, NoAlias, ReadOnly] public SlotIndexMap*    hierarchyIDLookupPtr;
        [NativeDisableUnsafePtrRestriction, NoAlias, ReadOnly] public SlotIndexMap*    nodeIDLookupPtr;
        [NoAlias, ReadOnly] public NativeList<CompactNodeID>                        nodesLookup;

        [NoAlias, ReadOnly] public NativeList<NodeID>                             nodes;
        [NoAlias, ReadOnly] public NativeList<CompactHierarchy>                   hierarchyList;
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<BrushMeshBlob>>  brushMeshes;

        // Write
        [NoAlias, WriteOnly] public NativeList<GeneratedNodeDefinition>.ParallelWriter            generatedNodeDefinitions;
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushMeshBlob>>.ParallelWriter  brushMeshBlobs;

        public void Execute()
        {
            ref var hierarchyIDLookup = ref UnsafeUtility.AsRef<SlotIndexMap>(hierarchyIDLookupPtr);
            ref var nodeIDLookup = ref UnsafeUtility.AsRef<SlotIndexMap>(nodeIDLookupPtr);
            var hierarchyListPtr = (CompactHierarchy*)hierarchyList.GetUnsafeReadOnlyPtr();
            for (int i = 0; i < nodes.Length; i++) 
            {
                var nodeID              = nodes[i];
                var compactNodeID       = CompactHierarchyManager.GetCompactNodeIDNoError(ref nodeIDLookup, nodesLookup, nodeID);
                var hierarchyIndex      = CompactHierarchyManager.GetHierarchyIndexUnsafe(ref hierarchyIDLookup, compactNodeID);
                var transformation      = hierarchyListPtr[hierarchyIndex].GetLocalTransformation(compactNodeID);
                var operation           = hierarchyListPtr[hierarchyIndex].GetOperation(compactNodeID);
                var contents            = hierarchyListPtr[hierarchyIndex].GetContents(compactNodeID);
                var parentCompactNodeID = hierarchyListPtr[hierarchyIndex].ParentOf(compactNodeID);
                var siblingIndex        = hierarchyListPtr[hierarchyIndex].SiblingIndexOf(compactNodeID);
                var brushMeshBlob       = brushMeshes[i];

                generatedNodeDefinitions.AddNoResize(new GeneratedNodeDefinition
                {
                    parentCompactNodeID = parentCompactNodeID,
                    compactNodeID       = compactNodeID,
                    hierarchyIndex      = hierarchyIndex,
                    siblingIndex        = siblingIndex,
                    operation           = operation,
                    contents            = contents,
                    transformation      = transformation
                });
                brushMeshBlobs.AddNoResize(brushMeshBlob);
            }
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public class GeneratorBrushJobPool<Generator> : IGeneratorJobPool
        where Generator : unmanaged, IBrushGenerator
    {
        NativeList<Generator>                                      generators;
        NativeList<BlobAssetReference<BrushMeshBlob>>              brushMeshes;
        NativeList<BlobAssetReference<InternalChiselSurfaceArray>> surfaceArrays;
        NativeList<NodeID>                                         generatorNodes;

        JobHandle updateHierarchyJobHandle = default;
        JobHandle initializeArraysJobHandle = default;
        JobHandle previousJobHandle = default;
        
        public GeneratorBrushJobPool() { GeneratorJobPoolManager.Register(this); }

        public void AllocateOrClear()
        {
            updateHierarchyJobHandle.Complete();
            updateHierarchyJobHandle = default;
            initializeArraysJobHandle.Complete();
            initializeArraysJobHandle = default;
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;
            
            if (generators    .IsCreated) generators    .Clear(); else generators     = new NativeList<Generator>(Allocator.Persistent); // Confirmed to be disposed
			if (brushMeshes   .IsCreated) brushMeshes   .Clear(); else brushMeshes    = new NativeList<BlobAssetReference<BrushMeshBlob>>(Allocator.Persistent); // Confirmed to be disposed
			if (surfaceArrays .IsCreated) surfaceArrays .Clear(); else surfaceArrays  = new NativeList<BlobAssetReference<InternalChiselSurfaceArray>>(Allocator.Persistent); // Confirmed to be disposed
			if (generatorNodes.IsCreated) generatorNodes.Clear(); else generatorNodes = new NativeList<NodeID>(Allocator.Persistent); // Confirmed to be disposed
		}

		public void Dispose()
		{
			// Confirmed to be called ChiselBox/ChiselSphere
			GeneratorJobPoolManager.Unregister(this);
            if (generators    .IsCreated) generators    .Dispose();
            if (brushMeshes   .IsCreated) brushMeshes   .Dispose();
            if (surfaceArrays .IsCreated) surfaceArrays .DisposeDeep();
            if (generatorNodes.IsCreated) generatorNodes.Dispose();

			generators = default;
			brushMeshes = default;
			surfaceArrays = default;
            generatorNodes = default;
        }

        public bool PrepareJobs()
        {
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;

            if (!generatorNodes.IsCreated)
                return false;

            for (int i = generatorNodes.Length - 1; i >= 0; i--)
            {
                var nodeID = generatorNodes[i];
                if (surfaceArrays[i].IsCreated &&
                    CompactHierarchyManager.IsValidNodeID(nodeID) &&
                    CompactHierarchyManager.GetTypeOfNode(nodeID) == CSGNodeType.Brush)
                    continue;

                if (surfaceArrays[i].IsCreated)
                    surfaceArrays[i].Dispose();
                surfaceArrays.RemoveAt(i);
                generators        .RemoveAt(i);
                generatorNodes    .RemoveAt(i);
            }
            return generatorNodes.Length > 0;
        }

        public void ScheduleUpdate(CSGTreeNode generatorNode, Generator settings, BlobAssetReference<InternalChiselSurfaceArray> surfaceArray)
        {
            if (!generatorNodes.IsCreated)
                AllocateOrClear();

            if (!surfaceArray.IsCreated)
                return;

            var nodeID = generatorNode.nodeID;
            var index = generatorNodes.IndexOf(nodeID);
            if (index != -1)
            {
                if (surfaceArrays[index].IsCreated)
                    surfaceArrays[index].Dispose();

                surfaceArrays [index] = surfaceArray;
                generators    [index] = settings;
                generatorNodes[index] = nodeID;
            } else
            { 
                surfaceArrays .Add(surfaceArray);
                generators    .Add(settings);
                generatorNodes.Add(nodeID); 
            }
        }

        public JobHandle ScheduleGenerateJob(bool runInParallel, JobHandle dependsOn = default)
        {
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;

            // after PrepareJobs
            if (!generatorNodes.IsCreated)
                return dependsOn;

            if (generatorNodes.Length == 0)
                return dependsOn;

            brushMeshes.Clear();
            brushMeshes.Resize(generators.Length, NativeArrayOptions.ClearMemory);
            var job = new CreateBrushesJob<Generator>
            {
                // read
                generators    = generators,
                surfaceArrays = surfaceArrays,

                // write
                brushMeshes   = brushMeshes
            };
            var createJobHandle = job.Schedule(runInParallel, generators, 8, dependsOn);
            var surfaceDeepDisposeJobHandle = surfaceArrays.DisposeDeep(createJobHandle);
            var generatorsDisposeJobHandle = generators.Dispose(createJobHandle);
            generators = default;
            surfaceArrays = default;
            return JobHandleExtensions.CombineDependencies(createJobHandle, surfaceDeepDisposeJobHandle, generatorsDisposeJobHandle);
        }
         
        public JobHandle ScheduleUpdateHierarchyJob(bool runInParallel, JobHandle dependsOn, int index, NativeArray<int> totalCounts)
        {
            var updateHierarchyJob = new UpdateHierarchyJob
            {
                generatorNodes  = generatorNodes,
                index           = index,
                totalCounts     = totalCounts
            };
            updateHierarchyJobHandle = updateHierarchyJob.Schedule(runInParallel, dependsOn);
            return updateHierarchyJobHandle;
        }

        public JobHandle ScheduleInitializeArraysJob(bool runInParallel, 
                                                     [NoAlias, ReadOnly] NativeList<CompactHierarchy> hierarchyList, 
                                                     [NoAlias, WriteOnly] NativeList<GeneratedNodeDefinition> generatedNodeDefinitions,
                                                     [NoAlias, WriteOnly] NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshBlobs,
                                                     JobHandle dependsOn)
        {
            var initializeArraysJob = new InitializeArraysJob
            {
                // Read
                nodes                    = generatorNodes,
                brushMeshes              = brushMeshes,
                hierarchyList            = hierarchyList,

                // Write
                generatedNodeDefinitions = generatedNodeDefinitions.AsParallelWriter(),
                brushMeshBlobs           = brushMeshBlobs.AsParallelWriter()
            };
            initializeArraysJob.InitializeLookups();
            initializeArraysJobHandle = initializeArraysJob.Schedule(runInParallel, dependsOn);
            var combinedJobHandle = JobHandleExtensions.CombineDependencies(
                                        initializeArraysJobHandle,
                                        generatorNodes.Dispose(initializeArraysJobHandle),
                                        brushMeshes.Dispose(initializeArraysJobHandle));
            generatorNodes = default;
            brushMeshes = default;
            return combinedJobHandle;
        }
    }
    
    // Makes each generator ready to build: in batches (IBranchGenerator.PrepareBatches), or all at once, its nodes counted.
    // (how many batches, how many nodes when built at once)
    [BurstCompile(CompileSynchronously = true)]
    public unsafe struct BranchPrepareAndCountBrushesJob<Generator> : IJobParallelForDefer
        where Generator : unmanaged, IBranchGenerator
    {
        [NativeDisableUnsafePtrRestriction]
        [NoAlias] public UnsafeList<Generator>*     settings;
        [NoAlias, ReadOnly] public NativeList<Generator>      generators; // required because it's used for the count of IJobParallelForDefer
        [NativeDisableParallelForRestriction]
        [NoAlias, WriteOnly] public NativeArray<int2> prepared;

        public void Execute(int index)
        {
            ref var setting = ref settings->ElementAt(index);
            var batchCount = setting.PrepareBatches();
            prepared[index] = new int2(batchCount, batchCount > 0 ? 0 : setting.PrepareAndCountRequiredBrushMeshes());
        }
    }

    // Lists the batches the generators are built in, (generator, batch), batch -1 for a generator built all at once, each
    // with a list for the nodes it builds (BranchCreateBrushesJob); and for each generator its batches (first, how many)
    [BurstCompile(CompileSynchronously = true)]
    struct BranchListBatchesJob : IJob
    {
        [NoAlias, ReadOnly] public NativeArray<int2>                    prepared;
        [NoAlias, WriteOnly] public NativeArray<int2>                   generatorBatches;
        [NoAlias] public NativeList<int2>                               batches;
        [NoAlias] public NativeList<UnsafeList<GeneratedNode>>          batchNodes;

        public void Execute()
        {
            batches.Clear();
            for (int i = 0; i < prepared.Length; i++)
            {
                var first = batches.Length;
                if (prepared[i].x > 0)
                {
                    for (int b = 0; b < prepared[i].x; b++)
                        batches.Add(new int2(i, b));
                } else
                if (prepared[i].y > 0)
                    batches.Add(new int2(i, -1));
                generatorBatches[i] = new int2(first, batches.Length - first);
            }
            batchNodes.Clear();
            batchNodes.Resize(batches.Length, NativeArrayOptions.ClearMemory);
        }
    }

    // Builds a batch of a generator's nodes (BranchListBatchesJob) into its own list, at the same time as the other batches.
    // A batch that fails marks its generator failed; one that didn't finish has no list (BranchAllocateBrushesJob)
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct BranchCreateBrushesJob<Generator> : IJobParallelForDefer
        where Generator : unmanaged, IBranchGenerator
    {
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<InternalChiselSurfaceArray>> surfaceArrays;
        [NoAlias, ReadOnly] public NativeList<int2>     batches; // also the count of IJobParallelForDefer
        [NoAlias, ReadOnly] public NativeArray<int2>    prepared;

        [NativeDisableUnsafePtrRestriction]
        [NoAlias, ReadOnly] public UnsafeList<Generator>* settings;

        // each batch writes only its own
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<UnsafeList<GeneratedNode>> batchNodes;
        [NativeDisableParallelForRestriction]
        [NoAlias, WriteOnly] public NativeArray<int>    failed;

        public void Execute(int index)
        {
            var batch     = batches[index];
            var generator = batch.x;
            var built     = false;
            // what is built is kept to be let go of with the rest when the generator fails, but not what GenerateNodes
            // made before it failed: that is its own
            var keep      = false;
            var nodes     = new NativeList<GeneratedNode>(Allocator.Temp);
            if (surfaceArrays[generator].IsCreated)
            {
                ref var setting = ref settings->ElementAt(generator);
                if (batch.y >= 0)
                {
                    keep  = true;
                    built = setting.GenerateBatch(batch.y, surfaceArrays[generator], nodes);
                } else
                {
                    var count = prepared[generator].y;
                    nodes.Resize(count, NativeArrayOptions.ClearMemory);
                    keep  = setting.GenerateNodes(surfaceArrays[generator], nodes);
                    Debug.Assert(!keep || nodes.Length == count);
                    built = keep && nodes.Length == count;
                }
            }
            var list = new UnsafeList<GeneratedNode>(keep ? nodes.Length : 0, Allocator.Persistent);
            if (keep)
                list.AddRange(nodes.GetUnsafeReadOnlyPtr(), nodes.Length);
            nodes.Dispose();
            batchNodes[index] = list;
            if (!built)
                failed[generator] = 1;
        }
    }

    // Gives each generator its range of the generated nodes, room for what all its batches built (BranchCreateBrushesJob),
    // none when one of them failed
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct BranchAllocateBrushesJob : IJob
    {
        [NoAlias, ReadOnly] public NativeArray<int2>                    generatorBatches;
        [NoAlias, ReadOnly] public NativeList<UnsafeList<GeneratedNode>> batchNodes;
        [NoAlias] public NativeArray<int>                               failed;
        [NativeDisableUnsafePtrRestriction]
        [NoAlias, WriteOnly] public UnsafeList<Range>*                  ranges;
        [NoAlias] public NativeList<GeneratedNode>                      generatedNodes;
        [NoAlias] public NativeList<int2>                               generatedHashes;

        public void Execute()
        {
            var total = 0;
            for (int i = 0; i < generatorBatches.Length; i++)
            {
                var length    = 0;
                var batchesOf = generatorBatches[i];
                for (int b = batchesOf.x; b < batchesOf.x + batchesOf.y; b++)
                {
                    if (!batchNodes[b].IsCreated)
                        failed[i] = 1;
                    length += batchNodes[b].Length;
                }
                if (failed[i] != 0)
                    length = 0;
                (*ranges)[i] = new Range { start = total, end = total + length };
                total += length;
            }
            generatedNodes.Clear();
            generatedNodes.Resize(total, NativeArrayOptions.ClearMemory);
            generatedHashes.Clear();
            generatedHashes.Resize(total, NativeArrayOptions.ClearMemory);
        }
    }

    // Where a generator's branch is in the hierarchy
    struct GeneratorBranch
    {
        public CompactNodeID    compactNodeID;
        public int              hierarchyIndex;
    }

    // How many children a generator's branch had before it was built again, and which of them the meshes built for it
    // keep (GeneratedNodeMatching): (index of the child, index of the mesh)
    struct BranchMatches
    {
        public int              childCount;
        public UnsafeList<int2> matches;
    }

    // After all batches of a generator are built (BranchCreateBrushesJob): puts their nodes in its range, hides the faces its
    // brushes have against each other, hashes their meshes and matches them with the brushes its branch has
    // (BranchMatches), or, when a batch failed, lets go of what they built. Disposes the generator and the batches' lists
    // either way. The hierarchy isn't changed while this runs: it is changed after all generators are built
    // (UpdateHierarchyJob)
    [BurstCompile(CompileSynchronously = true)]
    unsafe struct BranchFinishBrushesJob<Generator> : IJobParallelForDefer
        where Generator : unmanaged, IBranchGenerator
    {
        [NoAlias, ReadOnly] public NativeList<Generator> generators; // required because it's used for the count of IJobParallelForDefer

        [NoAlias, ReadOnly] public NativeArray<GeneratorBranch>                         branches;
        [NoAlias, ReadOnly] public NativeList<CompactHierarchy>                         hierarchyList;
        [NoAlias, ReadOnly] public NativeParallelHashMap<int, RefCountedBrushMeshBlob>  brushMeshBlobCache;
        [NativeDisableParallelForRestriction]
        [NoAlias, WriteOnly] public NativeArray<BranchMatches>                          branchMatches;

        [NativeDisableUnsafePtrRestriction]
        [NoAlias] public UnsafeList<Generator>* settings;
            
        [NativeDisableUnsafePtrRestriction]
        [NoAlias] public UnsafeList<Range>*     ranges;

        [NoAlias, ReadOnly] public NativeArray<int> failed;
        [NoAlias, ReadOnly] public NativeArray<int2> generatorBatches;
        [NoAlias, ReadOnly] public NativeList<UnsafeList<GeneratedNode>> batchNodes;

        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<GeneratedNode>   generatedNodes;
        // the hashes of each generated node's mesh (0 without one): the one it is registered with and its geometry's
        // (BrushMeshBlob.CalculateHashCodes)
        [NativeDisableParallelForRestriction]
        [NoAlias, WriteOnly] public NativeList<int2> generatedHashes;

        public void Execute(int index)
        {
            var batchesOf = generatorBatches[index];
            try
            {
                if (failed[index] != 0)
                {
                    for (int b = batchesOf.x; b < batchesOf.x + batchesOf.y; b++)
                    {
                        var built = batchNodes[b];
                        for (int i = 0; i < built.Length; i++)
                        {
                            if (built[i].brushMesh.IsCreated)
                                built[i].brushMesh.Dispose();
                        }
                    }
                    return;
                }
                ref var range = ref ranges->ElementAt(index);
                if (range.Length == 0)
                    return;
                var nodes = generatedNodes.AsArray().GetSubArray(range.start, range.Length);
                for (int b = batchesOf.x, at = 0; b < batchesOf.x + batchesOf.y; b++)
                {
                    var built = batchNodes[b];
                    for (int i = 0; i < built.Length; i++, at++)
                        nodes[at] = built[i];
                }
                GeneratedInsideFaces.Hide(nodes);
                NativeArray<int> after;
                using var _after = after = new NativeArray<int>(range.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int i = range.start, m = 0; i < range.end; i++, m++)
                {
                    var hashes = int2.zero;
                    if (nodes[m].brushMesh.IsCreated)
                        BrushMeshBlob.CalculateHashCodes(ref nodes[m].brushMesh.Value, out hashes.x, out hashes.y);
                    generatedHashes[i] = hashes;
                    after[m] = hashes.y;
                }
                branchMatches[index] = Match(branches[index], in after);
            }
            finally
            {
                for (int b = batchesOf.x; b < batchesOf.x + batchesOf.y; b++)
                {
                    var built = batchNodes[b];
                    if (built.IsCreated)
                        built.Dispose();
                }
                ref var setting = ref settings->ElementAt(index);
                setting.Dispose();
            }
        }

        // the geometry hashes of the meshes of the branch's children (0 for one that isn't a brush or has no mesh), matched
        // with those of the meshes built for it
        BranchMatches Match(GeneratorBranch branch, in NativeArray<int> after)
        {
            var hierarchy  = hierarchyList[branch.hierarchyIndex];
            var childCount = hierarchy.ChildCount(branch.compactNodeID);
            NativeArray<int> before;
            using var _before = before = new NativeArray<int>(childCount, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int b = 0; b < childCount; b++)
            {
                var child = hierarchy.GetChildCompactNodeIDAt(branch.compactNodeID, b);
                var key   = 0;
                if (hierarchy.GetTypeOfNode(child) == CSGNodeType.Brush &&
                    brushMeshBlobCache.TryGetValue(hierarchy.GetChildRef(child).brushMeshHash, out var entry))
                    key = entry.geometryHash;
                before[b] = key;
            }
            using var matches = new NativeList<int2>(math.min(childCount, after.Length), Allocator.Temp);
            GeneratedNodeMatching.Match(in before, in after, matches);
            var result = new BranchMatches { childCount = childCount, matches = new UnsafeList<int2>(matches.Length, Allocator.Persistent) };
            result.matches.AddRange(matches.GetUnsafeReadOnlyPtr(), matches.Length);
            return result;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    public class GeneratorBranchJobPool<Generator> : IGeneratorJobPool
        where Generator : unmanaged, IBranchGenerator
    {
        NativeList<BlobAssetReference<InternalChiselSurfaceArray>> surfaceArrays;
        NativeList<Generator>       generators;
        NativeList<NodeID>          generatorRootNodeIDs;
        NativeList<int>             generatorContents;      // the contents of every brush the generator emits
        NativeList<Range>           generatorNodeRanges;
        NativeList<GeneratedNode>   generatedNodes;
        NativeList<int2>            generatedHashes;
        // made by the generate job, used by UpdateHierarchyJob
        NativeArray<BranchMatches>  branchMatches;
        
        JobHandle previousJobHandle = default;

        public GeneratorBranchJobPool() { GeneratorJobPoolManager.Register(this); }

        void DisposeBranchMatches()
        {
            if (!branchMatches.IsCreated)
                return;
            for (int i = 0; i < branchMatches.Length; i++)
            {
                if (branchMatches[i].matches.IsCreated)
                    branchMatches[i].matches.Dispose();
            }
            branchMatches.Dispose();
            branchMatches = default;
        }

		public void AllocateOrClear()
        {
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;

            // Dispose generators that never reached a scheduled job.
            DisposeGenerators();
            DisposeBranchMatches();
            if (surfaceArrays.IsCreated)
            {
                for (int i = 0; i < surfaceArrays.Length; i++)
                {
                    if (surfaceArrays[i].IsCreated)
                        surfaceArrays[i].Dispose();
                }
            }

            if (generatorRootNodeIDs.IsCreated) generatorRootNodeIDs.Clear(); else generatorRootNodeIDs = new NativeList<NodeID>(Allocator.Persistent); // Confirmed to be disposed
			if (generatorContents   .IsCreated) generatorContents   .Clear(); else generatorContents    = new NativeList<int>(Allocator.Persistent); // Confirmed to be disposed
			if (generatorNodeRanges .IsCreated) generatorNodeRanges .Clear(); else generatorNodeRanges  = new NativeList<Range>(Allocator.Persistent); // Confirmed to be disposed
			if (surfaceArrays       .IsCreated) surfaceArrays       .Clear(); else surfaceArrays        = new NativeList<BlobAssetReference<InternalChiselSurfaceArray>>(Allocator.Persistent); // Confirmed to be disposed
			if (generatedNodes      .IsCreated) generatedNodes      .Clear(); else generatedNodes       = new NativeList<GeneratedNode>(Allocator.Persistent); // Confirmed to be disposed
			if (generatedHashes     .IsCreated) generatedHashes     .Clear(); else generatedHashes      = new NativeList<int2>(Allocator.Persistent); // Confirmed to be disposed
			if (generators          .IsCreated) generators          .Clear(); else generators           = new NativeList<Generator>(Allocator.Persistent); // Confirmed to be disposed
		}

		public void Dispose()
        {
            // Confirmed to be called ChiselExtrudedShape
            GeneratorJobPoolManager.Unregister(this);
            previousJobHandle.Complete();
            previousJobHandle = default;
            DisposeGenerators();
            DisposeBranchMatches();
            if (generatorRootNodeIDs.IsCreated) generatorRootNodeIDs.SafeDispose();
            if (generatorContents   .IsCreated) generatorContents   .SafeDispose();
            if (generatorNodeRanges .IsCreated) generatorNodeRanges .SafeDispose();
            if (surfaceArrays       .IsCreated) surfaceArrays       .DisposeDeep(); // Confirmed to be called on children
            if (generatedNodes      .IsCreated) generatedNodes      .SafeDispose();
            if (generatedHashes     .IsCreated) generatedHashes     .SafeDispose();
            if (generators          .IsCreated) generators          .SafeDispose();
            
            generatorRootNodeIDs = default;
            generatorContents = default;
            generatorNodeRanges = default;
            surfaceArrays = default;
            generatedNodes = default;
            generatedHashes = default;
            generators = default;
        }

        void DisposeGenerators()
        {
            if (!generators.IsCreated)
                return;
            for (int i = 0; i < generators.Length; i++)
                generators.ElementAt(i).Dispose();
        }

        public void ScheduleUpdate(CSGTreeNode node, Generator settings, BlobAssetReference<InternalChiselSurfaceArray> surfaceArray, int contents = ChiselContentsList.kSolidIndex)
        {
            if (!generatorRootNodeIDs.IsCreated)
                AllocateOrClear();

            if (!surfaceArray.IsCreated)
                return;

            var nodeID = node.nodeID;
            var index = generatorRootNodeIDs.IndexOf(nodeID);
            if (index != -1)
            {
                if (surfaceArrays[index].IsCreated)
                    surfaceArrays[index].Dispose();

                generators.ElementAt(index).Dispose();

                generatorRootNodeIDs[index] = nodeID;
                generatorContents   [index] = contents;
                surfaceArrays       [index] = surfaceArray;
                generators          [index] = settings;
            } else
            {
                generatorRootNodeIDs.Add(nodeID);
                generatorContents   .Add(contents);
                surfaceArrays       .Add(surfaceArray);
                generators          .Add(settings);
            }
        }

        public bool PrepareJobs()
        {
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;

            if (!generatorRootNodeIDs.IsCreated)
                return false;

            for (int i = generatorRootNodeIDs.Length - 1; i >= 0; i--)
            {
                var nodeID = generatorRootNodeIDs[i];
                if (surfaceArrays[i].IsCreated &&
                    CompactHierarchyManager.IsValidNodeID(nodeID) &&
                    CompactHierarchyManager.GetTypeOfNode(nodeID) == CSGNodeType.Branch)
                    continue;

                if (surfaceArrays[i].IsCreated)
                    surfaceArrays[i].Dispose();
                generators.ElementAt(i).Dispose();

                generatorRootNodeIDs.RemoveAt(i);
                generatorContents   .RemoveAt(i);
                surfaceArrays  .RemoveAt(i);
                generators          .RemoveAt(i);
            }
            return generatorRootNodeIDs.Length > 0;
        }

        const Allocator defaultAllocator = Allocator.TempJob;

        public unsafe JobHandle ScheduleGenerateJob(bool runInParallel, JobHandle dependsOn = default)
        {
            previousJobHandle.Complete(); // <- make sure we've completed the previous schedule
            previousJobHandle = default;

            // after PrepareJobs
            if (!generatorRootNodeIDs.IsCreated)
                return dependsOn;

            if (generatorRootNodeIDs.Length == 0)
                return dependsOn;

            generatorNodeRanges.Clear();
            generatorNodeRanges.Resize(generators.Length, NativeArrayOptions.ClearMemory);

            // the branches (all valid: PrepareJobs) stay where they are until the generators are built: the hierarchy changes
            // after (UpdateHierarchyJob)
            var branches = new NativeArray<GeneratorBranch>(generators.Length, defaultAllocator, NativeArrayOptions.UninitializedMemory);
            for (int i = 0; i < generatorRootNodeIDs.Length; i++)
            {
                var compactNodeID = CompactHierarchyManager.GetCompactNodeID(generatorRootNodeIDs[i]);
                branches[i] = new GeneratorBranch
                {
                    compactNodeID  = compactNodeID,
                    hierarchyIndex = CompactHierarchyManager.GetHierarchyIndexUnsafe(ref CompactHierarchyManager.HierarchyIDLookup, compactNodeID)
                };
            }
            DisposeBranchMatches();
            branchMatches = new NativeArray<BranchMatches>(generators.Length, Allocator.Persistent, NativeArrayOptions.ClearMemory);

            var prepared         = new NativeArray<int2>(generators.Length, defaultAllocator);
            var failed           = new NativeArray<int>(generators.Length, defaultAllocator);
            var generatorBatches = new NativeArray<int2>(generators.Length, defaultAllocator);
            var batches          = new NativeList<int2>(generators.Length, defaultAllocator);
            var batchNodes       = new NativeList<UnsafeList<GeneratedNode>>(generators.Length, defaultAllocator);
            var prepareJob = new BranchPrepareAndCountBrushesJob<Generator>
            {
                settings       = generators.GetUnsafeList(),
                generators     = generators,// required because it's used for the count of IJobParallelForDefer
                prepared       = prepared
            };
            var prepareJobHandle = prepareJob.Schedule(runInParallel, generators, 8, dependsOn);

            var listBatchesJob = new BranchListBatchesJob
            {
                prepared         = prepared,
                generatorBatches = generatorBatches,
                batches          = batches,
                batchNodes       = batchNodes
            };
            var listBatchesJobHandle = listBatchesJob.Schedule(runInParallel, prepareJobHandle);

            // one batch to a worker: a batch is a whole generator, or a step of a path
            var createJob = new BranchCreateBrushesJob<Generator>
            {
                settings        = generators.GetUnsafeList(),
                batches         = batches,
                prepared        = prepared,
                batchNodes      = batchNodes,
                failed          = failed,
                surfaceArrays   = surfaceArrays
            };
            var createJobHandle = createJob.Schedule(runInParallel, batches, 1, listBatchesJobHandle);

            var allocateBrushesJob = new BranchAllocateBrushesJob
            {
                generatorBatches = generatorBatches,
                batchNodes       = batchNodes,
                failed           = failed,
                ranges           = generatorNodeRanges.GetUnsafeList(),
                generatedNodes   = generatedNodes,
                generatedHashes  = generatedHashes
            };
            var allocateBrushesJobHandle = allocateBrushesJob.Schedule(runInParallel, createJobHandle);

            var finishJob = new BranchFinishBrushesJob<Generator>
            {
                settings        = generators.GetUnsafeList(),
                generators      = generators, // required because it's used for the count of IJobParallelForDefer
                ranges          = generatorNodeRanges.GetUnsafeList(),
                failed          = failed,
                generatorBatches = generatorBatches,
                batchNodes      = batchNodes,
                generatedNodes  = generatedNodes,
                generatedHashes = generatedHashes,
                branches            = branches,
                hierarchyList       = CompactHierarchyManager.HierarchyList,
                brushMeshBlobCache  = ChiselMeshLookup.Value.brushMeshBlobCache,
                branchMatches       = branchMatches
            };
            var finishJobHandle = finishJob.Schedule(runInParallel, generators, 1, allocateBrushesJobHandle);

            var surfaceDeepDisposeJobHandle = surfaceArrays.DisposeDeep(finishJobHandle);
            surfaceArrays = default;
            using var disposes = new JobHandleAccumulator(6, Allocator.Temp);
            disposes.Add(prepared.Dispose(surfaceDeepDisposeJobHandle));
            disposes.Add(failed.Dispose(surfaceDeepDisposeJobHandle));
            disposes.Add(generatorBatches.Dispose(surfaceDeepDisposeJobHandle));
            disposes.Add(batches.Dispose(surfaceDeepDisposeJobHandle));
            disposes.Add(batchNodes.Dispose(surfaceDeepDisposeJobHandle));
            disposes.Add(branches.Dispose(surfaceDeepDisposeJobHandle));
            previousJobHandle = disposes.Combine();
            return previousJobHandle;
        }
        

        internal struct UpdateHierarchyJob : IJob
        {
            [NoAlias, ReadOnly] public NativeList<NodeID>   generatorRootNodeIDs;
            [NoAlias, ReadOnly] public NativeList<Range>    generatorNodeRanges;
            [NoAlias, ReadOnly] public NativeArray<BranchMatches> branchMatches;
            
            [NoAlias] public NativeList<Generator>          generators;

            [NoAlias, ReadOnly] public int                  index;
            [NoAlias, WriteOnly] public NativeArray<int>    totalCounts;
            
            void ClearBrushes(CSGTreeBranch branch)
            {
                for (int i = branch.Count - 1; i >= 0; i--)
                    branch[i].Destroy();
                branch.Clear();
            }

            // Gives the branch a brush for each generated mesh in range, in build order (the brush at a place among the
            // branch's children is the one built at that place). A brush whose mesh's geometry is generated again gets
            // that mesh, where both keep their order: brushes are put in or taken out where meshes are added or gone, not
            // at the end, so the brushes after them keep their geometry and their CSG isn't done again (a mesh that only
            // maps its surfaces another way makes only its surfaces again, BrushMeshBlob.SameGeometry).
            void BuildBrushes(CSGTreeBranch branch, Range range, in BranchMatches found)
            {
                var count = branch.Count;
                // matched before the hierarchy changed (BranchFinishBrushesJob), and nothing changes the branch until now
                Debug.Assert(found.matches.IsCreated && found.childCount == count);
                var matches = found.childCount == count ? found.matches : default;

                // between two kept brushes (or the start or end) as many brushes as meshes generated there, by putting in
                // or taking out brushes after those that are there; from the end, so the places of the brushes before stay
                var next = new int2(count, range.Length);
                for (int m = matches.Length; m >= 0; m--)
                {
                    var last   = m > 0 ? matches[m - 1] : new int2(-1, -1);
                    var places = next - last - 1;
                    var at     = last.x + 1 + math.min(places.x, places.y);
                    if (places.x > places.y)
                        RemoveBrushes(branch, at, places.x - places.y);
                    else if (places.y > places.x)
                        InsertBrushes(branch, at, places.y - places.x);
                    next = last;
                }
            }

            static void InsertBrushes(CSGTreeBranch branch, int at, int count)
            {
                var tree = branch.Tree;
                NativeArray<CSGTreeNode> newRange;
                using var _newRange = newRange = new NativeArray<CSGTreeNode>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var entityId = branch.EntityId;
                for (int i = 0; i < count; i++)
                    newRange[i] = tree.CreateBrush(entityId: entityId, operation: CSGOperationType.Additive);
                branch.InsertRange(at, newRange);
            }

            static void RemoveBrushes(CSGTreeBranch branch, int at, int count)
            {
                NativeArray<CSGTreeNode> oldRange;
                using var _oldRange = oldRange = new NativeArray<CSGTreeNode>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < count; i++)
                    oldRange[i] = branch[at + i];
                branch.RemoveRange(at, count);
                for (int i = 0; i < count; i++)
                    oldRange[i].Destroy();
            }
        
            public void Execute()
            {
                int count = 0;
                for (int i = 0; i < generatorRootNodeIDs.Length; i++)
                {
                    var range = generatorNodeRanges[i];
                    var branch = CSGTreeBranch.Find(generatorRootNodeIDs[i]);
                    if (!branch.Valid)
                        continue;

                    if (range.Length == 0)
                    {
                        ClearBrushes(branch);
                        continue;
                    }

                    count += range.Length;
                    BuildBrushes(branch, range, branchMatches[i]);
                }

                totalCounts[index] = count;
            }
        }

        public JobHandle ScheduleUpdateHierarchyJob(bool runInParallel, JobHandle dependsOn, int index, NativeArray<int> totalCounts)
        {
            var updateHierarchyJob = new UpdateHierarchyJob
            {
                generatorRootNodeIDs = generatorRootNodeIDs,
                generatorNodeRanges  = generatorNodeRanges,
                branchMatches        = branchMatches,
                generators           = generators,
                index                = index,
                totalCounts          = totalCounts
            };
            // Runs on the main thread: as a scheduled job, creating new linear stairs gave errors
#if true
            dependsOn.Complete();
            updateHierarchyJob.Execute();
            DisposeBranchMatches();
            return generators.Dispose((JobHandle)default);
#else
            var updateHierarchyJobHandle = updateHierarchyJob.Schedule(runInParallel, dependsOn);
            return generators.Dispose(updateHierarchyJobHandle);
#endif
        }
        
        [BurstCompile(CompileSynchronously = true)]
        internal unsafe struct InitializeArraysJob : IJob
        {
            public void InitializeLookups()
            {
                hierarchyIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.HierarchyIDLookup);
                nodeIDLookupPtr = (SlotIndexMap*)UnsafeUtility.AddressOf(ref CompactHierarchyManager.NodeIDLookup);
                nodesLookup = CompactHierarchyManager.Nodes;
            }

            // Read
            [NativeDisableUnsafePtrRestriction, NoAlias, ReadOnly] public SlotIndexMap*    hierarchyIDLookupPtr;
            [NativeDisableUnsafePtrRestriction, NoAlias, ReadOnly] public SlotIndexMap*    nodeIDLookupPtr;
            [NoAlias, ReadOnly] public NativeList<CompactNodeID>                        nodesLookup;

            [NoAlias, ReadOnly] public NativeList<NodeID>               generatorRootNodeIDs;
            [NoAlias, ReadOnly] public NativeList<int>                  generatorContents;
            [NoAlias, ReadOnly] public NativeList<Range>                generatorNodeRanges;
            [NoAlias, ReadOnly] public NativeList<CompactHierarchy>     hierarchyList;
            [NoAlias, ReadOnly] public NativeList<GeneratedNode>        generatedNodes;
            [NoAlias, ReadOnly] public NativeList<int2>                 generatedHashes;

            // Write
            [NoAlias, WriteOnly] public NativeList<GeneratedNodeDefinition>.ParallelWriter            generatedNodeDefinitions;
            [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushMeshBlob>>.ParallelWriter  brushMeshBlobs;

            public void Execute()
            {
                ref var hierarchyIDLookup = ref UnsafeUtility.AsRef<SlotIndexMap>(hierarchyIDLookupPtr);
                ref var nodeIDLookup = ref UnsafeUtility.AsRef<SlotIndexMap>(nodeIDLookupPtr);
                var hierarchyListPtr = (CompactHierarchy*)hierarchyList.GetUnsafeReadOnlyPtr();
                for (int i = 0; i < generatorRootNodeIDs.Length; i++)
                {
                    var range = generatorNodeRanges[i];
                    if (range.Length == 0)
                        continue;
                    
                    var rootNodeID           = generatorRootNodeIDs[i];
                    var rootCompactNodeID    = CompactHierarchyManager.GetCompactNodeIDNoError(ref nodeIDLookup, nodesLookup, rootNodeID);
                    var hierarchyIndex       = CompactHierarchyManager.GetHierarchyIndexUnsafe(ref hierarchyIDLookup, rootCompactNodeID);
                    ref var compactHierarchy = ref hierarchyListPtr[hierarchyIndex];

                    NativeArray<CompactNodeID> childCompactNodeIDs;
					using var _childCompactNodeIDs = childCompactNodeIDs = new NativeArray<CompactNodeID>(range.Length, Allocator.Temp);
                    for (int b = 0; b < range.Length; b++)
                        childCompactNodeIDs[b] = compactHierarchy.GetChildCompactNodeIDAtNoError(rootCompactNodeID, b);

                    int siblingIndex = 0;
                    int prevParentIndex = -1;
                    for (int b = 0, m = range.start; m < range.end; b++, m++)
                    {
                        var compactNodeID = childCompactNodeIDs[b];
                        var operation     = generatedNodes[m].operation;
                        var brushMeshBlob = generatedNodes[m].brushMesh;
                        var parentIndex   = generatedNodes[m].parentIndex;
                        if (parentIndex < prevParentIndex || parentIndex >= b)
                            parentIndex = prevParentIndex;
                        if (prevParentIndex != parentIndex)
                            siblingIndex = 0;
                        var parentCompactNodeID = (parentIndex == -1) ? rootCompactNodeID : childCompactNodeIDs[parentIndex];
                        var transformation      = generatedNodes[m].transformation;
                        generatedNodeDefinitions.AddNoResize(new GeneratedNodeDefinition
                        {
                            parentCompactNodeID = parentCompactNodeID,
                            compactNodeID       = compactNodeID,
                            hierarchyIndex      = hierarchyIndex,
                            siblingIndex        = siblingIndex,
                            operation           = operation,
                            contents            = generatorContents[i],
                            transformation      = transformation,
                            brushMeshHash       = generatedHashes[m].x,
                            geometryHash        = generatedHashes[m].y
                        });
                        brushMeshBlobs.AddNoResize(brushMeshBlob);
                        siblingIndex++;
                    }
                }
            }
        }

        public JobHandle ScheduleInitializeArraysJob(bool runInParallel, 
                                                     [NoAlias, ReadOnly] NativeList<CompactHierarchy>                   hierarchyList, 
                                                     [NoAlias, WriteOnly] NativeList<GeneratedNodeDefinition>           generatedNodeDefinitions, 
                                                     [NoAlias, WriteOnly] NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshBlobs, 
                                                     JobHandle dependsOn)
        {
            var initializeArraysJob = new InitializeArraysJob
            {
                // Read
                generatorRootNodeIDs    = generatorRootNodeIDs,
                generatorContents       = generatorContents,
                generatorNodeRanges     = generatorNodeRanges,
                generatedNodes          = generatedNodes,
                generatedHashes         = generatedHashes,
                hierarchyList           = hierarchyList,

                // Write
                generatedNodeDefinitions = generatedNodeDefinitions.AsParallelWriter(),
                brushMeshBlobs           = brushMeshBlobs.AsParallelWriter()
            };
            initializeArraysJob.InitializeLookups();
            var initializeArraysJobHandle = initializeArraysJob.Schedule(runInParallel, dependsOn);
            var combinedJobHandle = JobHandleExtensions.CombineDependencies(
                                        initializeArraysJobHandle,
                                        generatorRootNodeIDs.Dispose(initializeArraysJobHandle),
                                        generatorContents.Dispose(initializeArraysJobHandle),
                                        generatorNodeRanges.Dispose(initializeArraysJobHandle),
                                        generatedNodes.Dispose(initializeArraysJobHandle),
                                        generatedHashes.Dispose(initializeArraysJobHandle));

            generatorRootNodeIDs = default;
            generatorContents = default;
            generatorNodeRanges = default;
            generatedNodes = default;
            generatedHashes = default;
            return combinedJobHandle;
        }
	}
}
