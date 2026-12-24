using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    public sealed class TestSceneViewTests
    {
        // An error logged while it opens fails the test
        [UnityTest]
        public IEnumerator ASceneView_OpenedAfterTheSelectionChanged_LogsNoErrors([Values] bool destroyed)
        {
            var selected   = Selection.objects;
            var focused    = EditorWindow.focusedWindow;
            var gameObject = new GameObject("selected");
            SceneView sceneView = null;
            try
            {
                Selection.activeGameObject = gameObject;
                // the editor finds its tools out of date in the next update
                yield return null;
                if (destroyed)
                    Object.DestroyImmediate(gameObject);
                sceneView = TestSceneView.Create();
                sceneView.SendEvent(new Event { type = EventType.Layout });
                sceneView.SendEvent(new Event { type = EventType.Repaint });
            }
            finally
            {
                if (sceneView)
                    sceneView.Close();
                if (focused)
                    focused.Focus();
                Selection.objects = selected;
                if (gameObject)
                    Object.DestroyImmediate(gameObject);
            }
        }

        // Unity never frees a closed Scene view, so the tests share one
        [Test]
        public void OpenedAgain_ItIsTheSameView()
        {
            var first = TestSceneView.Open();
            TestSceneView.Close(first);
            var again = TestSceneView.Open();
            try
            {
                Assert.That(again, Is.SameAs(first));
            }
            finally
            {
                TestSceneView.Close(again);
            }
        }

        // It is the Scene view in use, as a new one would be, also when it still had the focus
        [Test]
        public void OpenedAgain_ItIsTheLastActiveView()
        {
            var view = TestSceneView.Open();
            TestSceneView.Close(view);
            TestSceneView.MakeLastActive(null);
            // without one Unity takes the first Scene view there is
            var other = SceneView.lastActiveSceneView;
            Assume.That(other, Is.Not.SameAs(view), "there is another Scene view");
            view = TestSceneView.Open();
            try
            {
                Assert.That(SceneView.lastActiveSceneView, Is.SameAs(view));
            }
            finally
            {
                TestSceneView.Close(view);
            }
        }

        // What one test changed of it is undone for the next
        [Test]
        public void OpenedAgain_ItIsAsItWasMade()
        {
            var view = TestSceneView.Open();
            Rect position; Vector3 pivot; Quaternion rotation; float size; bool orthographic; SceneView.CameraMode cameraMode;
            bool overlaysEnabled, displayed;
            string overlayID;
            try
            {
                position = view.position; pivot = view.pivot; rotation = view.rotation; size = view.size;
                orthographic = view.orthographic; cameraMode = view.cameraMode; overlaysEnabled = view.overlayCanvas.overlaysEnabled;
                Assume.That(view.TryGetOverlay(ChiselViewOptionsToolbar.kOverlayId, out var overlay), Is.True);
                overlayID = overlay.id;
                displayed = overlay.displayed;

                view.position = new Rect(position.x + 50, position.y + 40, position.width - 100, position.height - 80);
                view.LookAt(pivot + new Vector3(3, 2, 1), Quaternion.Euler(10, 70, 0), size * 2, !orthographic, instant: true);
                view.cameraMode = SceneView.GetBuiltinCameraMode(DrawCameraMode.Wireframe);
                view.overlayCanvas.overlaysEnabled = !overlaysEnabled;
                overlay.displayed = !displayed;
                view.camera.worldToCameraMatrix = Matrix4x4.TRS(new Vector3(0, 0, -10), Quaternion.Euler(0, 30, 0), Vector3.one);
                view.camera.projectionMatrix    = Matrix4x4.Ortho(-1, 1, -1, 1, 0.1f, 100);
            }
            finally
            {
                TestSceneView.Close(view);
            }

            view = TestSceneView.Open();
            try
            {
                Assert.That(view.position, Is.EqualTo(position));
                Assert.That(view.pivot, Is.EqualTo(pivot));
                Assert.That(Quaternion.Angle(view.rotation, rotation), Is.LessThan(0.01f));
                Assert.That(view.size, Is.EqualTo(size).Within(1e-4f));
                Assert.That(view.orthographic, Is.EqualTo(orthographic));
                Assert.That(view.cameraMode, Is.EqualTo(cameraMode));
                Assert.That(view.overlayCanvas.overlaysEnabled, Is.EqualTo(overlaysEnabled));
                Assert.That(view.TryGetOverlay(overlayID, out var overlay), Is.True);
                Assert.That(overlay.displayed, Is.EqualTo(displayed));
                // the camera's matrices follow the camera again
                var camera = view.camera;
                var worldToCamera = Matrix4x4.Scale(new Vector3(1, 1, -1)) * camera.transform.worldToLocalMatrix;
                var projection    = camera.orthographic ? Matrix4x4.Ortho(-camera.orthographicSize * camera.aspect, camera.orthographicSize * camera.aspect, -camera.orthographicSize, camera.orthographicSize, camera.nearClipPlane, camera.farClipPlane)
                                                        : Matrix4x4.Perspective(camera.fieldOfView, camera.aspect, camera.nearClipPlane, camera.farClipPlane);
                for (int i = 0; i < 16; i++)
                {
                    Assert.That(camera.worldToCameraMatrix[i], Is.EqualTo(worldToCamera[i]).Within(1e-4f), "world to camera");
                    Assert.That(camera.projectionMatrix[i], Is.EqualTo(projection[i]).Within(1e-4f), "projection");
                }
            }
            finally
            {
                TestSceneView.Close(view);
            }
        }

        // Two users of the one view would change it under each other
        [Test]
        public void OpenedWhileOpen_IsRefused()
        {
            var view = TestSceneView.Open();
            try
            {
                Assert.Throws<System.InvalidOperationException>(() => TestSceneView.Open());
            }
            finally
            {
                TestSceneView.Close(view);
            }
        }
    }
}
