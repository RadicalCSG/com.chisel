using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEditor.IMGUI.Controls;
using UnityEngine;

namespace Chisel.Editors
{
    // The groups, outlines and points of the 2D Shape window's shape, as the Hierarchy lists objects: in the order they
    // are applied, top first, each in its group (ShapeHierarchy), and an outline's points under it. A group or outline is
    // selected with all the points in it; dragged, it goes in another place or group. Its icon shows what it does with
    // what is before it, and is clicked to change that. A row is known by the id of its point, of its outline's first
    // point or of its group, so it stays selected when the shape changes
    sealed class ChiselShapeOutlineTreeView : TreeView<int>
    {
        const string kDragKey = "ChiselShapeOutlines";
        const float  kIconSize = 16;

        readonly ChiselShapeWindow window;
        Curve2D shape;
        ShapeHierarchy hierarchy;
        Hash128 shown;      // what the rows show of the shape: undo changes a shape where it is

        static readonly GUIContent kOperationContent = new();

        public ChiselShapeOutlineTreeView(TreeViewState<int> state, ChiselShapeWindow window) : base(state)
        {
            this.window = window;
        }

        /// <summary>The id of an outline's row</summary>
        internal static int IdOf(Curve2D shape, int outline) => ShapeHierarchy.IDOf(shape, outline);

        // An outline's row has its first point's id, a group's the negative of its own: the points' are beyond both
        const int kPointRows = int.MinValue;

        /// <summary>The id of a point's row</summary>
        internal static int IdOfPoint(Curve2D shape, int point) => kPointRows + shape.controlPoints[point].id;

        // each point's row, by its id, with which point it is and of which outline
        readonly Dictionary<int, (int point, int outline)> pointRows = new();

        /// <summary>The id of a group's row</summary>
        internal static int IdOfGroup(int groupId) => -groupId;

        internal ShapeHierarchy Hierarchy => hierarchy;

        /// <summary>Shows the shape, with these rows selected</summary>
        internal void Show(Curve2D edited, List<int> selectedRows)
        {
            var rows = RowsOf(edited);
            if (!ReferenceEquals(edited, shape) || rows != shown)
            {
                shape     = edited;
                hierarchy = edited.closed ? ShapeHierarchy.Of(edited) : null;
                // a point dragged is another shape at each step, with the same rows
                if (rows != shown || !isInitialized)
                    Reload();
                shown = rows;
            }
            var here = selectedHere;
            selectedHere = false;
            shownSelected.Clear();
            shownSelected.UnionWith(selectedRows);
            var current = GetSelection();
            if (current.Count == selectedRows.Count && new HashSet<int>(current).SetEquals(selectedRows))
                return;
            SetSelection(selectedRows, TreeViewSelectionOptions.None);
            // as the Hierarchy shows what is selected somewhere else, unfolding what it is in
            if (selectedRows.Count > 0 && !here)
                FrameItem(selectedRows[0]);
        }

        // the rows shown selected, before what is clicked changes them
        readonly HashSet<int> shownSelected = new();

        // whether the selection was last changed by the rows themselves, which are left where they are then
        bool selectedHere;

        /// <summary>Shows what is in every group, and the points of every outline</summary>
        internal void ExpandOutlines(Curve2D of)
        {
            var expanded = new HashSet<int>(state.expandedIDs);
            for (int o = 0; o < of.OutlineCount; o++)
                expanded.Add(IdOf(of, o));
            foreach (var group in of.ValidGroups)
                expanded.Add(IdOfGroup(group.id));
            var ids = new List<int>(expanded);
            // as the tree keeps them: it looks them up in order
            ids.Sort();
            state.expandedIDs = ids;
            shown = default;
        }

        // what the rows show: the outlines in order, what they do, their points by their ids, and the groups
        static Hash128 RowsOf(Curve2D shape)
        {
            var hash   = new Hash128();
            var closed = shape.closed ? 1 : 0;
            hash.Append(ref closed);
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                var row = new Vector2Int(ShapeHierarchy.IDOf(shape, o), (int)shape.GetOperation(o));
                hash.Append(ref row);
            }
            foreach (var point in shape.controlPoints)
            {
                var id = point.id;
                hash.Append(ref id);
            }
            foreach (var group in shape.ValidGroups)
            {
                var row = new Vector4(group.id, group.parent, group.firstOutline, group.outlineCount);
                var op  = (int)group.operation;
                hash.Append(ref row);
                hash.Append(ref op);
            }
            return hash;
        }

        /// <summary>Opens a row, and the groups it is in</summary>
        internal void Reveal(int id)
        {
            SetExpanded(id, true);
            FrameItem(id);
        }

