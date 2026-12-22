using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // The GPU Resident Drawer reads a mesh's index counts only when its renderer is registered: a renderer whose mesh
    // changes its counts in place keeps being drawn with the old counts, cutting off the end of its index buffer
    [TestFixture]
    public class ChiselResizedMeshTests
    {
        readonly List<GameObject> roots = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            // the drawer only takes changes in the player loop, unless a test says otherwise
            ChiselRenderObjects.s_FindDrawerUpdate  = () => null;
            ChiselRenderObjects.s_LastDrawerFrame = -1;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
            ChiselRenderObjects.s_FindDrawerUpdate = ChiselRenderObjects.FindDrawerUpdate;
            Update();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselModelComponent TwoBoxes(out ChiselBoxComponent moved)
        {
            var root = new GameObject("resized mesh test");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var fixedBox = new GameObject("fixed").AddComponent<ChiselBoxComponent>();
            fixedBox.transform.SetParent(root.transform, false);
            fixedBox.Min = new float3(0, 0, 0);
            fixedBox.Max = new float3(2, 2, 2);
            moved = new GameObject("moved").AddComponent<ChiselBoxComponent>();
            moved.transform.SetParent(root.transform, false);
            moved.Min = new float3(4, 0, 0);
            moved.Max = new float3(6, 2, 2);
            Update();
            return model;
        }

        // Both boxes share a material, so they are drawn by the same renderer
        static ChiselRenderObjects Drawn(ChiselModelComponent model)
        {
            ChiselRenderObjects found = null;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.meshRenderer || !renderable.sharedMesh || renderable.sharedMesh.vertexCount == 0 ||
                    (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                Assert.That(found, Is.Null, "one renderer draws both boxes");
                found = renderable;
            }
            Assert.That(found, Is.Not.Null, "the model draws the boxes");
            return found;
        }

        static long IndexCount(Mesh mesh)
        {
            long count = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
                count += mesh.GetIndexCount(s);
            return count;
        }

        [Test]
        public void ARendererWhoseIndexCountChanges_DrawsANewMesh()
        {
            var model  = TwoBoxes(out var moved);
            var before = Drawn(model);
            var mesh   = before.sharedMesh;
            var count  = IndexCount(mesh);
            before.MarkUsedByDrawer();

            // overlapping the other box splits its faces
            moved.Min = new float3(1, 1, 1);
            moved.Max = new float3(3, 3, 3);
            Update();

            var after = Drawn(model);
            Assert.That(IndexCount(after.sharedMesh), Is.Not.EqualTo(count), "the overlap changes the index count");
            Assert.That(after.sharedMesh, Is.Not.SameAs(mesh), "a new mesh, so its renderer is registered again");
            Assert.That(after.meshFilter.sharedMesh, Is.SameAs(after.sharedMesh), "the renderer draws the new mesh");
        }

        // The GPU Resident Drawer takes a renderer's changes in the player loop. Until then it draws with the mesh it had, and
        // an editor in the background renders without running the player loop.
        static void AssertOutlivesRendersUntilThePlayerLoopRan(Mesh mesh)
        {
            var frame = Time.frameCount;
            for (int render = 0; render < 10; render++)
                ChiselRenderObjects.DestroyReplacedMeshes(frame);
            Assert.That(mesh != null, Is.True, "still there however often it is rendered without the player loop");
            ChiselRenderObjects.DestroyReplacedMeshes(frame + ChiselRenderObjects.kFramesBeforeDestroy);
            Assert.That(mesh == null, Is.True, "and destroyed once the player loop ran");
        }

        static void IgnoreWithoutARenderPipeline()
        {
            if (UnityEngine.Rendering.GraphicsSettings.currentRenderPipeline == null)
                Assert.Ignore("there is no GPU Resident Drawer without a render pipeline");
        }

        [Test]
        public void AReplacedMesh_StaysAliveUntilTheDrawerLetGoOfIt()
        {
            IgnoreWithoutARenderPipeline();
            var model = TwoBoxes(out var moved);
            var drawn = Drawn(model);
            var mesh  = drawn.sharedMesh;
            drawn.MarkUsedByDrawer();
            moved.Min = new float3(1, 1, 1);
            moved.Max = new float3(3, 3, 3);
            Update();
            Assert.That(drawn.sharedMesh, Is.Not.SameAs(mesh));
            AssertOutlivesRendersUntilThePlayerLoopRan(mesh);
        }

        [Test]
        public void ARemovedRenderersMesh_StaysAliveUntilTheDrawerLetGoOfIt()
        {
            IgnoreWithoutARenderPipeline();
            var model = TwoBoxes(out _);
            var drawn = Drawn(model);
            var mesh  = drawn.sharedMesh;
            drawn.MarkUsedByDrawer();
            drawn.Destroy();
            AssertOutlivesRendersUntilThePlayerLoopRan(mesh);
        }

        // so the editor never repaints with the old mesh
        [Test]
        public void TheDrawerTakesANewMesh_InTheUpdateThatMadeIt_AndTheOldOneIsDestroyed()
        {
            IgnoreWithoutARenderPipeline();
            var model = TwoBoxes(out var moved);
            var drawn = Drawn(model);
            var mesh  = drawn.sharedMesh;
            Mesh taken = null;
            var  oldWasThere = false;
            ChiselRenderObjects.s_FindDrawerUpdate = () => () =>
            {
                if (taken)
                    return;
                taken       = drawn.meshFilter.sharedMesh;
                oldWasThere = mesh != null;
            };
            drawn.MarkUsedByDrawer();
            moved.Min = new float3(1, 1, 1);
            moved.Max = new float3(3, 3, 3);
            Update();
            Assert.That(drawn.sharedMesh, Is.Not.SameAs(mesh));
            Assert.That(taken, Is.SameAs(drawn.sharedMesh), "the drawer has the new mesh");
            Assert.That(oldWasThere, Is.True, "the old one was there until it had");
            Assert.That(mesh == null, Is.True, "and then destroyed");
        }

        // a renderer can be removed, and the view drawn, before the next update
        [Test]
        public void AMeshTheDrawerUsedInThisFrame_StaysAliveWhenItsRendererIsRemoved()
        {
            IgnoreWithoutARenderPipeline();
            ChiselRenderObjects.s_FindDrawerUpdate = () => () => { };
            var drawn = Drawn(TwoBoxes(out _));
            var mesh  = drawn.sharedMesh;
            drawn.Destroy();
            AssertOutlivesRendersUntilThePlayerLoopRan(mesh);
        }

        // so that updates in an editor in the background don't pile up meshes
        [Test]
        public void AMeshReplacedBeforeTheDrawerTookIt_IsDestroyedAtOnce()
        {
            IgnoreWithoutARenderPipeline();
            var model = TwoBoxes(out var moved);
            var drawn = Drawn(model);
            var taken = drawn.sharedMesh;
            drawn.MarkUsedByDrawer();
            moved.Min = new float3(1, 1, 1);
            moved.Max = new float3(3, 3, 3);
            Update();
            var between = drawn.sharedMesh;
            moved.Min = new float3(10, 0, 0);
            moved.Max = new float3(12, 2, 2);
            Update();
            Assert.That(drawn.sharedMesh, Is.Not.SameAs(between));
            Assert.That(between == null, Is.True, "never taken by the drawer");
            Assert.That(taken != null, Is.True, "the one the drawer has");
        }

        [Test]
        public void ARendererWhoseIndexCountStays_KeepsItsMesh()
        {
            var model = TwoBoxes(out var moved);
            moved.Min = new float3(6, 0, 0);
            moved.Max = new float3(8, 2, 2);
            Update();
            var mesh  = Drawn(model).sharedMesh;
            var count = IndexCount(mesh);

            moved.Min = new float3(10, 0, 0);
            moved.Max = new float3(12, 2, 2);
            Update();

            var after = Drawn(model);
            Assert.That(IndexCount(after.sharedMesh), Is.EqualTo(count), "moving a box apart keeps the index count");
            Assert.That(after.sharedMesh, Is.SameAs(mesh), "the mesh is updated in place");
        }
    }
}
