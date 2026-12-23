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

        // on the pivot's ring, off the axes and the middle of the scale tool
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
            var arrow = new Vector2(window.HandleSize * 0.9f, 0);
            Drag(arrow, arrow + new Vector2(1.02f, 0));
            AreAt(Positions(window.Shape), new Vector2[] { new(1, 0), new(5, 0), new(1, 2) });
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(1, 0)));

            Undo.PerformUndo();
            AreAt(Positions(window.Shape), kTriangle);
            Assert.That(window.Pivot, Is.EqualTo(Vector2.zero));

            ChiselMenuItems.Named(window.MenuAt(window.ToCanvas(new Vector2(-1, -1))), "Reset Pivot").func();
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)));
            Assert.That(ResetPivotIsInTheMenuAt(new Vector2(-1, -1)), Is.False, "it is where it was");
        }

        bool ResetPivotIsInTheMenuAt(Vector2 position) =>
            System.Array.Exists(ChiselMenuItems.Of(window.MenuAt(window.ToCanvas(position))), item => item.name == "Reset Pivot");

        [Test]
        public void ThePivotsReset_IsInTheMenuOfTheShapeAndOfEmptySpace_OnlyWhileItIsPlaced()
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            Assert.That(ResetPivotIsInTheMenuAt(new Vector2(-1, -1)), Is.False);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            Assert.That(ResetPivotIsInTheMenuAt(new Vector2(-1, -1)), Is.True, "beside the shape");
            Assert.That(ResetPivotIsInTheMenuAt(new Vector2(1, 0.5f)), Is.True, "on the shape");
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
        public void ThePivotDragged_IsForgotten_WhenOtherPointsAreSelected_OrThePivotToggleChanges([Values] bool toggle)
        {
            HandleOnATriangle(ChiselShapeWindow.Tool.Rotate);
            var from = OnThePivotsRing;
            Drag(from, from - new Vector2(2, 1));
            Assume.That(window.Pivot, Is.EqualTo(Vector2.zero));
            if (toggle)
            {
                window.TogglePivotMode();
                window.TogglePivotMode();
            } else
            {
                window.SelectIn(new Vector2(3, -1), new Vector2(5, 1), SelectionType.Replace);
                Assert.That(window.Pivot, Is.EqualTo(new Vector2(4, 0)));
                Assert.That(Command("SelectAll"), Is.True);
            }
            Assert.That(window.Pivot, Is.EqualTo(new Vector2(2, 1)));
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

        [Test]
        public void TheMoveTool_MovesTheSelectedPointsAlongAnAxis_OnTheGrid()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Move);
            var pivot = new Vector2(2, 2);
            var size  = window.HandleSize;
            Drag(pivot + new Vector2(size * 0.9f, 0), pivot + new Vector2(size * 0.9f + 1.02f, 0.3f));
            AreAt(Positions(window.Shape), new Vector2[] { new(1, 0), new(5, 0), new(5, 4), new(1, 4) });
        }

        [Test]
        public void TheRectTools_Side_SizesTheSelectedPoints_FromTheOtherSide()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rect);
            Drag(new Vector2(4, 1), new Vector2(6.02f, 1.1f));
            AreAt(Positions(window.Shape), new Vector2[] { new(0, 0), new(6, 0), new(6, 4), new(0, 4) });
        }

        [Test]
        public void TheRectTool_TurnsTheSelectedPoints_FromJustOutsideACorner()
        {
            EditorSnapSettings.rotate = 15;
            HandleOnTheSquare(ChiselShapeWindow.Tool.Rect);
            var pivot = new Vector2(2, 2);
            // twelve pixels out, where turning is picked up
            var outside = (window.FromWindow(window.ToWindow(new Vector2(4, 4)) + new Vector2(12, -12) * 0.7071f) - new Vector2(4, 4)).magnitude;
            var from    = new Vector2(4, 4) + new Vector2(1, 1).normalized * outside;
            Drag(from, pivot + (Vector2)(Quaternion.Euler(0, 0, 90) * (from - pivot)));
            AreAt(Positions(window.Shape), kQuarterTurned);
        }

        [Test]
        public void ALockedShape_HasNoToolButSelect()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            shared.hideFlags |= HideFlags.NotEditable;
            Send(EventType.MouseMove, mouse);
            window.PickTool(ChiselShapeWindow.Tool.Rotate);
            Assert.That(window.CurrentTool, Is.EqualTo(ChiselShapeWindow.Tool.Select));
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
            Assert.That(KeyOf(ChiselShapeWindowShortcuts.kSelectId), Is.EqualTo(KeyCode.Q));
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