        static string NameOf(ShapeHierarchy.Node node) => node.IsGroup ? "Group" : Curve2DPropertyDrawer.OutlineName(node.outline);

        protected override TreeViewItem<int> BuildRoot()
        {
            var root = new TreeViewItem<int> { id = 0, depth = -1, displayName = "Outlines" };
            var rows = new List<TreeViewItem<int>>();
            pointRows.Clear();
            void AddPoints(int outline, int depth)
            {
                var start = shape.OutlineStart(outline);
                for (int p = start; p < shape.OutlineEnd(outline); p++)
                {
                    var id = IdOfPoint(shape, p);
                    pointRows[id] = (p, outline);
                    rows.Add(new TreeViewItem<int> { id = id, depth = depth, displayName = Curve2DPropertyDrawer.PointName(p - start) });
                }
            }
            void Add(ShapeHierarchy.Node node, int depth)
            {
                foreach (var child in node.children)
                {
                    rows.Add(new TreeViewItem<int> { id = child.ID, depth = depth, displayName = NameOf(child) });
                    if (child.IsGroup) Add(child, depth + 1);
                    else               AddPoints(child.outline, depth + 1);
                }
            }
            if (hierarchy != null)
                Add(hierarchy.Root, 0);
            else if (shape != null)
            {
                // an open shape is one outline
                for (int o = 0; o < shape.OutlineCount; o++)
                {
                    rows.Add(new TreeViewItem<int> { id = IdOf(shape, o), depth = 0, displayName = Curve2DPropertyDrawer.OutlineName(o) });
                    AddPoints(o, 1);
                }
            }
            SetupParentsAndChildrenFromDepths(root, rows);
            return root;
        }

        internal static readonly ShapeOperation[] kOperations = { ShapeOperation.Additive, ShapeOperation.Subtractive, ShapeOperation.Intersecting };
        static readonly string[] kOperationNames = System.Enum.GetNames(typeof(ShapeOperation));

        /// <summary>An operation's icon, with what it does as its tooltip, as its button in the inspector has them</summary>
        internal static GUIContent LookOf(ShapeOperation operation) =>
            EnumToggleButtonsPropertyDrawer.IconsOf(typeof(ShapeOperation), kOperationNames)[(int)operation][0];

        protected override void RowGUI(RowGUIArgs args)
        {
            var id      = args.item.id;
            var node    = hierarchy?.Find(id);
            var isPoint = pointRows.TryGetValue(id, out var row);
            var outline = isPoint ? -1 : node is { IsGroup: false } ? node.outline : node == null ? OutlineOfRow(id) : -1;
            var rect    = args.rowRect;
            var evt     = Event.current;
            if (evt.type == EventType.MouseMove && rect.Contains(evt.mousePosition))
            {
                if (isPoint)          window.HoverPointRow(row.point);
                else if (outline < 0) Hover(node);
                else                  window.HoverOutline(outline);
            }
            else if (evt.type == EventType.Repaint && (isPoint ? window.IsPointHovered(row.point) : outline < 0 ? IsHovered(node) : IsHovered(outline, IsExpanded(id))))
                EditorGUI.DrawRect(rect, ChiselEditorColors.RowHover);
            // room for the operation's icon, before the name
            extraSpaceBeforeIconAndLabel = node == null ? 0 : kIconSize + 2;
            if (node == null)
            {
                base.RowGUI(args);
                return;
            }
            var iconRect  = new Rect(rect.x + GetContentIndent(args.item), rect.y + (rect.height - kIconSize) * 0.5f, kIconSize, kIconSize);
            // the first outline is always additive: there is nothing yet to cut it out of
            var fixedFirst = !node.IsGroup && node.outline == 0;
            var operation  = node.IsGroup ? node.group.operation : shape.GetOperation(node.outline);
            var look       = LookOf(operation);
            kOperationContent.image   = look.image;
            kOperationContent.tooltip = fixedFirst ? "Additive: the first outline has nothing before it to cut"
                                                   : $"{look.tooltip}; click to change it";
            using (new EditorGUI.DisabledScope(fixedFirst || !window.CanChange))
            {
                if (GUI.Button(iconRect, kOperationContent, GUIStyle.none))
                    OperationMenu(node).DropDown(iconRect);
            }
            base.RowGUI(args);
        }

        /// <summary>Where a row is in the tree, by its id</summary>
        internal Rect RowRect(int id)
        {
            var item = FindItem(id, rootItem);
            return item == null ? default : GetRowRect(FindRowOfItem(item));
        }

