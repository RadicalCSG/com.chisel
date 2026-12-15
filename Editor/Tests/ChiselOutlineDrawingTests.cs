using System;
using Chisel.Core;
using Chisel.Core.Tests;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // What a scene view draws for a generator, the shapes it's placed as, the handles that are lines and the box round it,
    // is drawn as every generator's outline is
    public sealed class ChiselOutlineDrawingTests
    {
        static readonly Bounds kBounds = new(new Vector3(1, 2, 3), new Vector3(2, 4, 6));

        // Runs the action in a layout and then a repaint of a scene view
        static void InASceneView(Action action)
        {
            var focused   = EditorWindow.focusedWindow;
            var sceneView = EditorWindow.CreateWindow<SceneView>();
            var repainted = false;
            void OnSceneGUI(SceneView view)
            {
                if (view != sceneView || repainted)
                    return;
                repainted = Event.current.type == EventType.Repaint;
                action();
            }
            SceneView.duringSceneGui += OnSceneGUI;
            try
            {
                sceneView.position = new Rect(100, 100, 800, 600);
                sceneView.SendEvent(new Event { type = EventType.Layout });
                sceneView.SendEvent(new Event { type = EventType.Repaint });
            }
            finally
            {
                SceneView.duringSceneGui -= OnSceneGUI;
                sceneView.Close();
                if (focused)
                    focused.Focus();
            }
            Assert.That(repainted, Is.True, "repainted");
        }

        static void AssertIsOutline(FakeChiselHandles drawn, int lineCount)
        {
            Assert.That(drawn.StrokesNotOfAnOutline(), Is.Empty);
            Assert.That(drawn.outlines, Has.Count.EqualTo(lineCount));
            Assert.That(drawn.matrix, Is.EqualTo(Matrix4x4.identity), "the matrix it was given");
        }

        static void AssertFills(FakeChiselHandles drawn, Bounds expected)
        {
            var bounds = new Bounds(drawn.outlines[0].from, Vector3.zero);
            foreach (var (from, to) in drawn.outlines)
            {
                bounds.Encapsulate(from);
                bounds.Encapsulate(to);
            }
            Assert.That(Vector3.Distance(bounds.min, expected.min), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(bounds.max, expected.max), Is.LessThan(1e-4f));
        }

        [Test]
        public void ABox()
        {
            var drawn = new FakeChiselHandles();
            InASceneView(() => HandleRendering.RenderBox(drawn, kBounds));
            AssertIsOutline(drawn, 12);
            AssertFills(drawn, kBounds);
        }

        [Test]
        public void ACylinder()
        {
            var drawn = new FakeChiselHandles();
            InASceneView(() => HandleRendering.RenderCylinder(drawn, kBounds, 8));
            AssertIsOutline(drawn, 3 * 8);
            // eight sides have their flats on the box's sides, their corners as far out as its size
            AssertFills(drawn, new Bounds(kBounds.center, Vector3.Scale(kBounds.size, new Vector3(Mathf.Cos(Mathf.PI / 8), 1, Mathf.Cos(Mathf.PI / 8)))));
            Assert.That(drawn.color, Is.EqualTo(Color.white), "the color it was given");
        }

        [Test]
        public void AShape()
        {
            var shape = new Curve2D { closed = true, controlPoints = new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(2, 3) } };
            var drawn = new FakeChiselHandles();
            InASceneView(() => HandleRendering.RenderShape(drawn, shape, 4));
            AssertIsOutline(drawn, 3 * 3);
            AssertFills(drawn, new Bounds(new Vector3(1, 2, 1.5f), new Vector3(2, 4, 3)));
        }

        static FakeChiselHandles Draw(IChiselHandle handle)
        {
            var drawn = new FakeChiselHandles();
            ((ChiselEditorHandles.IChiselEditorHandle)handle).Draw(drawn, focus: false);
            return drawn;
        }

        [Test]
        public void ALineHandle()
        {
            AssertIsOutline(Draw(new ChiselEditorHandles().CreateLineHandle(Vector3.zero, Vector3.one, Color.white)), 1);
        }

        [Test]
        public void ALineLoopHandle()
        {
            AssertIsOutline(Draw(new ChiselEditorHandles().CreateLineLoopHandle(new[] { Vector3.zero, Vector3.right, Vector3.one }, Color.white)), 3);
        }

        [Test]
        public void ACircleHandle([Values(360, 90)] float angles)
        {
            var drawn = Draw(new ChiselEditorHandles().CreateCircleHandle(Vector3.zero, Vector3.up, 2, Color.white, 0, angles));
            Assert.That(drawn.StrokesNotOfAnOutline(), Is.Empty);
            Assert.That(drawn.outlines, Is.Not.Empty);
            foreach (var (from, _) in drawn.outlines)
                Assert.That(from.magnitude, Is.EqualTo(1).Within(1e-4f), "on the circle");
        }

        [Test]
        public void TheBoxHandle()
        {
            var drawn = new FakeChiselHandles();
            InASceneView(() => SceneHandles.BoundsHandle(kBounds, Quaternion.identity, drawn));
            AssertIsOutline(drawn, 12);
            AssertFills(drawn, kBounds);
        }
    }
}
