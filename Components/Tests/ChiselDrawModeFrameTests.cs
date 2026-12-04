using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A camera whose draw mode shows helper surfaces switches every model to its draw mode before it renders and back
    // after (ChiselUnityVisibilityManager.BeginDrawModeForCamera / EndDrawModeForCamera), every frame
    [TestFixture]
    public class ChiselDrawModeFrameTests
    {
        const int kColliders = ChiselGeneratedObjects.kColliderDebugVisualizationIndex;

        readonly List<GameObject> roots = new();
        int debugVisualizations;
        Camera camera;
        GameObject hidden;

        [SetUp]
        public void SetUp()
        {
            if (Object.FindObjectsByType<ChiselModelComponent>(FindObjectsInactive.Include).Length > 0)
                Assert.Ignore("A Chisel model is loaded; run these in a scene without one");
            debugVisualizations = CompactHierarchyManager.DebugVisualizations;
            CompactHierarchyManager.DebugVisualizations = debugVisualizations | (1 << kColliders);
            var cameraObject = new GameObject("Draw mode camera");
            roots.Add(cameraObject);
            camera = cameraObject.AddComponent<Camera>();
            camera.enabled = false;
        }

        [TearDown]
        public void TearDown()
        {
            if (hidden)
                UnityEditor.SceneVisibilityManager.instance.Show(hidden, false);
            hidden = null;
            if (camera)
                ChiselUnityVisibilityManager.ResetCameraDrawMode(camera);
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
            CompactHierarchyManager.DebugVisualizations = debugVisualizations;
            Update();
            RefreshVisibility();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static void RefreshVisibility()
        {
            ChiselUnityVisibilityManager.UpdateVisibility(force: true);
            ChiselUnityVisibilityManager.Update();
        }

        static GameObject Box(ChiselModelComponent model, float3 min, float3 max)
        {
            var go = new GameObject("Box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            if (math.any(min > box.Max)) { box.Max = max; box.Min = min; }
            else                         { box.Min = min; box.Max = max; }
            return go;
        }

        // Two boxes in one chunk, the second hidden in the Scene view
        ChiselModelComponent ModelWithAHiddenBox()
        {
            var root = new GameObject("Draw mode Model");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            Box(model, new float3(0, 0, 0), new float3(1, 1, 1));
            var second = Box(model, new float3(3, 0, 0), new float3(4, 1, 1));
            Update();
            hidden = second;
            UnityEditor.SceneVisibilityManager.instance.Hide(hidden, false);
            RefreshVisibility();
            return model;
        }

        static ChiselRenderObjects ColliderHelper(ChiselModelComponent model)
        {
            foreach (var renderable in model.generated.debugVisualizationRenderables)
            {
                if (renderable != null && renderable.debugMode == kColliders)
                    return renderable;
            }
            Assert.Fail("no collider helper surfaces were made");
            return null;
        }

        static int IndexCount(Mesh mesh)
        {
            var count = 0;
            for (int s = 0; s < mesh.subMeshCount; s++)
                count += (int)mesh.GetIndexCount(s);
            return count;
        }

        void Frame()
        {
            ChiselUnityVisibilityManager.BeginDrawModeForCamera(camera);
            ChiselUnityVisibilityManager.EndDrawModeForCamera();
        }

        // Frames of a camera that shows the collider surfaces, with nothing else changing, bring no visibility mesh up to
        // date again: the copy of the collider surfaces without the hidden box is kept, shown while the camera renders,
        // and the renderers stay as they were
        [Test]
        public void FramesOfACameraShowingHelperSurfaces_KeepTheirVisibilityMeshes()
        {
            var model = ModelWithAHiddenBox();
            var helper = ColliderHelper(model);
            var renderers = new List<(MeshRenderer, bool)>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable != null && renderable.meshRenderer)
                    renderers.Add((renderable.meshRenderer, renderable.meshRenderer.forceRenderingOff));
            }
            Assert.That(renderers, Is.Not.Empty);

            ChiselUnityVisibilityManager.SetCameraDrawMode(camera, DrawModeFlags.ShowColliders);
            Frame();
            Frame();

            var updates = ChiselRenderObjects.VisibilityMeshUpdates;
            for (int i = 0; i < 10; i++)
            {
                Frame();
                foreach (var (renderer, forceRenderingOff) in renderers)
                    Assert.That(renderer.forceRenderingOff, Is.EqualTo(forceRenderingOff), "the renderers are left as they were");
            }
            Assert.That(ChiselRenderObjects.VisibilityMeshUpdates - updates, Is.Zero, "nothing changed, so no visibility mesh is looked at again");

            ChiselUnityVisibilityManager.BeginDrawModeForCamera(camera);
            try
            {
                Assert.That(helper.IsEnabled(), Is.True, "shown while the camera renders");
                Assert.That(helper.DrawnMesh, Is.SameAs(helper.partialMesh), "without the hidden box");
                Assert.That(IndexCount(helper.partialMesh), Is.GreaterThan(0));
                Assert.That(IndexCount(helper.partialMesh), Is.LessThan(IndexCount(helper.sharedMesh)));
            }
            finally
            {
                ChiselUnityVisibilityManager.EndDrawModeForCamera();
            }
            Assert.That(helper.IsEnabled(), Is.False, "not shown after it rendered");
        }

        // While a camera shows the collider surfaces, showing the hidden box again brings their copy up to date
        [Test]
        public void ShowingAHiddenBox_WhileHelperSurfacesAreShown_UpdatesTheirCopy()
        {
            var model = ModelWithAHiddenBox();
            var helper = ColliderHelper(model);
            ChiselUnityVisibilityManager.SetCameraDrawMode(camera, DrawModeFlags.ShowColliders);
            Frame();
            Frame();

            UnityEditor.SceneVisibilityManager.instance.Show(hidden, false);
            hidden = null;
            ChiselUnityVisibilityManager.UpdateVisibility(force: true);
            Frame();

            ChiselUnityVisibilityManager.BeginDrawModeForCamera(camera);
            try
            {
                Assert.That(helper.IsEnabled(), Is.True);
                Assert.That(helper.DrawnMesh, Is.SameAs(helper.sharedMesh), "every box shown: the helper's mesh itself");
            }
            finally
            {
                ChiselUnityVisibilityManager.EndDrawModeForCamera();
            }
        }
    }
}