        // a group's outlines, gathered without allocating
        readonly List<int> groupOutlines = new();

        // the mouse is over a group's row: all its outlines
        void Hover(ShapeHierarchy.Node node)
        {
            groupOutlines.Clear();
            ShapeHierarchy.GetOutlines(node, groupOutlines);
            foreach (var outline in groupOutlines)
                window.HoverOutline(outline);
        }

        // an outline's row is shown hovered while the outline is, wherever the mouse is over it; folded up, also for the
        // points it doesn't show
        bool IsHovered(int outline, bool isUnfolded)
        {
            if (window.IsOutlineHovered(outline))
                return true;
            if (isUnfolded)
                return false;
            foreach (var point in window.HoveredPoints)
            {
                if (point >= shape.OutlineStart(outline) && point < shape.OutlineEnd(outline))
                    return true;
            }
            return false;
        }

        // a group's row while all its outlines are; folded up, while anything in it is
        bool IsHovered(ShapeHierarchy.Node group)
        {
            groupOutlines.Clear();
            ShapeHierarchy.GetOutlines(group, groupOutlines);
            var isUnfolded = IsExpanded(group.ID);
            var all        = groupOutlines.Count > 0;
            foreach (var outline in groupOutlines)
            {
                var hovered = IsHovered(outline, isUnfolded);
                if (hovered && !isUnfolded)
                    return true;
                all &= hovered;
            }
            return all;
        }

        // what a row can do
        GenericMenu OperationMenu(ShapeHierarchy.Node node)
        {
            var menu = new GenericMenu();
            foreach (var operation in kOperations)
            {
                var chosen = operation;
                var isSet  = (node.IsGroup ? node.group.operation : shape.GetOperation(node.outline)) == operation;
                if (node.IsGroup) menu.AddItem(new GUIContent(operation.ToString()), isSet, () => window.SetGroupOperation(-node.ID, chosen));
                else              menu.AddItem(new GUIContent(operation.ToString()), isSet, () => window.SetOperation(node.outline, chosen));
            }
            return menu;
        }

        /// <summary>The groups and outlines of these rows, without what is in another of them</summary>
        internal List<int> Topmost(IList<int> ids)
        {
            var topmost = new List<int>();
            foreach (var id in ids)
            {
                if (hierarchy.Find(id) is not { } node)
                    continue;
                var isInside = false;
                for (var parent = node.parent; parent != null && !isInside; parent = parent.parent)
                    isInside = parent != hierarchy.Root && ids.Contains(parent.ID);
                if (!isInside)
                    topmost.Add(id);
            }
            return topmost;
        }

        protected override void SelectionChanged(IList<int> selectedIds) => RowsSelected(selectedIds, Event.current != null && EditorGUI.actionKey && !Event.current.shift);

        /// <summary>The rows now selected are these: their points are, and their groups. toggled when a row was added or
        /// taken out by itself: its points are then, and the others stay as they are</summary>
        internal void RowsSelected(IList<int> selectedIds, bool toggled)
        {
            selectedHere = true;
            var points = new HashSet<int>();
            var groups = new HashSet<int>();
            if (toggled)
            {
                points.UnionWith(window.SelectedIndices());
                groups.UnionWith(window.SelectedGroups);
                foreach (var id in selectedIds)
                    AddGroup(id, groups);
                foreach (var id in shownSelected)
                {
                    if (selectedIds.Contains(id))
                        continue;
                    var own = new HashSet<int>();
                    AddPointsOf(id, own);
                    points.ExceptWith(own);
                    groups.Remove(-id);
                }
                foreach (var id in selectedIds)
                {
                    if (!shownSelected.Contains(id))
                        AddPointsOf(id, points);
                }
            } else
            {
                foreach (var id in selectedIds)
                {
                    // a range of rows that goes on in an outline has some of its points, not all of them
                    if (HasSomePointRows(id, selectedIds))
                        continue;
                    AddPointsOf(id, points);
                    AddGroup(id, groups);
                }
            }
            window.SelectFromHierarchy(points, groups);
        }

        void AddGroup(int id, HashSet<int> groups)
        {
            if (hierarchy?.Find(id) is { IsGroup: true })
                groups.Add(-id);
        }

        // whether some but not all rows of an outline's points are among these
        bool HasSomePointRows(int id, IList<int> ids)
        {
            if (pointRows.ContainsKey(id) || OutlineOfRow(id) is var outline && outline < 0)
                return false;
            var found = 0;
            for (int p = shape.OutlineStart(outline); p < shape.OutlineEnd(outline); p++)
                found += ids.Contains(IdOfPoint(shape, p)) ? 1 : 0;
            return found > 0 && found < shape.OutlineEnd(outline) - shape.OutlineStart(outline);
        }

