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
                // a new Scene view is turned as the last one was, and the outline of something round depends on it
                sceneView.LookAt(Vector3.zero, Quaternion.Euler(30, 45, 0), 5, false, true);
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

        // Handles drawing to a list of lines, making the handles a scene view draws
        static FakeChiselHandles Recorder() { return new FakeChiselHandles { allocation = new ChiselEditorHandles() }; }

        // Locked, a generator has no handles, but the lines they are dragged by are its outline
        [Test]
        public void ALockedBoxHandle_IsABox()
        {
            var drawn  = Recorder();
            var bounds = kBounds;
            Assert.That(new ChiselLockedHandles(drawn).DoBoundsHandle(ref bounds), Is.False);
            Assert.That(drawn.boxes, Is.EqualTo(new[] { kBounds }));
        }

        public enum Dragged { Distance, Distances, Slider, Sliders, SliderPosition, SliderPositions, Turn, Turns, Shown }

        static void Drag(IChiselHandles handles, Dragged dragged, IChiselHandle handle)
        {
            var distance = 2.0f;
            var position = Vector3.zero;
            var all      = new[] { handle };
            switch (dragged)
            {
                case Dragged.Distance:        handles.DoDistanceHandle(ref distance, Vector3.zero, Vector3.up, handle); break;
                case Dragged.Distances:       handles.DoDistanceHandle(ref distance, Vector3.zero, Vector3.up, all); break;
                case Dragged.Slider:          handles.DoSlider1DHandle(ref distance, Vector3.zero, Vector3.up, handle); break;
                case Dragged.Sliders:         handles.DoSlider1DHandle(ref distance, Vector3.zero, Vector3.up, all); break;
                case Dragged.SliderPosition:  handles.DoSlider1DHandle(ref position, Vector3.up, handle); break;
                case Dragged.SliderPositions: handles.DoSlider1DHandle(ref position, Vector3.up, all); break;
                case Dragged.Turn:            handles.DoCircleRotationHandle(ref distance, Vector3.zero, Vector3.up, handle); break;
                case Dragged.Turns:           handles.DoCircleRotationHandle(ref distance, Vector3.zero, Vector3.up, all); break;
                case Dragged.Shown:           handles.DoRenderHandles(all); break;
            }
            Assert.That(distance, Is.EqualTo(2));
            Assert.That(position, Is.EqualTo(Vector3.zero));
        }

        [Test]
        public void ALockedLineOrCircle_IsDrawn_ButAPointIsNot([Values] Dragged dragged)
        {
            var drawn  = Recorder();
            var locked = new ChiselLockedHandles(drawn);
            Drag(locked, dragged, locked.CreateLineHandle(Vector3.zero, Vector3.one));
            AssertIsOutline(drawn, 1);
            Drag(locked, dragged, locked.CreateCircleHandle(Vector3.zero, Vector3.up, 2));
            Assert.That(drawn.outlines, Has.Count.GreaterThan(1 + 16));
            Assert.That(drawn.StrokesNotOfAnOutline(), Is.Empty);
            Assert.That(drawn.color, Is.EqualTo(Color.white), "the color it was given");
            var count = drawn.strokes.Count;
            Drag(locked, dragged, locked.CreateNormalHandle(Vector3.zero, Vector3.up));
            Assert.That(drawn.strokes, Has.Count.EqualTo(count), "a point to drag");
        }

        [Test]
        public void ALockedEdge_IsDrawn_UnlessItIsOnlyThereToDrag()
        {
            var drawn  = Recorder();
            var locked = new ChiselLockedHandles(drawn);
            locked.DoEdgeHandle1D(out _, Axis.Y, Vector3.zero, Vector3.right);
            locked.DoEdgeHandle1DOffset(out float _, Axis.Y, Vector3.zero, Vector3.right);
            locked.DoEdgeHandle1DOffset(out Vector3 _, Axis.Y, Vector3.zero, Vector3.right, Vector3.up);
            AssertIsOutline(drawn, 3);
            locked.DoEdgeHandle1D(out _, Axis.Y, Vector3.zero, Vector3.right, thickness: 5);
            locked.DoEdgeHandle1DOffset(out float _, Axis.Y, Vector3.zero, Vector3.right, renderLine: false);
            locked.DoEdgeHandle1DOffset(out Vector3 _, Axis.Y, Vector3.zero, Vector3.right, Vector3.up, renderLine: false);
            locked.DoEdgeHandle1DOffset(out Vector3 _, Axis.Y, Vector3.zero, Vector3.right, Vector3.up, thickness: 5);
            AssertIsOutline(drawn, 3);
        }

        // its outline goes round all of it
        [TestCase(typeof(ChiselBoxDefinition),          1, 1)]
        [TestCase(typeof(ChiselCylinderDefinition),     1, 1)]
        // it has as many sides as it is built with, flat where the circle round it is as wide as it is
        [TestCase(typeof(ChiselCapsuleDefinition),      0.9239f, 1)]
        [TestCase(typeof(ChiselHemisphereDefinition),   1, 0.5f)]
        [TestCase(typeof(ChiselLinearStairsDefinition), 1, 1)]
        [TestCase(typeof(ChiselSpiralStairsDefinition), 2, 1)]
        [TestCase(typeof(ChiselPathedStairsDefinition), 2, 1)]
        public void ALockedGenerator_IsOutlined(Type type, float width, float height)
        {
            var size       = new Vector3(width, height, width);
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            definition.Validate();
            var drawn = Recorder();
            InASceneView(() => definition.OnEdit(new ChiselLockedHandles(drawn)));
            Bounds? filled = null;
            void Add(Vector3 point) { if (filled is { } bounds) { bounds.Encapsulate(point); filled = bounds; } else filled = new Bounds(point, Vector3.zero); }
            foreach (var (from, to) in drawn.outlines) { Add(from); Add(to); }
            foreach (var box in drawn.boxes) { Add(box.min); Add(box.max); }
            Assert.That(filled.HasValue, Is.True, "nothing is drawn");
            Assert.That(Vector3.Distance(filled.Value.size, size), Is.LessThan(0.01f), $"{filled.Value.size}");
        }

        // at each corner of its path the slope of its steps, and along each side of it the edges on the floor and at the top
        [Test]
        public void LockedPathedStairs_ShowTheirEdges([Values] bool closed, [Values(0, 0.3f)] float baseHeight)
        {
            var definition = new ChiselPathedStairsDefinition();
            definition.Reset();
            definition.shape.closed = closed;
            definition.settings.stairs.plateauHeight = baseHeight;
            definition.settings.stairs.Depth = 0.5f;
            definition.Validate();
            var drawn = Recorder();
            InASceneView(() => { drawn.outlines.Clear(); definition.OnEdit(new ChiselLockedHandles(drawn)); });
            var slopes = drawn.outlines.FindAll(line => Mathf.Abs(line.to.y - line.from.y) > 0.01f &&
                                                        new Vector2(line.to.x - line.from.x, line.to.z - line.from.z).magnitude > 0.01f);
            Assert.That(slopes, Has.Count.EqualTo(4));

            var floor  = definition.settings.stairs.bounds.Min.y;
            var top    = definition.settings.stairs.bounds.Max.y;
            var points = definition.shape.controlPoints;
            for (int i = 0; i < (closed ? 4 : 3); i++)
            {
                var from = new Vector3(points[i].position.x, floor, points[i].position.y);
                var to   = new Vector3(points[(i + 1) % 4].position.x, floor, points[(i + 1) % 4].position.y);
                Assert.That(drawn.outlines.FindAll(line => Vector3.Distance(line.from, from) < 1e-4f && Vector3.Distance(line.to, to) < 1e-4f), Has.Count.EqualTo(1), $"on the floor, side {i}");
                var along  = (to - from).normalized;
                var inward = new Vector3(-along.z, 0, along.x);
                var atTop = drawn.outlines.FindAll(line => Mathf.Abs(line.from.y - top) < 1e-4f && Mathf.Abs(line.to.y - top) < 1e-4f &&
                                                           Vector3.Cross(line.to - line.from, along).magnitude < 1e-4f && Vector3.Dot(line.to - line.from, along) > 0 &&
                                                           Mathf.Abs(Vector3.Dot(line.from - from, inward) - 0.5f) < 1e-4f);
                Assert.That(atTop, Has.Count.EqualTo(1), $"at the top, side {i}");
            }
            // nothing floats in between
            Assert.That(drawn.outlines.FindAll(line => Mathf.Abs(line.from.y) < 1e-4f && Mathf.Abs(line.to.y) < 1e-4f), Is.Empty, "the path, at the object's height");
        }

        sealed class CountedHandle : IChiselHandle, ChiselEditorHandles.IChiselEditorHandle
        {
            public int drawn;
            public Color Color { get; set; }
            public bool TryGetClosestPoint(out Vector3 closestPoint, bool interpolate = true) { closestPoint = default; return false; }
            public float MouseDistance() { return float.PositiveInfinity; }
            public void Draw(IChiselHandles handles, bool focus) { drawn++; }
        }

        // a circle is dragged on its plane, which the mouse isn't over when it is above the horizon
        [Test]
        public void ACircle_IsDrawn_WhereverTheMouseIs([Values(-1, 1)] int side)
        {
            var circle  = new CountedHandle();
            var handles = new ChiselEditorHandles();
            InASceneView(() =>
            {
                handles.Start(null, SceneView.currentDrawingSceneView);
                var camera   = Camera.current.transform;
                var center   = camera.position + camera.up * side * 100;
                var diameter = 2.0f;
                handles.DoDistanceHandle(ref diameter, center, camera.up, circle);
                handles.End();
                Assert.That(diameter, Is.EqualTo(2));
            });
            Assert.That(circle.drawn, Is.EqualTo(1));
        }
    }
}
