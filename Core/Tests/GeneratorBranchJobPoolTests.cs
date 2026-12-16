using System.Threading;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public unsafe class GeneratorBranchJobPoolTests
    {
        internal struct CountingGenerator : IBranchGenerator
        {
            [NativeDisableUnsafePtrRestriction] public int* disposed;

            public int PrepareAndCountRequiredBrushMeshes() => 0;
            public bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;
            public int PrepareBatches() => 0;
            public bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;
            public void Dispose()
            {
                if (disposed != null)
                    Interlocked.Increment(ref *disposed);
                disposed = null;
            }
            public void Reset() { }
            public int RequiredSurfaceCount => 0;
            public void UpdateSurfaces(ref ChiselSurfaceArray surfaceArray) { }
            public bool Validate() => true;
            public void GetWarningMessages(IChiselMessageHandler messages) { }
        }

        // a box for each of its batches, extra more in batch 1; the batch that fails (-1: none) fails after adding its box;
        // nodes without meshes with noMeshes. Only building them tells how many there are
        internal struct BatchedGenerator : IBranchGenerator
        {
            [NativeDisableUnsafePtrRestriction] public int* disposed;
            public int batches, fail, extra;
            public bool noMeshes;

            public int PrepareAndCountRequiredBrushMeshes() => 0;
            public bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;
            public int PrepareBatches() => batches;
            public bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent)
            {
                var boxes = batch == 1 ? 1 + extra : 1;
                for (int i = 0; i < boxes; i++)
                {
                    if (noMeshes)
                    {
                        nodes.Add(GeneratedNode.GenerateBrush(BlobAssetReference<BrushMeshBlob>.Null));
                        continue;
                    }
                    if (!BrushMeshFactory.CreateBox(new float3(batch * 2, i * 2, 0), new float3(batch * 2 + 1, i * 2 + 1, 1), in internalSurfaceArrayBlob, out var mesh, allocator))
                        return false;
                    nodes.Add(GeneratedNode.GenerateBrush(mesh));
                }
                return batch != fail;
            }
            public void Dispose()
            {
                if (disposed != null)
                    Interlocked.Increment(ref *disposed);
                disposed = null;
            }
            public void Reset() { }
            public int RequiredSurfaceCount => 6;
            public void UpdateSurfaces(ref ChiselSurfaceArray surfaceArray) { }
            public bool Validate() => true;
            public void GetWarningMessages(IChiselMessageHandler messages) { }
        }

        NativeArray<int> disposed;
        GeneratorBranchJobPool<CountingGenerator> pool;
        readonly System.Collections.Generic.List<CSGTreeBranch> branches = new();

        [SetUp]
        public void SetUp()
        {
            disposed = new NativeArray<int>(1, Allocator.Persistent);
            pool     = new GeneratorBranchJobPool<CountingGenerator>();
        }

        [TearDown]
        public void TearDown()
        {
            pool.Dispose();
            foreach (var branch in branches)
            {
                if (branch.Valid)
                    branch.Destroy();
            }
            branches.Clear();
            disposed.Dispose();
        }

        CountingGenerator Generator() => new CountingGenerator { disposed = (int*)disposed.GetUnsafePtr() };

        // The pool takes ownership of the surface array as well, and disposes it with the generator
        static BlobAssetReference<InternalChiselSurfaceArray> Surfaces() => BrushMeshManager.BuildInternalSurfaceArrayBlob(1, Allocator.TempJob);

        CSGTreeBranch Branch()
        {
            var branch = CSGTreeBranch.Create();
            branches.Add(branch);
            return branch;
        }

        // The control: a generator that runs is disposed once, by the create job
        [Test]
        public void AGeneratorThatRuns_IsDisposedOnce()
        {
            pool.ScheduleUpdate(Branch(), Generator(), Surfaces());
            Assert.That(pool.PrepareJobs(), Is.True);
            pool.ScheduleGenerateJob(runInParallel: false).Complete();
            Assert.That(disposed[0], Is.EqualTo(1));
        }

        // The same node scheduled twice before the pool runs: the second generator replaces the first
        [Test]
        public void AGeneratorReplacedBeforeItRuns_IsDisposed()
        {
            var branch = Branch();
            pool.ScheduleUpdate(branch, Generator(), Surfaces());
            pool.ScheduleUpdate(branch, Generator(), Surfaces());
            Assert.That(pool.PrepareJobs(), Is.True);
            pool.ScheduleGenerateJob(runInParallel: false).Complete();
            Assert.That(disposed[0], Is.EqualTo(2), "two generators were handed to the pool");
        }

        // The node went away before the pool ran, so the pool drops its generator
        [Test]
        public void AGeneratorWhoseNodeIsGone_IsDisposed()
        {
            var branch = Branch();
            pool.ScheduleUpdate(branch, Generator(), Surfaces());
            var destroyed = branch;
            destroyed.Destroy();
            Assert.That(pool.PrepareJobs(), Is.False);
            Assert.That(disposed[0], Is.EqualTo(1));
        }

        // GeneratorJobPoolManager.Clear, at the end of every tree update, clears every pool
        [Test]
        public void AGeneratorStillWaitingWhenThePoolIsCleared_IsDisposed()
        {
            pool.ScheduleUpdate(Branch(), Generator(), Surfaces());
            pool.AllocateOrClear();
            Assert.That(disposed[0], Is.EqualTo(1));
        }

        // Builds a generator in batches through the whole pool, as a tree update does: returns how many brushes its branch got
        int BuildInBatches(int batches, int fail, int extra = 0)
        {
            using var batchedPool = new GeneratorBranchJobPool<BatchedGenerator>();
            var tree = CSGTree.Create(default(UnityEngine.EntityId));
            var branch = tree.CreateBranch();
            try
            {
                batchedPool.ScheduleUpdate(branch, new BatchedGenerator { disposed = (int*)disposed.GetUnsafePtr(), batches = batches, fail = fail, extra = extra },
                                         BrushMeshManager.BuildInternalSurfaceArrayBlob(6, Allocator.TempJob));
                GeneratorJobPoolManager.ScheduleJobs(runInParallel: true).Complete();
                return branch.Count;
            }
            finally
            {
                GeneratorJobPoolManager.Clear();
                if (branch.Valid)
                {
                    branch.DestroyChildren(); // destroying the branch only detaches the brushes it was given
                    branch.Destroy();
                }
                if (tree.Valid)
                    tree.Destroy();
            }
        }

        [Test]
        public void AGeneratorBuiltInBatches_GetsTheBrushesOfAll_AndIsDisposedOnce()
        {
            Assert.That(BuildInBatches(3, fail: -1), Is.EqualTo(3));
            Assert.That(disposed[0], Is.EqualTo(1));
        }

        // How many brushes a batch makes is known once it is built
        [Test]
        public void AGeneratorBuiltInBatches_GetsAllTheBrushesItsBatchesMake()
        {
            Assert.That(BuildInBatches(3, fail: -1, extra: 2), Is.EqualTo(5));
        }

        // One batch that fails fails the generator: its branch gets no brushes, and what the other batches built is let go
        [Test]
        public void AGeneratorWithABatchThatFails_GetsNoBrushes_AndLeavesNothingBehind()
        {
            // the pool's lists and the caches that grow once are made first
            BuildInBatches(3, fail: 1);
            BuildInBatches(3, fail: 1);
            UnsafeUtility.CheckForLeaks();
            Assert.That(BuildInBatches(3, fail: 1), Is.Zero);
            Assert.That(UnsafeUtility.CheckForLeaks(), Is.Zero, "allocations left behind");
            Assert.That(disposed[0], Is.EqualTo(3));
        }

        [Test]
        public void AGeneratorBuiltInBatches_LeavesNothingBehind()
        {
            BuildInBatches(3, fail: -1);
            BuildInBatches(3, fail: -1);
            UnsafeUtility.CheckForLeaks();
            Assert.That(BuildInBatches(3, fail: -1), Is.EqualTo(3));
            Assert.That(UnsafeUtility.CheckForLeaks(), Is.Zero, "allocations left behind");
        }

        // Builds a generator without updating its branch's brushes after, then clears or disposes the pool
        void BuildWithoutUpdating(bool dispose)
        {
            var batchedPool = new GeneratorBranchJobPool<BatchedGenerator>();
            try
            {
                batchedPool.ScheduleUpdate(Branch(), new BatchedGenerator { disposed = (int*)disposed.GetUnsafePtr(), batches = 3, fail = -1, noMeshes = true },
                                           BrushMeshManager.BuildInternalSurfaceArrayBlob(6, Allocator.TempJob));
                Assert.That(batchedPool.PrepareJobs(), Is.True);
                batchedPool.ScheduleGenerateJob(runInParallel: true).Complete();
                if (!dispose)
                    batchedPool.AllocateOrClear();
            }
            finally
            {
                batchedPool.Dispose();
            }
        }

        // What the pool finds out about a branch's brushes as it builds its generator is let go when the pool is cleared
        // or disposed, also when the branch is never updated
        [TestCase(false)]
        [TestCase(true)]
        public void APoolBuiltWithoutUpdating_LeavesNothingBehind(bool dispose)
        {
            BuildWithoutUpdating(dispose);
            BuildWithoutUpdating(dispose);
            UnsafeUtility.CheckForLeaks();
            BuildWithoutUpdating(dispose);
            Assert.That(UnsafeUtility.CheckForLeaks(), Is.Zero, "allocations left behind");
        }

        // a brush without a mesh
        internal struct EmptyBrushGenerator : IBrushGenerator
        {
            public BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob, Allocator allocator = Allocator.Persistent) => BlobAssetReference<BrushMeshBlob>.Null;
            public void Reset() { }
            public int RequiredSurfaceCount => 6;
            public void UpdateSurfaces(ref ChiselSurfaceArray surfaceArray) { }
            public bool Validate() => true;
            public void GetMessages(IChiselMessageHandler messages) { }
        }

        // A pool that builds branches, of which the jobs read the hierarchy, scheduled before a pool that builds brushes:
        // every pool looks at the hierarchy (PrepareJobs) before any schedules its jobs
        [Test]
        public void ABranchPoolScheduledBeforeABrushPool_LeavesTheHierarchyToItsJobs()
        {
            var tree = CSGTree.Create(default(UnityEngine.EntityId));
            var batchedPool = new GeneratorBranchJobPool<BatchedGenerator>();
            var brushPool   = new GeneratorBrushJobPool<EmptyBrushGenerator>();
            try
            {
                batchedPool.ScheduleUpdate(tree.CreateBranch(), new BatchedGenerator { disposed = (int*)disposed.GetUnsafePtr(), batches = 3, fail = -1, noMeshes = true },
                                           BrushMeshManager.BuildInternalSurfaceArrayBlob(6, Allocator.TempJob));
                brushPool.ScheduleUpdate(tree.CreateBrush(), new EmptyBrushGenerator(), BrushMeshManager.BuildInternalSurfaceArrayBlob(6, Allocator.TempJob));
                Assert.That(batchedPool.PrepareJobs(), Is.True);
                Assert.That(brushPool.PrepareJobs(), Is.True);
                var branchJobs = batchedPool.ScheduleGenerateJob(runInParallel: true);
                var brushJobs  = brushPool.ScheduleGenerateJob(runInParallel: true);
                JobHandle.CombineDependencies(branchJobs, brushJobs).Complete();
                Assert.That(disposed[0], Is.EqualTo(1));
            }
            finally
            {
                batchedPool.Dispose();
                brushPool.Dispose();
                if (tree.Valid)
                    tree.Destroy();
            }
        }

        // A domain reload disposes every pool
        [Test]
        public void AGeneratorStillWaitingWhenThePoolIsDisposed_IsDisposed()
        {
            pool.ScheduleUpdate(Branch(), Generator(), Surfaces());
            pool.Dispose();
            Assert.That(disposed[0], Is.EqualTo(1));
        }
    }
}
