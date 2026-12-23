using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A window with only a 2D shape's handle, drawn with a handle matrix and a grid of the test's own, seen by an
    // orthographic camera looking along z, so mouse events can be sent to it
    sealed class Curve2DHandleTestWindow : EditorWindow
    {
        internal const float kPixelsPerUnit = 40;
        static readonly int kHash = "Curve2DHandleTestWindow".GetHashCode();

        internal Matrix4x4        matrix = Matrix4x4.identity;
        internal Grid             grid;
        internal Curve2D          curve;
        internal Curve2DSelection selection = new();
        internal bool             disabled;
        internal Vector2          lastMouse;
        // what is drawn instead of the handle, given the camera, which it sets up itself
        internal System.Action<Camera> onGUI;

        Camera camera;

        void OnEnable()
        {
            wantsMouseMove = true;
            var cameraObject = EditorUtility.CreateGameObjectWithHideFlags("Curve2DHandleTestWindow camera", HideFlags.HideAndDontSave, typeof(Camera));
            camera = cameraObject.GetComponent<Camera>();
            camera.enabled       = false;
            camera.orthographic  = true;
            camera.nearClipPlane = 0.01f;
            camera.farClipPlane  = 100;
            camera.transform.SetPositionAndRotation(new Vector3(0, 0, -50), Quaternion.identity);
        }

        void OnDisable()
        {
            if (camera)
                DestroyImmediate(camera.gameObject);
        }

        /// <summary>Where a world position is seen in the window</summary>
        internal Vector2 ToWindow(Vector3 world) => new(position.width * 0.5f + world.x * kPixelsPerUnit, position.height * 0.5f - world.y * kPixelsPerUnit);

        void OnGUI()
        {
            var evt  = Event.current;
            if (onGUI != null)
            {
                onGUI(camera);
                return;
            }
            var area = new Rect(0, 0, position.width, position.height);
            if (evt.type == EventType.MouseMove)
                lastMouse = evt.mousePosition;
            camera.orthographicSize = area.height * 0.5f / kPixelsPerUnit;
            camera.aspect           = area.width / area.height;
            Handles.SetCamera(area, camera);
            if (evt.type != EventType.Repaint)
            {
                camera.pixelRect = new Rect(Vector2.zero, camera.pixelRect.size);
                Camera.SetupCurrent(camera);
            }
            var id          = GUIUtility.GetControlID(kHash, FocusType.Keyboard);
            var wasDisabled = SceneHandles.Disabled;
            SceneHandles.Disabled = disabled;
            try
            {
                using (new Handles.DrawingScope(matrix))
                    curve = SceneHandles.Curve2DHandle(id, curve, ref selection, grid);
            }
            finally { SceneHandles.Disabled = wasDisabled; }
        }
    }

    // The 2D shape handle with the mouse: a click only selects, except on a point, where it goes through the ways its
    // sides meet. Dragged with any handle matrix, in any plane, on a grid turned any way, a point follows the mouse in the
    // shape's plane and snaps to the grid it lies in. Disabled, it changes nothing
    [TestFixture]
    public sealed class ChiselCurve2DHandleEventTests
    {
        Curve2DHandleTestWindow window;
        SnapToggles             toggles;
        Vector2                 windowOffset;

        static Grid Spaced(Matrix4x4 gridToWorld) => new(gridToWorld, new Vector3(0.5f, 0.5f, 0.5f));

        // the xy plane, where the shape is seen flat
        static Grid FlatGrid => Spaced(Grid.DefaultGrid.GridXY.GridToWorldSpace);

        [SetUp]
        public void SetUp()
        {
            toggles = new SnapToggles(all: true);
            window  = ScriptableObject.CreateInstance<Curve2DHandleTestWindow>();
            window.grid  = FlatGrid;
            window.curve = Square();
            window.ShowUtility();
            window.position = new Rect(100, 100, 600, 600);
            // events sent to a window are placed from its border, above its tab: how far that is off, the window says
            windowOffset = Vector2.zero;
            var sent = new Vector2(300, 300);
            Send(EventType.MouseMove, sent);
            windowOffset = sent - window.lastMouse;
            Send(EventType.Repaint, sent);
        }

        [TearDown]
        public void TearDown()
        {
            if (window)
                window.Close();
            toggles.Dispose();
        }

        static Curve2D Square() => new(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(2, 2), new CurveControlPoint2D(0, 2));

        void Send(EventType type, Vector2 position, Vector2 delta = default, int button = 0)
        {
            position += windowOffset;
            // as the window gets them: a layout before each, which finds what is under the mouse
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = position });
            if (type != EventType.Layout)
                window.SendEvent(new Event { type = type, mousePosition = position, delta = delta, button = button, clickCount = 1 });
        }

        // the shape's place in the window, through the handle matrix
        Vector2 Seen(Vector2 local) => window.ToWindow(window.matrix.MultiplyPoint(local));

        void Click(Vector2 local)
        {
            var at = Seen(local);
            Send(EventType.MouseMove, at);
            Send(EventType.MouseDown, at);
            Send(EventType.MouseUp,   at);
        }

        void Drag(Vector2 local, Vector2 to)
        {
            var at = Seen(local);
            Send(EventType.MouseMove, at);
            Send(EventType.MouseDown, at);
            Send(EventType.MouseDrag, to, to - at);
            Send(EventType.MouseUp,   to);
        }

        static void AreSame(Curve2D shape, Curve2D expected)
        {
            Assert.That(shape.controlPoints.Length, Is.EqualTo(expected.controlPoints.Length));
            for (int i = 0; i < expected.controlPoints.Length; i++)
            {
                var a = shape.controlPoints[i];
                var b = expected.controlPoints[i];
                Assert.That((a.position, a.tangent1, a.tangent2, a.constraint1, a.constraint2), Is.EqualTo((b.position, b.tangent1, b.tangent2, b.constraint1, b.constraint2)), $"point {i}");
            }
        }

        [Test]
        public void ATangentClicked_ChangesNothing()
        {
            var shape = Square();
            SceneHandles.Curve2DHandleUtility.SetPointConstraint(shape, 1, ControlPointConstraint.Mirrored);
            shape.controlPoints[1].tangent1 = new Vector2(1, 1);
            shape.controlPoints[1].tangent2 = new Vector2(-1, -1);
            window.curve = shape;
            var before = new Curve2D(shape);

            // the tangent's handle is the point less its tangent, beside the shape
            Click(shape.controlPoints[1].position - shape.controlPoints[1].tangent1);
            AreSame(window.curve, before);
        }

        [Test]
        public void ASideClicked_ChangesNothing()
        {
            Click(new Vector2(0, 1));
            AreSame(window.curve, Square());
        }

        [Test]
        public void APointClicked_GoesThroughEveryWayItsSidesMeet_InTurn()
        {
            var seen = new List<ControlPointConstraint>();
            Click(new Vector2(2, 2));
            AreSame(window.curve, Square());
            for (int i = 0; i < 4; i++)
            {
                Click(new Vector2(2, 2));
                seen.Add(window.curve.controlPoints[2].constraint1);
            }
            Assert.That(seen, Is.EqualTo(new[] { ControlPointConstraint.Mirrored, ControlPointConstraint.Broken, ControlPointConstraint.Rounded, ControlPointConstraint.Straight }));
        }

        // a click selects the point by itself, whether it was selected with others, others were or none was; only a click
        // on the one point selected changes it
        [TestCase(false, false, false, false)]
        [TestCase(true,  false, false, false)]
        [TestCase(false, true,  true,  false)]
        [TestCase(true,  true,  true,  true)]
        public void APointClicked_IsSelectedByItself_AndChangedByTheNextClick(params bool[] selected)
        {
            window.selection.selectedPoints = selected;
            Click(new Vector2(2, 2));
            AreSame(window.curve, Square());
            Assert.That(window.selection.selectedPoints, Is.EqualTo(new[] { false, false, true, false }));

            Click(new Vector2(2, 2));
            Assert.That(window.curve.controlPoints[2].constraint1, Is.EqualTo(ControlPointConstraint.Mirrored));
            Assert.That(window.curve.controlPoints[1].constraint1, Is.EqualTo(ControlPointConstraint.Straight));
            Assert.That(window.selection.selectedPoints, Is.EqualTo(new[] { false, false, true, false }));
        }

        // the rule both a 2D shape's points and a path's follow
        [Test]
        public void OnlyALeftClickWithoutModifierKeys_ChangesAPointsType()
        {
            static bool Changes(int button, EventModifiers modifiers, bool dragged = false) =>
                SceneHandleUtility.ClickChangesPointType(new Event { button = button, modifiers = modifiers }, dragged);
            Assert.That(Changes(0, EventModifiers.None),     Is.True);
            Assert.That(Changes(0, EventModifiers.CapsLock), Is.True, "not a key that changes what a click does");
            Assert.That(Changes(0, EventModifiers.None, dragged: true), Is.False);
            Assert.That(Changes(2, EventModifiers.None),     Is.False);
            Assert.That(Changes(1, EventModifiers.None),     Is.False);
            foreach (var modifier in new[] { EventModifiers.Shift, EventModifiers.Control, EventModifiers.Alt, EventModifiers.Command })
                Assert.That(Changes(0, modifier), Is.False, modifier.ToString());
        }

        [Test]
        public void Disabled_ItChangesNothing()
        {
            window.disabled = true;
            Click(new Vector2(2, 2));
            Drag(new Vector2(2, 2), Seen(new Vector2(3, 3)));
            Drag(new Vector2(0, 1), Seen(new Vector2(-1, 1)));
            AreSame(window.curve, Square());
        }

        // moved, turned in its plane, sized; or tilted out of the plane the camera looks at
        static readonly Matrix4x4[] kMatrices =
        {
            Matrix4x4.TRS(new Vector3(1, -0.5f, 0), Quaternion.Euler(0, 0, 30), new Vector3(1.5f, 1.5f, 1.5f)),
            Matrix4x4.TRS(new Vector3(-1, 0.5f, 0), Quaternion.Euler(40, 0, 0), Vector3.one),
        };

        [Test]
        public void WithoutSnapping_ADraggedPointStaysUnderTheMouse_WhateverTheHandleMatrix([ValueSource(nameof(kMatrices))] Matrix4x4 matrix)
        {
            using var _ = new SnapToggles(all: false);
            window.matrix = matrix;
            var to = Seen(new Vector2(2, 2)) + new Vector2(23, -37);
            Drag(new Vector2(2, 2), to);
            var moved = window.curve.controlPoints[2].position;
            Assert.That(Vector2.Distance(Seen(moved), to), Is.LessThan(0.01f), $"{moved} is seen at {Seen(moved)}, the mouse at {to}");
            foreach (var other in new[] { 0, 1, 3 })
                Assert.That(window.curve.controlPoints[other].position, Is.EqualTo(Square().controlPoints[other].position), $"point {other}");
        }

        [Test]
        public void ADraggedPoint_SnapsToTheGridItsPlaneIsIn_TurnedAnyWay([Values(0f, 30f, 45f)] float gridDegrees)
        {
            var turned = Matrix4x4.Rotate(Quaternion.Euler(0, 0, gridDegrees)) * Grid.DefaultGrid.GridXY.GridToWorldSpace;
            window.grid = Spaced(turned);
            // further along each of the grid's axes than a snap moves it, as a shorter drag keeps that axis where it started
            var along = new Vector3(1.37f, 0, 1.13f);
            var to    = window.ToWindow(new Vector3(2, 2, 0) + window.grid.GridToWorldSpace.MultiplyVector(along));
            Drag(new Vector2(2, 2), to);
            var world  = (Vector3)window.curve.controlPoints[2].position;
            var onGrid = window.grid.WorldToGridSpace.MultiplyPoint(world);
            Assert.That(world, Is.Not.EqualTo(new Vector3(2, 2, 0)), "it moved");
            foreach (var value in new[] { onGrid.x, onGrid.z })
                Assert.That(Mathf.Abs(value / 0.5f - Mathf.Round(value / 0.5f)), Is.LessThan(1e-3f), $"{world} is {onGrid} on the grid, off its lines");
        }
    }
}
