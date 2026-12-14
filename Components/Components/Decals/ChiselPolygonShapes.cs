using System.Collections.Generic;
using Chisel.Core;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components
{
    /// <summary>Whether a polygon decal's outline covers anything (<see cref="ChiselPolygonShapes.Check"/>)</summary>
    public enum ChiselPolygonShape : byte
    {
        Valid,
        /// <summary>fewer than three corners</summary>
        TooFewCorners,
        /// <summary>all its corners lie on one line</summary>
        NoArea,
        /// <summary>two of its edges that don't share a corner cross each other</summary>
        CrossesItself,
    }

    public static class ChiselPolygonShapes
    {
        /// <summary>
        /// What is wrong with an outline, either way round. Decided exactly (ExactFloat2): two edges cross when each has
        /// its ends strictly either side of the other's line, so edges that only touch don't count.
        /// </summary>
        public static ChiselPolygonShape Check(IReadOnlyList<Vector2> polygon)
        {
            var count = polygon.Count;
            if (count < 3)
                return ChiselPolygonShape.TooFewCorners;

            var first = (float2)polygon[0];
            var hasArea = false;
            for (int i = 1; i + 1 < count && !hasArea; i++)
                hasArea = ExactFloat2.Orientation(first, polygon[i], polygon[i + 1]) != 0;
            if (!hasArea)
                return ChiselPolygonShape.NoArea;

            // each pair of edges that don't share a corner: the first edge and the last share one
            for (int a = 0; a < count; a++)
            {
                float2 a0 = polygon[a], a1 = polygon[(a + 1) % count];
                for (int b = a + 2; b < count; b++)
                {
                    if (a == 0 && b == count - 1)
                        continue;
                    float2 b0 = polygon[b], b1 = polygon[(b + 1) % count];
                    if (ExactFloat2.Orientation(a0, a1, b0) * ExactFloat2.Orientation(a0, a1, b1) < 0 &&
                        ExactFloat2.Orientation(b0, b1, a0) * ExactFloat2.Orientation(b0, b1, a1) < 0)
                        return ChiselPolygonShape.CrossesItself;
                }
            }
            return ChiselPolygonShape.Valid;
        }
    }
}
