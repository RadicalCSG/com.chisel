using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The ray through a point in a window is the one handles are picked by: what WorldToGUIPoint puts at that point lies
    // on it, also with something below the camera's view and in a GUI clip, where Unity's own GUIPointToWorldRay is off
    [TestFixture]
    public sealed class ChiselGUIPointRayTests
    {
        Curve2DHandleTestWindow window;

        [SetUp]
        public void SetUp()
        {
            window = ScriptableObject.CreateInstance<Curve2DHandleTestWindow>();
            window.curve = new Curve2D();
            window.ShowUtility();
            window.position = new Rect(100, 100, 600, 500);
        }

        [TearDown]
        public void TearDown()
        {
            if (window)
                window.Close();
        }

        static readonly Vector3[] kPoints = { new(0, 0, 0), new(3, -2, 1), new(-4, 3.5f, -2), new(1.25f, 4, 7) };

        // how far each point is from the ray through where it is seen, by the ray of the test or Unity's, with the camera's
        // view in a part of the window, in a GUI clip, set up as the 2D Shape window sets up its canvas
        List<float> Misses(Rect view, Matrix4x4 matrix, bool unitys, Rect? clipAfterCamera = null)
        {
            var misses = new List<float>();
            window.onGUI = camera =>
            {
                var evt = Event.current;
                if (evt.type != EventType.Layout)
                    return;
                GUI.BeginClip(view);
                camera.orthographicSize = view.height * 0.5f / Curve2DHandleTestWindow.kPixelsPerUnit;
                camera.aspect           = view.width / view.height;
                Handles.SetCamera(new Rect(0, 0, view.width, view.height), camera);
                if (evt.type != EventType.Repaint)
                {
                    camera.pixelRect = new Rect(Vector2.zero, camera.pixelRect.size);
                    Camera.SetupCurrent(camera);
                }
                if (clipAfterCamera.HasValue)
                    GUI.BeginClip(clipAfterCamera.Value);
                using (new Handles.DrawingScope(matrix))
                {
                    foreach (var point in kPoints)
                    {
                        var seen  = HandleUtility.WorldToGUIPoint(point);
                        var ray   = unitys ? HandleUtility.GUIPointToWorldRay(seen) : SceneHandleUtility.GUIPointToWorldRay(seen);
                        var world = matrix.MultiplyPoint(point);
                        misses.Add(Vector3.Cross(ray.direction.normalized, world - ray.origin).magnitude);
                    }
                }
                if (clipAfterCamera.HasValue)
                    GUI.EndClip();
                GUI.EndClip();
            };
            window.SendEvent(new Event { type = EventType.Layout });
            Assert.That(misses.Count, Is.EqualTo(kPoints.Length), "the window was drawn");
            return misses;
        }

        static readonly Matrix4x4 kTurned = Matrix4x4.TRS(new Vector3(1, -0.5f, 2), Quaternion.Euler(20, 30, 40), new Vector3(1.5f, 0.5f, 1));

        // the whole window; below a toolbar with a status bar under it; and moved in from the left too
        static readonly Rect[] kViews = { new(0, 0, 600, 500), new(0, 23, 600, 457), new(30, 23, 500, 400) };

        [Test]
        public void ThePointSeen_IsOnTheRay([ValueSource(nameof(kViews))] Rect view, [Values] bool turned)
        {
            foreach (var miss in Misses(view, turned ? kTurned : Matrix4x4.identity, unitys: false))
                Assert.That(miss, Is.LessThan(1e-3f));
        }

        // a clip begun after the camera is set up, as a group of controls drawn over the view is
        [Test]
        public void ThePointSeen_IsOnTheRay_InAClipInTheView([Values] bool turned)
        {
            foreach (var miss in Misses(kViews[1], turned ? kTurned : Matrix4x4.identity, unitys: false, clipAfterCamera: new Rect(15, 10, 400, 300)))
                Assert.That(miss, Is.LessThan(1e-3f));
        }

        // what the ray is there for
        [Test]
        public void UnitysRay_IsOff_WithSomethingBelowTheView()
        {
            var misses = Misses(kViews[1], Matrix4x4.identity, unitys: true);
            Assert.That(misses.TrueForAll(miss => miss > 0.1f), Is.True, string.Join(", ", misses));
        }
    }
}
