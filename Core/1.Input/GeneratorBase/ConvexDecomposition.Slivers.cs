using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    static partial class ConvexDecomposition
    {
        // A brush without a volume isn't built, which it has from about this width on, for its size (BrushShapeChecks)
        const float kThinnest = 4e-6f;
        // how far a crossing can be off the sides that cross there, for how far it is from the origin: a few of a float's steps
        const float kRounding = 5e-7f;

        // Corners that would be on one line if floats could be there (a rounded crossing, and corners its side runs past)
        // can leave a piece between them that is too thin for a brush. It goes to the piece past its longest side, which
        // gets its other corners: no gap is left, and every corner between pieces stays one of both. That piece turns right
        // there by no more than the rounding, which a brush can. A sliver whose longest side is a side of the shape is
        // taken off: the pieces past its other sides have that side then.
        public static void MergeSlivers(ref UnsafeList<SegmentVertex> pieceVertices, ref UnsafeList<int> pieceEnds)
        {
            for (int p = 0; p < pieceEnds.Length; )
            {
                int start = p == 0 ? 0 : pieceEnds[p - 1], end = pieceEnds[p];
                // the piece after one taken out is at p then; those before it only got larger
                if (!IsSliver(in pieceVertices, start, end, out var thinnest) || !TakeOut(p, start, end, thinnest, ref pieceVertices, ref pieceEnds))
                    p++;
            }
        }

        // Its area over its size is between its width and half of that
        static bool IsSliver(in UnsafeList<SegmentVertex> vertices, int start, int end, out float thinnest)
        {
            float2 low = vertices[start].position, high = low;
            var area = 0.0;
            for (int v = end - 1, w = start; w < end; v = w++)
            {
                // from a corner of it, which keeps the products small
                double2 a = (double2)vertices[v].position - vertices[start].position, b = (double2)vertices[w].position - vertices[start].position;
                area += a.x * b.y - b.x * a.y;
                low  = math.min(low,  vertices[w].position);
                high = math.max(high, vertices[w].position);
            }
            var size = math.length(high - low);
            thinnest = math.max(kThinnest * math.max(1, size), kRounding * math.cmax(math.max(math.abs(low), math.abs(high))));
            return area <= (double)thinnest * size;
        }

        static bool TakeOut(int piece, int start, int end, float thinnest, ref UnsafeList<SegmentVertex> vertices, ref UnsafeList<int> ends)
        {
            var count   = end - start;
            var longest = 0;
            for (int i = 1; i < count; i++)
            {
                if (LengthSq(in vertices, start, count, i) > LengthSq(in vertices, start, count, longest))
                    longest = i;
            }
            var sliver = new NativeArray<SegmentVertex>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            try
            {
                // from where its longest side ends, round to where that starts
                for (int i = 0; i < count; i++)
                    sliver[i] = vertices[start + (longest + 1 + i) % count];
                var side = sliver[count - 1];
                if (!side.cut)
                {
                    for (int i = 0; i + 1 < count; i++)
                    {
                        if (!sliver[i].cut || !FindSide(sliver[i + 1].position, sliver[i].position, piece, in vertices, in ends, out _, out var at))
                            continue;
                        var corner = vertices[at];
                        corner.segmentIndex = side.segmentIndex;
                        corner.cut          = false;
                        vertices[at] = corner;
                    }
                } else
                {
                    if (!FindSide(sliver[0].position, side.position, piece, in vertices, in ends, out var other, out var at) ||
                        !CanTake(in vertices, other == 0 ? 0 : ends[other - 1], ends[other], at, sliver, thinnest))
                        return false;
                    // its first corner is where the other piece's side starts, its last where that ends
                    vertices[at] = sliver[0];
                    var added = count - 2;
                    vertices.InsertRangeWithBeginEnd(at + 1, at + 1 + added);
                    for (int i = 0; i < added; i++)
                        vertices[at + 1 + i] = sliver[1 + i];
                    for (int p = other; p < ends.Length; p++)
                        ends[p] += added;
                    if (other < piece)
                        start += added;
                }
                vertices.RemoveRange(start, count);
                for (int p = piece; p < ends.Length; p++)
                    ends[p] -= count;
                ends.RemoveAt(piece);
                return true;
            }
            finally
            {
                sliver.Dispose();
            }
        }

        static float LengthSq(in UnsafeList<SegmentVertex> vertices, int start, int count, int side)
        {
            return math.distancesq(vertices[start + side].position, vertices[start + (side + 1) % count].position);
        }

        // The side of another piece from one position to another: the piece, and the corner it starts at
        static bool FindSide(float2 from, float2 to, int notPiece, in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> ends, out int piece, out int corner)
        {
            corner = -1;
            for (piece = 0; piece < ends.Length; piece++)
            {
                if (piece == notPiece)
                    continue;
                int start = piece == 0 ? 0 : ends[piece - 1], end = ends[piece];
                for (corner = start; corner < end; corner++)
                {
                    if (vertices[corner].cut && math.all(vertices[corner].position == from) && math.all(vertices[corner + 1 < end ? corner + 1 : start].position == to))
                        return true;
                }
            }
            return false;
        }

        // Whether a piece with the corners of a sliver between those of its side at a corner turns right no more than a
        // brush can: at the side's two ends, its other corners turn as they did
        static bool CanTake(in UnsafeList<SegmentVertex> vertices, int start, int end, int corner, NativeArray<SegmentVertex> sliver, float thinnest)
        {
            var count  = end - start;
            var before = vertices[start + (corner - start + count - 1) % count].position;
            var after  = vertices[start + (corner - start + 2) % count].position;
            var last   = sliver.Length - 1;
            return TurnsRight(before, sliver[0].position, sliver[1].position) <= thinnest &&
                   TurnsRight(sliver[last - 1].position, sliver[last].position, after) <= thinnest;
        }

        // how far corner b is inside of the line from a to c; not more than 0 when the corner turns left
        static double TurnsRight(float2 a, float2 b, float2 c)
        {
            double2 along = (double2)c - a, offset = (double2)b - a;
            var length = math.length(along);
            return length > 0 ? (along.x * offset.y - along.y * offset.x) / length : 0;
        }
    }
}
