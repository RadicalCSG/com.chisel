using System.Collections.Generic;
using Unity.Burst;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    /// <summary>
    /// What a <see cref="ChiselDecalProjection.Polygon"/> decal covers, as the edges round it: each from one corner to the
    /// next (c0 to c1) with what is covered on its left, so round a hole they run the other way. Edges only meet at their
    /// ends.
    /// </summary>
    [BurstCompile]
    public static class ChiselDecalOutline
    {
        /// <summary>
        /// The edges round what a 2D shape fills: its outlines, holes, mirror images and groups put together, with each
        /// curved side and rounded corner cut into curveSegments. Where outlines cross or overlap, only what is round all
        /// of them is left. An open shape is taken as closed. False, without edges, when it fills nothing.
        /// </summary>
        public static bool GetEdges(Curve2D shape, int curveSegments, List<float2x2> edges)
        {
            edges.Clear();
            if (shape?.controlPoints == null || shape.controlPoints.Length < 3)
                return false;
            foreach (var point in shape.controlPoints)
            {
                if (!math.all(math.isfinite(new float4(point.position, point.tangent1))) || !math.all(math.isfinite(new float3(point.tangent2, point.radius))))
                    return false;
            }
            if (!shape.closed)
                shape = new Curve2D(shape) { closed = true };
            using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
            var found = new NativeList<float2x2>(shape.controlPoints.Length, Allocator.Temp);
            unsafe
            {
                FindEdges((ChiselCurve2DBlob*)blob.GetUnsafePtr(), math.max(1, curveSegments), &found);
            }
            foreach (var edge in found)
                edges.Add(edge);
            found.Dispose();
            return edges.Count > 0;
        }

        /// <summary>Whether what the edges go round covers a point: a line from it crosses them an odd number of times</summary>
        public static bool Covers(IReadOnlyList<float2x2> edges, float2 point)
        {
            var inside = false;
            for (int e = 0; e < edges.Count; e++)
            {
                double2 from = edges[e].c0, to = edges[e].c1;
                if ((from.y > point.y) != (to.y > point.y) && point.x < from.x + (to.x - from.x) * ((point.y - from.y) / (to.y - from.y)))
                    inside = !inside;
            }
            return inside;
        }

        // Run by Burst: a shape's edges are found again at every step of dragging one of its points
        [BurstCompile]
        internal static unsafe void FindEdges(ChiselCurve2DBlob* shape, int curveSegments, NativeList<float2x2>* edges)
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            shape->AddPathVertices(curveSegments, shapeVertices, shapeEnds);

            // an outline that crosses itself is split where it crosses, into loops that don't: it goes round what they do
            using var loopVertices  = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds      = new NativeList<int>(Allocator.Temp);
            using var loopOutlines  = new NativeList<int>(Allocator.Temp);
            using var loop          = new NativeList<SegmentVertex>(Allocator.Temp);
            using var copiesProgram = new NativeList<ShapeInstruction>(shape->program.Length + shapeEnds.Length, Allocator.Temp);
            shape->AddCopiesProgram(copiesProgram);
            for (int o = 0, start = 0; o < shapeEnds.Length; start = shapeEnds[o], o++)
            {
                loop.Clear();
                for (int n = start; n < shapeEnds[o]; n++)
                    loop.Add(shapeVertices[n]);
                ChiselCurve2DBlob.SplitAtCrossings(loop, loopVertices, loopEnds);
                while (loopOutlines.Length < loopEnds.Length)
                    loopOutlines.Add(o);
            }

            using var corners  = new NativeList<float2>(loopVertices.Length, Allocator.Temp);
            using var boundary = new NativeList<ShapeRegion.Edge>(loopVertices.Length, Allocator.Temp);
            if (!ShapeRegion.Outline(loopVertices, loopEnds, loopOutlines, copiesProgram.AsArray(), shapeEnds.Length, corners, boundary))
                return;
            for (int e = 0; e < boundary.Length; e++)
                edges->Add(new float2x2(corners[boundary[e].from], corners[boundary[e].to]));
        }
    }
}
