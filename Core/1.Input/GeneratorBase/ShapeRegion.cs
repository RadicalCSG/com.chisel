using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    // What several closed outlines make together, as their program says (ShapeProgram), in convex pieces, as
    // ConvexDecomposition makes them of one outline. An outline goes round every place it goes round once or more.
    //
    // Each outline that fills (ShapeProgram.GetRoles) has pieces of its own: what of it is filled once the outlines that
    // fill after it are left out. Whatever is filled one of those goes round; where it does, nothing before it changes
    // that, and the last one round a place is never left out there, so a place is in some pieces exactly when it is
    // filled. Where outlines that fill overlap their pieces do too, which CSG puts together; cut to fit each other their
    // sides would bend where they cross, and leave slivers too thin to be a brush. Only the outlines that don't fill and
    // come after it can change what of it is filled; without those near it, all of it is or none of it. For the others:
    //
    // 1. The outlines' sides are split where they cross, touch or run along each other, until they only meet at their ends
    //    (Arrange). A crossing is rounded to float; a side through it bends by that much, and is tested again. Outlines that
    //    don't cross keep every corner as it is.
    // 2. Each side with the region on one side of it only is on its boundary, and is kept with the region on its left
    //    (FindBoundary).
    // 3. The boundary is joined up into loops, each hole is joined to the loop around it, the loops are cut into triangles,
    //    and the triangles are put together into pieces (RegionTriangulator, ConvexDecomposition.Merger).
    //
    // Every decision is exact (ExactFloat2), as in ExactTriangulator, whose steps the triangulation follows.
    static class ShapeRegion
    {
        // A side from one corner to the next, as an outline runs it, or on the boundary with the region on its left
        internal struct Edge
        {
            public int from, to;
            public int segment;
            public int outline;
        }

        // Rounded crossings bend sides into new ones only ever by a float's last digits: a few passes settle it
        const int kMaxPasses = 64;

        // Whether a place is filled, by which of the loops near one that fills go round it: loops[0] is that one. The
        // others are of outlines that don't fill; those not near it and the outlines that fill after it go round none of it
        struct Filled
        {
            public NativeArray<ShapeInstruction> program;
            public NativeList<int>               loopOutlines;   // the outline each loop near it is of
            public NativeArray<bool>             inside;         // by outline
            public NativeArray<bool>             stack;
            // every loop is there, and none of them is the one that fills: what all of the outlines make together
            public bool                          whole;

            public bool Run()
            {
                for (int o = 0; o < inside.Length; o++)
                    inside[o] = false;
                inside[loopOutlines[0]] = true;
                return ShapeProgram.Run(program, inside, stack);
            }

            public bool Inside(NativeArray<int> windings)
            {
                if (!whole && windings[0] == 0)
                    return false;
                for (int o = 0; o < inside.Length; o++)
                    inside[o] = false;
                for (int l = 0; l < windings.Length; l++)
                    inside[loopOutlines[l]] |= windings[l] != 0;
                return ShapeProgram.Run(program, inside, stack);
            }
        }

        // vertices: the corners of each loop, one after the other, loopEnds where each ends, loopOutlines the outline of
        // the program each is a part of; none crosses itself (ChiselCurve2DBlob.SplitAtCrossings), and an outline goes
        // round what its loops do. Appends the pieces as ConvexDecomposition.Decompose does. False when a coordinate is not
        // finite or the outlines could not be taken apart; what has no area has no pieces.
        public static bool Decompose(NativeList<SegmentVertex> vertices, NativeList<int> loopEnds, NativeList<int> loopOutlines, NativeArray<ShapeInstruction> program,
                                     int outlineCount, ref UnsafeList<SegmentVertex> pieceVertices, ref UnsafeList<int> pieceEnds)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!math.all(math.isfinite(vertices[i].position)))
                    return false;
            }
            var lows     = new NativeArray<float2>(loopEnds.Length, Allocator.Temp);
            var highs    = new NativeArray<float2>(loopEnds.Length, Allocator.Temp);
            var outlines = new NativeList<SegmentVertex>(vertices.Length, Allocator.Temp);
            var ends     = new NativeList<int>(loopEnds.Length, Allocator.Temp);
            var fills    = new NativeArray<bool>(outlineCount, Allocator.Temp);
            var cuts     = new NativeArray<bool>(outlineCount, Allocator.Temp);
            var filled   = new Filled
            {
                program      = program,
                loopOutlines = new NativeList<int>(loopEnds.Length, Allocator.Temp),
                inside       = new NativeArray<bool>(outlineCount, Allocator.Temp),
                stack        = new NativeArray<bool>(program.Length + 1, Allocator.Temp)
            };
            try
            {
                ShapeProgram.GetRoles(program, fills, cuts);
                for (int o = 0, start = 0; o < loopEnds.Length; start = loopEnds[o], o++)
                {
                    float2 low = float.PositiveInfinity, high = float.NegativeInfinity;
                    for (int v = start; v < loopEnds[o]; v++)
                    {
                        low  = math.min(low,  vertices[v].position);
                        high = math.max(high, vertices[v].position);
                    }
                    lows[o]  = low;
                    highs[o] = high;
                }
                for (int o = 0; o < loopEnds.Length; o++)
                {
                    if (!fills[loopOutlines[o]])
                        continue;
                    outlines.Clear();
                    ends.Clear();
                    filled.loopOutlines.Clear();
                    AddOutline(o, vertices, loopEnds, outlines, ends);
                    filled.loopOutlines.Add(loopOutlines[o]);
                    if (outlines.Length < 3)
                        continue;
                    for (int c = o + 1; c < loopEnds.Length; c++)
                    {
                        if (!fills[loopOutlines[c]] && math.all(lows[c] < highs[o]) && math.all(lows[o] < highs[c]))
                        {
                            AddOutline(c, vertices, loopEnds, outlines, ends);
                            filled.loopOutlines.Add(loopOutlines[c]);
                        }
                    }
                    if (ends.Length == 1)
                    {
                        if (filled.Run() && !ConvexDecomposition.Decompose(outlines, ref pieceVertices, ref pieceEnds))
                            return false;
                    } else if (!DecomposeCut(outlines, ends, filled, ref pieceVertices, ref pieceEnds))
                        return false;
                }
                return true;
            }
            finally
            {
                lows.Dispose();
                highs.Dispose();
                outlines.Dispose();
                ends.Dispose();
                fills.Dispose();
                cuts.Dispose();
                filled.loopOutlines.Dispose();
                filled.inside.Dispose();
                filled.stack.Dispose();
            }
        }

        // What all of the outlines make together, as its sides: each from one corner to another with what is filled on its
        // left, only meeting other sides at its ends. Where outlines cross or touch, the sides end in the corner that makes
        // (steps 1 and 2 above, for all of them at once). False when a coordinate is not finite or the outlines could not
        // be taken apart; what fills nothing has no sides.
        public static bool Outline(NativeList<SegmentVertex> vertices, NativeList<int> loopEnds, NativeList<int> loopOutlines, NativeArray<ShapeInstruction> program,
                                   int outlineCount, NativeList<float2> corners, NativeList<Edge> boundary)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                if (!math.all(math.isfinite(vertices[i].position)))
                    return false;
            }
            var sides  = new NativeList<Edge>(vertices.Length, Allocator.Temp);
            var filled = new Filled
            {
                program      = program,
                loopOutlines = loopOutlines,
                inside       = new NativeArray<bool>(outlineCount, Allocator.Temp),
                stack        = new NativeArray<bool>(program.Length + 1, Allocator.Temp),
                whole        = true
            };
            try
            {
                if (!Arrange(vertices, loopEnds, corners, sides))
                    return false;
                FindBoundary(corners, sides, loopEnds.Length, filled, boundary);
                return true;
            }
            finally
            {
                sides.Dispose();
                filled.inside.Dispose();
                filled.stack.Dispose();
            }
        }

        static void AddOutline(int outline, NativeList<SegmentVertex> vertices, NativeList<int> outlineEnds, NativeList<SegmentVertex> outlines, NativeList<int> ends)
        {
            for (int v = outline == 0 ? 0 : outlineEnds[outline - 1]; v < outlineEnds[outline]; v++)
                outlines.Add(vertices[v]);
            ends.Add(outlines.Length);
        }

        // The pieces of what of the first outline is filled
        static bool DecomposeCut(NativeList<SegmentVertex> vertices, NativeList<int> outlineEnds, Filled filled, ref UnsafeList<SegmentVertex> pieceVertices, ref UnsafeList<int> pieceEnds)
        {
            var corners  = new NativeList<float2>(vertices.Length, Allocator.Temp);
            var sides    = new NativeList<Edge>(vertices.Length, Allocator.Temp);
            var boundary = new NativeList<Edge>(vertices.Length, Allocator.Temp);
            try
            {
                if (!Arrange(vertices, outlineEnds, corners, sides))
                    return false;
                FindBoundary(corners, sides, outlineEnds.Length, filled, boundary);
                return boundary.Length == 0 || ConvexDecomposition.DecomposeRegion(corners, boundary, ref pieceVertices, ref pieceEnds);
            }
            finally
            {
                corners.Dispose();
                sides.Dispose();
                boundary.Dispose();
            }
        }

        // ---- the outlines' sides, only meeting at their ends ---------------------------------------------------------

        // The corner at a position, the same one for every outline that goes through it
        static int CornerAt(float2 position, NativeList<float2> corners, NativeHashMap<float2, int> cornerAt)
        {
            position += 0.0f;   // -0 is 0
            if (!cornerAt.TryGetValue(position, out var corner))
            {
                corner = corners.Length;
                corners.Add(position);
                cornerAt.Add(position, corner);
            }
            return corner;
        }

        static bool Arrange(NativeList<SegmentVertex> vertices, NativeList<int> outlineEnds, NativeList<float2> corners, NativeList<Edge> sides)
        {
            var cornerAt = new NativeHashMap<float2, int>(vertices.Length * 2, Allocator.Temp);
            try
            {
                for (int o = 0, start = 0; o < outlineEnds.Length; start = outlineEnds[o], o++)
                {
                    var end = outlineEnds[o];
                    for (int v = start; v < end; v++)
                    {
                        var next = v + 1 == end ? start : v + 1;
                        AddSide(new Edge { from    = CornerAt(vertices[v].position, corners, cornerAt),
                                           to      = CornerAt(vertices[next].position, corners, cornerAt),
                                           segment = vertices[v].segmentIndex,
                                           outline = o }, sides);
                    }
                }
                for (int pass = 0; pass < kMaxPasses; pass++)
                {
                    var split = false;
                    for (int i = 1; i < sides.Length; i++)
                    {
                        // sides split off are added at the end, and reached in this pass
                        for (int j = 0; j < i; j++)
                            split |= SplitWhereTheyMeet(i, j, corners, sides, cornerAt);
                    }
                    if (!split)
                        return true;
                }
                return false;
            }
            finally
            {
                cornerAt.Dispose();
            }
        }

        static void AddSide(in Edge side, NativeList<Edge> sides)
        {
            if (side.from != side.to)
                sides.Add(side);
        }

        // A side in two at a corner that isn't one of its ends
        static bool SplitAt(int index, int corner, NativeList<Edge> sides)
        {
            var side = sides[index];
            if (corner == side.from || corner == side.to)
                return false;
            var rest = side;
            side.to   = corner;
            rest.from = corner;
            sides[index] = side;
            sides.Add(rest);
            return true;
        }

        static bool SplitWhereTheyMeet(int i, int j, NativeList<float2> corners, NativeList<Edge> sides, NativeHashMap<float2, int> cornerAt)
        {
            var one = sides[i];
            var two = sides[j];
            float2 a = corners[one.from], b = corners[one.to], c = corners[two.from], d = corners[two.to];
            // apart in x or y: exact, as floats compare exactly
            if (math.any(math.max(a, b) < math.min(c, d)) || math.any(math.max(c, d) < math.min(a, b)))
                return false;
            if ((one.from == two.from && one.to == two.to) || (one.from == two.to && one.to == two.from))
                return false;

            // an end of one on the other: split there, at the end itself
            if (ConvexDecomposition.InsideSegment(c, a, b)) return SplitAt(i, two.from, sides);
            if (ConvexDecomposition.InsideSegment(d, a, b)) return SplitAt(i, two.to,   sides);
            if (ConvexDecomposition.InsideSegment(a, c, d)) return SplitAt(j, one.from, sides);
            if (ConvexDecomposition.InsideSegment(b, c, d)) return SplitAt(j, one.to,   sides);

            if (!ChiselCurve2DBlob.Crossing(a, b, c, d, out var point))
                return false;
            var corner = CornerAt(point, corners, cornerAt);
            var first  = SplitAt(i, corner, sides);
            var second = SplitAt(j, corner, sides);
            return first || second;
        }

        // ---- the sides the region is on one side of ------------------------------------------------------------------

        static long Key(int from, int to) => ((long)math.min(from, to) << 32) | (uint)math.max(from, to);

        // Lower by x, then y
        static bool Before(float2 a, float2 b) => a.x < b.x || (a.x == b.x && a.y < b.y);

        static void FindBoundary(NativeList<float2> corners, NativeList<Edge> sides, int outlineCount, Filled filled, NativeList<Edge> boundary)
        {
            var seen     = new NativeHashSet<long>(sides.Length, Allocator.Temp);
            var windings = new NativeArray<int>(outlineCount, Allocator.Temp);
            try
            {
                for (int s = 0; s < sides.Length; s++)
                {
                    var side = sides[s];
                    if (!seen.Add(Key(side.from, side.to)))
                        continue;
                    if (Before(corners[side.to], corners[side.from]))
                        (side.from, side.to) = (side.to, side.from);

                    // how often each outline goes round the places just left of the side, by the sides past it on that
                    // side, near where it starts; then just right of it, by the sides along it too
                    for (int o = 0; o < windings.Length; o++)
                        windings[o] = 0;
                    var upright = corners[side.from].x == corners[side.to].x;
                    for (int p = 0; p < sides.Length; p++)
                        windings[sides[p].outline] += Passing(side, sides[p], upright, corners);
                    var left = filled.Inside(windings);
                    for (int p = s; p < sides.Length; p++)
                    {
                        var along = sides[p];
                        if (along.from == side.from && along.to == side.to) windings[along.outline]--;
                        if (along.from == side.to && along.to == side.from) windings[along.outline]++;
                    }
                    var right = filled.Inside(windings);
                    if (left == right)
                        continue;
                    if (right)
                        (side.from, side.to) = (side.to, side.from);
                    boundary.Add(side);
                }
            }
            finally
            {
                seen.Dispose();
                windings.Dispose();
            }
        }

        // What another side adds to the winding round a place just left of `side`, just past where it starts: the ray goes
        // on to the left, up from a side that isn't upright, -x from one that is. Sides only meet at their ends here, so
        // the other one is on one side of it all along
        static int Passing(in Edge side, in Edge other, bool upright, NativeList<float2> corners)
        {
            float2 a = corners[side.from], b = corners[side.to], c = corners[other.from], d = corners[other.to];
            var turns = 1;
            float start = upright ? a.y : a.x, low = upright ? c.y : c.x, high = upright ? d.y : d.x;
            if (low > high)
            {
                (low, high) = (high, low);
                (c, d)      = (d, c);
            } else
                turns = -1;
            if (low > start || high <= start)
                return 0;
            var turn = ExactFloat2.Orientation(c, d, a);
            // from the same corner: the one that leaves it more to the left
            if (turn == 0)
                turn = -ExactFloat2.Orientation(a, b, d);
            return turn < 0 ? turns : 0;
        }
    }
}
