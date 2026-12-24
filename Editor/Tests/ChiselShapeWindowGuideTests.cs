using System.Collections.Generic;
using System.Linq;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The 2D Shape window as Chisel's other tools and windows are: undo names, shortcuts and tooltips, Escape, the drag
    // threshold, and a selection rectangle that shows what it will select
    public sealed partial class ChiselShapeWindowTests
    {
        void Key(KeyCode key)
        {
            var at = mouse + windowOffset;
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = key, mousePosition = at });
        }

        // the undo step a change leaves, named for what was done
        [Test]
        public void TheWindowsChanges_AreUndoneByWhatWasDone()
        {
            // what was recorded becomes an undo step at the end of the frame, or now
            static string StepName()
            {
                Undo.FlushUndoRecordObjects();
                return Undo.GetCurrentGroupName();
            }
            window.Edit(Shared());
            Show();
            Undo.IncrementCurrentGroup();
            Assert.That(window.Flip(horizontally: true), Is.True);
            Assert.That(StepName(), Is.EqualTo("Flip 2D Points Horizontally"));
            Undo.IncrementCurrentGroup();
            Assert.That(window.AddFromLibrary("Circle"), Is.True);
            Assert.That(StepName(), Is.EqualTo("Add 2D Outline"));
            Undo.IncrementCurrentGroup();
            // the circle's points are rounded
            Assert.That(window.SetType(ControlPointConstraint.Straight), Is.True);
            Assert.That(StepName(), Is.EqualTo("Set 2D Point Type"));
            Undo.IncrementCurrentGroup();
            Assert.That(window.RemoveSelected(), Is.True);
            Assert.That(StepName(), Is.EqualTo("Delete 2D Points"));
        }

        static readonly string[] kActionIds =
        {
            ChiselShapeWindowShortcuts.kCreateEmptyGroupId,    ChiselShapeWindowShortcuts.kGroupSelectionId,
            ChiselShapeWindowShortcuts.kUngroupId,             ChiselShapeWindowShortcuts.kIntersectingId,
            ChiselShapeWindowShortcuts.kToggleGridId,          ChiselShapeWindowShortcuts.kHalveGridSizeId,
            ChiselShapeWindowShortcuts.kDoubleGridSizeId,      ChiselShapeWindowShortcuts.kUnityToggleSnappingId,
            ChiselShapeWindowShortcuts.kSymmetricHorizontallyId, ChiselShapeWindowShortcuts.kSymmetricVerticallyId,
            ChiselShapeWindowShortcuts.kApplySymmetryId,       ChiselShapeWindowShortcuts.kFlipHorizontallyId,
            ChiselShapeWindowShortcuts.kFlipVerticallyId,      ChiselShapeWindowShortcuts.kSnapToGridId,
            ChiselShapeWindowShortcuts.kShapeFromSelectionId,  ChiselShapeWindowShortcuts.kAdditiveId,
            ChiselShapeWindowShortcuts.kSubtractiveId,         ChiselShapeWindowShortcuts.kSelectOutlinesId,
            ChiselShapeWindowShortcuts.kSelectPointsInOnePlaceId, ChiselShapeWindowShortcuts.kCheckLocksAgainId,
            ChiselShapeWindowShortcuts.kStraightPointsId,      ChiselShapeWindowShortcuts.kSmoothPointsId,
            ChiselShapeWindowShortcuts.kBrokenPointsId,        ChiselShapeWindowShortcuts.kRoundedPointsId,
            ChiselShapeWindowShortcuts.kToggleLockId,
        };

        // every button and menu item has a shortcut, that users can give a key; the window's own Pivot/Center key is Unity's
        [Test]
        public void EveryButtonAndMenuItem_HasAShortcut()
        {
            var registered = new HashSet<string>(ShortcutManager.instance.GetAvailableShortcutIds());
            foreach (var id in kActionIds)
                Assert.That(registered, Does.Contain(id));
            foreach (var entry in ShapeLibrary.Entries)
                Assert.That(registered, Does.Contain(ChiselShapeWindowShortcuts.IdOfAdd(entry.name)));
            Assert.That(registered, Does.Contain(ChiselShapeWindowShortcuts.kTogglePivotId));
            Assert.That(registered, Does.Contain(ChiselShapeWindowShortcuts.kTakeBackPointId));
            Assert.That(ShortcutManager.instance.GetShortcutBinding(ChiselShapeWindowShortcuts.kTogglePivotId).keyCombinationSequence,
                        Has.Some.Matches<KeyCombination>(key => key.keyCode == KeyCode.Z));
        }

        // "Name (key): what it does", what it does in lower case without a full stop
        static void IsGuideTooltip(string tooltip, string name)
        {
            Assert.That(tooltip, Does.StartWith(name));
            var what = tooltip[(tooltip.IndexOf(": ") + 2)..];
            Assert.That(char.IsLower(what[0]), Is.True, tooltip);
            Assert.That(what, Does.Not.EndWith("."), tooltip);
        }

        [Test]
        public void TheToolbarsTooltips_HaveTheirNameAndKey([Values] bool on)
        {
            foreach (ChiselShapeWindow.Tool tool in System.Enum.GetValues(typeof(ChiselShapeWindow.Tool)))
                IsGuideTooltip(ChiselShapeWindow.ToolContent(tool, on).tooltip, tool.ToString());
            IsGuideTooltip(ChiselShapeWindow.PivotContent(PivotMode.Pivot).tooltip,  "Pivot (Z): ");
            IsGuideTooltip(ChiselShapeWindow.PivotContent(PivotMode.Center).tooltip, "Center (Z): ");
            IsGuideTooltip(ChiselShapeWindow.Keyed(new GUIContent("Add Square"), ChiselShapeWindowShortcuts.IdOfAdd("Square"), "add one").tooltip, "Add Square");
            Assert.That(ShortcutManager.instance.GetAvailableShortcutIds().ToList(), Does.Contain(ChiselShapeWindow.kUnityFrameSelectedId), "Unity's key in the Frame button's tooltip");
        }

        // the overlay's fields, drawn in a window of their own
        sealed class PointsWindow : EditorWindow
        {
            [System.NonSerialized] public ChiselShapeWindow shapes;
            [System.NonSerialized] public System.Exception failure;
            [System.NonSerialized] public float height;

            void OnGUI()
            {
                if (shapes == null)
                    return;
                try { shapes.SelectedPointsGUI(260); }
                catch (System.Exception e) when (e is not ExitGUIException) { failure ??= e; }
                if (Event.current.type == EventType.Repaint)
                    height = GUILayoutUtility.GetLastRect().yMax;
            }
        }

        void WithPointsWindow(System.Action<PointsWindow> test)
        {
            var points = ScriptableObject.CreateInstance<PointsWindow>();
            try
            {
                points.shapes = window;
                points.ShowUtility();
                points.position = new Rect(100, 100, 300, 300);
                test(points);
                Assert.That(points.failure, Is.Null);
            }
            finally { points.Close(); }
        }

        static void SendTo(EditorWindow to, Event evt)
        {
            to.SendEvent(new Event { type = EventType.Layout, mousePosition = evt.mousePosition });
            to.SendEvent(evt);
        }

        // the number changed is set for every point a field is of, the other stays as each has it
        [Test]
        public void ANumberChangedForSeveralPoints_IsSetForThemAll_AndOneUndoTakesItBack([Values] bool y)
        {
            var shared = Shared();
            window.Edit(shared);
            Show();
            window.SelectPoints(new[] { 0, 2 });
            Undo.IncrementCurrentGroup();
            window.SetNumbers("Move 2D Points", _ => true, point => point.position, (after, p, value) => after.controlPoints[p].position = value,
                              new Vector2(7, 7), changedX: !y, changedY: y);
            Assert.That(Positions(shared.Shape), Is.EqualTo(y ? new Vector2[] { new(0, 7), new(4, 0), new(4, 7), new(0, 4) }
                                                              : new Vector2[] { new(7, 0), new(4, 0), new(7, 4), new(0, 4) }));
            Undo.PerformUndo();
            Assert.That(Positions(shared.Shape), Is.EqualTo(Positions(Square())));
        }

        // what no selected point uses isn't shown: tangents of straight points, the radius of ones that aren't rounded
        [Test]
        public void TheSelectedPointsFields_AreThoseTheyUse()
        {
            window.Edit(Shared());
            Show();
            WithPointsWindow(points =>
            {
                float Rows(params int[] selected)
                {
                    window.SelectPoints(selected);
                    SendTo(points, new Event { type = EventType.Repaint });
                    Assert.That(points.height, Is.EqualTo(window.SelectedPointsRows() * (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing)).Within(EditorGUIUtility.standardVerticalSpacing + 1), "as high as the overlay is made");
                    return Mathf.Round(points.height / (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing));
                }
                Assert.That(Rows(0), Is.EqualTo(4), "position, two types and smooth side");
                window.SelectPoints(new[] { 1 });
                window.SetType(ControlPointConstraint.Rounded);
                Assert.That(Rows(1), Is.EqualTo(5), "and its radius");
                window.SelectPoints(new[] { 2 });
                window.SetType(ControlPointConstraint.Mirrored);
                Assert.That(Rows(2), Is.EqualTo(6), "and two tangents");
                Assert.That(Rows(0, 1, 2), Is.EqualTo(7), "all that one of them uses");
            });
        }

        // it is on the canvas while points are selected, and what is under it isn't clicked through it
        [Test]
        public void TheSelectedPointsOverlay_IsOnTheCanvas_WhilePointsAreSelected()
        {
            window.Edit(Shared());
            Show();
            var canvas = new Rect(window.CanvasCenter - window.CanvasSize * 0.5f, window.CanvasSize);
            void IsOnCanvas(string when)
            {
                var place = window.PointsOverlayRect;
                Assert.That(place.width > 0 && place.xMin >= canvas.xMin && place.xMax <= canvas.xMax && place.yMin >= canvas.yMin && place.yMax <= canvas.yMax, Is.True, $"{when}: {place} in {canvas}");
            }
            Assert.That(window.PointsOverlayRect.width, Is.Zero, "nothing selected");
            window.SelectPoints(new[] { 1 });
            Send(EventType.Repaint, mouse);
            IsOnCanvas("selected");
            Assert.That(window.PointsOverlayRect.center.x > canvas.center.x && window.PointsOverlayRect.center.y > canvas.center.y, Is.True, "in the bottom right");

            var place = window.PointsOverlayRect;
            var title = new Vector2(place.center.x, place.y + 8);
            Send(EventType.MouseDown, title);
            Send(EventType.MouseDrag, title + new Vector2(-60, -40), new Vector2(-60, -40));
            Send(EventType.MouseUp,   title + new Vector2(-60, -40));
            Assert.That(window.PointsOverlayRect.position, Is.EqualTo(place.position + new Vector2(-60, -40)), "dragged by its title");
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1 }), "nothing under it is clicked");

            title += new Vector2(-60, -40);
            Send(EventType.MouseDown, title);
            Send(EventType.MouseDrag, title + new Vector2(-2000, 2000), new Vector2(-2000, 2000));
            Send(EventType.MouseUp,   title + new Vector2(-2000, 2000));
            IsOnCanvas("dragged off the canvas");

            var scale = window.ToWindow(new Vector2(1, 0)) - window.ToWindow(Vector2.zero);
            Send(EventType.ScrollWheel, window.PointsOverlayRect.center, Vector2.up);
            Send(EventType.MouseMove, window.PointsOverlayRect.center);
            Assert.That(window.ToWindow(new Vector2(1, 0)) - window.ToWindow(Vector2.zero), Is.EqualTo(scale), "nor zoomed");
            Assert.That(window.Cursor, Is.Null, "the mouse is over it, not the canvas");

            window.SetTool(ChiselShapeWindow.Tool.Draw);
            Send(EventType.Repaint, mouse);
            Assert.That(window.PointsOverlayRect.width, Is.Zero, "while drawing");
            window.SetTool(ChiselShapeWindow.Tool.Move);
            Send(EventType.Repaint, mouse);
            // the window's keys work after a click in it
            title = new Vector2(window.PointsOverlayRect.center.x, window.PointsOverlayRect.y + 8);
            Send(EventType.MouseDown, title);
            Send(EventType.MouseUp,   title);
            Key(KeyCode.Escape, title);
            Assert.That(window.SelectedIndices(), Is.Empty);
            Send(EventType.Repaint, mouse);
            Assert.That(window.PointsOverlayRect.width, Is.Zero, "deselected");
        }

        // a shape is framed with room for it, so all its points can be clicked
        // The overlay has what the Move tool changes point by point: it is only there with that tool
        [Test]
        public void TheSelectedPointsOverlay_IsOnlyThereWithTheMoveTool([Values("Rotate", "Scale", "Rect")] string tool)
        {
            window.Edit(Shared());
            Show();
            window.SelectPoints(new[] { 0, 1 });
            Send(EventType.Repaint, mouse);
            Assume.That(window.PointsOverlayRect.width, Is.GreaterThan(0), "with the Move tool");
            window.PickTool(System.Enum.Parse<ChiselShapeWindow.Tool>(tool));
            Send(EventType.Repaint, mouse);
            Assert.That(window.PointsOverlayRect.width, Is.Zero);
            window.PickTool(ChiselShapeWindow.Tool.Move);
            Send(EventType.Repaint, mouse);
            Assert.That(window.PointsOverlayRect.width, Is.GreaterThan(0), "back with the Move tool");
        }

        [Test]
        public void AFramedShape_HasNoPointUnderTheOverlay([Values(700, 840, 1180, 1800)] int width)
        {
            window.Edit(Shared());
            Show(width);
            window.SelectPoints(new[] { 0 });
            Send(EventType.Repaint, mouse);
            foreach (var point in Positions(window.Shape))
                Assert.That(window.PointsOverlayRect.Contains(window.ToWindow(point)), Is.False, $"{point}");
        }

        // it isn't over a point just selected, which may be dragged next, and goes back when none is in the way
        [Test]
        public void TheSelectedPointsOverlay_GoesToACornerWithoutSelectedPoints()
        {
            window.Edit(Shared());
            Show();
            // the square's corners in those of the canvas
            for (int i = 0; i < 60 && window.ToWindow(new Vector2(4, 4)).y > window.CanvasCenter.y - window.CanvasSize.y * 0.5f + 40; i++)
                Send(EventType.ScrollWheel, window.CanvasCenter, Vector2.down * 0.3f);
            var points = Positions(window.Shape);
            void Select(params int[] selected)
            {
                window.SelectPoints(selected);
                Send(EventType.Repaint, mouse);
                foreach (var p in selected)
                    Assert.That(window.PointsOverlayRect.Contains(window.ToWindow(points[p])), Is.False, $"over point {p}");
            }
            Select(0);
            var first = window.PointsOverlayRect;
            Assert.That(first.Contains(window.ToWindow(points[1])), Is.True, "it would be over the bottom right point");
            Select(1);
            Assert.That(window.PointsOverlayRect, Is.Not.EqualTo(first));
            Select(3);
            Assert.That(window.PointsOverlayRect, Is.EqualTo(first), "back where it was");
        }

        // as the Inspector: locked, it keeps its shape whatever is selected; unlocked, it shows what is selected right away
        [Test]
        public void ALockedWindow_KeepsItsShape_UntilItIsUnlocked()
        {
            var wasSelected = Selection.objects;
            try
            {
                var first  = Shared();
                var second = Shared();
                window.IsLocked = true;
                Assert.That(window.IsLocked, Is.False, "there is no shape to lock it to");
                window.Edit(first);
                window.IsLocked = true;
                Selection.activeObject = second;
                window.FollowSelection();
                Assert.That(window.Edited, Is.SameAs(first), "locked");
                window.IsLocked = false;
                Assert.That(window.Edited, Is.SameAs(second), "unlocked");
                Selection.activeObject = first;
                window.FollowSelection();
                Assert.That(window.Edited, Is.SameAs(first), "follows again");
            }
            finally { Selection.objects = wasSelected; }
        }

        // As the Inspector: it shows the shape of what is selected, and nothing when that has no shape or nothing is
        // selected; locked, it keeps what it shows
        [Test]
        public void TheWindow_ShowsNothing_WhenNothingWithAShapeIsSelected([Values] bool locked)
        {
            var wasSelected = Selection.objects;
            var other       = new GameObject("no shape");
            try
            {
                var shared = Shared();
                Selection.activeObject = shared;
                window.FollowSelection();
                Assume.That(window.Edited, Is.SameAs(shared));
                window.IsLocked = locked;

                Selection.activeObject = null;
                window.FollowSelection();
                Assert.That(window.Edited, locked ? Is.SameAs(shared) : Is.Null, "nothing selected");
                Assert.That(window.Shape, locked ? Is.Not.Null : Is.Null);

                Selection.activeObject = shared;
                window.FollowSelection();
                Assert.That(window.Edited, Is.SameAs(shared), "selected again");

                Selection.activeObject = other;
                window.FollowSelection();
                Assert.That(window.Edited, locked ? Is.SameAs(shared) : Is.Null, "something without a shape selected");
            }
            finally
            {
                Selection.objects = wasSelected;
                Object.DestroyImmediate(other);
            }
        }

        // when what it was locked to is gone, it isn't stuck without a shape, nor locked to the next one
        [Test]
        public void AWindowLockedToAShapeThatIsGone_FollowsTheSelection()
        {
            var wasSelected = Selection.objects;
            try
            {
                var gone = Shared();
                var next = Shared();
                window.Edit(gone);
                window.IsLocked = true;
                Object.DestroyImmediate(gone);
                Selection.activeObject = next;
                window.FollowSelection();
                Assert.That(window.Edited, Is.SameAs(next));
                Assert.That(window.IsLocked, Is.False);
            }
            finally { Selection.objects = wasSelected; }
        }

        [Test]
        public void AWindowLockedToAShapeThatUndoBringsBack_IsStillLocked()
        {
            var wasSelected = Selection.objects;
            try
            {
                var generator = Extruded();
                window.Edit(generator);
                Show();
                window.IsLocked = true;
                Undo.IncrementCurrentGroup();
                Undo.DestroyObjectImmediate(generator.gameObject);
                Selection.activeObject = null;
                window.FollowSelection();
                Send(EventType.Repaint, mouse);
                Undo.PerformUndo();
                Send(EventType.Repaint, mouse);
                Assert.That(window.Shape, Is.Not.Null, "undo brought it back");
                Assert.That(window.IsLocked, Is.True);
            }
            finally { Selection.objects = wasSelected; }
        }

        // a shape is opened where it is shown, or else in a window that isn't locked to another
        [Test]
        public void AShapeOpened_LeavesLockedWindowsAsTheyAre()
        {
            var first  = Shared();
            var second = Shared();
            var other  = ScriptableObject.CreateInstance<ChiselShapeWindow>();
            created.Add(other);
            window.Edit(first);
            window.IsLocked = true;
            Assert.That(ChiselShapeWindow.WindowFor(second, new[] { window, other }), Is.SameAs(other), "the one not locked");
            Assert.That(ChiselShapeWindow.WindowFor(first,  new[] { other, window }), Is.SameAs(window), "the one that has it");
            Assert.That(ChiselShapeWindow.WindowFor(second, new[] { window }), Is.Null, "a new one is needed");
            Assert.That(ChiselShapeWindow.WindowFor(null,   new[] { window }), Is.SameAs(window), "any will do");
        }

        [Test]
        public void TheTabsMenu_HasTheLock([Values] bool locked)
        {
            window.Edit(Shared());
            window.IsLocked = locked;
            var menu = new GenericMenu();
            window.AddItemsToMenu(menu);
            Assert.That(ChiselMenuItems.Named(menu, "Lock").isSet, Is.EqualTo(locked));
            ChiselMenuItems.Named(menu, "Lock").func();
            Assert.That(window.IsLocked, Is.EqualTo(!locked));
        }

        // Unity's own style for a lock is there in every version
        [Test]
        public void TheLocksStyle_IsUnitys() => Assert.That(EditorGUIUtility.GetBuiltinSkin(EditorSkin.Inspector).FindStyle(ChiselShapeWindow.kLockStyle), Is.Not.Null);

        // the field above the hierarchy only shows the shape
        [Test]
        public void AShapeDroppedOnTheShapesField_ChangesNothing()
        {
            var first  = Shared();
            window.Edit(first);
            Show();
            var at = new Vector2(80, 30);
            DragAndDrop.PrepareStartDrag();
            DragAndDrop.objectReferences = new Object[] { Shared() };
            try
            {
                Send(EventType.DragUpdated, at);
                Send(EventType.DragPerform, at);
            }
            finally { DragAndDrop.PrepareStartDrag(); }
            Assert.That(window.Edited, Is.SameAs(first));
        }

        // its tab is as recognizable as Unity's own windows' tabs are
        [Test]
        public void TheWindowsTab_HasItsNameAndIcon()
        {
            Assert.That(window.titleContent.text, Is.EqualTo("2D Shape"));
            Assert.That(AssetDatabase.GetAssetPath(window.titleContent.image), Does.EndWith("shared_shape.png"));
        }

        // an operation's icon and what it does are the same in the hierarchy as on its button in the inspector
        [Test]
        public void AnOperation_LooksTheSameEverywhere()
        {
            var inspector = EnumToggleButtonsPropertyDrawer.IconsOf(typeof(ShapeOperation), System.Enum.GetNames(typeof(ShapeOperation)));
            foreach (var operation in ChiselShapeOutlineTreeView.kOperations)
            {
                var look = ChiselShapeOutlineTreeView.LookOf(operation);
                Assert.That(look.image, Is.Not.Null.And.SameAs(inspector[(int)operation][0].image), operation.ToString());
                IsGuideTooltip(look.tooltip, $"{operation}: ");
            }
        }

        // every toolbar button is an icon, with a tooltip that starts with its name
        [Test]
        public void TheToolbarsButtons_AreIcons_NamedInTheirTooltips()
        {
            var buttons = new (GUIContent content, string name)[]
            {
                (ChiselShapeWindow.FlipContent(horizontally: true),  "Flip Horizontally"),
                (ChiselShapeWindow.FlipContent(horizontally: false), "Flip Vertically"),
                (ChiselShapeWindow.SnapToGridContent(),              "Snap to Grid"),
                (ChiselShapeWindow.FrameContent(),                   "Frame Selected"),
                (ChiselShapeWindow.CheckAgainContent(),              "Check Locks Again"),
                (ChiselShapeWindow.SymmetryContent(ShapeSymmetry.Horizontal, false), "Symmetric Horizontally"),
                (ChiselShapeWindow.SymmetryContent(ShapeSymmetry.Horizontal, true),  "Symmetric Horizontally"),
                (ChiselShapeWindow.SymmetryContent(ShapeSymmetry.Vertical, false),   "Symmetric Vertically"),
                (ChiselShapeWindow.SymmetryContent(ShapeSymmetry.Vertical, true),    "Symmetric Vertically"),
                (ChiselShapeWindow.ApplySymmetryContent(),           "Apply Symmetry"),
            };
            foreach (var (content, name) in buttons)
            {
                Assert.That(content.image, Is.Not.Null, name);
                Assert.That(content.text, Is.Null.Or.Empty, name);
                IsGuideTooltip(content.tooltip, name);
            }
        }

        [Test]
        public void WhatTheShortcutsDo_IsDoneToTheOutlinesWithSelectedPoints()
        {
            window.Edit(Shared());
            window.Change("Hole", _ => SquareWithHole());
            window.SelectPoints(new[] { 0, 5 });
            Assert.That(window.SetOperationOfSelected(ShapeOperation.Additive), Is.True);
            Assert.That(window.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Additive), "the first outline is always additive");
            Assert.That(window.ToggleSymmetry(ShapeSymmetry.Horizontal), Is.True);
            Assert.That(window.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.Horizontal));
            Assert.That(window.Shape.GetSymmetry(1), Is.EqualTo(ShapeSymmetry.Horizontal));
            Assert.That(window.ToggleSymmetry(ShapeSymmetry.Horizontal), Is.True);
            Assert.That(window.Shape.GetSymmetry(0), Is.EqualTo(ShapeSymmetry.None), "off again once all have it");
        }

        [Test]
        public void SelectPointsInOnePlace_SelectsTheFirstOfEachTwo()
        {
            var shared = Shared();
            shared.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(0, 4));
            window.Edit(shared);
            window.SelectPointsOnTheNext();
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1 }));
        }

        // Escape during a drag puts back what it changed, and the mouse let go afterwards does nothing
        [Test]
        public void Escape_CancelsAPointDragged()
        {
            window.Edit(Shared());
            Show();
            var from = window.ToWindow(new Vector2(4, 4));
            var to   = window.ToWindow(new Vector2(3.02f, 2.97f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            Assume.That(Positions(window.Shape), Is.Not.EqualTo(Positions(Square())));
            Key(KeyCode.Escape);
            Assert.That(GUIUtility.hotControl, Is.Zero);
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
            Send(EventType.MouseUp, to);
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void Escape_CancelsAnOutlineMovedByItsSurface()
        {
            window.Edit(Shared());
            Show();
            var from = window.ToWindow(new Vector2(2, 2));
            var to   = window.ToWindow(new Vector2(3, 2));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            Assume.That(Positions(window.Shape), Is.Not.EqualTo(Positions(Square())));
            Key(KeyCode.Escape);
            Send(EventType.MouseUp, to);
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void Escape_CancelsATransformHandleDragged()
        {
            HandleOnTheSquare(ChiselShapeWindow.Tool.Scale);
            var pivot = new Vector2(2, 2);
            var size  = window.HandleSize;
            var from  = window.ToWindow(pivot + new Vector2(size, 0));
            var to    = window.ToWindow(pivot + new Vector2(size * 2.1f, 0.3f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            Assume.That(Positions(window.Shape), Is.Not.EqualTo(Positions(Square())));
            Key(KeyCode.Escape);
            Send(EventType.MouseUp, to);
            Assert.That(Positions(window.Shape), Is.EqualTo(Positions(Square())));
        }

        [Test]
        public void Escape_CancelsARectangle_AndThenDeselects()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            window.SelectPoints(new[] { 0 });
            var from = window.ToWindow(new Vector2(3.5f, -0.5f));
            var to   = window.ToWindow(new Vector2(4.5f, 4.5f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            Key(KeyCode.Escape);
            Send(EventType.MouseUp, to);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0 }), "the rectangle selected nothing");
            Key(KeyCode.Escape);
            Assert.That(window.SelectedIndices(), Is.Empty, "with nothing going on Escape deselects");
        }

        // while it is dragged, the points are shown as they will be selected when it is let go, by the keys held now
        [Test]
        public void ARectangleDragged_ShowsWhatItWillSelect()
        {
            window.Edit(Shared());
            Show();
            ZoomOut();
            window.SelectPoints(new[] { 0, 1 });
            var from = window.ToWindow(new Vector2(3.5f, -0.5f));
            var to   = window.ToWindow(new Vector2(4.5f, 4.5f));
            Send(EventType.MouseMove, from);
            Send(EventType.MouseDown, from);
            Send(EventType.MouseDrag, to, to - from);
            static bool[] Shown(ChiselShapeWindow window, EventModifiers modifiers) => window.ShownSelection(new Event { type = EventType.Repaint, modifiers = modifiers }).selectedPoints;
            Assert.That(Shown(window, EventModifiers.None),  Is.EqualTo(new[] { false, true, true, false }), "replaced");
            Assert.That(Shown(window, EventModifiers.Shift), Is.EqualTo(new[] { true, true, true, false }),  "added");
            var actionKey = Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;
            Assert.That(Shown(window, actionKey),            Is.EqualTo(new[] { true, false, false, false }), "removed");
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 0, 1 }), "nothing changes before it is let go");
            Send(EventType.Repaint, to);
            Assert.That(IsYellow(DrawnAt(new Vector2(4, 4))), Is.True, "drawn as it will be selected");
            Send(EventType.MouseUp, to);
            Assert.That(window.SelectedIndices(), Is.EqualTo(new[] { 1, 2 }));
            Assert.That(window.ShownSelection(new Event { type = EventType.Repaint }).selectedPoints, Is.EqualTo(new[] { false, true, true, false }));
        }

        // a press that moved no further than the drag threshold is a click: on a point with the Draw tool, a corner there
        [Test]
        public void APressMovedWithinTheDragThreshold_IsAClick()
        {
            window.Edit(Shared());
            Show();
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            var at    = window.ToWindow(new Vector2(4, 4));
            var moved = at + new Vector2(SceneHandleUtility.kDragThreshold - 0.5f, 0);
            Send(EventType.MouseMove, at);
            Send(EventType.MouseDown, at);
            Send(EventType.MouseDrag, moved, moved - at);
            Send(EventType.MouseUp,   moved);
            Assert.That(window.IsDrawingPoints, Is.True);
        }

        // the window's own handles have their own context menu, not the Scene view's
        [Test]
        public void TheWindowsPoints_AreNotInTheSceneViewsMenu()
        {
            window.Edit(Shared());
            Show();
            var before = ChiselPointTypeMenu.PointsInLayout;
            Send(EventType.MouseMove, window.ToWindow(new Vector2(4, 4)));
            Assert.That(ChiselPointTypeMenu.PointsInLayout, Is.EqualTo(before));
        }
    }
}
