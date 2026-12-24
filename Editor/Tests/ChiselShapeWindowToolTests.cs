using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The 2D Shape window's Move, Rotate, Scale and Rect tools: Unity's handles on the selected points
    public sealed partial class ChiselShapeWindowTests
    {
        // the whole square selected, with a tool's handle on it
        void HandleOnTheSquare(ChiselShapeWindow.Tool tool, PivotMode pivotMode = PivotMode.Center)
        {
            Tools.pivotMode = pivotMode;
            window.Edit(Shared());
            Show();
            window.PickTool(tool);
            Assume.That(window.CurrentTool, Is.EqualTo(tool));
            Assert.That(Command("SelectAll"), Is.True);
            Send(EventType.Repaint, mouse);
            // the Move tool has no handle
            if (tool != ChiselShapeWindow.Tool.Move)
                Assume.That(window.HandleSize, Is.GreaterThan(0));
            Undo.IncrementCurrentGroup();
        }

        // turned a quarter round (2, 2)
        static readonly Vector2[] kQuarterTurned = { new(4, 0), new(4, 4), new(0, 4), new(0, 0) };

        [Test]
        public void TheRotateTool_TurnsTheSelectedPoints_ByUnitysAngleSnap_AndOneUndoTakesItBack()
        {
            EditorSnapSettings.rotate = 15;
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rotate);
            var pivot = new Vector2(2, 2);
            var size  = window.HandleSize;

            // 88 degrees: the nearest step is 90
            Drag(pivot + new Vector2(size, 0), pivot + (Vector2)(Quaternion.Euler(0, 0, 88) * new Vector2(size, 0)));
            AreAt(Positions(window.Shape), kQuarterTurned);

            Undo.PerformUndo();
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void InPivotMode_TheSelectedPointsTurnRoundTheShapesOrigin()
        {
            EditorSnapSettings.rotate = 15;
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rotate, PivotMode.Pivot);
            Assert.That(Tools.pivotMode, Is.EqualTo(PivotMode.Pivot));
            Assert.That(ChiselShapeWindow.PivotOf(window.Shape, new[] { 0, 1, 2, 3 }), Is.EqualTo(Vector2.zero));
            var size = window.HandleSize;
            // on the ring left of the square, where none of its sides are, turned a quarter clockwise
            var from = (Vector2)(Quaternion.Euler(0, 0, 135) * new Vector2(size, 0));
            Drag(from, (Vector2)(Quaternion.Euler(0, 0, -90) * from));
            AreAt(Positions(window.Shape), new Vector2[] { new(0, 0), new(0, -4), new(4, -4), new(4, 0) });
        }

        // its bounding box is another when it is turned, and so is the middle of that
        static readonly Vector2[] kTriangle = { new(0, 0), new(4, 0), new(0, 2) };

        void HandleOnATriangle(ChiselShapeWindow.Tool tool)
        {
            var shared = Shared();
            shared.Shape = new Curve2D(System.Array.ConvertAll(kTriangle, corner => new CurveControlPoint2D(corner)));
            Tools.pivotMode = PivotMode.Center;
            window.Edit(shared);
            Show();
            window.PickTool(tool);
            Assert.That(Command("SelectAll"), Is.True);
            Send(EventType.Repaint, mouse);
            Undo.IncrementCurrentGroup();
        }

        static Vector2 Turned(Vector2 place, Vector2 pivot, float degrees) => pivot + (Vector2)(Quaternion.Euler(0, 0, degrees) * (place - pivot));

        static Vector2[] Turned(Vector2[] places, Vector2 pivot, float degrees) => System.Array.ConvertAll(places, place => Turned(place, pivot, degrees));

        [Test]
        public void WhatIsTurned_StaysRoundOnePlace_WhileDragged_AndTheNextTime()
        {
            EditorSnapSettings.rotate = 15;
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var pivot = new Vector2(2, 1);
            var at    = pivot + (Vector2)(Quaternion.Euler(0, 0, 100) * new Vector2(window.HandleSize, 0));
            for (int drag = 0; drag < 2; drag++)
            {
                var before = Positions(window.Shape);
                Send(EventType.MouseMove, window.ToWindow(at));
                Send(EventType.MouseDown, window.ToWindow(at));
                for (int step = 1; step <= 3; step++)
                {
                    Send(EventType.MouseDrag, window.ToWindow(Turned(at, pivot, step * 15)));
                    AreAt(Positions(window.Shape), Turned(before, pivot, step * 15));
                    Assert.That((window.Pivot - pivot).magnitude, Is.LessThan(1e-4f), $"drag {drag}, step {step}");
                }
                at = Turned(at, pivot, 45);
                Send(EventType.MouseUp, window.ToWindow(at));
                Assert.That((window.Pivot - pivot).magnitude, Is.LessThan(1e-4f), $"after drag {drag}");
                Undo.IncrementCurrentGroup();
            }
        }

        // on the pivot's circle, off the axes and the middle of the scale tool
        Vector2 OnThePivotsRing => window.Pivot + (Vector2)(Quaternion.Euler(0, 0, 225) * new Vector2(window.HandleSize * SceneHandles.kPivot2DSize, 0));

        [Test]
        public void ThePivotDraggedOntoAPoint_IsWhatTheSelectedPointsTurnRound()
        {
            EditorSnapSettings.rotate = 15;
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            // near the point: it snaps to it
            Drag(from, from + new Vector2(4.03f, -0.02f) - new Vector2(2, 1));
            AreAt(Positions(window.Shape), kTriangle);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(4, 0)));

            var ring = window.Pivot + (Vector2)(Quaternion.Euler(0, 0, 45) * new Vector2(window.HandleSize, 0));
            Drag(ring, Turned(ring, window.Pivot, 90));
            AreAt(Positions(window.Shape), Turned(kTriangle, new Vector2(4, 0), 90));
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(4, 0)));
        }

        [Test]
        public void ThePivotDragged_IsWhatTheSelectedPointsAreSizedRound()
        {
            EditorSnapSettings.scale = 0.5f;
            HandleOnATriangle(ChiselShapeWindow.Tool.Scale);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
            var end = new Vector2(window.HandleSize, 0);
            Drag(end, end * 2.1f);
            AreAt(Positions(window.Shape), new Vector2[] { new(0, 0), new(8, 0), new(0, 2) });
        }

        [Test]
        public void ThePivotDragged_GoesWithTheMovedPoints_AndBackWithUndo_UntilItIsReset()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            Undo.IncrementCurrentGroup();
            window.PickTool(ChiselShapeWindow.Tool.Move);
            Send(EventType.Repaint, mouse);
            // by the outline's surface
            Drag(new Vector2(1, 0.5f), new Vector2(2.02f, 0.5f));
            AreAt(Positions(window.Shape), new Vector2[] { new(1, 0), new(5, 0), new(1, 2) });
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(1, 0)));

            Undo.PerformUndo();
            AreAt(Positions(window.Shape), kTriangle);
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));

            window.ResetPivot();
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)));
        }

        const string kToSelectionCenter = "Move Pivot to Selection Center", kToOrigin = "Move Pivot to Origin";

        bool IsInTheMenuAt(string name, Vector2 position) =>
            System.Array.Exists(ChiselMenuItems.Of(window.MenuAt(window.ToCanvas(position))), item => item.name == name);

        void Choose(string name) => ChiselMenuItems.Named(window.MenuAt(window.ToCanvas(new Vector2(-1, -1))), name).func();

        // Each goes where it says, whatever Unity's Pivot/Center toggle is on, and the pivot stays there
        [Test]
        public void TheMenu_MovesThePivotToTheOutlinesCenter_AndToTheOrigin([Values] PivotMode mode)
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            Tools.pivotMode = mode;
            Assert.That(IsInTheMenuAt(kToSelectionCenter, new Vector2(-1, -1)) && IsInTheMenuAt(kToOrigin, new Vector2(-1, -1)), Is.True, "beside the shape");
            Assert.That(IsInTheMenuAt(kToSelectionCenter, new Vector2(1, 0.5f)) && IsInTheMenuAt(kToOrigin, new Vector2(1, 0.5f)), Is.True, "on the shape");
            Assert.That(IsInTheMenuAt("Reset Pivot", new Vector2(-1, -1)), Is.False);

            Choose(kToOrigin);
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
            Choose(kToSelectionCenter);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)));

            // turned round it, a quarter
            EditorSnapSettings.rotate = 15;
            Choose(kToOrigin);
            Send(EventType.Repaint, mouse);
            var ring = (Vector2)(Quaternion.Euler(0, 0, 45) * new Vector2(window.HandleSize, 0));
            Drag(ring, Turned(ring, Vector2.zero, 90));
            AreAt(Positions(window.Shape), Turned(kTriangle, Vector2.zero, 90));
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero), "it stays where it was put");
        }

        // The middle of what is selected: of one side its middle, of the whole outline the outline's
        [Test]
        public void TheSelectionsCenter_IsTheMiddleOfTheSelectedPoints()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            window.SelectPoints(new[] { 0, 1 });
            Assume.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)), "the outline's, until it is put elsewhere");
            Choose(kToSelectionCenter);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 0)), "the middle of the side");
            Assert.That(Command("SelectAll"), Is.True);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 0)), "it stays there");
            Choose(kToSelectionCenter);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)), "the middle of the outline");
        }

        [Test]
        public void WithNothingSelected_TheMenuHasNoPivotItems()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            window.SelectIn(new Vector2(10, 10), new Vector2(11, 11), SelectionType.Replace);
            Assert.That(IsInTheMenuAt(kToSelectionCenter, new Vector2(-1, -1)) || IsInTheMenuAt(kToOrigin, new Vector2(-1, -1)), Is.False);
        }

        // The circle is there with the tools that turn and size round it, and dragging it only moves the pivot
        [Test]
        public void ThePivot_IsDragged_WithTheToolsThatUseIt([Values("Rotate", "Scale")] string tool)
        {
            HandleOnATriangle(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            var from = OnThePivotsRing;
            // onto the triangle's first point
            Drag(from, from - new Vector2(2, 1));
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
            AreAt(Positions(window.Shape), kTriangle);
        }

        // The middle of what is selected is on the triangle's longest side; from there to beside another place on that side
        [Test]
        public void ThePivotDraggedNearASide_GoesOntoIt()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from + new Vector2(3.03f, 0.55f) - new Vector2(2, 1));
            var pivot = window.Pivot;
            // on the line from (4, 0) to (0, 2), near where it was let go
            Assert.That(pivot.x + 2 * pivot.y, Is.EqualTo(4).Within(1e-4f));
            Assert.That((pivot - new Vector2(3.03f, 0.55f)).magnitude, Is.LessThan(0.1f));
            Assert.That(Mathf.Abs(pivot.x * 4 - Mathf.Round(pivot.x * 4)), Is.GreaterThan(1e-3f), "not on the grid: the side comes first");
        }

        // Past the triangle's sides, a hair from the lines through the origin
        [Test]
        public void ThePivotDraggedNearALineThroughTheOrigin_GoesOntoIt()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from + new Vector2(0.03f, 2.6f) - new Vector2(2, 1));
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(0, 2.5f)), "onto the y axis, and the grid along it");
            from = OnThePivotsRing;
            Drag(from, from + new Vector2(5.6f, 0.03f) - window.Pivot);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(5.5f, 0)), "onto the x axis");
        }

        [Test]
        public void WithoutSnapping_ThePivotGoesWhereItIsDragged()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            EditorSnapSettings.snapEnabled = false;
            var from = OnThePivotsRing;
            Drag(from, from + new Vector2(4.03f, -0.02f) - new Vector2(2, 1));
            Assert.That((window.Pivot - new Vector2(4.03f, -0.02f)).magnitude, Is.LessThan(1e-3f));
        }

        [Test]
        public void ThePivotsColor_IsTheRedOfChiselsIcons()
        {
            // as the icon itself has it
            var icon  = ChiselEditorResources.GetIconContent(ChiselIcon.CenterPivotOnEach)[0].image as Texture2D;
            Assert.That(icon, Is.Not.Null);
            var copy = new RenderTexture(icon.width, icon.height, 0, RenderTextureFormat.ARGB32, RenderTextureReadWrite.sRGB);
            var read = new Texture2D(icon.width, icon.height, TextureFormat.RGBA32, false);
            var active = RenderTexture.active;
            try
            {
                Graphics.Blit(icon, copy);
                RenderTexture.active = copy;
                read.ReadPixels(new Rect(0, 0, icon.width, icon.height), 0, 0);
                var red = (Color32)ChiselColors.Pivot.Default;
                Assert.That(System.Array.Exists(read.GetPixels32(), pixel => pixel.a > 200 && Mathf.Abs(pixel.r - red.r) <= 2 && Mathf.Abs(pixel.g - red.g) <= 2 && Mathf.Abs(pixel.b - red.b) <= 2),
                            Is.True, $"no pixel of the pivot icon is {red}");
            }
            finally
            {
                RenderTexture.active = active;
                copy.Release();
                Object.DestroyImmediate(copy);
                Object.DestroyImmediate(read);
            }
            Assert.That(ChiselColors.All, Has.Member(ChiselColors.Pivot), "it can be changed in the preferences");
        }

        // The Scene view's Move Pivot tool shows its pivot as the window does: the same circle, as large on the screen
        [Test]
        public void ThePivotInTheSceneView_IsTheSameCircle()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            Assert.That(SceneHandles.PivotColor(), Is.EqualTo(ChiselColors.Pivot.Value));
            Assert.That(SceneHandles.PivotRadius(window.HandleSize), Is.EqualTo(window.HandleSize * SceneHandles.kPivot2DSize));
            var at = new Vector3(1, 2, 3);
            Assert.That(ChiselMovePivotTool.PivotRadius(at), Is.EqualTo(HandleUtility.GetHandleSize(at) * SceneHandles.kPivot2DSize));
        }

        [Test]
        public void ThePivotDoubleClicked_StaysWhereItIs()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            var ring = window.ToWindow(OnThePivotsRing);
            Send(EventType.MouseDown, ring, clickCount: 2);
            Send(EventType.MouseUp,   ring, clickCount: 2);
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ThePivotDragged_IsForgotten_WhenThePivotToggleChanges()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            Assume.That(window.Pivot, Is.EqualTo(Vector2.zero));
            window.TogglePivotMode();
            window.TogglePivotMode();
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)));
        }

        // The pivot is the outline's: the middle of the outline whichever of its points are selected, and where it was put
        // until points of another outline are selected
        [Test]
        public void ThePivot_IsTheOutlines_WhicheverOfItsPointsAreSelected()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            // one point, then one side
            window.SelectIn(new Vector2(3, -1), new Vector2(5, 1), SelectionType.Replace);
            Assume.That(window.SelectedIndices(), Is.EqualTo(new[] { 1 }));
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)), "the middle of the triangle, not the point");
            window.SelectPoints(new[] { 0, 1 });
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)), "not the middle of the side");

            Choose(kToOrigin);
            window.SelectPoints(new[] { 2 });
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero), "where it was put");
            window.SelectPoints(new[] { 0, 1, 2 });
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
        }

        [Test]
        public void ThePivotPutSomewhere_IsForgotten_WhenAnotherOutlineIsSelected()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            Tools.pivotMode = PivotMode.Center;
            window.PickTool(ChiselShapeWindow.Tool.Rotate);
            window.SelectOutline(0);
            window.MovePivotTo(new Vector2(0, 0));
            Assume.That(window.Pivot, Is.EqualTo(Vector2.zero));
            window.SelectOutline(1);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 2)), "the middle of the hole");
            window.SelectOutline(0);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 2)), "and of the square again");
        }

        [Test]
        public void TheScaleTool_SizesTheSelectedPointsAlongAnAxis_ByUnitysScaleSnap()
        {
            EditorSnapSettings.scale = 0.5f;
            HandleOnTheSquare(ChiselShapeWindow.Tool.Scale);
            var pivot = new Vector2(2, 2);
            var size  = window.HandleSize;

            // past twice as far: the nearest step is twice the size
            Drag(pivot + new Vector2(size, 0), pivot + new Vector2(size * 2.1f, 0.2f));
            AreAt(Positions(window.Shape), new Vector2[] { new(-2, 0), new(6, 0), new(6, 4), new(-2, 4) });
        }

        // With Shift held, an axis sizes the points as much along the other
        [Test]
        public void TheScaleTool_SizesBothWays_WithShift()
        {
            EditorSnapSettings.scale = 0.5f;
            HandleOnTheSquare(ChiselShapeWindow.Tool.Scale);
            var pivot = new Vector2(2, 2);
            var size  = window.HandleSize;
            Drag(pivot + new Vector2(size, 0), pivot + new Vector2(size * 2.1f, 0.2f), EventModifiers.Shift);
            AreAt(Positions(window.Shape), new Vector2[] { new(-2, -2), new(6, -2), new(6, 6), new(-2, 6) });
        }

        // Nothing of a tool's handle is on the pivot: a press right on it moves the pivot, whatever the tool
        [Test]
        public void APressOnThePivotsMiddle_MovesThePivot([Values("Rotate", "Scale")] string tool)
        {
            HandleOnATriangle(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            // onto the triangle's first point
            Drag(new Vector2(2, 1), Vector2.zero);
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));
            AreAt(Positions(window.Shape), kTriangle);
        }

        // The Move tool has no pivot and no handle: a drag from the middle of the selected points, where the other tools
        // have their pivot, moves them by their outline, on the grid
        [Test]
        public void TheMoveTool_HasNoPivot_AndMovesTheSelectedPointsByTheirOutline()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Move);
            Drag(new Vector2(2, 2), new Vector2(3.02f, 2.3f));
            AreAt(Positions(window.Shape), new Vector2[] { new(1, 0.25f), new(5, 0.25f), new(5, 4.25f), new(1, 4.25f) });
            Assert.That(IsInTheMenuAt(kToSelectionCenter, new Vector2(-1, -1)) || IsInTheMenuAt(kToOrigin, new Vector2(-1, -1)), Is.False, "no pivot items in its menu");
        }

        // With a tool that turns or sizes, nothing is moved by dragging a point, a side or an outline: that is moving them.
        // The Rect tool's own rectangle is on the corners and sides of a square that is selected whole
        [TestCase("Rotate", "point")]
        [TestCase("Rotate", "side")]
        [TestCase("Rotate", "outline")]
        [TestCase("Scale", "point")]
        [TestCase("Scale", "side")]
        [TestCase("Scale", "outline")]
        [TestCase("Rect", "outline")]
        public void WithATurningOrSizingTool_NothingIsMovedByDraggingIt(string tool, string dragged)
        {
            HandleOnTheSquare(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            // the square's corner at (4, 4), the middle of its right side, and its surface away from the handles
            var from = dragged == "point" ? new Vector2(4, 4) : dragged == "side" ? new Vector2(4, 3.3f) : new Vector2(0.5f, 0.5f);
            Drag(from, from + new Vector2(-0.52f, -0.27f));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
            Assert.That(Undo.GetCurrentGroupName(), Is.Not.EqualTo("Edit 2D Shape"));
        }

        void MoveTo(Vector2 place) => Send(EventType.MouseMove, window.ToWindow(place));

        void ClickOn(Vector2 place, EventModifiers modifiers = EventModifiers.None)
        {
            var at = window.ToWindow(place);
            Send(EventType.MouseMove, at, modifiers: modifiers);
            Send(EventType.MouseDown, at, modifiers: modifiers);
            Send(EventType.MouseUp,   at, modifiers: modifiers);
        }

        // With a tool that turns or sizes, a click on a point or a side selects as it does with the Move tool, and nothing
        // else: the shape, the points' types and the pivot stay as they are
        [Test]
        public void WithATurningOrSizingTool_AClickSelects([Values("Rotate", "Scale")] string tool)
        {
            HandleOnTheSquare(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            ClickOn(new Vector2(4, 4));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 2 }), "a point");
            ClickOn(new Vector2(4, 4));
            Assert.That(window.Shape.controlPoints[2].constraint1, Is.EqualTo(ControlPointConstraint.Straight), "clicked again, it keeps its type");
            ClickOn(new Vector2(0, 2), EventModifiers.Shift);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 2, 3 }), "a side, added with Shift");
            ClickOn(new Vector2(0, 0), ChiselSnappingToggleTests.ActionKey);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 2, 3 }), "a point, taken out with the action key");
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        // A press on a point or a side that becomes a drag is no click: it selects nothing, moves nothing and adds no
        // point, with Shift either
        [Test]
        public void WithATurningOrSizingTool_ADragDoesNothing([Values("Rotate", "Scale")] string tool, [Values] bool shift, [Values] bool onAPoint)
        {
            HandleOnTheSquare(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            window.SelectPoints(new[] { 0, 1 });
            var modifiers = shift ? EventModifiers.Shift : EventModifiers.None;
            var from      = onAPoint ? new Vector2(4, 4) : new Vector2(4, 3.3f);
            Drag(from, from + new Vector2(-0.8f, -0.4f), modifiers);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
            Assert.That(SceneHandles.Curve2DHandleLogic.TryGetAddedPointPlace(window.HandleId, out _), Is.False);
        }

        // A click selects when it is let go of, not when it is pressed
        [Test]
        public void WithATurningOrSizingTool_AClickSelectsWhenItIsLetGoOf([Values("Rotate", "Scale")] string tool)
        {
            HandleOnTheSquare(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            var corner = window.ToWindow(new Vector2(4, 4));
            Send(EventType.MouseMove, corner);
            Send(EventType.MouseDown, corner);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2, 3 }), "pressed");
            Send(EventType.MouseUp, corner);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 2 }), "let go of");
        }

        // The menu of a point that isn't selected places the pivot of what is: the selection stays
        [Test]
        public void PlacingThePivotAtAPoint_KeepsWhatIsSelected([Values("Rotate", "Scale")] string tool)
        {
            HandleOnTheSquare(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            window.SelectPoints(new[] { 0, 1 });
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 4)));
            var menu = window.MenuAt(window.ToCanvas(new Vector2(4, 4)));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1 }), "the menu is for what was selected");
            ChiselMenuItems.Named(menu, ChiselShapeWindow.kPlacePivotAtPoint).func();
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(4, 4)));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1 }));
        }

        // Escape while the pivot is dragged puts it back where it was, and leaves what is selected
        [Test]
        public void Escape_PutsADraggedPivotBack([Values] bool placedBefore)
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            if (placedBefore)
                window.MovePivotTo(new Vector2(1, 0.5f));
            Send(EventType.Repaint, mouse);
            var before = window.Pivot;
            var from   = window.ToWindow(OnThePivotsRing);
            var to     = window.ToWindow(OnThePivotsRing + new Vector2(0.9f, 0.6f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            Assume.That(window.Pivot, Is.Not.EqualTo(before), "dragged");
            Assert.That(window.CancelDrag(), Is.True);
            Assert.That(window.Pivot, Is.EqualTo(before));
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1, 2 }));
            Send(EventType.MouseUp, to);
            Assert.That(window.Pivot, Is.EqualTo(before), "and stays there once the mouse is let go");
        }

        // With Shift held both axes are sized, so both show it
        [Test]
        public void WithShift_BothAxesOfTheScaleHandleShowTheyAreSized()
        {
            Assert.That(SceneHandles.Transform2D.ScaleAxisLit(thisAxis: true,  eitherAxis: true,  shift: false), Is.True);
            Assert.That(SceneHandles.Transform2D.ScaleAxisLit(thisAxis: false, eitherAxis: true,  shift: false), Is.False, "the other one, without Shift");
            Assert.That(SceneHandles.Transform2D.ScaleAxisLit(thisAxis: false, eitherAxis: true,  shift: true),  Is.True,  "the other one, with Shift");
            Assert.That(SceneHandles.Transform2D.ScaleAxisLit(thisAxis: false, eitherAxis: false, shift: true),  Is.False, "the mouse on neither");
        }

        // The pivot's commands have shortcuts, which do what the menu's items do, with a tool that has a pivot
        [Test]
        public void ThePivotsCommands_HaveShortcuts([Values("Move", "Rotate", "Scale", "Rect")] string tool)
        {
            foreach (var id in new[] { ChiselShapeWindowShortcuts.kMovePivotToSelectionCenterId, ChiselShapeWindowShortcuts.kMovePivotToOriginId,
                                       ChiselShapeWindowShortcuts.kPlacePivotAtPointId })
                Assert.That(ShortcutManager.instance.GetAvailableShortcutIds(), Has.Member(id));
            var picked = System.Enum.Parse<ChiselShapeWindow.Tool>(tool);
            HandleOnTheSquare(picked);
            var has = picked is ChiselShapeWindow.Tool.Rotate or ChiselShapeWindow.Tool.Scale;
            Assert.That(window.MovePivotToOrigin(), Is.EqualTo(has));
            Assert.That(window.PlacePivotAtPoint(2), Is.EqualTo(has));
            window.SelectPoints(new[] { 0, 1 });
            Assert.That(window.MovePivotToSelectionCenter(), Is.EqualTo(has));
            if (has)
                Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 0)));
        }

        // The handles of tangents and radiuses are not there: where a rounded point's radius handle is, nothing is picked
        [Test]
        public void WithATurningOrSizingTool_ARadiusHasNoHandle([Values("Rotate", "Scale", "Rect")] string tool)
        {
            window.Edit(Shared());
            Show();
            window.Change("Rounded", shape =>
            {
                var rounded = new Curve2D(shape);
                rounded.controlPoints[2].constraint1 = rounded.controlPoints[2].constraint2 = ControlPointConstraint.Rounded;
                rounded.controlPoints[2].radius      = 1;
                return rounded;
            });
            var handle = (Vector2)SceneHandles.Curve2DHandleUtility.GetOutline(window.Shape, SceneHandles.kCurveEdges).radiusHandles[2];
            Assert.That(Command("SelectAll"), Is.True);
            var before = Positions(window.Shape);
            var radius = window.Shape.controlPoints[2].radius;

            window.PickTool(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            Send(EventType.Repaint, mouse);
            Drag(handle, handle + new Vector2(-0.4f, -0.4f));
            Assert.That(window.Shape.controlPoints[2].radius, Is.EqualTo(radius));
            Assert.That(Positions(window.Shape), Is.EqualTo(before));
        }

        // With a tool that turns or sizes, points and sides are not changed on the canvas: not from Unity's Edit menu and
        // its keys, nor by Chisel's shortcuts for it
        [Test]
        public void WithATurningOrSizingTool_NothingOnTheCanvasChangesThePoints([Values("Rotate", "Scale", "Rect")] string tool)
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            window.SelectOutline(1);
            Assert.That(Command("Copy"), Is.True, "copying changes nothing");
            window.PickTool(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            Send(EventType.Repaint, mouse);
            Assert.That(window.CanChangeOnCanvas, Is.False);
            var before = JsonUtility.ToJson(window.Shape);

            // not taken, so the Edit menu shows they can't be done
            foreach (var command in new[] { "Delete", "SoftDelete", "Cut", "Paste", "Duplicate" })
            {
                Assert.That(Command(command), Is.False, command);
                Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), command);
            }
            var edits = new (string name, System.Action edit)[]
            {
                ("flip",                 () => window.Flip(horizontally: true)),
                ("snap to grid",         () => window.SnapSelectedToGrid()),
                ("point type",           () => window.SetType(ControlPointConstraint.Rounded)),
                ("symmetry",             () => window.ToggleSymmetry(ShapeSymmetry.Horizontal)),
                ("apply symmetry",       () => window.ApplySymmetry()),
                ("shape from selection", () => window.ShapeFromSelection()),
            };
            foreach (var (name, edit) in edits)
            {
                edit();
                Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), name);
            }

            window.PickTool(ChiselShapeWindow.Tool.Move);
            Assert.That(window.CanChangeOnCanvas, Is.True);
            Assert.That(Command("Delete"), Is.True, "with the Move tool again");
            Assert.That(JsonUtility.ToJson(window.Shape), Is.Not.EqualTo(before), "which deletes");
        }

        // The outline list changes outlines with any tool: what an outline does, groups, adding and deleting
        [Test]
        public void TheOutlineList_ChangesOutlines_WithAnyTool([Values("Rotate", "Scale", "Rect")] string tool)
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            Show();
            window.PickTool(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            Send(EventType.Repaint, mouse);
            Assert.That(window.CanChange, Is.True);

            window.SelectOutline(1);
            Assert.That(window.SetOperationOfSelected(ShapeOperation.Additive), Is.True);
            Assert.That(window.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));

            var outlines = window.Shape.OutlineCount;
            window.AddFromLibrary("Circle");
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(outlines + 1), "added from the list's Create menu");

            window.SelectOutline(1);
            var delete = ChiselMenuItems.Named(window.HierarchyMenu(), "Delete");
            Assert.That(delete.Enabled, Is.True);
            delete.func();
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(outlines), "deleted from the list's menu");
        }

        // What changes points and sides is in the menu with every tool, grayed out with those that only turn and size;
        // what selects, copies or places the pivot can be used
        [Test]
        public void TheMenusEdits_AreGrayedOut_WithATurningOrSizingTool([Values("Move", "Rotate", "Scale", "Rect")] string tool)
        {
            var picked = System.Enum.Parse<ChiselShapeWindow.Tool>(tool);
            HandleOnTheSquare(picked);
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 4)));
            var menu  = window.MenuAt(window.ToCanvas(new Vector2(4, 4)));
            var names = System.Array.ConvertAll(ChiselMenuItems.Of(menu), item => item.name);
            var moves = picked == ChiselShapeWindow.Tool.Move;
            foreach (var name in new[] { "Straight", "Smooth", "Broken", "Rounded", "Flip Horizontally", "Flip Vertically", "Snap to Grid", "Shape from Selection",
                                         "Delete Points", "Symmetric Horizontally", "Group Selection", "Cut", "Duplicate", "Draw Outline" })
                Assert.That(ChiselMenuItems.Named(menu, name).Enabled, Is.EqualTo(moves), name);
            Assert.That(ChiselMenuItems.Named(menu, "Copy").Enabled, Is.True);
            // the two flips are a group of their own
            var flip = System.Array.IndexOf(names, "Flip Horizontally");
            Assert.That(names[flip - 1], Is.Empty, "a line before");
            Assert.That(names[flip + 1], Is.EqualTo("Flip Vertically"));
            Assert.That(names[flip + 2], Is.Empty, "a line after");
        }

        // With a tool that has a pivot, a point's menu places the pivot at it; the other tools have no such item
        [Test]
        public void APointsMenu_PlacesThePivotAtIt_WithAToolThatHasAPivot([Values("Move", "Rotate", "Scale", "Rect")] string tool)
        {
            var picked = System.Enum.Parse<ChiselShapeWindow.Tool>(tool);
            HandleOnTheSquare(picked);
            var corner = window.ToWindow(new Vector2(4, 4));
            Send(EventType.MouseMove, corner);
            var menu = window.MenuAt(window.ToCanvas(new Vector2(4, 4)));
            var has  = System.Array.Exists(ChiselMenuItems.Of(menu), item => item.name == ChiselShapeWindow.kPlacePivotAtPoint);
            Assert.That(has, Is.EqualTo(picked is ChiselShapeWindow.Tool.Rotate or ChiselShapeWindow.Tool.Scale));
            if (!has)
                return;
            ChiselMenuItems.Named(menu, ChiselShapeWindow.kPlacePivotAtPoint).func();
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(4, 4)));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));

            // beside the points there is no such item
            menu = window.MenuAt(window.ToCanvas(new Vector2(1, 1)));
            Assert.That(System.Array.Exists(ChiselMenuItems.Of(menu), item => item.name == ChiselShapeWindow.kPlacePivotAtPoint), Is.False);
        }

        [Test]
        public void TheRectTools_Side_SizesTheSelectedPoints_FromTheOtherSide()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rect);
            Drag(new Vector2(4, 1), new Vector2(6.02f, 1.1f));
            AreAt(Positions(window.Shape), new Vector2[] { new(0, 0), new(6, 0), new(6, 4), new(0, 4) });
        }

        // The Rect tool only sizes: a drag from just outside a corner turns nothing
        [Test]
        public void TheRectTool_DoesNotTurnTheSelectedPoints()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rect);
            var middle  = new Vector2(2, 2);
            // twelve pixels out from the corner
            var outside = (window.FromWindow(window.ToWindow(new Vector2(4, 4)) + new Vector2(12, -12) * 0.7071f) - new Vector2(4, 4)).magnitude;
            var from    = new Vector2(4, 4) + new Vector2(1, 1).normalized * outside;
            Drag(from, middle + (Vector2)(Quaternion.Euler(0, 0, 90) * (from - middle)));
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        // The Rect tool shows no pivot: a press where one was put with Rotate doesn't move it, and its menu has no pivot
        // items
        [Test]
        public void TheRectTool_HasNoPivot()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rotate);
            window.MovePivotTo(new Vector2(1, 1));
            window.PickTool(ChiselShapeWindow.Tool.Rect);
            Send(EventType.Repaint, mouse);
            Assert.That(IsInTheMenuAt(kToSelectionCenter, new Vector2(-1, -1)) || IsInTheMenuAt(kToOrigin, new Vector2(-1, -1)), Is.False);

            Drag(new Vector2(1, 1), new Vector2(2.5f, 1.5f));
            Assert.That(Command("SelectAll"), Is.True);
            window.PickTool(ChiselShapeWindow.Tool.Rotate);
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(1, 1)), "not moved by the press");
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void ALockedShape_HasNoToolButMove()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            shared.hideFlags |= HideFlags.NotEditable;
            Send(EventType.MouseMove, mouse);
            window.PickTool(ChiselShapeWindow.Tool.Rotate);
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Move));
        }

        // A shape that is locked (read-only, or locked in version control) is never changed by the window: not by
        // dragging, the Edit menu's commands and their keys, Chisel's commands, or the outline list
        [Test]
        public void ALockedShape_IsNeverChanged()
        {
            var shared = Shared();
            window.Edit(shared);
            window.Change("Hole", _ => SquareWithHole());
            Show();
            window.SelectOutline(1);
            Assert.That(Command("Copy"), Is.True);
            shared.hideFlags |= HideFlags.NotEditable;
            Send(EventType.MouseMove, mouse);
            Assert.That(window.CanChange, Is.False);
            Assert.That(window.CanChangeOnCanvas, Is.False);
            var before = JsonUtility.ToJson(window.Shape);

            foreach (var command in new[] { "Delete", "SoftDelete", "Cut", "Paste", "Duplicate" })
            {
                Assert.That(Command(command), Is.False, command);
                Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), command);
            }
            Drag(new Vector2(3, 3), new Vector2(3.5f, 3.5f));
            Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), "a point dragged");
            Drag(new Vector2(0.5f, 0.5f), new Vector2(1, 1.5f));
            Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), "an outline dragged");

            window.SelectOutline(1);
            var edits = new (string name, System.Action edit)[]
            {
                ("flip",                 () => window.Flip(horizontally: true)),
                ("snap to grid",         () => window.SnapSelectedToGrid()),
                ("point type",           () => window.SetType(ControlPointConstraint.Rounded)),
                ("symmetry",             () => window.ToggleSymmetry(ShapeSymmetry.Horizontal)),
                ("operation",            () => window.SetOperationOfSelected(ShapeOperation.Additive)),
                ("shape from selection", () => window.ShapeFromSelection()),
                ("add from the library", () => window.AddFromLibrary("Circle")),
                ("group",                () => window.GroupSelection()),
                ("empty group",          () => window.CreateEmptyGroup()),
                ("delete",               () => window.RemoveSelected()),
                ("any change",           () => window.Change("Anything", shape => new Curve2D(Square()))),
            };
            foreach (var (name, edit) in edits)
            {
                edit();
                Assert.That(JsonUtility.ToJson(window.Shape), Is.EqualTo(before), name);
            }
            Assert.That(ChiselMenuItems.Named(window.HierarchyMenu(), "Delete").Enabled, Is.False, "the outline list's Delete");
        }

        // Unity's tool keys, only while the window has a shape
        [Test]
        public void TheToolsKeys_AreUnitysToolKeys()
        {
            static KeyCode KeyOf(string id)
            {
                foreach (var combination in ShortcutManager.instance.GetShortcutBinding(id).keyCombinationSequence)
                    return combination.keyCode;
                return KeyCode.None;
            }
            Assert.That(KeyOf(ChiselShapeWindowShortcuts.kMoveId),   Is.EqualTo(KeyCode.W));
            Assert.That(KeyOf(ChiselShapeWindowShortcuts.kRotateId), Is.EqualTo(KeyCode.E));
            Assert.That(KeyOf(ChiselShapeWindowShortcuts.kScaleId),  Is.EqualTo(KeyCode.R));
            Assert.That(KeyOf(ChiselShapeWindowShortcuts.kRectId),   Is.EqualTo(KeyCode.T));
            Assert.That(ChiselShapeWindowShortcuts.IsInUse(null),   Is.False);
            Assert.That(ChiselShapeWindowShortcuts.IsInUse(window), Is.False, "without a shape");
            window.Edit(Shared());
            Assert.That(ChiselShapeWindowShortcuts.IsInUse(window), Is.True);
        }

        // Backspace takes back a corner only while corners are drawn; everywhere else it is Unity's
        [Test]
        public void TheTakeBackPointKey_IsBackspace_OnlyWhileCornersAreDrawn()
        {
            var binding = ShortcutManager.instance.GetShortcutBinding(ChiselShapeWindowShortcuts.kTakeBackPointId);
            Assert.That(binding.keyCombinationSequence, Has.Some.Matches<KeyCombination>(key => key.keyCode == KeyCode.Backspace));
            window.Edit(Shared());
            Show();
            Assert.That(window.IsDrawingPoints, Is.False);
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Assert.That(window.IsDrawingPoints, Is.False, "nothing drawn yet");
            window.AddCorner(new Vector2(6, 0));
            window.AddCorner(new Vector2(7, 0));
            Assert.That(window.IsDrawingPoints, Is.True);
            window.TakeBackPoint();
            window.AddCorner(new Vector2(7, 1));
            window.AddCorner(new Vector2(6, 1));
            Assert.That(window.FinishDrawing(), Is.True);
            Assert.That(Positions(window.Shape)[4..], Is.EqualTo(new Vector2[] { new(6, 0), new(7, 1), new(6, 1) }));
        }

        [Test]
        public void EveryToolsButton_HasAnIcon([Values] bool on)
        {
            foreach (ChiselShapeWindow.Tool tool in System.Enum.GetValues(typeof(ChiselShapeWindow.Tool)))
            {
                var content = ChiselShapeWindow.ToolContent(tool, on);
                Assert.That(content.image, Is.Not.Null, tool.ToString());
                Assert.That(content.tooltip, Does.Contain($"({ShortcutManager.instance.GetShortcutBinding(ChiselShapeWindowShortcuts.IdOf(tool))})"));
            }
        }

        [Test]
        public void ThePivotToggle_HasUnitysIcons([Values] PivotMode mode)
        {
            Assert.That(ChiselShapeWindow.PivotContent(mode).image, Is.Not.Null);
        }
    }
}
