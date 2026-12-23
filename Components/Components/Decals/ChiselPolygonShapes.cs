using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>Whether a polygon decal's shape covers anything (<see cref="ChiselPolygonShapes.Check"/>)</summary>
    public enum ChiselPolygonShape : byte
    {
        Valid,
        /// <summary>fewer than three points</summary>
        TooFewCorners,
        /// <summary>its outlines go round nothing, or what they go round is cut away again</summary>
        NoArea,
    }

    public static class ChiselPolygonShapes
    {
        static readonly List<float2x2> s_Edges = new();

        /// <summary>What is wrong with a shape, and the box round what it covers, which is empty when that is nothing</summary>
        public static ChiselPolygonShape Check(Curve2D shape, int curveSegments, out Rect bounds)
        {
            bounds = default;
            if (shape?.controlPoints == null || shape.controlPoints.Length < 3)
                return ChiselPolygonShape.TooFewCorners;
            if (!ChiselDecalOutline.GetEdges(shape, curveSegments, s_Edges))
                return ChiselPolygonShape.NoArea;
            bounds = BoundsOf(s_Edges);
            return ChiselPolygonShape.Valid;
        }

        /// <summary>The box round the edges of a shape (<see cref="ChiselDecalOutline"/>), of which there is at least one</summary>
        public static Rect BoundsOf(IReadOnlyList<float2x2> edges)
        {
            float2 min = float.PositiveInfinity, max = float.NegativeInfinity;
            for (int e = 0; e < edges.Count; e++)
            {
                min = math.min(min, math.min(edges[e].c0, edges[e].c1));
                max = math.max(max, math.max(edges[e].c0, edges[e].c1));
            }
            return Rect.MinMaxRect(min.x, min.y, max.x, max.y);
        }

        /// <summary>Whether the edges of a shape go round a point</summary>
        public static bool Covers(IReadOnlyList<float2x2> edges, float2 point) => ChiselDecalOutline.Covers(edges, point);
    }
}