        // the points a row is of: its own, its outline's, or those of all its group's outlines
        void AddPointsOf(int id, HashSet<int> points)
        {
            if (pointRows.TryGetValue(id, out var row))
            {
                points.Add(row.point);
                return;
            }
            groupOutlines.Clear();
            if (hierarchy?.Find(id) is { } node)    ShapeHierarchy.GetOutlines(node, groupOutlines);
            else if (OutlineOfRow(id) is >= 0 and var outline) groupOutlines.Add(outline);
            foreach (var o in groupOutlines)
            {
                for (int p = shape.OutlineStart(o); p < shape.OutlineEnd(o); p++)
                    points.Add(p);
            }
        }

        int OutlineOfRow(int id)
        {
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                if (IdOf(shape, o) == id)
                    return o;
            }
            return -1;
        }

        // as the Hierarchy's: what is right clicked is selected
        protected override void ContextClickedItem(int id)
        {
            if (!IsSelected(id))
                SetSelection(new[] { id }, TreeViewSelectionOptions.FireSelectionChanged);
            window.HierarchyMenu().ShowAsContext();
            Event.current.Use();
        }

        protected override void ContextClicked()
        {
            window.HierarchyMenu().ShowAsContext();
            Event.current.Use();
        }

        // as the Hierarchy frames what is double clicked
        protected override void DoubleClickedItem(int id) => window.FrameSelected();

        protected override bool CanMultiSelect(TreeViewItem<int> item) => true;

        // a point keeps its place in its outline
        protected override bool CanStartDrag(CanStartDragArgs args) => window.CanChange && hierarchy?.Find(args.draggedItem.id) != null;

        protected override void SetupDragAndDrop(SetupDragAndDropArgs args)
        {
            DragAndDrop.PrepareStartDrag();
            // what is in a dragged group or outline goes with it
            var dragged = Topmost(args.draggedItemIDs);
            DragAndDrop.SetGenericData(kDragKey, dragged);
            DragAndDrop.objectReferences = System.Array.Empty<Object>();
            DragAndDrop.StartDrag(dragged.Count == 1 ? "Outline" : "Outlines");
        }

        protected override DragAndDropVisualMode HandleDragAndDrop(DragAndDropArgs args)
        {
            if (DragAndDrop.GetGenericData(kDragKey) is not List<int> draggedIds || hierarchy == null)
                return DragAndDropVisualMode.None;
            var on = args.dragAndDropPosition switch
            {
                DragAndDropPosition.BetweenItems => Drop.Between,
                DragAndDropPosition.UponItem     => Drop.Upon,
                _                                => Drop.Outside,
            };
            if (!DropPlace(on, args.parentItem?.id ?? 0, args.insertAtIndex, out var parent, out var index))
                return DragAndDropVisualMode.Rejected;
            // not into itself, or into what is in it
            foreach (var id in draggedIds)
            {
                if (hierarchy.Find(id) is { } node && (parent ?? hierarchy.Root).IsIn(node))
                    return DragAndDropVisualMode.Rejected;
            }
            if (args.performDrop)
            {
                window.MoveInHierarchy(draggedIds, parent == null || parent == hierarchy.Root ? 0 : parent.ID, index);
                DragAndDrop.AcceptDrag();
            }
            return DragAndDropVisualMode.Move;
        }

        internal enum Drop { Between, Upon, Outside }

        /// <summary>Where rows dropped go: in a group, at an index among what is in it as it is now. Between rows where
        /// the tree says; on a group at its end, on an outline before it, beside every row at the end</summary>
        internal bool DropPlace(Drop position, int parentId, int insertAt, out ShapeHierarchy.Node parent, out int index)
        {
            parent = hierarchy.Root;
            index  = hierarchy.Root.children.Count;
            var target = parentId == 0 ? hierarchy.Root : hierarchy.Find(parentId);
            switch (position)
            {
                case Drop.Between:
                    if (target == null || !(target == hierarchy.Root || target.IsGroup))
                        return false;
                    parent = target;
                    index  = insertAt;
                    return true;
                case Drop.Upon:
                    if (target == null || target == hierarchy.Root)
                        return false;
                    if (target.IsGroup)
                    {
                        parent = target;
                        index  = target.children.Count;
                    } else
                    {
                        parent = target.parent;
                        index  = parent.children.IndexOf(target);
                    }
                    return true;
                default:
                    return true;
            }
        }
    }
}
