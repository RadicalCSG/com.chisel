using Chisel.Core;
using Unity.Entities;

namespace Chisel.Components
{
    /// <summary>What is wrong with what a generator made. Each is warned about and outlined: NothingLeft in the removed
    /// outline color, the others in the problem outline color</summary>
    public enum ChiselShapeProblem : byte
    {
        None,
        /// <summary>its settings made no brush with a mesh</summary>
        NoShape,
        /// <summary>it subtracts, but touches nothing before it</summary>
        CutsNothing,
        /// <summary>it intersects, but touches nothing before it, so everything before it is removed</summary>
        RemovesAllBefore,
        /// <summary>it adds, but nothing of it is left in the model</summary>
        NothingLeft,
    }

    /// <summary>
    /// What a node's brushes did in its model's last update, read from what the CSG built of them. Before the first
    /// update nothing is known, and every question is answered false.
    /// </summary>
    public static class ChiselBrushEffect
    {
        static bool TryGetBuffer(CSGTreeBrush brush, out BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            buffer = default;
            if (!brush.Valid || brush.BrushMesh == BrushMeshInstance.InvalidInstance)
                return false;
            var tree    = ((CSGTreeNode)brush).Tree;
            var lookups = ChiselTreeLookup.Value;
            if (!tree.Valid || !lookups.HasTree(tree))
                return false;
            var data = lookups[tree];
            // the update finished its meshes in its Flush: what is left of it are its clean-ups
            data.lastJobHandle.Complete();
            return data.brushRenderBufferLookup.IsCreated &&
                   data.brushRenderBufferLookup.TryGetValue(CompactHierarchyManager.GetCompactNodeID(brush), out buffer) &&
                   buffer.IsCreated;
        }

        // A brush of its own (not a decal's) surface with triangles
        static bool LeftSomething(ref ChiselBrushRenderBuffer buffer)
        {
            ref var surfaces = ref buffer.surfaces;
            for (int s = 0; s < surfaces.Length; s++)
            {
                if (surfaces[s].decalEntityID == 0 && surfaces[s].indexCount > 0)
                    return true;
            }
            return false;
        }

        enum Question : byte { TouchesNoEarlierBrush, LeftNothing }

        static bool Ask(CSGTreeBrush brush, Question question)
        {
            if (!TryGetBuffer(brush, out var buffer))
                return false;
            return question == Question.TouchesNoEarlierBrush ? buffer.Value.touchesNoEarlierBrush : !LeftSomething(ref buffer.Value);
        }

        // true when every brush with a mesh under node answers true, and there is at least one
        static bool AllBrushes(CSGTreeNode node, Question question, ref bool any)
        {
            switch (node.Type)
            {
                case CSGNodeType.Brush:
                {
                    var brush = (CSGTreeBrush)node;
                    if (brush.BrushMesh == BrushMeshInstance.InvalidInstance)
                        return true;
                    any = true;
                    return Ask(brush, question);
                }
                case CSGNodeType.Branch:
                {
                    var branch = (CSGTreeBranch)node;
                    for (int i = 0; i < branch.Count; i++)
                    {
                        if (!AllBrushes(branch[i], question, ref any))
                            return false;
                    }
                    return true;
                }
                default:
                    return true;
            }
        }

        static bool AllBrushes(CSGTreeNode node, Question question)
        {
            var any = false;
            return node.Valid && AllBrushes(node, question, ref any) && any;
        }

        /// <summary>None of its brushes touches a brush before it in the tree: as a subtractive or intersecting node, it
        /// cuts nothing that comes before it</summary>
        public static bool TouchesNoEarlierBrush(CSGTreeNode node) => AllBrushes(node, Question.TouchesNoEarlierBrush);

        /// <summary>Nothing of any of its brushes is left in the model: other brushes cut it all away or cover it</summary>
        public static bool LeftNothing(CSGTreeNode node) => AllBrushes(node, Question.LeftNothing);
    }
}
