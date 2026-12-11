using System.Collections.Generic;
using Unity.Mathematics;

namespace Chisel.Core
{
    /// <summary>
    /// The borders of a node's surfaces (a generator's surfaces, by their descriptionIndex), each outlined on its own
    /// in the node's space (<see cref="ChiselShapeOutline.BuildSurfaceBorder"/>). The node's shape is cut into pieces
    /// once, and again only when it changes (<see cref="ChiselShapeOutline.Hash"/>); a surface's border is made the
    /// first time it's asked for.
    /// </summary>
    public sealed class ChiselSurfaceBorders
    {
        readonly CSGTreeNode node;
        uint hash;
        List<ChiselShapeOutline.Piece> pieces;
        readonly Dictionary<int, ChiselWireframe> borders = new();

        static readonly List<float3> s_Vertices = new();
        static readonly List<int>    s_Lines    = new();

        public ChiselSurfaceBorders(CSGTreeNode node) { this.node = node; }

        public CSGTreeNode Node => node;

        /// <summary>The border of a surface in the node's space; null when the node has no such surface, or none of it
        /// is on the outside of its shape</summary>
        public ChiselWireframe BorderOf(int surface)
        {
            if (!node.Valid)
                return null;
            var current = ChiselShapeOutline.Hash(node);
            if (pieces == null || current != hash)
            {
                hash   = current;
                pieces = ChiselShapeOutline.SurfacePieces(ChiselShapeOutline.Gather(node));
                borders.Clear();
            }
            if (borders.TryGetValue(surface, out var border))
                return border;
            ChiselShapeOutline.BuildSurfaceBorder(pieces, surface, s_Vertices, s_Lines);
            if (s_Lines.Count > 0)
            {
                border = new ChiselWireframe
                {
                    vertices          = s_Vertices.ToArray(),
                    visibleOuterLines = s_Lines.ToArray(),
                    originNode        = node,
                    originSurface     = surface,
                    outlineHash       = hash
                };
            }
            s_Vertices.Clear();
            s_Lines.Clear();
            borders[surface] = border;
            return border;
        }
    }
}
