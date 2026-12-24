using System.Collections.Generic;
using System.Reflection;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The 2D shape window edits a generator's own shape or a shared one, with the handle the shape has in the scene
    [TestFixture]
    public sealed partial class ChiselShapeWindowTests
    {
        readonly List<Object> created = new();
        ChiselShapeWindow     window;
        float                 gridSize;
        SnapToggles           toggles;
        int                   undoGroup;
        PivotMode             pivotMode;
        float                 rotateStep, scaleStep;
        string                copyBuffer;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            gridSize  = ChiselEditorSettings.UniformSnapSize;
            ChiselEditorSettings.UniformSnapSize = 0.25f;
            toggles = new SnapToggles(all: true);
            pivotMode  = Tools.pivotMode;
            rotateStep = EditorSnapSettings.rotate;
            scaleStep  = EditorSnapSettings.scale;
            copyBuffer = EditorGUIUtility.systemCopyBuffer;
            window = ScriptableObject.CreateInstance<ChiselShapeWindow>();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselEditorSettings.UniformSnapSize = gridSize;
            toggles.Dispose();
            Tools.pivotMode          = pivotMode;
            EditorSnapSettings.rotate = rotateStep;
            EditorSnapSettings.scale  = scaleStep;
            EditorGUIUtility.systemCopyBuffer = copyBuffer;
            // a test stopped during a drag doesn't leave the mouse held for the ones after it
            GUIUtility.hotControl = 0;
            if (window)
            {
                // a window that was never shown has no host to close
                if (shown) window.Close();
                else       Object.DestroyImmediate(window);
            }
            shown = false;
            Undo.RevertAllDownToGroup(undoGroup);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        static Curve2D Square() => new(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));

        ChiselShapeAsset Shared()
        {
            var shared = ScriptableObject.CreateInstance<ChiselShapeAsset>();
            created.Add(shared);
            shared.Shape = Square();
            return shared;
        }

        ChiselExtrudedShapeComponent Extruded()
        {
            var model = new GameObject("__ChiselShapeWindowTests").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var generator = new GameObject("Shape").AddComponent<ChiselExtrudedShapeComponent>();
            generator.transform.SetParent(model.transform, false);
            generator.Shape = Square();
            return generator;
        }

        static Vector2[] Positions(Curve2D shape) => System.Array.ConvertAll(shape.controlPoints, point => point.position);

        [Test]
        public void AnObject_IsEditedByTheShapeItUses()
        {
            var generator = Extruded();
            var shared    = Shared();
            Assert.That(ChiselShapeWindow.ShapeOf(generator.gameObject), Is.SameAs(generator), "its own");
            generator.SharedShape = shared;
            Assert.That(ChiselShapeWindow.ShapeOf(generator.gameObject), Is.SameAs(shared), "the shared one");
            Assert.That(ChiselShapeWindow.ShapeOf(shared), Is.SameAs(shared));
            Assert.That(ChiselShapeWindow.ShapeOf(generator.transform.parent.gameObject), Is.Null, "a model has no shape");
            Assert.That(ChiselShapeWindow.ShapeOf(null), Is.Null);
        }

        [Test]
        public void AnOutlineDrawnInsideTheShape_IsAHole_AndUndoTakesItOut([Values] bool sharedShape)
        {
            var generator = Extruded();
            if (sharedShape)
                generator.SharedShape = Shared();
            window.Edit(generator);
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            foreach (var corner in new Vector2[] { new(1, 1), new(2, 1), new(2, 2) })
                window.AddCorner(corner);
            Undo.IncrementCurrentGroup();

            Assert.That(window.FinishDrawing(), Is.True);

            Assert.That(generator.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(generator.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6 }), "what was drawn is selected");

            Undo.PerformUndo();
            Assert.That(generator.Shape.OutlineCount, Is.EqualTo(1));
            Assert.That(generator.SurfaceDefinition.surfaces.Length, Is.EqualTo(6));
        }

        [Test]
        public void AnOutlineOfTwoCorners_IsNotFinished()
        {
            window.Edit(Shared());
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            window.AddCorner(new Vector2(1, 1));
            window.AddCorner(new Vector2(1, 1));
            window.AddCorner(new Vector2(2, 1));
            Assert.That(window.FinishDrawing(), Is.False);
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(1));
        }

        [Test]
        public void ARectangle_SelectsThePointsInIt()
        {
            window.Edit(Shared());
            window.SelectIn(new Vector2(5, 5), new Vector2(3, -1), SelectionType.Replace);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 2 }), "dragged either way");
            window.SelectIn(new Vector2(-1, -1), new Vector2(1, 1), SelectionType.Additive);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2 }));
            window.SelectIn(new Vector2(3, 3), new Vector2(5, 5), SelectionType.Subtractive);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1 }));
            window.SelectIn(new Vector2(2, 2), new Vector2(2, 2), SelectionType.Replace);
            Assert.That(window.SelectedIndices(), Is.Empty, "a click beside everything");
        }

        [Test]
        public void RemovingPoints_LeavesAtLeastATriangle()
        {
            window.Edit(Shared());
            window.SelectIn(new Vector2(-1, -1), new Vector2(1, 1), SelectionType.Replace);
            Assert.That(window.RemoveSelected(), Is.True);
            Assert.That(Positions(window.Shape), Is.EqualTo(new Vector2[] { new(4, 0), new(4, 4), new(0, 4) }));
            window.SelectIn(new Vector2(-1, -1), new Vector2(5, 1), SelectionType.Replace);
            Assert.That(window.RemoveSelected(), Is.False);
            Assert.That(window.Shape.controlPoints.Length, Is.EqualTo(3));
        }

        [Test]
        public void TypeAndOperation_ChangeWhatIsSelected()
        {
            window.Edit(Shared());
            window.Change("Hole", shape => shape.WithOutlineInTheMiddle(ShapeLibrary.Square()));
            window.SelectOutline(1);
            Assert.That(window.SetType(ControlPointConstraint.Rounded), Is.True);
            for (int p = 0; p < 8; p++)
                Assert.That(window.Shape.controlPoints[p].constraint1, Is.EqualTo(p < 4 ? ControlPointConstraint.Straight : ControlPointConstraint.Rounded), $"point {p}");
            Assert.That(window.Shape.controlPoints[4].radius, Is.GreaterThan(0));
            Assert.That(window.SetOperation(1, ShapeOperation.Additive), Is.True);
            Assert.That(window.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));
        }

        // twice the area of what is drawn as filled
        static float Filled(Curve2D shape)
        {
            var triangles = new List<Vector3>();
            ChiselShapeWindow.GetFill(shape, triangles);
            var twice = 0f;
            for (int i = 0; i < triangles.Count; i += 3)
                twice += Mathf.Abs(Vector3.Cross(triangles[i + 1] - triangles[i], triangles[i + 2] - triangles[i]).z);
            return twice;
        }

        [Test]
        public void TheFill_LeavesHolesOpen()
        {
            Assert.That(Filled(Square()), Is.EqualTo(2 * 16f).Within(1e-3f));
            var hole = new CurveControlPoint2D[] { new(1, 1), new(3, 1), new(3, 3), new(1, 3) };
            Assert.That(Filled(Square().WithOutline(hole, ShapeOperation.Subtractive)), Is.EqualTo(2 * 12f).Within(1e-3f));
        }

        bool    shown;
        Vector2 windowOffset;

        void Show(float width = 840)
        {
            window.ShowUtility();
            shown = true;
            window.position = new Rect(100, 100, width, 600);
            // events sent to a window are placed from its border, above its tab: how far that is off, the cursor says
            windowOffset = Vector2.zero;
            var sent = new Vector2(300, 300);
            Send(EventType.MouseMove, sent);
            Assert.That(window.Cursor, Is.Not.Null, "over the canvas");
            windowOffset = sent - window.ToWindow(window.Cursor.Value);
            // the first time it is drawn it shows the whole shape
            Send(EventType.Repaint, sent);
        }

        // where the mouse was last sent
        Vector2 mouse;

        // a point is highlighted while the mouse is over its row in the hierarchy or over it on the canvas, until it leaves
        // it or the window; over a side both its points are
        [Test]
        public void APointUnderTheMouse_IsHovered_InTheHierarchy_AndOnTheCanvas([Values] bool sharedShape)
        {
            var generator = Extruded();
            if (sharedShape)
                generator.SharedShape = Shared();
            window.Edit(generator);
            Show();
            var row = window.HierarchyRow(ChiselShapeOutlineTreeView.IdOfPoint(window.Shape, 2));
            Assert.That(row.height, Is.GreaterThan(0), "the hierarchy shows the points");

            Send(EventType.MouseMove, row.center);
            Assert.That(window.HoveredPoints, Is.EqualTo(new[] { 2 }), "its row");
            Assert.That(window.HoveredOutlines, Is.Empty, "not its outline");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(2, 2)));
            Assert.That(window.HoveredPoints, Is.Empty, "over the surface");
            Assert.That(window.HoveredOutlines, Is.EqualTo(new[] { 0 }));
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 0)));
            Assert.That(window.HoveredPoints, Is.EqualTo(new[] { 1 }), "over a point");
            Assert.That(window.HoveredOutlines, Is.Empty, "a press there picks the point");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 2)));
            Assert.That(window.HoveredPoints, Is.EquivalentTo(new[] { 1, 2 }), "over a side");
            Send(EventType.MouseLeaveWindow, mouse);
            Assert.That(window.HoveredPoints, Is.Empty, "out of the window");
        }

        // what can be done stays put while the place after it changes, and is cut off before the place is
        [Test]
        public void TheStatusBarsHint_StaysPut_AsThePlaceChanges()
        {
            Assert.That(ChiselShapeWindow.StatusHintWidth(1000, 400, 60), Is.EqualTo(ChiselShapeWindow.StatusHintWidth(1000, 400, 90)));
            Assert.That(ChiselShapeWindow.StatusHintWidth(1000, 400, 60), Is.GreaterThan(400), "with room between them");
            Assert.That(ChiselShapeWindow.StatusHintWidth(300, 400, 60), Is.EqualTo(240), "too narrow for both");
        }

        // the status bar has the place of the point under the mouse or held, not of the mouse beside its middle
        [Test]
        public void TheStatusBar_ShowsWhereThePointUnderTheMouseIs()
        {
            window.Edit(Shared());
            Show();
            string Place() => window.StatusPlace;
            string Text(float x, float y) => $"{Units.ToDistanceString(x)}, {Units.ToDistanceString(y)}";
            var beside = new Vector2(2, 1);
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 4)) + beside);
            Assert.That(Place(), Is.EqualTo(Text(4, 4)), "over a point");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 2)) + beside, modifiers: EventModifiers.Shift);
            Assert.That(Place(), Does.StartWith(Units.ToDistanceString(4f) + ","), "on the side, where Shift adds a point");
            Send(EventType.MouseDown, window.ToWindow(new Vector2(4, 4)) + beside);
            Send(EventType.MouseDrag, window.ToWindow(new Vector2(20, 4)) + beside, window.ToWindow(new Vector2(20, 4)) - window.ToWindow(new Vector2(4, 4)));
            Assert.That(window.Cursor, Is.Null, "off the canvas");
            Assert.That(Place(), Is.EqualTo(Text(20, 4)), "dragged off the canvas");
            Send(EventType.MouseUp, mouse);
            Send(EventType.MouseMove, window.HierarchyRow(ChiselShapeOutlineTreeView.IdOfPoint(window.Shape, 3)).center);
            Send(EventType.Repaint, mouse);
            Assert.That(Place(), Is.EqualTo(Text(0, 4)), "over its row in the hierarchy");
        }

        void Send(EventType type, Vector2 position, Vector2 delta = default, EventModifiers modifiers = EventModifiers.None, int button = 0, int clickCount = 1)
        {
            mouse     = position;
            position += windowOffset;
            // as the window gets them: a layout before each, which finds what is under the mouse
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = position, modifiers = modifiers });
            if (type != EventType.Layout)
                window.SendEvent(new Event { type = type, mousePosition = position, delta = delta, modifiers = modifiers, button = button, clickCount = clickCount });
        }

        void Drag(Vector2 from, Vector2 to, EventModifiers modifiers = EventModifiers.None)
        {
            var a = window.ToWindow(from);
            var b = window.ToWindow(to);
            Send(EventType.MouseMove, a, modifiers: modifiers);
            Send(EventType.MouseDown, a, modifiers: modifiers);
            Send(EventType.MouseDrag, b, b - a, modifiers);
            Send(EventType.MouseUp,   b, modifiers: modifiers);
        }

        [Test]
        public void APointDragged_MovesOnTheGrid_AndOneUndoTakesItBack([Values] bool sharedShape)
        {
            var generator = Extruded();
            if (sharedShape)
                generator.SharedShape = Shared();
            window.Edit(generator);
            Show();
            Undo.IncrementCurrentGroup();

            Drag(new Vector2(4, 4), new Vector2(3.02f, 2.97f));
            Assert.That(Positions(generator.Shape), Is.EqualTo(new Vector2[] { new(0, 0), new(4, 0), new(3, 3), new(0, 4) }));

            Undo.PerformUndo();
            Assert.That(Positions(generator.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void SelectedPoints_AreDraggedTogether()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            Drag(new Vector2(3.5f, -0.5f), new Vector2(4.5f, 4.5f));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 2 }), "in the rectangle");
            Drag(new Vector2(4, 4), new Vector2(3.02f, 3.97f));
            Assert.That(Positions(window.Shape), Is.EqualTo(new Vector2[] { new(0, 0), new(3, 0), new(3, 4), new(0, 4) }));
        }

        // the modifier keys do the same for a point, a side and an outline's surface: Shift adds what is clicked, the action
        // key takes it out, also when it is all that was selected
        [TestCase(4, 4, new[] { 2 },          TestName = "ModifierClicks_AddAndTakeOut(a point)")]
        [TestCase(4, 2, new[] { 1, 2 },       TestName = "ModifierClicks_AddAndTakeOut(a side)")]
        [TestCase(0.5f, 2, new[] { 0, 1, 2, 3 }, TestName = "ModifierClicks_AddAndTakeOut(an outline)")]
        public void ModifierClicks_AddAndTakeOut(float x, float y, int[] clicked)
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            var at        = new Vector2(x, y);
            var actionKey = Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;
            var before    = Positions(window.Shape);
            var other     = new[] { 5 };
            var both      = new List<int>(clicked) { 5 };

            window.SelectPoints(other);
            Click(at, EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(both), "added to another outline's point");
            Click(at, EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(both), "Shift again takes nothing out");
            Click(at, actionKey);
            Assert.That(window.SelectedIndices(), Is.EqualTo(other), "taken out");
            Click(at, actionKey);
            Assert.That(window.SelectedIndices(), Is.EqualTo(other), "not selected, nothing changes");
            window.SelectPoints(clicked);
            Click(at, actionKey);
            Assert.That(window.SelectedIndices(), Is.Empty, "the last ones taken out");
            Click(at, EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(clicked), "added to nothing");
            Assert.That(Positions(window.Shape), Is.EqualTo(before), "the shape stays as it is");
        }

        // as with points: Shift adds the side's two to what is selected. Only a drag puts a
        // point on the side, not a click that slips a little
        [Test]
        public void ShiftClickedSide_AddsItsPointsToTheSelection()
        {
            window.Edit(Shared());
            Show();
            window.SelectPoints(new[] { 0 });
            Click(new Vector2(4, 2), EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2 }), "added");
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())), "no point added");

            window.SelectPoints(new[] { 0 });
            var at    = window.ToWindow(new Vector2(4, 2));
            var slip  = new Vector2(SceneHandleUtility.kDragThreshold - 1, 0);
            Send(EventType.MouseMove, at, modifiers: EventModifiers.Shift);
            Send(EventType.MouseDown, at, modifiers: EventModifiers.Shift);
            Send(EventType.MouseDrag, at + slip, slip, modifiers: EventModifiers.Shift);
            Send(EventType.MouseUp,   at + slip, modifiers: EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2 }), "slipped");
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())), "no point added");
        }

        [Test]
        public void ShiftDraggedSide_HasANewPoint()
        {
            window.Edit(Shared());
            Show();
            Drag(new Vector2(4, 2), new Vector2(5.02f, 2.03f), EventModifiers.Shift);
            Assert.That(Positions(window.Shape), Is.EqualTo(new Vector2[] { new(0, 0), new(4, 0), new(5, 2), new(4, 4), new(0, 4) }));
        }

        [Test]
        public void APointClicked_ChangesHowItsSidesMeet()
        {
            window.Edit(Shared());
            Show();
            Click(new Vector2(4, 4));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 2 }));
            Assert.That(window.Shape.controlPoints[2].constraint1, Is.EqualTo(ControlPointConstraint.Straight), "only selected");
            Click(new Vector2(4, 4));
            Assert.That(window.Shape.controlPoints[2].constraint1, Is.Not.EqualTo(ControlPointConstraint.Straight));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void ALockedShape_StaysAsItIs()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            shared.hideFlags |= HideFlags.NotEditable;
            Drag(new Vector2(4, 4), new Vector2(3.02f, 2.97f));
            Assert.That(window.Change("Hole", shape => shape.WithOutlineInTheMiddle(ShapeLibrary.Square())), Is.False);
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(Square())));
        }

        // pressed and let go of
        void Click(Vector2 place, EventModifiers modifiers = EventModifiers.None)
        {
            var at = window.ToWindow(place);
            Send(EventType.MouseMove, at, modifiers: modifiers);
            Send(EventType.MouseDown, at, modifiers: modifiers);
            Send(EventType.MouseUp,   at, modifiers: modifiers);
        }

        // more of the canvas beside the shape
        void ZoomOut()
        {
            for (int i = 0; i < 6; i++)
                Send(EventType.ScrollWheel, window.ToWindow(new Vector2(2, 2)), Vector2.up);
        }

        static Curve2D SquareWithHole() =>
            Square().WithOutline(new CurveControlPoint2D[] { new(1, 1), new(3, 1), new(3, 3), new(1, 3) }, ShapeOperation.Subtractive);

        // next to the first corner on the canvas, or where the grid has the first corner as the nearest place
        [Test]
        public void AClickByTheFirstCorner_ClosesTheOutline([Values] bool byTheGrid)
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            if (byTheGrid)
                ChiselEditorSettings.UniformSnapSize = 1;
            var offset = byTheGrid ? new Vector2(0.4f, -0.4f) : window.FromWindow(new Vector2(5, 4)) - window.FromWindow(Vector2.zero);
            window.SetTool(ChiselShapeWindow.Tool.Draw);

            Click(new Vector2(6, 0));
            Click(new Vector2(6, 0));
            Click(new Vector2(7, 0));
            Click(new Vector2(6, 0));
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Draw), "two corners are no outline");
            Click(new Vector2(7, 1));
            Click(new Vector2(6, 0) + offset);

            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(Positions(window.Shape)[4..], Is.EqualTo(new Vector2[] { new(6, 0), new(7, 0), new(7, 1) }), "each corner once");
        }

        static void AreAt(Vector2[] positions, Vector2[] expected)
        {
            Assert.That(positions.Length, Is.EqualTo(expected.Length));
            for (int i = 0; i < expected.Length; i++)
                Assert.That(Vector2.Distance(positions[i], expected[i]), Is.LessThan(0.005f), $"{positions[i]} instead of {expected[i]}");
        }

        [Test]
        public void ACornerDrawn_SnapsAsUnitysToggleSays_ReversedByTheActionKey([Values] bool enabled, [Values] bool held)
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            EditorSnapSettings.snapEnabled = enabled;

            var modifiers = held ? ChiselSnappingToggleTests.ActionKey : EventModifiers.None;
            var clicked   = new Vector2[] { new(5.6f, 0.1f), new(6.9f, 0.1f), new(6.9f, 1.1f) };
            foreach (var place in clicked)
                Click(place, modifiers);
            Assert.That(window.FinishDrawing(), Is.True);

            var drawn = Positions(window.Shape)[4..];
            if (enabled != held)
                Assert.That(drawn, Is.EqualTo(new Vector2[] { new(5.5f, 0), new(7, 0), new(7, 1) }));
            else
                AreAt(drawn, clicked);
        }

        // the action key pressed before a drag selects; pressed during it, it reverses the toggle
        [Test]
        public void WhatIsDragged_SnapsAsUnitysToggleSays_ReversedByTheActionKey([Values] bool enabled, [Values] bool held, [Values] bool bySurface)
        {
            window.Edit(Shared());
            Show();
            EditorSnapSettings.snapEnabled = enabled;

            Vector2 from = window.ToWindow(bySurface ? new Vector2(2, 2) : new Vector2(4, 4)), by = new(0.6f, 0.4f);
            var to = window.ToWindow(window.FromWindow(from) + by);
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from, held ? ChiselSnappingToggleTests.ActionKey : EventModifiers.None);
            Send(EventType.MouseUp,   to);

            var moved    = enabled != held ? new Vector2(0.5f, 0.5f) : by;
            var expected = Positions(Square());
            for (int p = 0; p < expected.Length; p++)
                expected[p] += bySurface || p == 2 ? moved : Vector2.zero;
            AreAt(Positions(window.Shape), expected);
        }

        [Test]
        public void AnOutlineClicked_IsSelected()
        {
            var shared = Shared();
            shared.Shape = SquareWithHole();
            window.Edit(shared);
            Show();

            Click(new Vector2(0.5f, 2));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2, 3 }), "on its surface");
            Click(new Vector2(2, 2));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6, 7 }), "in the hole");
            Click(new Vector2(0.5f, 2), EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Has.Count.EqualTo(8), "added with Shift");
            Click(new Vector2(4, 2));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 2 }), "on a side: its two points");
            Click(new Vector2(0.5f, 2));
            Click(new Vector2(4, 2));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 2 }), "also of a selected outline");
            Click(new Vector2(4.5f, 2));
            Assert.That(window.SelectedIndices(), Is.Empty, "beside everything");
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(SquareWithHole())), "nothing has moved");
        }

        [Test]
        public void AnOutlineDraggedByItsSurface_MovesOnTheGrid_AndOneUndoTakesItBack([Values] bool sharedShape)
        {
            var generator = Extruded();
            if (sharedShape)
                generator.SharedShape = Shared();
            window.Edit(generator);
            window.Change("Hole", _ => SquareWithHole());
            Show();
            Undo.IncrementCurrentGroup();

            Drag(new Vector2(2, 2), new Vector2(2.52f, 1.73f));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6, 7 }));
            Assert.That(Positions(generator.Shape), Is.EqualTo(new Vector2[]
            {
                new(0, 0), new(4, 0), new(4, 4), new(0, 4), new(1.5f, 0.75f), new(3.5f, 0.75f), new(3.5f, 2.75f), new(1.5f, 2.75f)
            }));

            Undo.PerformUndo();
            Assert.That(Positions(generator.Shape), Is.EqualTo(Positions(SquareWithHole())));
        }

        // a press changes nothing on an outline a click would select: let go of, it is a click; dragged, the outline is
        // selected as the drag starts, and moves
        [Test]
        public void APressOnAnOutline_SelectsItOnlyWhenLetGoOfOrDragged([Values] bool dragged)
        {
            var shared = Shared();
            shared.Shape = SquareWithHole();
            window.Edit(shared);
            Show();

            var at = window.ToWindow(new Vector2(2, 2));
            Send(EventType.MouseMove, at);
            Send(EventType.MouseDown, at);
            Assert.That(window.SelectedIndices(), Is.Empty, "pressed");
            var to = window.ToWindow(dragged ? new Vector2(2.52f, 1.73f) : new Vector2(2, 2)) + new Vector2(1, 0);
            Send(EventType.MouseDrag, to, to - at);
            Assert.That(window.SelectedIndices(), dragged ? Is.EqualTo(new[] { 4, 5, 6, 7 }) : Is.Empty, "dragged");
            Send(EventType.MouseUp, to);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6, 7 }), "let go of");
            Assert.That(Positions(shared.Shape)[4], Is.EqualTo(dragged ? new Vector2(1.5f, 0.75f) : new Vector2(1, 1)));
        }

        public enum Dragged { Surface, Point, ScaleTool }

        // a drag's undo group holds nothing but the drag: a change made before it, in the same group, stays
        [Test]
        public void ADragCanceled_TakesBackOnlyTheDrag([Values] Dragged dragged)
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            window.Change("Hole", _ => SquareWithHole());
            Vector2 from = new(2, 2);
            if (dragged == Dragged.Point)
                from = new Vector2(3, 3);
            if (dragged == Dragged.ScaleTool)
            {
                window.SelectOutline(1);
                window.PickTool(ChiselShapeWindow.Tool.Scale);
                Send(EventType.Repaint, mouse);
                Assume.That(window.HandleSize, Is.GreaterThan(0));
                // on the end of its x axis, from the middle of the hole
                from = new Vector2(2, 2) + new Vector2(window.HandleSize, 0);
            }
            var a = window.ToWindow(from);
            // the scale handle past twice its length, which is twice the size whatever Unity's scale snap is
            var b = window.ToWindow(from + (dragged == Dragged.ScaleTool ? new Vector2(window.HandleSize * 1.1f, 0.3f) : new Vector2(0.5f, 0.5f)));
            Send(EventType.MouseMove, a);
            Send(EventType.MouseDown, a);
            Send(EventType.MouseDrag, b, b - a);
            Assume.That(Positions(shared.Shape), Is.Not.EqualTo(Positions(SquareWithHole())), "dragged");
            Assert.That(window.CancelDrag(), Is.True);
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(SquareWithHole())));
        }

        void Key(KeyCode key, Vector2 position)
        {
            position += windowOffset;
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = position });
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, mousePosition = position });
        }

        // the keys are the window's, wherever the mouse is in it: over the hierarchy or the status bar too
        [Test]
        public void EscapeAndEnter_WorkWithTheMouseOffTheCanvas([Values] bool overStatusBar, [Values] bool finish)
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Click(new Vector2(6, 0));
            Click(new Vector2(7, 0));
            Click(new Vector2(7, 1));
            var away = overStatusBar ? new Vector2(400, window.position.height - 5) : new Vector2(10, 300);
            Send(EventType.MouseMove, away);
            Assume.That(window.Cursor, Is.Null, "off the canvas");
            Key(finish ? KeyCode.Return : KeyCode.Escape, away);
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(finish ? 2 : 1));
        }

        [Test]
        public void TheStatusBar_ShowsWhereTheMouseIs_InTheDistanceUnit()
        {
            window.Edit(Shared());
            Show();
            var unit = Units.ActiveDistanceUnit;
            try
            {
                Units.ActiveDistanceUnit = DistanceUnit.Centimeters;
                Send(EventType.MouseMove, window.ToWindow(new Vector2(2, 1)));
                Assert.That(window.StatusPlace, Is.EqualTo("200 cm, 100 cm"));
            }
            finally { Units.ActiveDistanceUnit = unit; }
        }

        public enum DrawingButton { Finish, TakeBackPoint, Cancel }

        // while an outline is drawn, its keys are buttons too, so they can be found
        [Test]
        public void WhileDrawing_TheStatusBarHasButtonsForFinishTakeBackPointAndCancel([Values] DrawingButton button)
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            Send(EventType.Repaint, mouse);
            Assert.That(window.DrawingButtonRect((int)button).width, Is.Zero, "not while nothing is drawn");
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Click(new Vector2(6, 0));
            Click(new Vector2(7, 0));
            Click(new Vector2(7, 1));
            Send(EventType.Repaint, mouse);
            var at = window.DrawingButtonRect((int)button).center;
            Assert.That(at, Is.Not.EqualTo(Vector2.zero), "shown");
            Send(EventType.MouseMove, at);
            Send(EventType.MouseDown, at);
            Send(EventType.MouseUp,   at);
            switch (button)
            {
                case DrawingButton.Finish:
                    Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
                    Assert.That(window.Shape.OutlineCount, Is.EqualTo(2));
                    break;
                case DrawingButton.TakeBackPoint:
                    Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Draw));
                    Assert.That(window.FinishDrawing(), Is.False, "two corners left");
                    break;
                case DrawingButton.Cancel:
                    Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
                    Assert.That(window.Shape.OutlineCount, Is.EqualTo(1));
                    break;
            }
        }

        [Test]
        public void ALockedOutline_IsntMovedByItsSurface()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            shared.hideFlags |= HideFlags.NotEditable;
            Drag(new Vector2(2, 2), new Vector2(3, 3));
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void AShiftDragOverTheSurface_AddsThePointsInIt()
        {
            window.Edit(Shared());
            Show();
            window.SelectIn(new Vector2(-1, -1), new Vector2(1, 1), SelectionType.Replace);
            Drag(new Vector2(3, 3), new Vector2(4.5f, 4.5f), EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void TheRightButton_MovesTheView()
        {
            window.Edit(Shared());
            Show();
            var from   = window.ToWindow(new Vector2(2, 2));
            var moved  = new Vector2(40, -30);
            var before = window.ToWindow(Vector2.zero);
            Send(EventType.MouseDown, from, button: 1);
            Send(EventType.MouseDrag, from + moved, moved, button: 1);
            Send(EventType.MouseUp,   from + moved, button: 1);
            Assert.That(Vector2.Distance(window.ToWindow(Vector2.zero), before + moved), Is.LessThan(0.01f));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
            Assert.That(window.SelectedIndices(), Is.Empty);
        }

        [Test]
        public void TheContextMenu_SetsWhatAnOutlineDoes()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            Vector2 OnCanvas(Vector2 place) => window.ToCanvas(place);

            var menu = window.MenuAt(OnCanvas(new Vector2(2, 2)));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6, 7 }), "what the menu is for");
            Assert.That(ChiselMenuItems.Named(menu, "Subtractive").isSet, Is.True);
            Assert.That(ChiselMenuItems.Named(menu, "Additive").isSet, Is.False);
            Assert.That(ChiselMenuItems.Named(menu, "Cut").Enabled, Is.True, "with Copy and Duplicate");
            ChiselMenuItems.Named(menu, "Additive").func();
            Assert.That(window.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));

            menu = window.MenuAt(OnCanvas(new Vector2(0.5f, 2)));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2, 3 }));
            Assert.That(ChiselMenuItems.Named(menu, "Subtractive").Enabled, Is.False, "there is nothing to cut the first outline out of");

            menu = window.MenuAt(OnCanvas(new Vector2(4.5f, 2)));
            Assert.That(ChiselMenuItems.Groups(menu), Is.EqualTo(new[] { new[] { "Draw Outline" } }), "beside everything");
            ChiselMenuItems.Named(menu, "Draw Outline").func();
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Draw));
        }

        // Unity's menus have no headers: what is done to the points, to their outlines and to the shape come in that
        // order, apart, with lines between them and none at either end
        [Test]
        public void TheContextMenusItems_AreGroupedByWhatTheyAreDoneTo()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            var groups = ChiselMenuItems.Groups(window.MenuAt(window.ToCanvas(new Vector2(4, 4))));
            Assert.That(groups.TrueForAll(group => group.Count > 0), Is.True, "no line at an end, nor two together");
            int GroupOf(string name) => groups.FindIndex(group => group.Contains(name));
            Assert.That(GroupOf("Straight"),       Is.EqualTo(0));
            Assert.That(GroupOf("Delete Point"),   Is.GreaterThan(GroupOf("Straight")));
            Assert.That(GroupOf("Intersecting"),   Is.GreaterThan(GroupOf("Delete Point")));
            Assert.That(GroupOf("Select Outline"), Is.GreaterThan(GroupOf("Intersecting")));
            Assert.That(GroupOf("Draw Outline"),   Is.EqualTo(groups.Count - 1));
            Assert.That(groups[^1], Is.EqualTo(new[] { "Draw Outline" }));
        }

        [Test]
        public void TheHierarchysMenu_SetsWhatTheSelectedOutlinesDo()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            window.SelectFromHierarchy(new[] { 4, 5, 6, 7 }, new int[0]);
            var menu = window.HierarchyMenu();
            Assert.That(ChiselMenuItems.Groups(menu).TrueForAll(group => group.Count > 0), Is.True, "no line at an end, nor two together");
            Assert.That(ChiselMenuItems.Named(menu, "Subtractive").isSet, Is.True);
            ChiselMenuItems.Named(menu, "Intersecting").func();
            Assert.That(window.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Intersecting));
        }

        // undo makes another object of it, which has the id of the one that is gone
        [Test]
        public void AShapeThatUndoBringsBack_IsShownAgain([Values] bool editedAgain)
        {
            var generator = Extruded();
            var model     = generator.transform.parent;
            window.Edit(generator);
            Show();
            Undo.IncrementCurrentGroup();
            Undo.DestroyObjectImmediate(generator.gameObject);
            Send(EventType.MouseMove, new Vector2(300, 300));
            Undo.PerformUndo();

            generator = model.GetComponentInChildren<ChiselExtrudedShapeComponent>();
            Assume.That(generator, Is.Not.Null);
            if (editedAgain)
                window.Edit(generator);
            else
                Send(EventType.MouseMove, new Vector2(300, 300));
            Assert.That(window.Edited, Is.SameAs(generator));
            Drag(new Vector2(4, 4), new Vector2(3.02f, 2.97f));
            Assert.That(Positions(generator.Shape)[2], Is.EqualTo(new Vector2(3, 3)));
        }

        // What the window draws at a place of the shape
        Color DrawnAt(Vector2 place)
        {
            var parent = typeof(EditorWindow).GetField("m_Parent", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(window);
            var view   = parent.GetType();
            Send(EventType.Repaint, mouse);
            var scale  = EditorGUIUtility.pixelsPerPoint;
            var size   = Vector2Int.CeilToInt((Vector2)window.position.size * scale) + new Vector2Int(0, 64);
            var target = RenderTexture.GetTemporary(size.x, size.y, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var active = RenderTexture.active;
            var pixels = new Texture2D(size.x, size.y, TextureFormat.RGBA32, false, true);
            try
            {
                view.GetMethod("GrabPixels", BindingFlags.Instance | BindingFlags.Public | BindingFlags.NonPublic).Invoke(parent, new object[] { target, new Rect(0, 0, size.x, size.y) });
                RenderTexture.active = target;
                pixels.ReadPixels(new Rect(0, 0, size.x, size.y), 0, 0);
                var at = Vector2Int.RoundToInt((window.ToWindow(place) + windowOffset) * scale);
                return pixels.GetPixel(at.x, at.y);
            }
            finally
            {
                RenderTexture.active = active;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(pixels);
            }
        }

        static bool IsYellow(Color color) => color.r > 0.6f && color.g > 0.6f && color.b < 0.4f;

        [Test]
        public void WhatIsSelected_IsDrawnInItsOwnColor()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            Assert.That(IsYellow(DrawnAt(new Vector2(4, 4))), Is.False);
            window.SelectIn(new Vector2(3, 3), new Vector2(5, 5), SelectionType.Replace);
            Assert.That(IsYellow(DrawnAt(new Vector2(4, 4))), Is.True, "the selected point");
            Assert.That(IsYellow(DrawnAt(new Vector2(0, 0))), Is.False, "another one");
        }

        [Test]
        public void AnOutlineAClickWouldClose_IsDrawnSo()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Click(new Vector2(6, 0));
            Click(new Vector2(7, 0));
            Click(new Vector2(7, 1));
            Send(EventType.MouseMove, window.ToWindow(new Vector2(6, 2)));
            Assert.That(IsYellow(DrawnAt(new Vector2(6, 0))), Is.False, "away from its first corner");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(6.03f, 0.02f)));
            Assert.That(IsYellow(DrawnAt(new Vector2(6, 0))), Is.True, "on its first corner");
        }

        // as the Scene view's: Unity's selection rectangle, where the mouse was dragged
        [Test]
        public void TheSelectionRectangle_IsUnitys()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            var beside  = DrawnAt(new Vector2(5.6f, 1.1f));
            var further = DrawnAt(new Vector2(6.6f, 1.1f));
            var from    = window.ToWindow(new Vector2(5.1f, 0.6f));
            var to      = window.ToWindow(new Vector2(6.1f, 1.6f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            var inside  = DrawnAt(new Vector2(5.6f, 1.1f));
            var outside = DrawnAt(new Vector2(6.6f, 1.1f));
            Send(EventType.MouseUp, to);
            Assert.That(inside.b - beside.b, Is.GreaterThan(inside.g - beside.g));
            Assert.That(outside, Is.EqualTo(further), "only where the mouse was dragged");
        }

        // what Unity's Edit menu sends the focused window: true when the window takes the command
        bool Command(string name)
        {
            var validate = EditorGUIUtility.CommandEvent(name);
            validate.type = EventType.ValidateCommand;
            if (!window.SendEvent(validate))
                return false;
            window.SendEvent(EditorGUIUtility.CommandEvent(name));
            return true;
        }

        [Test]
        public void TheEditMenusSelectCommands_SelectPoints()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            Assert.That(Command("SelectAll"), Is.True);
            Assert.That(window.SelectedIndices(), Has.Count.EqualTo(8));
            Assert.That(Command("DeselectAll"), Is.True);
            Assert.That(window.SelectedIndices(), Is.Empty);
            window.SelectOutline(1);
            Assert.That(Command("InvertSelection"), Is.True);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2, 3 }));
        }

        [Test]
        public void TheEditMenusDelete_RemovesWhatIsSelected([Values("SoftDelete", "Delete")] string command)
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            Assert.That(Command(command), Is.False, "nothing is selected");
            window.SelectOutline(1);
            Assert.That(Command(command), Is.True);
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void TheEditMenusDelete_TakesBackTheLastCornerDrawn()
        {
            window.Edit(Shared());
            Show();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            window.AddCorner(new Vector2(6, 0));
            window.AddCorner(new Vector2(7, 0));
            window.AddCorner(new Vector2(7, 1));
            Assert.That(Command("SoftDelete"), Is.True);
            window.AddCorner(new Vector2(6, 1));
            Assert.That(window.FinishDrawing(), Is.True);
            Assert.That(Positions(window.Shape)[4..], Is.EqualTo(new Vector2[] { new(6, 0), new(7, 0), new(6, 1) }));
        }

        [Test]
        public void FrameSelected_ShowsTheSelectedPoints()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            window.SelectOutline(1);
            Vector2 Reach() => window.ToWindow(new Vector2(3, 3)) - window.ToWindow(new Vector2(1, 1));
            var whole = Reach();
            Assert.That(Command("FrameSelected"), Is.True);
            var middle = window.FromWindow(window.CanvasCenter);
            Assert.That(Vector2.Distance(middle, new Vector2(2, 2)), Is.LessThan(0.001f));
            Assert.That(Reach().magnitude, Is.EqualTo(whole.magnitude * 2).Within(1), "the hole, half as big as the shape, as big as that was");
        }

        // a field being typed in has the Edit menu's commands
        [Test]
        public void TheEditMenusCommands_AreLeftToAFieldBeingTypedIn()
        {
            window.Edit(Shared());
            Show();
            EditorGUIUtility.editingTextField = true;
            try
            {
                Assert.That(Command("SelectAll"), Is.False);
                Assert.That(window.SelectedIndices(), Is.Empty);
            }
            finally { EditorGUIUtility.editingTextField = false; }
        }

        // A domain reload keeps private fields too, but readonly ones start empty again: a key kept without what it is the
        // key of says that is up to date
        [Test]
        public void ADomainReload_DoesntKeepTheFillsKeyWithoutTheFill()
        {
            const BindingFlags kOwn = BindingFlags.Instance | BindingFlags.NonPublic;
            Assert.That(typeof(ChiselShapeWindow).GetField("fill", kOwn).IsInitOnly, Is.True);
            Assert.That(typeof(ChiselShapeWindow).GetField("filledShape", kOwn).IsDefined(typeof(System.NonSerializedAttribute)), Is.True);
            // the outline being drawn is kept with the tool
            Assert.That(typeof(ChiselShapeWindow).GetField("drawn", kOwn).IsInitOnly, Is.False);
        }

        // the window makes a hidden camera, which has to go with it
        [Test]
        public void Closed_ItLeavesNothingBehind()
        {
            var before = Resources.FindObjectsOfTypeAll<Camera>().Length;
            var other  = ScriptableObject.CreateInstance<ChiselShapeWindow>();
            Assert.That(Resources.FindObjectsOfTypeAll<Camera>().Length, Is.EqualTo(before + 1));
            Object.DestroyImmediate(other);
            Assert.That(Resources.FindObjectsOfTypeAll<Camera>().Length, Is.EqualTo(before));
        }
    }
}
