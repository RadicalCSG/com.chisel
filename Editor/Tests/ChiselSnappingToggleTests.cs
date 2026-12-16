using System;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Unity's snap toggles say when Chisel's controls snap, each kind its own, and the action key held reverses them, as
    // it does for Unity's handles. Chisel's settings only choose what they snap to
    public sealed class ChiselSnappingToggleTests
    {
        Vector3 m_GridSize, m_Move;

        [SetUp]
        public void SetUp()
        {
            m_GridSize = EditorSnapSettings.gridSize;
            m_Move     = EditorSnapSettings.move;
        }

        [TearDown]
        public void TearDown()
        {
            EditorSnapSettings.move     = m_Move;
            EditorSnapSettings.gridSize = m_GridSize;
        }

        internal static EventModifiers ActionKey => Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;

        internal static T WithActionKey<T>(bool held, Func<T> read)
        {
            T result = default;
            GUIEventWindow.Run(new Event { type = EventType.MouseDrag, modifiers = held ? ActionKey : EventModifiers.None }, () => result = read());
            return result;
        }

        [Test]
        public void Moving_SnapsAsUnitysToggleSays_ReversedByTheActionKey([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(move: enabled, rotate: !enabled, scale: !enabled);

            var active = WithActionKey(held, () => (bounds:  Snapping.BoundsSnappingActive,   pivot:    Snapping.PivotSnappingActive,
                                                    grid:    Snapping.GridSnappingActive,     vertices: Snapping.VertexSnappingActive,
                                                    edges:   Snapping.EdgeSnappingActive,     surfaces: Snapping.SurfaceSnappingActive));

            var snaps = enabled != held;
            Assert.That(active, Is.EqualTo((snaps, snaps, snaps, snaps, snaps, snaps)));
        }

        [Test]
        public void Rotating_SnapsAsUnitysToggleSays_ReversedByTheActionKey([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(move: !enabled, rotate: enabled, scale: !enabled);
            Assert.That(WithActionKey(held, () => Snapping.RotateSnappingActive), Is.EqualTo(enabled != held));
        }

        [Test]
        public void Scaling_SnapsAsUnitysToggleSays_ReversedByTheActionKey([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(move: !enabled, rotate: !enabled, scale: enabled);
            Assert.That(WithActionKey(held, () => Snapping.ScaleSnappingActive), Is.EqualTo(enabled != held));
        }

        // the action key doesn't bring back what was turned off in Chisel's toolbar
        [Test]
        public void ChiselsSettings_ChooseWhatMovingSnapsTo([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(all: enabled);
            Snapping.SnapSettings = SnapSettings.GeometryPivotToGrid;

            var active = WithActionKey(held, () => (Snapping.BoundsSnappingActive, Snapping.PivotSnappingActive, Snapping.VertexSnappingActive));

            Assert.That(active, Is.EqualTo((false, enabled != held, false)));
        }

        // Shift with the action key means something else while a box is drawn
        [Test]
        public void AnActionKeyATool_UsesForSomethingElse_ReversesNothing([Values] bool enabled)
        {
            using var toggles = new SnapToggles(all: enabled);
            var taken = Snapping.ActionKeyTaken;
            Snapping.ActionKeyTaken = true;
            try
            {
                var active = WithActionKey(true, () => (Snapping.GridSnappingActive, Snapping.RotateSnappingActive, Snapping.ScaleSnappingActive));
                Assert.That(active, Is.EqualTo((enabled, enabled, enabled)));
            }
            finally
            {
                Snapping.ActionKeyTaken = taken;
            }
        }

        // a polygon decal's corner near an edge of its surface
        [Test]
        public void ADecalsCorner_IsPulledOntoItsSurfacesEdge_WhenSnapping([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(all: enabled);
            var outline = new List<Vector3> { Vector3.zero, new(100, 0, 0), new(100, 0, 100), new(0, 0, 100) };
            var corner  = new Vector3(50, 0, 0.01f);

            var (pulled, snapped) = WithActionKey(held, () => (ChiselPolygonDecalTool.TrySnapToOutline(outline, corner, out var to), to));

            Assert.That(pulled, Is.EqualTo(enabled != held));
            Assert.That(snapped, Is.EqualTo(pulled ? new Vector3(50, 0, 0) : corner));
        }

        // the handle of a 2D shape's rounded corner, near a side of it
        [Test]
        public void ARadiusHandle_IsPulledOntoASide_WhenSnapping([Values] bool enabled, [Values] bool held)
        {
            using var toggles = new SnapToggles(all: enabled);
            var snaps = WithActionKey(held, () => (near: SceneHandles.Curve2DHandleUtility.SnapsOntoSide(2), far: SceneHandles.Curve2DHandleUtility.SnapsOntoSide(4)));
            Assert.That(snaps, Is.EqualTo((enabled != held, false)));
        }

        // points on a surface with the UV tools snap as moving does, the angle they turn over as rotating does
        [Test]
        public void TheUVTools_SnapAsUnitysTogglesSay([Values] bool move, [Values] bool rotate, [Values] bool held)
        {
            using var toggles = new SnapToggles(move, rotate, scale: false);
            var step      = Snapping.RotateSnappingStep;
            var overrides = ChiselUVToolCommon.s_ToolSnapOverrides;
            try
            {
                Snapping.RotateSnappingStep = 15;
                ChiselUVToolCommon.s_ToolSnapOverrides = SnapSettings.UVGeometryEdges | SnapSettings.UVGeometryVertices;
                Snapping.SnapSettings = SnapSettings.AllGeometry | SnapSettings.UVGeometryEdges;

                var (points, angle) = WithActionKey(held, () => (ChiselUVToolCommon.CurrentSnapSettings, ChiselUVToolCommon.SnapAngle(47)));

                Assert.That(points, Is.EqualTo(move != held ? SnapSettings.UVGeometryEdges : SnapSettings.None));
                Assert.That(angle,  Is.EqualTo(rotate != held ? 45 : 47));
            }
            finally
            {
                ChiselUVToolCommon.s_ToolSnapOverrides = overrides;
                Snapping.RotateSnappingStep = step;
            }
        }

        // making the toolbar's buttons changes nothing
        [Test]
        public void TheToolbarsButtons_ShowTheSettings([Values] bool on)
        {
            using var toggles = new SnapToggles(all: true);
            Snapping.SnapSettings = on ? SnapSettings.All : SnapSettings.None;

            var buttons = new ChiselSnappingToggle[] { new BoundsSnappingToggle(), new PivotSnappingToggle(), new EdgeSnappingToggle(), new VertexSnappingToggle(),
                                                       new SurfaceSnappingToggle(), new UVGridSnappingToggle(), new UVEdgeSnappingToggle(), new UVVertexSnappingToggle() };

            Assert.That(buttons, Has.All.Property(nameof(ChiselSnappingToggle.value)).EqualTo(on));
            Assert.That(Snapping.SnapSettings, Is.EqualTo(on ? SnapSettings.All : SnapSettings.None));
        }

        // Unity's own handles in Chisel's tools go to Unity's grid, not steps from where they were
        [Test]
        public void InChiselsTools_UnitysHandlesSnapToTheGrid()
        {
            var tool = ScriptableObject.CreateInstance<ChiselEditGeneratorTool>();
            try     { Assert.That(tool.gridSnapEnabled, Is.True); }
            finally { UnityEngine.Object.DestroyImmediate(tool); }
        }

        // one drag along an arrow, of Chisel's position handle and of Unity's own
        [Test]
        public void ThePositionHandle_SnapsWhenUnitysDoes([Values] bool enabled, [Values] bool held)
        {
            EditorSnapSettings.gridSize = Vector3.one;
            EditorSnapSettings.move     = Vector3.one;
            var chisel = DraggedAlongX(position => SceneHandles.PositionHandle(position, Quaternion.identity), enabled, held);
            var unity  = DraggedAlongX(position => Handles.PositionHandle(position, Quaternion.identity), enabled, held);

            Assert.That(IsOnTheGrid(unity),  Is.EqualTo(enabled != held), $"Unity's is at {unity}");
            Assert.That(IsOnTheGrid(chisel), Is.EqualTo(enabled != held), $"Chisel's is at {chisel}");
        }

        static bool IsOnTheGrid(float x) => Mathf.Abs(x - Mathf.Round(x)) < 1e-3f;

        static float DraggedAlongX(Func<Vector3, Vector3> handle, bool enabled, bool held)
        {
            var position = Vector3.zero;
            using var toggles = new SnapToggles(all: enabled);
            using var mouse   = new SceneViewMouse(() => position = handle(position), Vector3.zero, Quaternion.Euler(20, 10, 0), 5);
            Snapping.SnapSettings = SnapSettings.All;
            var size = 0f;
            mouse.Measure(() => size = HandleUtility.GetHandleSize(Vector3.zero));
            var arrow = Vector3.right * (size * 0.9f);
            mouse.DragTo(arrow, arrow + Vector3.right * 2.3f, held ? ActionKey : EventModifiers.None);
            Assert.That(position.x, Is.EqualTo(2.3f).Within(0.5f), "dragged along");
            return position.x;
        }
    }
}
