using System.Collections.Generic;
using NUnit.Framework;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A generator can build its brushes in batches, each on its own thread (IBranchGenerator.PrepareBatches)
    [TestFixture]
    public class GeneratedInBatchesTests
    {
        static readonly string[] kRolledShapes = ChiselPathCurveTests.kRolledShapes;

        // a path that twists its shape is built a step at a time
        [Test]
        public void ARolledShape_IsBuiltInABatchForEachStep([ValueSource(nameof(kRolledShapes))] string shape)
        {
            var definition = ChiselPathCurveTests.ARolledShape(shape);
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                Assert.That(settings.PrepareBatches(), Is.EqualTo(settings.pathMatrices.Length - 1));
            }
            finally
            {
                settings.Dispose();
            }
        }

        // a shape its path doesn't twist is built in one batch
        [Test]
        public void AStraightShape_IsBuiltInOneBatch()
        {
            var settings = Shape("a straight box").GetBranchGenerator();
            try
            {
                Assert.That(settings.PrepareBatches(), Is.EqualTo(1));
            }
            finally
            {
                settings.Dispose();
            }
        }

        static IEnumerable<string> Shapes()
        {
            foreach (var shape in kRolledShapes)
                yield return shape;
            yield return "a straight box";
        }

        static ChiselExtrudedShapeDefinition Shape(string shape)
        {
            if (shape != "a straight box")
                return ChiselPathCurveTests.ARolledShape(shape);
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            return definition;
        }

        // Builds the shape at once, its inside faces hidden as the pool does. Compiled by Burst as the pool's jobs are:
        // managed code rounds differently
        [BurstCompile(CompileSynchronously = true)]
        struct BuildAtOnceJob : IJob
        {
            public ChiselExtrudedShape                              settings;
            public BlobAssetReference<InternalChiselSurfaceArray>   surfaces;
            public NativeList<GeneratedNode>                        nodes;
            public NativeReference<bool>                            generated;

            public void Execute()
            {
                nodes.Resize(settings.PrepareAndCountRequiredBrushMeshes(), NativeArrayOptions.ClearMemory);
                generated.Value = settings.GenerateNodes(surfaces, nodes);
                if (generated.Value)
                    GeneratedInsideFaces.Hide(nodes.AsArray());
                settings.Dispose();
            }
        }

        // the full hashes of the brushes the shape is built of at once
        static List<int> BuiltAtOnce(ChiselExtrudedShapeDefinition definition)
        {
            var surfaces  = BrushMeshManager.BuildInternalSurfaceArrayBlob(definition.RequiredSurfaceCount, Allocator.TempJob);
            var nodes     = new NativeList<GeneratedNode>(Allocator.TempJob);
            var generated = new NativeReference<bool>(Allocator.TempJob);
            try
            {
                new BuildAtOnceJob { settings = definition.GetBranchGenerator(), surfaces = surfaces, nodes = nodes, generated = generated }.Run();
                Assert.That(generated.Value, Is.True, "generated at once");
                var hashes = new List<int>();
                foreach (var node in nodes)
                {
                    var hash = 0;
                    if (node.brushMesh.IsCreated)
                        BrushMeshBlob.CalculateHashCodes(ref node.brushMesh.Value, out hash, out _);
                    hashes.Add(hash);
                }
                return hashes;
            }
            finally
            {
                foreach (var node in nodes)
                    if (node.brushMesh.IsCreated) node.brushMesh.Dispose();
                nodes.Dispose();
                surfaces.Dispose();
                generated.Dispose();
            }
        }

        // The pool builds the batches at the same time: the branch gets the same brushes, in the same order, as building
        // them all at once gives
        [Test]
        public void AShapeBuiltByThePool_HasTheBrushesItHasBuiltAtOnce([ValueSource(nameof(Shapes))] string shape)
        {
            var definition = Shape(shape);
            Assert.That(definition.Validate(), Is.True);
            var expected = BuiltAtOnce(definition);

            var pool = new GeneratorBranchJobPool<ChiselExtrudedShape>();
            var tree = CSGTree.Create(default(UnityEngine.EntityId));
            var branch = tree.CreateBranch();
            try
            {
                pool.ScheduleUpdate(branch, definition.GetBranchGenerator(),
                                    BrushMeshManager.BuildInternalSurfaceArrayBlob(definition.RequiredSurfaceCount, Allocator.TempJob));
                GeneratorJobPoolManager.ScheduleJobs(runInParallel: true).Complete();

                var actual = new List<int>();
                for (int i = 0; i < branch.Count; i++)
                {
                    var mesh = BrushMeshManager.GetBrushMeshBlob(((CSGTreeBrush)branch[i]).BrushMesh);
                    var hash = 0;
                    if (mesh.IsCreated)
                        BrushMeshBlob.CalculateHashCodes(ref mesh.Value, out hash, out _);
                    actual.Add(hash);
                }
                Assert.That(actual, Is.EqualTo(expected));
            }
            finally
            {
                GeneratorJobPoolManager.Clear();
                pool.Dispose();
                if (branch.Valid)
                {
                    branch.DestroyChildren(); // destroying the branch only detaches the brushes it was given
                    branch.Destroy();
                }
                if (tree.Valid)
                    tree.Destroy();
            }
        }

        // builds a shape scaled to nothing all along its path by the pool: returns how many brushes its branch got
        static int BuildAShapeWithoutVolume()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero, 0), new ChiselPathPoint(Vector3.up, 0) });
            Assert.That(definition.Validate(), Is.True);

            using var pool = new GeneratorBranchJobPool<ChiselExtrudedShape>();
            var tree = CSGTree.Create(default(EntityId));
            try
            {
                var branch = tree.CreateBranch();
                pool.ScheduleUpdate(branch, definition.GetBranchGenerator(),
                                    BrushMeshManager.BuildInternalSurfaceArrayBlob(definition.RequiredSurfaceCount, Allocator.TempJob));
                GeneratorJobPoolManager.ScheduleJobs(runInParallel: true).Complete();
                return branch.Count;
            }
            finally
            {
                GeneratorJobPoolManager.Clear();
                if (tree.Valid)
                    tree.Destroy();
            }
        }

        // It has no batches, so the pool makes it ready to build a second time, to count its brushes at once
        [Test]
        public void AShapeWithoutVolume_GetsNoBrushes_AndLeavesNothingBehind()
        {
            // the lists and caches that grow once are made first
            BuildAShapeWithoutVolume();
            BuildAShapeWithoutVolume();
            UnsafeUtility.CheckForLeaks();
            Assert.That(BuildAShapeWithoutVolume(), Is.Zero);
            Assert.That(UnsafeUtility.CheckForLeaks(), Is.Zero, "allocations left behind");
        }
    }
}
