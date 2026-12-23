using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The pane left of the canvas, behind a splitter: what is edited, and its groups, outlines and points as the Hierarchy
    // shows objects, with Unity's Hierarchy's Create menu for groups and the library's outlines
    public sealed partial class ChiselShapeWindow
    {
        const float kMinHierarchyWidth = 120;
        const float kMinCanvasWidth    = 200;
        const float kSplitterWidth     = 1;
        const float kSplitterGrab      = 6;    // the width of where the splitter is dragged, round its line
        static readonly int kSplitterHash = "ChiselShapeWindowSplitter".GetHashCode();

        [SerializeField] float hierarchyWidth = 200;

        [SerializeField] UnityEditor.IMGUI.Controls.TreeViewState<int> outlineTreeState = new();
        [System.NonSerialized] ChiselShapeOutlineTreeView outlineTree;
        internal ChiselShapeOutlineTreeView OutlineTree => outlineTree;
        // what the outlines were last unfolded for: after that they stay as they are folded
        [SerializeField] Object expandedFor;

        // the groups selected in the hierarchy, by id: one is only while all its outlines are
        readonly HashSet<int> selectedGroups = new();
        internal IReadOnlyCollection<int> SelectedGroups => selectedGroups;

        static readonly GUIContent kEditedContent   = new(string.Empty, "The shape that is edited: a generator's own, or a shared 2D shape. Select another to edit that; the lock in the window's tab keeps this one");
        static readonly GUIContent kCreateContent   = new();
        static readonly GUIContent kHierarchyContent = new("Outlines", "In the order they are applied, top first, each in its group as Chisel's brushes are in composites: drag them to change that. Under each are its points");
        const string kCreateText        = "add an empty group, or an outline from the library in the middle of the shape";
        const string kCreateGroupText   = "add a group, in the selected group";
        const string kGroupSelectionText = "put the selected outlines and groups in a group of their own";
        const string kUngroupText       = "put what is in the selected groups where they are, without them";
        static string AddText(string name) => $"add a {name.ToLowerInvariant()} in the middle of the shape, a hole where it is filled";

        /// <summary>The width the hierarchy has in a window this wide</summary>
        float HierarchyWidth(float width) =>
            Mathf.Clamp(hierarchyWidth, kMinHierarchyWidth, Mathf.Max(kMinHierarchyWidth, width - kMinCanvasWidth - kSplitterWidth));

        void HierarchyPane(Rect area, Curve2D shape)
        {
            GUILayout.BeginArea(area);
            // only shows which it is: it is chosen by selecting it
            using (new EditorGUI.DisabledScope(true))
                EditorGUILayout.ObjectField(kEditedContent, edited, typeof(Object), true);
            using (new EditorGUILayout.HorizontalScope(EditorStyles.toolbar))
            {
                using (new EditorGUI.DisabledScope(shape == null || !CanChange))
                {
                    kCreateContent.image   = EditorGUIUtility.IconContent(kCreateIcon).image;
                    kCreateContent.tooltip = $"Create: {kCreateText}";
                    var button = GUILayoutUtility.GetRect(kCreateContent, EditorStyles.toolbarDropDown, GUILayout.ExpandWidth(false));
                    if (EditorGUI.DropdownButton(button, kCreateContent, FocusType.Passive, EditorStyles.toolbarDropDown))
                        CreateMenu().DropDown(button);
                }
                GUILayout.Label(kHierarchyContent, EditorStyles.miniLabel);
            }
            var tree = GUILayoutUtility.GetRect(GUIContent.none, GUIStyle.none, GUILayout.ExpandWidth(true), GUILayout.ExpandHeight(true));
            if (Event.current.type == EventType.Repaint)
            {
                treeArea = GUIUtility.GUIToScreenRect(tree);
                treeArea.position -= windowOrigin;
            }
            if (shape != null)
            {
                outlineTree ??= new ChiselShapeOutlineTreeView(outlineTreeState, this);
                // also for a locked shape, whose rows are only selected
                // its points are looked at here: they are shown when the window starts on a shape
                if (!ReferenceEquals(expandedFor, edited))
                {
                    expandedFor = edited;
                    outlineTree.ExpandOutlines(shape);
                }
                outlineTree.Show(shape, ShownRows(shape));
                outlineTree.OnGUI(tree);
                PointsOnTheNextWarning(shape);
            }
            GUILayout.EndArea();
        }

        // Unity's Hierarchy's Create menu, with a group in place of an empty object and the library's outlines
        GenericMenu CreateMenu()
        {
            var menu = new GenericMenu();
            menu.AddItem(new GUIContent("Create Empty Group"), false, () => CreateEmptyGroup());
            menu.AddSeparator(string.Empty);
            foreach (var entry in ShapeLibrary.Entries)
            {
                var name = entry.name;
                menu.AddItem(new GUIContent(name), false, () => AddFromLibrary(name));
            }
            return menu;
        }

        // a line beside the canvas, dragged to make what is on its other side wider: given where it is dragged to
        void Splitter(Rect line, System.Action<float> draggedTo)
        {
            var evt  = Event.current;
            var id   = GUIUtility.GetControlID(kSplitterHash, FocusType.Passive);
            var grab = new Rect(line.center.x - kSplitterGrab * 0.5f, line.y, kSplitterGrab, line.height);
            switch (evt.GetTypeForControl(id))
            {
                case EventType.MouseDown when evt.button == 0 && grab.Contains(evt.mousePosition):
                    GUIUtility.hotControl = id;
                    evt.Use();
                    break;
                case EventType.MouseDrag when GUIUtility.hotControl == id:
                    draggedTo(evt.mousePosition.x);
                    evt.Use();
                    Repaint();
                    break;
                case EventType.MouseUp when GUIUtility.hotControl == id:
                    GUIUtility.hotControl = 0;
                    evt.Use();
                    break;
                case EventType.Repaint:
                    EditorGUI.DrawRect(line, ChiselEditorColors.Separator);
                    EditorGUIUtility.AddCursorRect(grab, MouseCursor.ResizeHorizontal, id);
                    break;
            }
        }

        // the width the hierarchy gets when the splitter is dragged to a place in the window
        internal float HierarchyWidthAt(float x)
        {
            hierarchyWidth = x;
            return HierarchyWidth(position.width);
        }

        internal float CurrentHierarchyWidth => HierarchyWidth(position.width);

        // where the hierarchy's rows were last drawn, in the window
        Rect treeArea;

        /// <summary>Where a row of the hierarchy is in the window, by its id</summary>
        internal Rect HierarchyRow(int id)
        {
            if (outlineTree == null)
                return default;
            var row = outlineTree.RowRect(id);
            row.position += treeArea.position - outlineTreeState.scrollPos;
            // a row is drawn as wide as the hierarchy is
            row.width = Mathf.Min(row.width, treeArea.width);
            return row;
        }

        /// <summary>Changes the shape's hierarchy, undone in one step; the points selected stay selected. False, with
        /// nothing changed, when edit changes nothing, the shape is locked or would have no outline left</summary>
        internal bool ChangeHierarchy(string name, System.Func<ShapeHierarchy, bool> edit)
        {
            var before = Shape;
            if (before == null || !before.closed)
                return false;
            var hierarchy = ShapeHierarchy.Of(before);
            if (!edit(hierarchy))
                return false;
            var after = hierarchy.ApplyTo(before);
            if (after == null)
            {
                ShowNotification(new GUIContent("A shape has at least one outline, of three points"));
                return false;
            }
            // the order it has already changes nothing, and leaves no undo step
            if (ReferenceEquals(after, before))
                return false;
            var selectedIds = new HashSet<int>();
            foreach (var p in SelectedIndices())
                selectedIds.Add(before.controlPoints[p].id);
            if (!Change(name, _ => after))
                return false;
            var selected = new bool[after.controlPoints.Length];
            for (int p = 0; p < selected.Length; p++)
                selected[p] = selectedIds.Contains(after.controlPoints[p].id);
            selection.selectedPoints = selected;
            return true;
        }

        /// <summary>Puts the rows of these ids, with what is in them, in a group at index among its rows as they are now;
        /// 0 for no group. False when that changes nothing</summary>
        internal bool MoveInHierarchy(IReadOnlyCollection<int> ids, int parentId, int index)
        {
            return ChangeHierarchy("Reorder 2D Outlines", hierarchy =>
            {
                var parent = parentId == 0 ? hierarchy.Root : hierarchy.Find(parentId);
                return parent != null && hierarchy.Move(Nodes(hierarchy, ids), parent, index);
            });
        }

        static List<ShapeHierarchy.Node> Nodes(ShapeHierarchy hierarchy, IEnumerable<int> ids)
        {
            var nodes = new List<ShapeHierarchy.Node>();
            foreach (var id in ids)
            {
                if (hierarchy.Find(id) is { } node)
                    nodes.Add(node);
            }
            return nodes;
        }

        // The rows of what is selected: the groups selected, and the outlines whose points all are, but not those in a
        // selected group, as selecting an object in the Hierarchy doesn't select what is in it
        List<int> SelectedRows(Curve2D shape)
        {
            var rows = new List<int>();
            var inSelectedGroups = new HashSet<int>();
            if (selectedGroups.Count > 0 && shape.closed)
            {
                var hierarchy = ShapeHierarchy.Of(shape);
                var outlines  = new List<int>();
                foreach (var group in selectedGroups)
                {
                    if (hierarchy.Find(-group) is { } node)
                        ShapeHierarchy.GetOutlines(node, outlines);
                    rows.Add(-group);
                }
                inSelectedGroups.UnionWith(outlines);
            }
            foreach (var outline in SelectedOutlines())
            {
                if (!inSelectedGroups.Contains(outline))
                    rows.Add(ShapeHierarchy.IDOf(shape, outline));
            }
            return rows;
        }

        // The rows shown selected: the groups selected, and every outline and point that is, also in a selected group
        List<int> ShownRows(Curve2D shape)
        {
            var rows = new List<int>();
            foreach (var group in selectedGroups)
                rows.Add(-group);
            foreach (var outline in SelectedOutlines())
                rows.Add(ShapeHierarchy.IDOf(shape, outline));
            foreach (var point in SelectedIndices())
                rows.Add(ChiselShapeOutlineTreeView.IdOfPoint(shape, point));
            return rows;
        }

        /// <summary>The menu of the hierarchy's rows: for the groups, outlines and points selected, and to add a group</summary>
        internal GenericMenu HierarchyMenu()
        {
            var menu     = new Menu();
            var editable = CanChange && Shape is { closed: true };
            var rows     = SelectedRows(Shape);
            void Add(string name, bool enabled, GenericMenu.MenuFunction action)
            {
                if (enabled) menu.Add(name, false, action);
                else         menu.AddDisabled(name, false);
            }
            Add("Create Empty Group", editable, () => CreateEmptyGroup());
            Add("Group Selection",    editable && rows.Count > 0, () => GroupSelection());
            Add("Ungroup",            editable && selectedGroups.Count > 0, () => UngroupSelection());
            if (rows.Count > 0)
            {
                menu.Line();
                AddOperations(menu, editable);
            }
            if (rows.Count > 0 || SelectedIndices().Count > 0)
            {
                menu.Line();
                Add("Delete", CanChange, () => RemoveSelected());
            }
            return menu.items;
        }

        // the ids of the groups a shape has
        static HashSet<int> GroupIds(Curve2D shape)
        {
            var ids = new HashSet<int>();
            foreach (var group in shape.ValidGroups)
                ids.Add(group.id);
            return ids;
        }

        /// <summary>Selects these points, and these groups, as the hierarchy does</summary>
        internal void SelectFromHierarchy(IEnumerable<int> points, IEnumerable<int> groups)
        {
            SelectPoints(points);
            selectedGroups.Clear();
            selectedGroups.UnionWith(groups);
        }

        // a group stays selected only while all its outlines are; an empty one while it is there
        void KeepSelectedGroups(Curve2D shape)
        {
            if (selectedGroups.Count == 0)
                return;
            var selected  = new HashSet<int>(SelectedOutlines());
            var hierarchy = ShapeHierarchy.Of(shape);
            var outlines  = new List<int>();
            selectedGroups.RemoveWhere(id =>
            {
                if (hierarchy.Find(-id) is not { } node)
                    return true;
                outlines.Clear();
                ShapeHierarchy.GetOutlines(node, outlines);
                return !outlines.TrueForAll(selected.Contains);
            });
        }

        // a group made here is shown open, with its rows, and selected
        void SelectNewGroup(HashSet<int> before)
        {
            selectedGroups.Clear();
            foreach (var id in GroupIds(Shape))
            {
                if (before.Contains(id))
                    continue;
                selectedGroups.Add(id);
                outlineTree?.Reveal(-id);
            }
        }

        /// <summary>Adds an empty group, in the group selected when one is, else after everything</summary>
        internal bool CreateEmptyGroup()
        {
            var before = GroupIds(Shape);
            var parent = selectedGroups.Count == 1 ? -System.Linq.Enumerable.First(selectedGroups) : 0;
            if (!ChangeHierarchy("Create 2D Outline Group", hierarchy =>
            {
                var into  = parent == 0 ? hierarchy.Root : hierarchy.Find(parent) ?? hierarchy.Root;
                var group = new ShapeHierarchy.Node { group = new ShapeGroup { operation = ShapeOperation.Additive }, parent = into };
                into.children.Add(group);
                return true;
            }))
                return false;
            SelectOutlines(System.Array.Empty<int>());
            SelectNewGroup(before);
            return true;
        }

        /// <summary>Puts the selected groups and the outlines whose points are all selected in a group of their own</summary>
        internal bool GroupSelection()
        {
            var shape  = Shape;
            var rows   = SelectedRows(shape);
            var before = GroupIds(shape);
            if (rows.Count == 0 || !ChangeHierarchy("Group 2D Outlines", hierarchy => hierarchy.Group(Nodes(hierarchy, rows)) != null))
                return false;
            SelectNewGroup(before);
            return true;
        }

        /// <summary>Puts what is in the selected groups where they are, without them</summary>
        internal bool UngroupSelection()
        {
            var groups = new List<int>(selectedGroups);
            if (groups.Count == 0)
                return false;
            if (!ChangeHierarchy("Ungroup 2D Outlines", hierarchy =>
            {
                var nodes = Nodes(hierarchy, groups.ConvertAll(id => -id));
                foreach (var node in nodes)
                    hierarchy.Ungroup(node);
                return nodes.Count > 0;
            }))
                return false;
            selectedGroups.Clear();
            return true;
        }

        /// <summary>Sets what a group does with what is before it</summary>
        internal bool SetGroupOperation(int groupId, ShapeOperation operation)
        {
            return ChangeHierarchy("Set 2D Outline Operation", hierarchy =>
            {
                if (hierarchy.Find(-groupId) is not { IsGroup: true } node || node.group.operation == operation)
                    return false;
                node.group.operation = operation;
                return true;
            });
        }

        /// <summary>Takes the selected groups out with what is in them, and the outlines whose points are all selected</summary>
        bool RemoveSelectedRows()
        {
            var rows = SelectedRows(Shape);
            if (!ChangeHierarchy("Delete 2D Outlines", hierarchy =>
            {
                hierarchy.Remove(Nodes(hierarchy, rows));
                return true;
            }))
                return false;
            selectedGroups.Clear();
            selection.Clear();
            return true;
        }

        /// <summary>Adds an outline from the library in the middle of the shape, and selects it</summary>
        internal bool AddFromLibrary(string name)
        {
            var index = System.Array.FindIndex(ShapeLibrary.Entries, entry => entry.name == name);
            if (index < 0 || !Change("Add 2D Outline", before => before.WithOutlineInTheMiddle(ShapeLibrary.Entries[index].Points())))
                return false;
            selectedGroups.Clear();
            SelectOutline(Shape.OutlineCount - 1);
            return true;
        }
    }
}
