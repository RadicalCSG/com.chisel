using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Statics can move in memory while a job waits to run, so a job can't keep the address of one. Emptying the statics
    // once a job has been given what it needs does the same to a job that kept their address
    [TestFixture]
    public sealed class GeneratorJobsKeepNoStaticsTests
    {
        CSGTree              tree;
        CSGTreeBranch        branch;
        CSGTreeBrush         brush;
        NativeList<GeneratedNodeDefinition>             definitions;
        NativeList<BlobAssetReference<BrushMeshBlob>>   meshes;

        [SetUp]
        public void SetUp()
        {
            brush       = CSGTreeBrush.Create();
            branch      = CSGTreeBranch.Create();
            branch.Add(brush);
            tree        = CSGTree.Create();
            tree.Add(branch);
            definitions = new NativeList<GeneratedNodeDefinition>(4, Allocator.TempJob);
            meshes      = new NativeList<BlobAssetReference<BrushMeshBlob>>(4, Allocator.TempJob);
        }

        [TearDown]
        public void TearDown()
        {
            definitions.Dispose();
            meshes.Dispose();
            tree.Destroy();
            branch.Destroy();
            brush.Destroy();
        }

        static void RunWithoutTheStatics<Job>(Job job) where Job : struct, IJob
        {
            var hierarchyIDs = CompactHierarchyManager.HierarchyIDLookup;
            var nodeIDs      = CompactHierarchyManager.NodeIDLookup;
            CompactHierarchyManager.HierarchyIDLookup = default;
            CompactHierarchyManager.NodeIDLookup      = default;
            try { job.Run(); }
            finally
            {
                CompactHierarchyManager.HierarchyIDLookup = hierarchyIDs;
                CompactHierarchyManager.NodeIDLookup      = nodeIDs;
            }
        }

        void AssertDefinesTheBrush()
        {
            Assert.That(definitions.Length, Is.EqualTo(1));
            Assert.That(definitions[0].compactNodeID, Is.EqualTo(CompactHierarchyManager.GetCompactNodeID(brush)));
            Assert.That(definitions[0].parentCompactNodeID, Is.EqualTo(CompactHierarchyManager.GetCompactNodeID(branch)));
            Assert.That(meshes.Length, Is.EqualTo(1));
        }

        [Test]
        public void AGeneratorOfOneBrush_IsDefined_WhenTheStaticsMoved()
        {
            using var nodes       = new NativeList<NodeID>(1, Allocator.TempJob) { brush.nodeID };
            using var brushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(1, Allocator.TempJob) { default(BlobAssetReference<BrushMeshBlob>) };
            var job = new InitializeArraysJob
            {
                nodes                    = nodes,
                brushMeshes              = brushMeshes,
                hierarchyList            = CompactHierarchyManager.HierarchyList,
                generatedNodeDefinitions = definitions.AsParallelWriter(),
                brushMeshBlobs           = meshes.AsParallelWriter()
            };
            job.InitializeLookups();
            RunWithoutTheStatics(job);
            AssertDefinesTheBrush();
        }

        [Test]
        public void AGeneratorOfSeveralBrushes_IsDefined_WhenTheStaticsMoved()
        {
            using var roots     = new NativeList<NodeID>(1, Allocator.TempJob) { branch.nodeID };
            using var contents  = new NativeList<int>(1, Allocator.TempJob) { ChiselContentsList.kSolidIndex };
            using var ranges    = new NativeList<Range>(1, Allocator.TempJob) { new Range { start = 0, end = 1 } };
            using var generated = new NativeList<GeneratedNode>(1, Allocator.TempJob) { GeneratedNode.GenerateBrush(BlobAssetReference<BrushMeshBlob>.Null) };
            using var hashes    = new NativeList<int2>(1, Allocator.TempJob) { int2.zero };
            var job = new GeneratorBranchJobPool<ChiselTorus>.InitializeArraysJob
            {
                generatorRootNodeIDs     = roots,
                generatorContents        = contents,
                generatorNodeRanges      = ranges,
                generatedNodes           = generated,
                generatedHashes          = hashes,
                hierarchyList            = CompactHierarchyManager.HierarchyList,
                generatedNodeDefinitions = definitions.AsParallelWriter(),
                brushMeshBlobs           = meshes.AsParallelWriter()
            };
            job.InitializeLookups();
            RunWithoutTheStatics(job);
            AssertDefinesTheBrush();
        }

        [Test]
        public void GeneratedBrushes_GetTheirState_WhenTheStaticsMoved()
        {
            // the last brush goes to the front of its branch, for which the job looks the nodes up
            var last = CSGTreeBrush.Create();
            branch.Add(last);
            var transformation = float4x4.Translate(new float3(1, 2, 3));
            definitions.Add(new GeneratedNodeDefinition
            {
                hierarchyIndex      = CompactHierarchyManager.GetHierarchyIndexUnsafe(ref CompactHierarchyManager.HierarchyIDLookup, CompactHierarchyManager.GetCompactNodeID(last)),
                parentCompactNodeID = CompactHierarchyManager.GetCompactNodeID(branch),
                compactNodeID       = CompactHierarchyManager.GetCompactNodeID(last),
                siblingIndex        = 0,
                operation           = CSGOperationType.Subtractive,
                contents            = ChiselContentsList.kSolidIndex,
                transformation      = transformation
            });
            var job = new GeneratorJobPoolManager.AssignMeshesJob
            {
                generatedNodeDefinitions = definitions,
                hierarchyList            = CompactHierarchyManager.HierarchyList,
                brushMeshBlobCache       = ChiselMeshLookup.Value.brushMeshBlobCache
            };
            job.InitializeLookups();
            RunWithoutTheStatics(job);
            Assert.That(last.Operation, Is.EqualTo(CSGOperationType.Subtractive));
            Assert.That((float4x4)last.LocalTransformation, Is.EqualTo(transformation));
            Assert.That(branch[0].nodeID, Is.EqualTo(last.nodeID));
            Assert.That(branch[1].nodeID, Is.EqualTo(brush.nodeID));
            last.Destroy();
        }
    }
}
