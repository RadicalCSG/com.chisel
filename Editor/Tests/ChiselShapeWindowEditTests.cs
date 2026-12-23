using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The 2D Shape window's edits of what is selected: flipped, snapped to the grid, made into an outline, and copied,
    // cut, pasted and duplicated through Unity's Edit menu and the system clipboard
    public sealed partial class ChiselShapeWindowTests
    {
        // a square and a triangle beside it, whose first point has a tangent
        ChiselShapeAsset SquareAndTriangle()
        {
            var triangle = Triangle(6);
            triangle[0].constraint2 = ControlPointConstraint.Broken;
            triangle[0].tangent2    = new Vector2(1, 0.5f);
            var shared = Shared();
            shared.Shape = Square().WithOutline(triangle, ShapeOperation.Additive);
            window.Edit(shared);
            Show();
            return shared;
        }

        [Test]
        public void Flipped_TheSelectedPointsAreMirroredRoundTheirMiddle_AndOneUndoTakesItBack()
        {
            Tools.pivotMode = PivotMode.Center;
            var shared = SquareAndTriangle();
            var before = shared.Shape;
            window.SelectOutline(1);
            Undo.IncrementCurrentGroup();

            Assert.That(window.Flip(horizontally: true), Is.True);
            Assert.That(Positions(shared.Shape)[4..], Is.EqualTo(new Vector2[] { new(7, 0), new(6, 0), new(7, 1) }));
            Assert.That(shared.Shape.controlPoints[4].tangent2, Is.EqualTo(new Vector2(-1, 0.5f)), "the tangent is mirrored too");
            Assert.That(Positions(shared.Shape)[..4], Is.EqualTo(Positions(Square())), "the square isn't selected");

            Undo.PerformUndo();
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(before)));
        }

        [Test]
        public void Flipped_WithNothingSelected_TheWholeShapeIs()
        {
            Tools.pivotMode = PivotMode.Center;
            var shared = SquareAndTriangle();
            Assert.That(window.Flip(horizontally: false), Is.True);
            // the middle of it all is at a height of 2
            Assert.That(Positions(shared.Shape), Is.EqualTo(new Vector2[] { new(0, 4), new(4, 4), new(4, 0), new(0, 0), new(6, 4), new(7, 4), new(6, 3) }));
        }

        [Test]
        public void SnappedToTheGrid_TheSelectedPointsAreOnIt()
        {
            ChiselEditorSettings.UniformSnapSize = 1;
            var shared = Shared();
            shared.Shape = new Curve2D(new CurveControlPoint2D(0.3f, 0.2f), new CurveControlPoint2D(4.4f, -0.1f), new CurveControlPoint2D(3.8f, 4.6f), new CurveControlPoint2D(0.2f, 3.7f));
            window.Edit(shared);
            Show();
            window.SelectIn(new Vector2(-1, -1), new Vector2(5, 1), SelectionType.Replace);
            Assert.That(window.SnapSelectedToGrid(), Is.True);
            Assert.That(Positions(shared.Shape), Is.EqualTo(new Vector2[] { new(0, 0), new(4, 0), new(3.8f, 4.6f), new(0.2f, 3.7f) }));
        }

        [TestCase(new[] { 0, 1, 2 },       ExpectedResult = "(0, 0) (4, 0) (4, 4)",        TestName = "ShapeFromSelection_ThreePointsAreATriangle")]
        [TestCase(new[] { 0, 1, 2, 3 },    ExpectedResult = "(0, 0) (4, 0) (4, 4) (0, 4)", TestName = "ShapeFromSelection_FourAreAQuad")]
        [TestCase(new[] { 0, 1, 2, 3, 6 }, ExpectedResult = "(0, 0) (4, 0) (4, 4) (0, 4)", TestName = "ShapeFromSelection_MoreAreTheOutlineAroundThem")]
        public string ShapeFromSelection(int[] selected)
        {
            var shared = Shared();
            shared.Shape = SquareWithHole();
            window.Edit(shared);
            Show();
            var count = shared.Shape.OutlineCount;
            window.SelectPoints(selected);
            Assert.That(window.ShapeFromSelection(), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(count + 1));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { count }), "the new outline is selected");
            var added = Positions(shared.Shape)[shared.Shape.OutlineStart(count)..];
            return string.Join(" ", System.Array.ConvertAll(added, position => $"({position.x}, {position.y})"));
        }

        // the fourth inside the triangle of the others: it dents the side it is nearest to
        [Test]
        public void ShapeFromSelection_FourWithOneInside_AreADentedQuad()
        {
            var shared = Shared();
            shared.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(6, 0), new CurveControlPoint2D(3, 6))
                .WithOutline(new CurveControlPoint2D[] { new(3, 1), new(4, 2), new(2, 2) }, ShapeOperation.Subtractive);
            window.Edit(shared);
            Show();
            window.SelectPoints(new[] { 0, 1, 2, 3 });
            Assert.That(window.ShapeFromSelection(), Is.True);
            Assert.That(Positions(shared.Shape)[6..], Is.EqualTo(new Vector2[] { new(0, 0), new(3, 1), new(6, 0), new(3, 6) }));
        }

        [Test]
        public void ShapeFromSelection_OfPointsInALine_IsRefused()
        {
            var shared = Shared();
            shared.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(2, 3));
            window.Edit(shared);
            Show();
            var before = shared.Shape;
            window.SelectPoints(new[] { 0, 1, 2 });
            Assert.That(window.ShapeFromSelection(), Is.False);
            window.SelectPoints(new[] { 0, 1 });
            Assert.That(window.ShapeFromSelection(), Is.False);
            Assert.That(shared.Shape, Is.SameAs(before));
        }

        [Test]
        public void CopiedAndPasted_TheSelectedOutlinesAreAddedAgain_WithPointsOfTheirOwn()
        {
            var shared = SquareAndTriangle();
            window.SelectOutline(1);
            Assert.That(Command("Copy"), Is.True);
            Assert.That(EditorGUIUtility.systemCopyBuffer, Is.Not.Empty);

            Assert.That(Command("Paste"), Is.True);
            var shape = shared.Shape;
            Assert.That(shape.OutlineCount, Is.EqualTo(3));
            Assert.That(Positions(shape)[7..], Is.EqualTo(Positions(shape)[4..7]));
            Assert.That(shape.controlPoints[7].tangent2, Is.EqualTo(new Vector2(1, 0.5f)));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 2 }), "what is pasted is selected");
            var ids = new HashSet<int>();
            foreach (var point in shape.controlPoints)
                Assert.That(ids.Add(point.id), Is.True, "every point has an id of its own");
        }

        [Test]
        public void Pasted_AHoleIsAHole()
        {
            var shared = Shared();
            shared.Shape = SquareWithHole();
            window.Edit(shared);
            Show();
            window.SelectOutline(1);
            Assert.That(Command("Copy"), Is.True);
            Assert.That(Command("Paste"), Is.True);
            Assert.That(shared.Shape.GetOperation(2), Is.EqualTo(ShapeOperation.Subtractive));
        }

        [Test]
        public void Cut_TheSelectedOutlinesAreCopiedAndRemoved()
        {
            var shared = SquareAndTriangle();
            window.SelectOutline(1);
            Assert.That(Command("Cut"), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(1));
            Assert.That(Command("Paste"), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(Positions(shared.Shape)[4..], Is.EqualTo(new Vector2[] { new(6, 0), new(7, 0), new(6, 1) }));
        }

        [Test]
        public void Duplicated_TheSelectedOutlinesAreAddedAgain_AndTheClipboardIsLeftAsItWas()
        {
            var shared = SquareAndTriangle();
            EditorGUIUtility.systemCopyBuffer = "kept";
            window.SelectOutline(1);
            Undo.IncrementCurrentGroup();
            Assert.That(Command("Duplicate"), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(3));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 2 }));
            Assert.That(EditorGUIUtility.systemCopyBuffer, Is.EqualTo("kept"));
            Undo.PerformUndo();
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(2));
        }

        [Test]
        public void CopyAndPaste_AreOnlyTakenWhenTheyCanBeDone()
        {
            var shared = SquareAndTriangle();
            window.SelectPoints(new[] { 4, 5 });
            Assert.That(Command("Copy"), Is.False, "no outline is selected whole");
            Assert.That(Command("Duplicate"), Is.False);
            EditorGUIUtility.systemCopyBuffer = "not outlines";
            Assert.That(Command("Paste"), Is.False);

            window.SelectOutline(1);
            Assert.That(Command("Copy"), Is.True);
            shared.hideFlags |= HideFlags.NotEditable;
            Send(EventType.MouseMove, mouse);
            Assert.That(Command("Paste"), Is.False, "locked");
            Assert.That(Command("Cut"), Is.False, "locked");
            Assert.That(Command("Copy"), Is.True, "copying changes nothing");
        }

        // a triangle right of the origin, and another further right that isn't symmetric
        ChiselShapeAsset SymmetricTriangle()
        {
            var shared = Shared();
            shared.Shape = new Curve2D(Triangle(1)).WithOutline(Triangle(6), ShapeOperation.Additive);
            window.Edit(shared);
            window.SelectOutline(0);
            Assert.That(window.SetSymmetry(ShapeSymmetry.Horizontal, true), Is.True);
            Show();
            return shared;
        }

        [Test]
        public void Symmetry_IsOfTheOutlinesWithSelectedPoints_EachLineOnItsOwn()
        {
            var shared = SymmetricTriangle();
            Assert.That(shared.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.Horizontal));
            Assert.That(shared.Shape.GetSymmetry(1), Is.EqualTo(ShapeSymmetry.None), "not selected");
            window.SelectPoints(new[] { 1, 4 });
            window.SetSymmetry(ShapeSymmetry.Vertical, true);
            Assert.That(shared.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.Horizontal | ShapeSymmetry.Vertical));
            Assert.That(shared.Shape.GetSymmetry(1), Is.EqualTo(ShapeSymmetry.Vertical));
            window.SetSymmetry(ShapeSymmetry.Horizontal, false);
            Assert.That(shared.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.Vertical));
        }

        [Test]
        public void SymmetryApplied_SelectsTheOutlineAndItsMirrorImage_AndOneUndoTakesItBack()
        {
            var shared = SymmetricTriangle();
            window.SelectOutline(0);
            Undo.IncrementCurrentGroup();
            Assert.That(window.ApplySymmetry(), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(3));
            Assert.That(Positions(shared.Shape)[3..6], Is.EqualTo(new Vector2[] { new(-1, 0), new(-2, 0), new(-1, 1) }));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(window.ApplySymmetry(), Is.False, "they have none any more");

            Undo.PerformUndo();
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(shared.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.Horizontal));
        }

        // the mirror image goes where it is dragged: its outline goes the other way across the line
        [Test]
        public void AMirrorImage_Dragged_FollowsTheMouse()
        {
            ChiselEditorSettings.UniformSnapSize = 1;
            var shared = SymmetricTriangle();
            Drag(new Vector2(-1.3f, 0.3f), new Vector2(-2.3f, 2.3f));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 0 }));
            Assert.That(Positions(shared.Shape)[..3], Is.EqualTo(new Vector2[] { new(2, 2), new(3, 2), new(2, 3) }));
        }

        [Test]
        public void TheView_ShowsMirrorImagesToo()
        {
            SymmetricTriangle();
            var place = window.ToWindow(new Vector2(-2, 0));
            Assert.That(place.x, Is.GreaterThan(window.CanvasCenter.x - window.CanvasSize.x * 0.5f));
        }

        [Test]
        public void DuplicatedAndPastedOutlines_AreAsSymmetric()
        {
            var shared = SymmetricTriangle();
            window.SelectOutline(0);
            Assert.That(Command("Duplicate"), Is.True);
            Assert.That(shared.Shape.GetSymmetry(2), Is.EqualTo(ShapeSymmetry.Horizontal));
            Assert.That(shared.Shape.controlPoints[6].copyOf, Is.EqualTo(shared.Shape.controlPoints[0].id), "its sides look the same");
            window.SelectOutline(0);
            Assert.That(Command("Copy"), Is.True);
            Assert.That(Command("Paste"), Is.True);
            Assert.That(shared.Shape.GetSymmetry(3), Is.EqualTo(ShapeSymmetry.Horizontal));
            Assert.That(shared.Shape.controlPoints[9].copyOf, Is.Zero, "it may be from another shape");
        }

        [Test]
        public void MirrorImages_AreDrawnWithTheHandle_OfAClosedShapeOnly()
        {
            var shape = new Curve2D(Triangle(1)).WithSymmetry(0, ShapeSymmetry.Horizontal | ShapeSymmetry.Vertical);
            var lines = new List<Vector3[]>();
            SceneHandles.Curve2DHandleUtility.GetMirrorImages(shape, SceneHandles.Curve2DHandleUtility.GetOutline(shape, 8), lines);
            Assert.That(lines.Count, Is.EqualTo(3));
            Assert.That(lines[0], Is.SupersetOf(new Vector3[] { new(-1, 0), new(-2, 0), new(-1, 1) }));
            Assert.That(lines[0][^1], Is.EqualTo(lines[0][0]), "all the way round");
            lines.Clear();
            shape.closed = false;
            SceneHandles.Curve2DHandleUtility.GetMirrorImages(shape, SceneHandles.Curve2DHandleUtility.GetOutline(shape, 8), lines);
            Assert.That(lines, Is.Empty);
        }

        [Test]
        public void ACircleAdded_IsSelected_AndOneUndoTakesItOut()
        {
            var shared = Shared();
            window.Edit(shared);
            Undo.IncrementCurrentGroup();
            Assert.That(window.AddFromLibrary("Circle"), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(shared.Shape.controlPoints[4].IsRounded, Is.True);
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 1 }));
            Undo.PerformUndo();
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(1));
        }

        // its middle on the origin, as wide as it is set to be and as high as that makes it
        [Test]
        public void TheBackgroundImage_IsDrawnInTheShapesUnits()
        {
            static bool IsRed(Color color) => color.r > 0.8f && color.g < 0.3f && color.b < 0.3f;
            var image = new Texture2D(2, 1);
            created.Add(image);
            image.SetPixels(new[] { Color.red, Color.red });
            image.Apply();
            window.Edit(Shared());
            Show();
            ZoomOut();
            var inside = new Vector2(-1.8f, 0.8f);
            Assert.That(IsRed(DrawnAt(inside)), Is.False, "without an image");
            window.image        = image;
            window.imageWidth   = 4;
            window.imageOpacity = 1;
            Assert.That(IsRed(DrawnAt(inside)), Is.True);
            Assert.That(IsRed(DrawnAt(new Vector2(1.8f, -0.8f))), Is.True);
            Assert.That(IsRed(DrawnAt(new Vector2(-2.2f, 0.8f))), Is.False, "beside it");
            Assert.That(IsRed(DrawnAt(new Vector2(-1.8f, 1.2f))), Is.False, "above it");
            window.imageOpacity = 0;
            Assert.That(IsRed(DrawnAt(inside)), Is.False, "not seen");
        }

        [Test]
        public void APointOnTheNext_HasAWarning()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            ZoomOut();
            var place  = window.FromWindow(window.ToWindow(new Vector2(4, 4)) + ChiselShapeWindow.WarningOffset);
            var before = DrawnAt(place);
            Assert.That(window.PointsOnTheNext(shared.Shape), Is.Empty);
            window.Change("Two in one place", shape => new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4)));
            Assert.That(window.PointsOnTheNext(shared.Shape), Is.EqualTo(new[] { 2 }));
            Assert.That(DrawnAt(place), Is.Not.EqualTo(before));
        }
    }
}
