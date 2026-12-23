using System.Collections.Generic;

namespace Chisel.Core
{
    // A closed shape's outlines and groups as a tree, as its hierarchy shows them, top to bottom in the order they are
    // applied: changed as a tree, then given back to the shape
    public sealed class ShapeHierarchy
    {
        public sealed class Node
        {
            public int        outline = -1;    // the outline it is, -1 for a group
            public ShapeGroup group;           // for a group: its id and operation
            public Node       parent;
            public readonly List<Node> children = new();

            public bool IsGroup => outline < 0;

            // the id of its row: an outline's first point's id, a group's id negated; neither is ever 0
            public int ID;

            public bool IsIn(Node ancestor)
            {
                for (var node = this; node != null; node = node.parent)
                {
                    if (node == ancestor)
                        return true;
                }
                return false;
            }
        }

        public readonly Node Root = new();
        readonly Dictionary<int, Node> byID = new();

        /// <summary>The node of a row's id, null when there is none</summary>
        public Node Find(int id) => byID.TryGetValue(id, out var node) ? node : null;

        public static int IDOf(Curve2D shape, int outline) => shape.controlPoints[shape.OutlineStart(outline)].id;
        public static int IDOf(in ShapeGroup group) => -group.id;

        public static ShapeHierarchy Of(Curve2D shape)
        {
            var hierarchy = new ShapeHierarchy();
            var groups    = shape.ValidGroups;
            var nodes     = new Node[groups.Length];
            var open      = new List<int>(groups.Length);
            Node Parent() => open.Count == 0 ? hierarchy.Root : nodes[open[^1]];
            for (int o = 0, g = 0; o <= shape.OutlineCount; o++)
            {
                for (; g < groups.Length && groups[g].firstOutline == o; g++)
                {
                    while (open.Count > 0 && open[^1] != groups[g].parent)
                        open.RemoveAt(open.Count - 1);
                    nodes[g] = hierarchy.Add(Parent(), new Node { group = groups[g], ID = IDOf(groups[g]) });
                    open.Add(g);
                }
                if (o == shape.OutlineCount)
                    break;
                while (open.Count > 0 && !groups[open[^1]].Contains(o))
                    open.RemoveAt(open.Count - 1);
                hierarchy.Add(Parent(), new Node { outline = o, ID = IDOf(shape, o) });
            }
            return hierarchy;
        }

        Node Add(Node parent, Node node)
        {
            node.parent = parent;
            parent.children.Add(node);
            byID[node.ID] = node;
            return node;
        }

        // the nodes without those in others of them, in the order the tree has them
        List<Node> Outermost(IEnumerable<Node> nodes)
        {
            var chosen = new HashSet<Node>(nodes);
            var result = new List<Node>();
            void Visit(Node node)
            {
                foreach (var child in node.children)
                {
                    if (chosen.Contains(child))
                        result.Add(child);
                    else
                        Visit(child);
                }
            }
            Visit(Root);
            return result;
        }

        /// <summary>Puts nodes, with what is in them, in a group at index among its children as they are now, in the order
        /// the tree has them. False, with nothing changed, when the group is one of them or in one</summary>
        public bool Move(IEnumerable<Node> nodes, Node parent, int index)
        {
            parent ??= Root;
            if (!parent.IsGroup && parent != Root)
                return false;
            var moved = Outermost(nodes);
            if (moved.Count == 0 || moved.Exists(parent.IsIn))
                return false;
            index = System.Math.Clamp(index, 0, parent.children.Count);
            foreach (var node in moved)
            {
                if (node.parent == parent && parent.children.IndexOf(node) < index)
                    index--;
            }
            foreach (var node in moved)
                node.parent.children.Remove(node);
            foreach (var node in moved)
                node.parent = parent;
            parent.children.InsertRange(index, moved);
            return true;
        }

        /// <summary>Puts nodes in a new group, where the first of them is. Null when there are none</summary>
        public Node Group(IEnumerable<Node> nodes, ShapeOperation operation = ShapeOperation.Additive)
        {
            var grouped = Outermost(nodes);
            if (grouped.Count == 0)
                return null;
            var first = grouped[0];
            var group = new Node { group = new ShapeGroup { operation = operation }, parent = first.parent };
            first.parent.children.Insert(first.parent.children.IndexOf(first), group);
            foreach (var node in grouped)
            {
                node.parent.children.Remove(node);
                node.parent = group;
            }
            group.children.AddRange(grouped);
            return group;
        }

        /// <summary>Puts what is in a group where the group is, without it</summary>
        public void Ungroup(Node group)
        {
            if (!group.IsGroup || group == Root)
                return;
            var parent = group.parent;
            var index  = parent.children.IndexOf(group);
            parent.children.RemoveAt(index);
            foreach (var child in group.children)
                child.parent = parent;
            parent.children.InsertRange(index, group.children);
            group.children.Clear();
        }

        /// <summary>Takes nodes out, with what is in them</summary>
        public void Remove(IEnumerable<Node> nodes)
        {
            foreach (var node in Outermost(nodes))
                node.parent.children.Remove(node);
        }

        /// <summary>The outlines in a node, in order: itself, or those in a group and the groups in it</summary>
        public static void GetOutlines(Node node, List<int> outlines)
        {
            if (!node.IsGroup)
            {
                outlines.Add(node.outline);
                return;
            }
            foreach (var child in node.children)
                GetOutlines(child, outlines);
        }

        /// <summary>The shape with its outlines and groups as the tree has them; the outlines it doesn't have are taken out.
        /// Null when it has none left</summary>
        public Curve2D ApplyTo(Curve2D shape)
        {
            var order  = new List<int>(shape.OutlineCount);
            var groups = new List<ShapeGroup>();
            void Flatten(Node node, int parent)
            {
                foreach (var child in node.children)
                {
                    if (!child.IsGroup)
                    {
                        order.Add(child.outline);
                        continue;
                    }
                    var index = groups.Count;
                    var group = child.group;
                    group.parent       = parent;
                    group.firstOutline = order.Count;
                    groups.Add(group);
                    Flatten(child, index);
                    group.outlineCount = order.Count - group.firstOutline;
                    groups[index]      = group;
                }
            }
            Flatten(Root, -1);
            if (order.Count == 0)
                return null;
            if (order.Count < shape.OutlineCount)
            {
                // the others first, as many fewer from where they were
                var kept    = new bool[shape.OutlineCount];
                var removed = new List<int>();
                foreach (var outline in order)
                    kept[outline] = true;
                for (int o = 0; o < shape.OutlineCount; o++)
                {
                    if (!kept[o])
                    {
                        for (int p = shape.OutlineStart(o); p < shape.OutlineEnd(o); p++)
                            removed.Add(p);
                    }
                }
                var keptBefore = new int[shape.OutlineCount + 1];
                for (int o = 0; o < shape.OutlineCount; o++)
                    keptBefore[o + 1] = keptBefore[o] + (kept[o] ? 1 : 0);
                for (int i = 0; i < order.Count; i++)
                    order[i] = keptBefore[order[i]];
                shape = shape.WithoutPoints(removed);
            }
            return shape.WithOutlinesInOrder(order.ToArray(), groups.ToArray());
        }
    }
}
