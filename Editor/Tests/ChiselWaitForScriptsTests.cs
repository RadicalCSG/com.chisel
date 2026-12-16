using Chisel.Components;
using Chisel.Components.Tests;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Burst can't compile the jobs of an update while scripts compile: the editor's updates wait until that is done
    [TestFixture]
    public class ChiselWaitForScriptsTests
    {
        GameObject root;
        ChiselModelComponent model;
        ChiselBoxComponent box;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            root  = new GameObject("wait test");
            model = root.AddComponent<ChiselModelComponent>();
            box   = new GameObject("box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(root.transform, false);
            box.Min = new float3(0, 0, 0);
            box.Max = new float3(1, 1, 1);
            EditorUpdate();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselUnityEventsManager.OnCompilationFinished(null);
            Object.DestroyImmediate(root);
            EditorUpdate();
        }

        static void EditorUpdate()
        {
            for (int i = 0; i < 3; i++)
                ChiselUnityEventsManager.OnEditorApplicationUpdate();
        }

        float Height()
        {
            var height = 0f;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable != null && renderable.HasGeometry)
                    height = Mathf.Max(height, renderable.sharedMesh.bounds.max.y);
            }
            return height;
        }

        [Test]
        public void AnEditWhileScriptsCompile_IsBuiltAfterwards()
        {
            Assert.That(Height(), Is.EqualTo(1).Within(0.001f));
            ChiselUnityEventsManager.OnCompilationStarted(null);
            box.Max = new float3(1, 3, 1);
            EditorUpdate();
            Assert.That(Height(), Is.EqualTo(1).Within(0.001f), "not while scripts compile");

            ChiselUnityEventsManager.OnCompilationFinished(null);
            Assert.That(Height(), Is.EqualTo(3).Within(0.001f), "built once they are compiled, before they are loaded");
        }

        [Test]
        public void AModelMadeWhileScriptsCompile_IsBuiltAfterwards()
        {
            ChiselUnityEventsManager.OnCompilationStarted(null);
            var other = new GameObject("other");
            try
            {
                var made = other.AddComponent<ChiselModelComponent>();
                new GameObject("box").AddComponent<ChiselBoxComponent>().transform.SetParent(other.transform, false);
                EditorUpdate();
                Assert.That(made.Node.Valid, Is.False, "not while scripts compile");

                ChiselUnityEventsManager.OnCompilationFinished(null);
                Assert.That(made.Node.Valid, Is.True);
                Assert.That(made.generated.renderables, Has.Some.Matches<ChiselRenderObjects>(r => r != null && r.HasGeometry));
            }
            finally { Object.DestroyImmediate(other); }
        }

        // The editor's updates stop once play mode is entered
        [Test]
        public void AnEditThatWaits_IsBuiltBeforePlayMode()
        {
            ChiselUnityEventsManager.OnCompilationStarted(null);
            box.Max = new float3(1, 3, 1);
            EditorUpdate();
            ChiselUnityEventsManager.OnPlayModeStateChanged(PlayModeStateChange.ExitingEditMode);
            Assert.That(Height(), Is.EqualTo(3).Within(0.001f));
        }
    }
}
