using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The 2D Shape window's outlines and groups, listed as the Hierarchy lists objects: selected, put in order and grouped there
    public sealed partial class ChiselShapeWindowTests
    {
        static CurveControlPoint2D[] Triangle(float x) => new[] { new CurveControlPoint2D(x, 0), new CurveControlPoint2D(x + 1, 0), new CurveControlPoint2D(x, 1) };

        // a square, a hole in it, and a triangle beside it
        ChiselShapeAsset ThreeOutlines()
        {
            var shared = Shared();
            shared.Shape = SquareWithHole().WithOutline(Triangle(6), ShapeOperation.Additive);
            window.Edit(shared);
            Show();
            return shared;
        }

        int Row(int outline) => ChiselShapeOutlineTreeView.IdOf(window.Shape, outline);
        int PointRow(int point) => ChiselShapeOutlineTreeView.IdOfPoint(window.Shape, point);

        // rows of points select them, across outlines; one row added or taken out leaves the others as they are
        [Test]
        public void RowsOfPoints_SelectThem_AndOneRowIsAddedOrTakenOutByItself()
        {
            ThreeOutlines();
            var tree = window.OutlineTree;
            tree.RowsSelected(new[] { PointRow(1), PointRow(5) }, toggled: false);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 5 }));
            Send(EventType.Repaint, mouse);
            Assert.That(tree.GetSelection(), Is.EquivalentTo(new[] { PointRow(1), PointRow(5) }));

            tree.RowsSelected(new[] { PointRow(1), PointRow(5), Row(2) }, toggled: true);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 5, 8, 9, 10 }), "an outline's row added");
            Send(EventType.Repaint, mouse);
            var shown = new List<int>(tree.GetSelection());
            Assert.That(shown, Is.EquivalentTo(new[] { PointRow(1), PointRow(5), Row(2), PointRow(8), PointRow(9), PointRow(10) }));

            shown.Remove(PointRow(9));
            tree.RowsSelected(shown, toggled: true);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 5, 8, 10 }), "one of its points taken out");
            Send(EventType.Repaint, mouse);
            Assert.That(tree.GetSelection().Contains(Row(2)), Is.False, "it isn't selected as a whole anymore");

            tree.RowsSelected(new[] { PointRow(3), Row(1), PointRow(4), PointRow(5) }, toggled: false);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 3, 4, 5 }), "a range that ends in an outline");
            tree.RowsSelected(new[] { Row(1) }, toggled: false);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 4, 5, 6, 7 }), "an outline's row by itself");
        }

        // dragged with everything in it selected, only the outline itself is moved
        [Test]
        public void DraggedRows_AreTheOutlinesAndGroups_NotWhatIsInThem()
        {
            ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7 });
            window.GroupSelection();
            Send(EventType.Repaint, mouse);
            var group = ChiselShapeOutlineTreeView.IdOfGroup(window.Shape.ValidGroups[0].id);
            Assert.That(window.OutlineTree.Topmost(new[] { group, Row(1), PointRow(4), Row(2), PointRow(8), PointRow(0) }), Is.EqualTo(new[] { group, Row(2) }));
        }

        // points selected on the canvas are shown, unfolding their outline; the outlines start unfolded, and stay as they
        // are folded when the shape changes
        [Test]
        public void AnOutlinesPoints_AreShown_UntilItIsFoldedUp_AndWhenOneIsSelected()
        {
            var shared = ThreeOutlines();
            var tree = window.OutlineTree;
            Assert.That(tree.IsExpanded(Row(0)) && tree.IsExpanded(Row(1)) && tree.IsExpanded(Row(2)), Is.True, "to start with");
            tree.SetExpanded(Row(0), false);
            window.Change("Move", before => { var after = new Curve2D(before); after.controlPoints[1].position.x += 1; return after; });
            Send(EventType.Repaint, mouse);
            Assert.That(tree.IsExpanded(Row(0)), Is.False, "folded up");
            window.SelectPoints(new[] { 1 });
            Send(EventType.Repaint, mouse);
            Assert.That(tree.IsExpanded(Row(0)), Is.True, "with a point of it selected");
        }

        [Test]
        public void TheRows_FollowWhatIsSelected_AndSelectThePointsOfTheirOutlines()
        {
            ThreeOutlines();
            window.SelectOutline(1);
            Send(EventType.Repaint, mouse);
            var tree = window.OutlineTree;
            Assert.That(tree, Is.Not.Null);
            Assert.That(tree.GetSelection(), Is.EquivalentTo(new[] { Row(1), PointRow(4), PointRow(5), PointRow(6), PointRow(7) }), "the outline, with its points");

            tree.SetSelection(new List<int> { Row(0), Row(2) }, TreeViewSelectionOptions.FireSelectionChanged);
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 0, 2 }));
            Assert.That(window.SelectedIndices().Count, Is.EqualTo(4 + 3));
        }

        [Test]
        public void MovedInTheHierarchy_OutlinesKeepTheirPointsSelected_AndOneUndoTakesItBack()
        {
            var shared = ThreeOutlines();
            var before = shared.Shape;
            window.SelectOutline(2);
            Undo.IncrementCurrentGroup();

            Assert.That(window.MoveInHierarchy(new[] { Row(2) }, 0, 0), Is.True);
            Assert.That(Positions(shared.Shape)[..3], Is.EqualTo(System.Array.ConvertAll(Triangle(6), point => point.position)));
            Assert.That(shared.Shape.GetOperation(2), Is.EqualTo(ShapeOperation.Subtractive), "the hole still cuts");
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 0 }), "the triangle, now first, is still selected");

            Undo.PerformUndo();
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(before)));
        }

        [Test]
        public void WhereItIs_LeavesNoUndoStep()
        {
            ThreeOutlines();
            Undo.IncrementCurrentGroup();
            var group = Undo.GetCurrentGroup();
            Assert.That(window.MoveInHierarchy(new[] { Row(1) }, 0, 1), Is.False);
            Assert.That(Undo.GetCurrentGroup(), Is.EqualTo(group));
            Assert.That(Undo.GetCurrentGroupName(), Is.Not.EqualTo("Reorder 2D Outlines"));
        }

        [Test]
        public void ALockedShapesOutlines_StayWhereTheyAre()
        {
            var shared = ThreeOutlines();
            var before = shared.Shape;
            shared.hideFlags |= HideFlags.NotEditable;
            Send(EventType.MouseMove, mouse);
            Assert.That(window.CanChange, Is.False);
            Assert.That(window.MoveInHierarchy(new[] { Row(2) }, 0, 0), Is.False);
            Assert.That(window.GroupSelection(), Is.False);
            Assert.That(shared.Shape, Is.SameAs(before));
        }

        // as the Hierarchy's Create Empty Parent: a group where the first of them was, selected and open
        [Test]
        public void GroupSelection_PutsTheSelectedOutlinesInAGroup_ThatIsSelected()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7, 8, 9, 10 });
            Undo.IncrementCurrentGroup();
            Assert.That(window.GroupSelection(), Is.True);
            var groups = shared.Shape.ValidGroups;
            Assert.That(groups, Has.Length.EqualTo(1));
            Assert.That((groups[0].firstOutline, groups[0].outlineCount, groups[0].parent), Is.EqualTo((1, 2, -1)));
            Assert.That(window.SelectedGroups, Is.EqualTo(new[] { groups[0].id }));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 1, 2 }), "its outlines' points stay selected");

            Send(EventType.Repaint, mouse);
            Assert.That(window.OutlineTree.GetSelection(), Does.Contain(ChiselShapeOutlineTreeView.IdOfGroup(groups[0].id)),
                        "the group's row, with those of what is in it");

            Undo.PerformUndo();
            Assert.That(shared.Shape.ValidGroups, Is.Empty);
        }

        [Test]
        public void AGroupSelected_StaysSelected_OnlyWhileAllItsOutlinesAre()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7, 8, 9, 10 });
            window.GroupSelection();
            Send(EventType.Repaint, mouse);
            Assert.That(window.SelectedGroups, Has.Count.EqualTo(1));
            window.SelectOutline(1);
            Send(EventType.Repaint, mouse);
            Assert.That(window.SelectedGroups, Is.Empty);
            Assert.That(window.OutlineTree.GetSelection(), Does.Contain(Row(1)));
        }

        [Test]
        public void CreateEmptyGroup_AddsOne_InTheSelectedGroup()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 8, 9, 10 });
            Assert.That(window.GroupSelection(), Is.True);
            var outer = shared.Shape.ValidGroups[0];
            Assert.That(window.CreateEmptyGroup(), Is.True);
            var groups = shared.Shape.ValidGroups;
            Assert.That(groups, Has.Length.EqualTo(2));
            Assert.That(groups[1].parent, Is.EqualTo(0), "in the group that was selected");
            Assert.That(groups[1].outlineCount, Is.EqualTo(0));
            Assert.That(groups[0].id, Is.EqualTo(outer.id));
            Assert.That(window.SelectedGroups, Is.EqualTo(new[] { groups[1].id }));
            Assert.That(window.SelectedIndices(), Is.Empty);
        }

        [Test]
        public void Ungroup_PutsWhatIsInTheGroupWhereItWas()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7, 8, 9, 10 });
            window.GroupSelection();
            var grouped = shared.Shape;
            Assert.That(window.UngroupSelection(), Is.True);
            Assert.That(shared.Shape.ValidGroups, Is.Empty);
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(grouped)));
            Assert.That(window.SelectedGroups, Is.Empty);
            Assert.That(window.UngroupSelection(), Is.False, "no group is selected");
        }

        [Test]
        public void AGroupsOperation_IsSetForTheGroup_NotItsOutlines([Values(ShapeOperation.Subtractive, ShapeOperation.Intersecting)] ShapeOperation operation)
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 8, 9, 10 });
            window.GroupSelection();
            Assert.That(window.SetOperationOfSelected(operation), Is.True);
            Assert.That(shared.Shape.ValidGroups[0].operation, Is.EqualTo(operation));
            Assert.That(shared.Shape.GetOperation(2), Is.EqualTo(ShapeOperation.Additive), "the triangle in it");
            Assert.That(shared.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive), "the hole beside it");
        }

        [Test]
        public void ASelectedGroupDeleted_TakesOutWhatIsInIt()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7, 8, 9, 10 });
            window.GroupSelection();
            Undo.IncrementCurrentGroup();
            Assert.That(window.RemoveSelected(), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(1));
            Assert.That(shared.Shape.ValidGroups, Is.Empty);
            Assert.That(window.SelectedGroups, Is.Empty);
            Undo.PerformUndo();
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(3));
        }

        [Test]
        public void AnOutlineDroppedOnAGroup_GoesInItAtItsEnd_AndOneOnAnOutline_BeforeIt()
        {
            ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7 });
            window.GroupSelection();
            Send(EventType.Repaint, mouse);
            var tree  = window.OutlineTree;
            var group = ChiselShapeOutlineTreeView.IdOfGroup(window.Shape.ValidGroups[0].id);

            Assert.That(tree.DropPlace(ChiselShapeOutlineTreeView.Drop.Upon, group, -1, out var parent, out var index), Is.True);
            Assert.That((parent.ID, index), Is.EqualTo((group, 1)));
            Assert.That(tree.DropPlace(ChiselShapeOutlineTreeView.Drop.Upon, Row(0), -1, out parent, out index), Is.True);
            Assert.That((parent, index), Is.EqualTo((tree.Hierarchy.Root, 0)));
            Assert.That(tree.DropPlace(ChiselShapeOutlineTreeView.Drop.Between, Row(0), 0, out _, out _), Is.False, "not between what is in an outline");
            Assert.That(tree.DropPlace(ChiselShapeOutlineTreeView.Drop.Outside, 0, -1, out parent, out index), Is.True);
            Assert.That((parent, index), Is.EqualTo((tree.Hierarchy.Root, 3)), "at the end");

            Assert.That(window.MoveInHierarchy(new[] { Row(2) }, group, 1), Is.True);
            Assert.That(window.Shape.ValidGroups[0].outlineCount, Is.EqualTo(2));
            Assert.That(window.MoveInHierarchy(new[] { group }, group, 0), Is.False, "not into itself");
        }

        [Test]
        public void AnOutlineFromTheLibrary_IsAddedSelected_WhereNoGroupIs()
        {
            var shared = ThreeOutlines();
            window.SelectPoints(new[] { 8, 9, 10 });
            window.GroupSelection();
            Assert.That(window.AddFromLibrary("Star"), Is.True);
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(4));
            Assert.That(shared.Shape.OutlineEnd(3) - shared.Shape.OutlineStart(3), Is.EqualTo(10));
            Assert.That(shared.Shape.ValidGroups[0].outlineCount, Is.EqualTo(1));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 3 }));
            Assert.That(window.SelectedGroups, Is.Empty);
            Assert.That(window.AddFromLibrary("Nothing"), Is.False);
        }

        [Test]
        public void TheSplitter_KeepsTheHierarchyAndTheCanvasWideEnough()
        {
            ThreeOutlines();
            Assert.That(window.HierarchyWidthAt(10), Is.GreaterThanOrEqualTo(120));
            Assert.That(window.HierarchyWidthAt(window.position.width), Is.LessThan(window.position.width - 199));
            Assert.That(window.HierarchyWidthAt(250), Is.EqualTo(250));
        }

        // An outline is highlighted while the mouse is over its row in the hierarchy or its surface on the canvas; a group's row highlights all its outlines
        [Test]
        public void AnOutlineUnderTheMouse_IsHovered_InTheHierarchy_AndOnTheCanvas()
        {
            ThreeOutlines();
            window.SelectPoints(new[] { 4, 5, 6, 7, 8, 9, 10 });
            Assert.That(window.GroupSelection(), Is.True);
            var group = window.Shape.ValidGroups[0].id;
            window.SelectPoints(System.Array.Empty<int>());
            Send(EventType.Repaint, mouse);

            var row = window.HierarchyRow(Row(0));
            Assert.That(row.height, Is.GreaterThan(0), "the hierarchy shows the outlines");
            Send(EventType.MouseMove, row.center);
            Assert.That(window.HoveredOutlines, Is.EqualTo(new[] { 0 }), "its row in the hierarchy");
            Send(EventType.MouseMove, window.HierarchyRow(ChiselShapeOutlineTreeView.IdOfGroup(group)).center);
            Assert.That(window.HoveredOutlines, Is.EquivalentTo(new[] { 1, 2 }), "its group's row");

            Send(EventType.MouseMove, window.ToWindow(new Vector2(6.2f, 0.2f)));
            Assert.That(window.HoveredOutlines, Is.EqualTo(new[] { 2 }), "the triangle on the canvas");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(5, 3)));
            Assert.That(window.HoveredOutlines, Is.Empty, "beside every outline");
            Send(EventType.MouseMove, window.ToWindow(new Vector2(6.2f, 0.2f)));
            Send(EventType.MouseLeaveWindow, mouse);
            Assert.That(window.HoveredOutlines, Is.Empty, "out of the window");
        }

        [Test]
        public void InTheDrawTool_DraggingFromPointToPoint_SplitsTheirOutline_AndOneUndoTakesItBack()
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Undo.IncrementCurrentGroup();

            Drag(new Vector2(0, 0), new Vector2(4.02f, 3.98f));
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(Positions(shared.Shape), Is.EqualTo(new Vector2[] { new(0, 0), new(4, 0), new(4, 4), new(4, 4), new(0, 4), new(0, 0) }));
            Assert.That(window.SelectedOutlines(), Is.EqualTo(new[] { 0, 1 }));
            Assert.That(window.IsDrawingPoints, Is.False, "no corner was drawn");

            Undo.PerformUndo();
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(Square())));
            Assert.That(shared.Shape.OutlineCount, Is.EqualTo(1));
        }

        [Test]
        public void InTheDrawTool_DraggingToWhereNoSplitCanBe_ChangesNothing()
        {
            var shared = Shared();
            shared.Shape = SquareWithHole();
            window.Edit(shared);
            Show();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            var before = shared.Shape;

            Drag(new Vector2(0, 0), new Vector2(1, 1));
            Assert.That(shared.Shape, Is.SameAs(before), "a point of the hole");
            Drag(new Vector2(0, 0), new Vector2(4, 0));
            Assert.That(shared.Shape, Is.SameAs(before), "the side is there");
            Drag(new Vector2(0, 0), new Vector2(2, 2));
            Assert.That(shared.Shape, Is.SameAs(before), "no point");
            Assert.That(window.IsDrawingPoints, Is.False);
        }

        [Test]
        public void InTheDrawTool_APointClicked_IsACorner()
        {
            window.Edit(Shared());
            Show();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Click(new Vector2(4, 4));
            Assert.That(window.IsDrawingPoints, Is.True);
            Assert.That(window.Shape.OutlineCount, Is.EqualTo(1));
        }
    }
}
