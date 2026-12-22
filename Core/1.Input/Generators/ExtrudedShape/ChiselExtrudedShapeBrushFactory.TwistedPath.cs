using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        /// <summary>
        /// A shape along a path that twists it, made in passes: first the planes of the path's matrices and the lines that
        /// two next to each other cross in, then every corner, each once, then the brushes. Every face of every brush is a
        /// triangle of three of those corners, so two brushes that meet have the same triangle there: neither can have
        /// another corner, or another plane.
        /// A step's brushes are tetrahedra from a middle to each triangle round it: its sides from the shape at one matrix
        /// to the shape at the next, and the shape at those matrices where the step needs them.
        /// Where a step bends round a line inside the shape, what is in front of that line goes forward and what is behind
        /// it back. Each of the two has its own middle. Where the step rolls the shape that line is at another place in the
        /// shape at each end, and the side follows it from the one to the other. At a matrix the shape is cut by the lines
        /// of the steps on either side of it, into triangles made once, which both steps have.
        /// </summary>
        internal struct TwistedPath : IDisposable
        {
            // an edge of the shape's pieces, cut at pieces - 1 points from first: one, whichever piece has it
            struct Edge
            {
                public int  from, to, first, pieces;
                public bool shared;     // two pieces have it

                public readonly int Point(int j) { return j == 0 ? from : j == pieces ? to : first + j - 1; }
            }

            // an edge as a piece goes round it
            struct Side
            {
                public int              edge;
                public bool             backward;   // from the edge's to to its from
                public int              source;     // the corner of the shape whose side it is
                public SegmentVertex    vertex;
            }

            struct Piece
            {
                public Range vertices;  // of the shape
                public Range sides;     // going round it
            }

            // A corner of the outline of a piece at a matrix of the path, going round it: on a side, along it from where that
            // starts (0 to 1). A point of the shape, or where a line of the path crosses the side (point -1)
            struct Entry
            {
                public int      corner;
                public int      point;
                public int      side;
                public float    along;
            }

            enum FaceOf : byte { Inside, Side, Start, End }

            // what a face is made as: of the side, or the piece, of sides[side]
            struct Surface
            {
                public FaceOf   of;
                public int      side;
            }

            // A tetrahedron of a brush: its face without the corner numbered outer (when 0 or more) is the outside, the one
            // without the corner numbered cap the start or the end of the path; the others are inside the shape
            struct Tetrahedron
            {
                public int4     corners;
                public int      outer, cap;
                public Surface  surface, capSurface, inside;
            }

            // Where a step turns a piece round a line inside it: where the outline crosses that line at the step's start, going
            // round from in front of it to behind it (x) and back (y), the same at its end (z, w), and where those are in the
            // outlines. Where the line misses the piece at one end both are the corner of the piece nearest to it, not on it
            struct Turn
            {
                public int4     corners, at;
                public bool2    onLine;     // at the start, at the end
                public Range    along;      // the corners on the line, in order along it (alongLine)
            }

            // a triangle of the band round a piece from its outline at a step's start to its outline at the end
            struct BandTriangle
            {
                public int3 corners;
                public int  side;
                public int  part;       // 0: in front of the line the step turns round, or all of the step; 1: behind it
                public int  atStart;    // which corners (bits) are of the outline at the start
            }

            UnsafeList<float2>      points;     // of the shape: its corners and where its sides are cut
            UnsafeList<Edge>        edges;
            UnsafeList<Side>        sides;
            UnsafeList<Piece>       pieces;
            UnsafeList<float3>      corners;    // the points at each matrix, then the others as they are made
            UnsafeList<int>         sameAs;     // the corner a corner is, where two were found to be one
            UnsafeList<float4x4>    matrices;
            UnsafeList<float3x2>    travels;    // [ring]: how far the steps before and after it move the shape's points along
                                                // the path, 0 on the line they turn it round, negative past it
            UnsafeList<byte>        turning;    // [step * pieces + piece]
            UnsafeList<Turn>        turns;      // [step * pieces + piece]
            UnsafeList<int>         alongLine;
            UnsafeList<Entry>       entries;
            UnsafeList<Range>       outlines;   // [ring * pieces + piece]
            UnsafeList<int4>        triangles;  // of the shape at a matrix; w: in front of the line before it (1), after it (2)
            UnsafeList<Range>       trianglesOf;// [ring * pieces + piece]
            UnsafeList<int2>        middles;    // [step * pieces + piece]: the step's own, or in front of the line and behind it
            UnsafeList<int2>        caps;       // [piece]: the middles of the start and the end of the path, -1 where none

            // of the step last split
            UnsafeList<Tetrahedron> tetrahedra;
            UnsafeList<int>         members;
            UnsafeList<int3>        brushes;    // first member, count, built inside out (1)

            int     rings, count;
            bool    closed;

            // a corner that moves less than half a step of the grid the CSG puts corners on doesn't move
            const float kUnmoved = (float)(0.5 / ExactPlane.kPointScale);
            // how far the CSG's grid can move a corner
            const double kGridMove = 0.8660254037844387 / ExactPlane.kPointScale;
            // Corners closer than this are one: the CSG can't keep anything thinner, and a brush between them would be
            const float kOne = CSGConstants.kFatPlaneWidthEpsilon;
            // The most steps before and after a matrix of the path that have the middle of the shape there as theirs. All their
            // brushes meet in it, and the CSG looks at each two brushes that meet
            const int kMostSteps = 4;

            // a closed path's last matrix is its first
            readonly int Ring(int ring) { return closed && ring == rings - 1 ? 0 : ring; }
            readonly int Corner(int ring, int point) { return Ring(ring) * count + point; }
            readonly int StepBefore(int ring) { return ring > 0 ? ring - 1 : closed ? rings - 2 : -1; }
            readonly int StepAfter(int ring) { return ring < rings - 1 ? ring : closed ? 0 : -1; }
            readonly bool Turns(int step, int piece) { return step >= 0 && turning[step * pieces.Length + piece] != 0; }
            // whether the shape at a matrix is cut into triangles: a step next to it turns the piece round a line inside it
            readonly bool IsCut(int ring, int piece) { return Turns(StepBefore(ring), piece) || Turns(StepAfter(ring), piece); }
            readonly Range Outline(int ring, int piece) { return outlines[Ring(ring) * pieces.Length + piece]; }

            public static TwistedPath Create(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices,
                                             in UnsafeList<int> segmentStarts, in UnsafeList<SideCuts> cuts, Allocator allocator)
            {
                var path = new TwistedPath
                {
                    points      = new UnsafeList<float2>(vertices.Length * 2, allocator),
                    edges       = new UnsafeList<Edge>(vertices.Length, allocator),
                    sides       = new UnsafeList<Side>(vertices.Length, allocator),
                    pieces      = new UnsafeList<Piece>(segments.Length, allocator),
                    corners     = new UnsafeList<float3>(vertices.Length * 4 * matrices.Length, allocator),
                    sameAs      = new UnsafeList<int>(vertices.Length * 4 * matrices.Length, allocator),
                    matrices    = new UnsafeList<float4x4>(matrices.Length, allocator),
                    travels     = new UnsafeList<float3x2>(matrices.Length, allocator),
                    turning     = new UnsafeList<byte>(matrices.Length * segments.Length, allocator),
                    turns       = new UnsafeList<Turn>(matrices.Length * segments.Length, allocator),
                    alongLine   = new UnsafeList<int>(64, allocator),
                    entries     = new UnsafeList<Entry>(vertices.Length * 2 * matrices.Length, allocator),
                    outlines    = new UnsafeList<Range>(matrices.Length * segments.Length, allocator),
                    triangles   = new UnsafeList<int4>(64, allocator),
                    trianglesOf = new UnsafeList<Range>(matrices.Length * segments.Length, allocator),
                    middles     = new UnsafeList<int2>(matrices.Length * segments.Length, allocator),
                    caps        = new UnsafeList<int2>(segments.Length, allocator),
                    tetrahedra  = new UnsafeList<Tetrahedron>(64, allocator),
                    members     = new UnsafeList<int>(64, allocator),
                    brushes     = new UnsafeList<int3>(16, allocator),
                    rings       = matrices.Length
                };
                path.AddShape(in vertices, in segments, in cuts);
                path.AddCorners(in matrices);
                path.AddTurns(in vertices);
                var qAt        = new NativeHashMap<int2, int>(16, Allocator.Temp);
                var crossingAt = new NativeHashMap<int3, int>(64, Allocator.Temp);
                path.AddCrossings(qAt, crossingAt);
                path.AddOutlines(crossingAt);
                path.AddLines(qAt);
                qAt.Dispose();
                crossingAt.Dispose();
                path.AddTriangles();
                path.AddMiddles(in vertices, in segmentStarts);
                return path;
            }

            void AddShape(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<SideCuts> cuts)
            {
                using var pointAt = new NativeHashMap<int2, int>(vertices.Length * 2, Allocator.Temp);
                using var edgeAt  = new NativeHashMap<int2, int>(vertices.Length * 2, Allocator.Temp);
                for (int p = 0; p < segments.Length; p++)
                {
                    var range = new Range { start = p == 0 ? 0 : segments[p - 1], end = segments[p] };
                    var first = sides.Length;
                    for (int i = range.start; i < range.end && range.Length >= 3; i++)
                    {
                        var from = PointAt(pointAt, cuts[i].from);
                        var to   = PointAt(pointAt, cuts[i].to);
                        if (from == to)
                            continue;
                        // an edge has the same points whichever piece it is of, and whichever way round that goes along it; a cut
                        // between pieces is inside the shape: it isn't seen that it doesn't follow the twist closely
                        var ends = new int2(math.min(from, to), math.max(from, to));
                        if (!edgeAt.TryGetValue(ends, out var e))
                        {
                            var edge = new Edge { from = ends.x, to = ends.y, first = points.Length, pieces = vertices[i].cut ? 1 : math.max(1, cuts[i].pieces) };
                            for (int j = 1; j < edge.pieces; j++)
                                points.Add(math.lerp(points[edge.from], points[edge.to], j / (float)edge.pieces));
                            e = edges.Length;
                            edges.Add(edge);
                            edgeAt.Add(ends, e);
                        } else
                        {
                            var edge = edges[e];
                            edge.shared = true;
                            edges[e] = edge;
                        }
                        sides.Add(new Side { edge = e, backward = from > to, source = i, vertex = vertices[i] });
                    }
                    pieces.Add(new Piece { vertices = range, sides = new Range { start = first, end = sides.Length } });
                }
                count = points.Length;
            }

            // the point of the shape there: one, whichever pieces have it
            int PointAt(NativeHashMap<int2, int> pointAt, float2 position)
            {
                var key = math.asint(position + 0f);
                if (pointAt.TryGetValue(key, out var point))
                    return point;
                point = points.Length;
                points.Add(position);
                pointAt.Add(key, point);
                return point;
            }

            void AddCorners(in UnsafeList<float4x4> pathMatrices)
            {
                for (int r = 0; r < rings; r++)
                    matrices.Add(pathMatrices[r]);
                // a closed path ends in the corners it starts from
                var last = rings - 1;
                closed = last > 1 && math.distancesq(matrices[0].c3.xyz, matrices[last].c3.xyz) <= kTravelEpsilon * kTravelEpsilon;
                for (int i = 0; i < count && closed; i++)
                    closed = math.distancesq(math.transform(matrices[0], new float3(points[i], 0)), math.transform(matrices[last], new float3(points[i], 0))) <= kTravelEpsilon * kTravelEpsilon;
                for (int r = 0; r < rings; r++)
                {
                    for (int i = 0; i < count; i++)
                    {
                        var at = corners.Length;
                        corners.Add(math.transform(matrices[r], new float3(points[i], 0)));
                        sameAs.Add(at);
                        if (r > 0 && IsUnmoved(corners[at], corners[at - count]))
                            sameAs[at] = Find(at - count);
                    }
                }
            }

            static bool IsUnmoved(float3 corner, float3 from) { return math.distancesq(corner, from) <= kUnmoved * kUnmoved; }

            int NewCorner(float3 position)
            {
                var at = corners.Length;
                corners.Add(position);
                sameAs.Add(at);
                return at;
            }

            int Find(int corner)
            {
                var root = corner;
                while (sameAs[root] != root)
                    root = sameAs[root];
                while (sameAs[corner] != root)
                {
                    var next = sameAs[corner];
                    sameAs[corner] = root;
                    corner = next;
                }
                return root;
            }

            // two corners become one: the one made first
            void Join(int a, int b)
            {
                a = Find(a);
                b = Find(b);
                if (a == b)
                    return;
                if (a < b)
                    sameAs[b] = a;
                else
                    sameAs[a] = b;
            }

            void AddTurns(in UnsafeList<SegmentVertex> vertices)
            {
                var last = rings - 1;
                travels.Resize(rings, NativeArrayOptions.ClearMemory);
                for (int r = 1; r < rings; r++)
                {
                    travels[r - 1] = new float3x2(travels[r - 1].c0, -DistanceAlongPath(matrices[r], matrices[r - 1]));
                    travels[r]     = new float3x2(DistanceAlongPath(matrices[r - 1], matrices[r]), travels[r].c1);
                }
                if (closed)
                {
                    travels[0]    = new float3x2(travels[last].c0, travels[0].c1);
                    travels[last] = new float3x2(travels[last].c0, travels[0].c1);
                }
                for (int s = 0; s < last; s++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        var range = pieces[p].vertices;
                        var turns = pieces[p].sides.Length >= 3 &&
                                    (Crosses(in vertices, range, travels[s].c1) || Crosses(in vertices, range, travels[s + 1].c0));
                        turning.Add((byte)(turns ? 1 : 0));
                    }
                }
            }

            // a corner where a line of the path crosses an edge at a matrix: the line of the step before it (line 0) or after
            readonly int3 CrossingKey(int ring, int edge, int line) { return new int3(Ring(ring), edge, line); }

            // Finds where the lines the steps that turn a piece round cross its outline, and where the lines of the two steps
            // at a matrix cross each other inside a piece (qAt); corners closer than kOne are made one
            void AddCrossings(NativeHashMap<int2, int> qAt, NativeHashMap<int3, int> crossingAt)
            {
                var last = rings - 1;
                using var found = new NativeList<int4>(64, Allocator.Temp);   // ring, edge, line, corner
                turns.Resize(last * pieces.Length, NativeArrayOptions.ClearMemory);
                for (int s = 0; s < last; s++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(s, p))
                            continue;
                        var start = Crossings(s,     1, travels[s].c1,     p, crossingAt, found, out var onStart);
                        var end   = Crossings(s + 1, 0, travels[s + 1].c0, p, crossingAt, found, out var onEnd);
                        turns[s * pieces.Length + p] = new Turn { corners = new int4(start, end), onLine = new bool2(onStart, onEnd) };
                    }
                }

                // a crossing at a point of the edge is that point; two lines crossing an edge at one place cross it there
                for (int k = 0; k < found.Length; k++)
                {
                    var crossing = found[k];
                    var edge     = edges[crossing.y];
                    var nearest  = -1;
                    var distance = kOne;
                    for (int j = 0; j <= edge.pieces; j++)
                    {
                        var corner = Find(Corner(crossing.x, edge.Point(j)));
                        var away   = math.distance(corners[corner], corners[crossing.w]);
                        if (away <= distance)
                        {
                            distance = away;
                            nearest  = corner;
                        }
                    }
                    if (nearest >= 0)
                        Join(nearest, crossing.w);
                    for (int o = 0; o < k; o++)
                    {
                        if (found[o].x == crossing.x && found[o].y == crossing.y && math.distance(corners[Find(found[o].w)], corners[Find(crossing.w)]) <= kOne)
                            Join(found[o].w, crossing.w);
                    }
                }

                // where the lines of the steps before and after a matrix cross inside a piece
                for (int r = 0; r < rings; r++)
                {
                    if (closed && r == last)
                        continue;
                    int before = StepBefore(r), after = StepAfter(r);
                    if (after == before)
                        continue;
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(before, p) || !Turns(after, p))
                            continue;
                        var a = turns[before * pieces.Length + p];
                        var b = turns[after  * pieces.Length + p];
                        if (!a.onLine.y || !b.onLine.x)
                            continue;
                        int a0 = Find(a.corners.z), a1 = Find(a.corners.w), b0 = Find(b.corners.x), b1 = Find(b.corners.y);
                        if (a0 == a1 || b0 == b1 || a0 == b0 || a0 == b1 || a1 == b0 || a1 == b1)
                            continue;
                        if (LinesCross(travels[r].c0, travels[r].c1, p, out var q))
                            qAt.Add(new int2(r, p), NewCorner(math.transform(matrices[r], new float3(q, 0))));
                    }
                }

                // the corners on the line a step turns a piece round: closer than kOne they are one
                using var line = new NativeList<int>(8, Allocator.Temp);
                for (int s = 0; s < last; s++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(s, p))
                            continue;
                        OnLine(s, p, qAt, line);
                        for (int i = 0; i < line.Length; i++)
                            for (int j = 0; j < i; j++)
                                if (math.distance(corners[Find(line[i])], corners[Find(line[j])]) <= kOne)
                                    Join(line[i], line[j]);
                    }
                }
            }

            // The two corners where a line at a matrix crosses the outline of a piece, going round it from in front of the line
            // to behind it and back; when it misses the piece (onLine false), both the corner of the piece nearest to it
            int2 Crossings(int ring, int line, float3 travel, int piece, NativeHashMap<int3, int> crossingAt, NativeList<int4> found, out bool onLine)
            {
                var range    = pieces[piece].sides;
                var crossing = new int2(-1, -1);
                var nearest  = -1;
                var least    = float.MaxValue;
                for (int k = range.start; k < range.end; k++)
                {
                    var side = sides[k];
                    var edge = edges[side.edge];
                    int a = side.backward ? edge.to : edge.from, b = side.backward ? edge.from : edge.to;
                    float atA = Travel(travel, points[a]), atB = Travel(travel, points[b]);
                    if (math.abs(atA) < least)
                    {
                        least   = math.abs(atA);
                        nearest = a;
                    }
                    if ((atA < 0) == (atB < 0))
                        continue;
                    var key = CrossingKey(ring, side.edge, line);
                    if (!crossingAt.TryGetValue(key, out var corner))
                    {
                        float atFrom = Travel(travel, points[edge.from]), atTo = Travel(travel, points[edge.to]);
                        var position = math.lerp(points[edge.from], points[edge.to], atFrom / (atFrom - atTo));
                        corner = NewCorner(math.transform(matrices[Ring(ring)], new float3(position, 0)));
                        crossingAt.Add(key, corner);
                        found.Add(new int4(Ring(ring), side.edge, line, corner));
                    }
                    if (atA < 0)
                        crossing.y = corner;
                    else
                        crossing.x = corner;
                }
                onLine = crossing.x >= 0 && crossing.y >= 0;
                return onLine ? crossing : new int2(Corner(ring, nearest), Corner(ring, nearest));
            }

            // where two lines in the shape cross, strictly inside a piece
            readonly bool LinesCross(float3 a, float3 b, int piece, out float2 q)
            {
                q = default;
                double det = (double)a.x * b.y - (double)a.y * b.x;
                if (math.abs(det) <= 1e-9 * math.length(a.xy) * math.length(b.xy))
                    return false;
                q = (float2)(new double2(-(double)a.z * b.y + (double)a.y * b.z, -(double)a.x * b.z + (double)a.z * b.x) / det);
                var range = pieces[piece].sides;
                var sign  = 0;
                for (int k = range.start; k < range.end; k++)
                {
                    var side = sides[k];
                    var edge = edges[side.edge];
                    float2 from = points[side.backward ? edge.to : edge.from], to = points[side.backward ? edge.from : edge.to];
                    var d = to - from;
                    var cross = d.x * (q.y - from.y) - d.y * (q.x - from.x);
                    var own   = cross > 0 ? 1 : cross < 0 ? -1 : 0;
                    if (own == 0 || (sign != 0 && own != sign))
                        return false;
                    sign = own;
                }
                return true;
            }

            // the corners on the line a step turns a piece round: where it crosses the outline at both ends, and where the lines
            // of the steps before and after it cross it in the piece
            void OnLine(int step, int piece, NativeHashMap<int2, int> qAt, NativeList<int> line)
            {
                line.Clear();
                var turn = turns[step * pieces.Length + piece];
                if (turn.onLine.x) { line.Add(turn.corners.x); line.Add(turn.corners.y); }
                if (turn.onLine.y) { line.Add(turn.corners.z); line.Add(turn.corners.w); }
                if (qAt.TryGetValue(new int2(Ring(step), piece), out var q))
                    line.Add(q);
                if (qAt.TryGetValue(new int2(Ring(step + 1), piece), out q))
                    line.Add(q);
            }

            // a corner on an edge: a point it is cut at (point), or where a line crosses it
            struct OnEdge
            {
                public int      point, corner;
                public float    along;
            }

            // the outline of each piece at each matrix: its points, and where the lines of the steps next to it cross it
            void AddOutlines(NativeHashMap<int3, int> crossingAt)
            {
                var ringCount = closed ? rings - 1 : rings;
                NativeList<OnEdge> onEdge;
                using var _onEdge = onEdge = new NativeList<OnEdge>(16, Allocator.Temp);
                for (int r = 0; r < ringCount; r++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        var start = entries.Length;
                        var range = pieces[p].sides;
                        for (int k = range.start; k < range.end; k++)
                        {
                            var side = sides[k];
                            var edge = edges[side.edge];
                            onEdge.Clear();
                            for (int j = 1; j < edge.pieces; j++)
                                onEdge.Add(new OnEdge { point = edge.Point(j), corner = Find(Corner(r, edge.Point(j))), along = j / (float)edge.pieces });
                            for (int line = 0; line < 2; line++)
                            {
                                if (!crossingAt.TryGetValue(CrossingKey(r, side.edge, line), out var corner))
                                    continue;
                                var travel = line == 0 ? travels[r].c0 : travels[r].c1;
                                float atFrom = Travel(travel, points[edge.from]), atTo = Travel(travel, points[edge.to]);
                                onEdge.Add(new OnEdge { point = -1, corner = Find(corner), along = atFrom / (atFrom - atTo) });
                            }
                            // in order along the edge
                            for (int i = 1; i < onEdge.Length; i++)
                                for (int j = i; j > 0 && onEdge[j - 1].along > onEdge[j].along; j--)
                                    (onEdge[j - 1], onEdge[j]) = (onEdge[j], onEdge[j - 1]);
                            var from = side.backward ? edge.to : edge.from;
                            AddEntry(start, new Entry { corner = Find(Corner(r, from)), point = from, side = k - range.start, along = 0 });
                            for (int i = 0; i < onEdge.Length; i++)
                            {
                                var e = onEdge[side.backward ? onEdge.Length - 1 - i : i];
                                AddEntry(start, new Entry { corner = e.corner, point = e.point, side = k - range.start, along = side.backward ? 1 - e.along : e.along });
                            }
                        }
                        // the last is next to the first
                        if (entries.Length - start > 1 && entries[entries.Length - 1].corner == entries[start].corner)
                        {
                            if (entries[start].point < 0)
                                entries[start] = entries[entries.Length - 1];
                            entries.Length--;
                        }
                        outlines.Add(new Range { start = start, end = entries.Length });
                    }
                }
            }

            // adds a corner to an outline, unless it is the one before it; a point of the shape is kept over a crossing
            void AddEntry(int start, Entry entry)
            {
                if (entries.Length > start && entries[entries.Length - 1].corner == entry.corner)
                {
                    if (entries[entries.Length - 1].point < 0 && entry.point >= 0)
                        entries[entries.Length - 1] = entry;
                    return;
                }
                entries.Add(entry);
            }

            // where in an outline a corner is
            readonly int IndexIn(Range outline, int corner)
            {
                for (int i = outline.start; i < outline.end; i++)
                    if (entries[i].corner == corner)
                        return i - outline.start;
                return -1;
            }

            // Where the crossings of each turn are in the outlines, and the corners on its line in order along it. Where the lines
            // of the steps before and after a matrix cross a piece in the same two corners the shape there is cut by them as
            // one: those steps, and all others joined to them that way, have the corners of all of their lines
            void AddLines(NativeHashMap<int2, int> qAt)
            {
                var last  = rings - 1;
                var count = last * pieces.Length;
                for (int s = 0; s < last; s++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(s, p))
                            continue;
                        var at   = s * pieces.Length + p;
                        var turn = turns[at];
                        turn.corners = new int4(Find(turn.corners.x), Find(turn.corners.y), Find(turn.corners.z), Find(turn.corners.w));
                        Range start = Outline(s, p), end = Outline(s + 1, p);
                        turn.at = new int4(IndexIn(start, turn.corners.x), IndexIn(start, turn.corners.y), IndexIn(end, turn.corners.z), IndexIn(end, turn.corners.w));
                        turns[at] = turn;
                        // not where it should be: built as a step that doesn't turn
                        if (math.any(turn.at < 0))
                            turning[at] = 0;
                    }
                }

                NativeArray<int> group;
                using var _group = group = new NativeArray<int>(count, Allocator.Temp);
                for (int i = 0; i < count; i++)
                    group[i] = i;
                for (int r = 0; r < rings; r++)
                {
                    int before = StepBefore(r), after = StepAfter(r);
                    if ((closed && r == last) || before < 0 || after < 0 || before == after)
                        continue;
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(before, p) || !Turns(after, p))
                            continue;
                        var a = turns[before * pieces.Length + p];
                        var b = turns[after  * pieces.Length + p];
                        if (!a.onLine.y || !b.onLine.x)
                            continue;
                        if ((a.corners.z == b.corners.x && a.corners.w == b.corners.y) || (a.corners.z == b.corners.y && a.corners.w == b.corners.x))
                        {
                            int ra = Root(group, before * pieces.Length + p), rb = Root(group, after * pieces.Length + p);
                            group[math.max(ra, rb)] = math.min(ra, rb);
                        }
                    }
                }

                using var line = new NativeList<int>(8, Allocator.Temp);
                for (int s = 0; s < last; s++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        if (!Turns(s, p))
                            continue;
                        var at        = s * pieces.Length + p;
                        var turn      = turns[at];
                        var root      = Root(group, at);
                        var direction = math.normalizesafe(math.cross(matrices[s].c2.xyz, matrices[s + 1].c2.xyz));
                        turn.along.start = alongLine.Length;
                        for (int o = p; o < count; o += pieces.Length)
                        {
                            if (!Turns(o / pieces.Length, p) || Root(group, o) != root)
                                continue;
                            OnLine(o / pieces.Length, p, qAt, line);
                            for (int i = 0; i < line.Length; i++)
                            {
                                var corner = Find(line[i]);
                                var known  = false;
                                for (int j = turn.along.start; j < alongLine.Length && !known; j++)
                                    known = alongLine[j] == corner;
                                if (known)
                                    continue;
                                alongLine.Add(corner);
                                for (int j = alongLine.Length - 1; j > turn.along.start && math.dot(corners[alongLine[j - 1]], direction) > math.dot(corners[alongLine[j]], direction); j--)
                                    (alongLine[j - 1], alongLine[j]) = (alongLine[j], alongLine[j - 1]);
                            }
                        }
                        turn.along.end = alongLine.Length;
                        turns[at] = turn;
                    }
                }
            }

            static int Root(NativeArray<int> group, int i)
            {
                while (group[i] != i)
                    i = group[i];
                return i;
            }

            // the corners on a turn's line strictly between two of them, from the first to the second
            readonly void Between(in Turn turn, int from, int to, NativeList<int> between)
            {
                between.Clear();
                int a = -1, b = -1;
                for (int i = turn.along.start; i < turn.along.end; i++)
                {
                    if (alongLine[i] == from) a = i;
                    if (alongLine[i] == to)   b = i;
                }
                if (a < 0 || b < 0 || a == b)
                    return;
                if (a < b)
                    for (int i = a + 1; i < b; i++) between.Add(alongLine[i]);
                else
                    for (int i = a - 1; i > b; i--) between.Add(alongLine[i]);
            }

            // The shape at each matrix that a step next to it turns round a line inside it: cut by the lines of the steps on
            // either side, into triangles, each with which side of those lines it is on
            void AddTriangles()
            {
                var ringCount = closed ? rings - 1 : rings;
                trianglesOf.Resize(rings * pieces.Length, NativeArrayOptions.ClearMemory);
                using var cells    = new NativeList<int>(32, Allocator.Temp);
                using var ranges   = new NativeList<int2>(8, Allocator.Temp);   // start, count in cells
                using var chord    = new NativeList<int>(8, Allocator.Temp);
                using var between  = new NativeList<int>(8, Allocator.Temp);
                using var other    = new NativeList<int>(8, Allocator.Temp);
                NativeHashMap<int, int4> lines;
                using var _lines   = lines = new NativeHashMap<int, int4>(32, Allocator.Temp);
                using var flat     = new NativeList<int3>(8, Allocator.Temp);
                for (int r = 0; r < ringCount; r++)
                {
                    for (int p = 0; p < pieces.Length; p++)
                    {
                        var start = triangles.Length;
                        if (IsCut(r, p))
                        {
                            cells.Clear();
                            ranges.Clear();
                            var outline = Outline(r, p);
                            for (int i = outline.start; i < outline.end; i++)
                                cells.Add(entries[i].corner);
                            ranges.Add(new int2(0, outline.Length));

                            int before = StepBefore(r), after = StepAfter(r);
                            var hasBefore = Chord(before, p, false, chord, between);
                            if (hasBefore)
                            {
                                other.Clear();
                                for (int i = 0; i < chord.Length; i++)
                                    other.Add(chord[i]);
                            }
                            var hasAfter = after != before && Chord(after, p, true, chord, between);
                            if (hasBefore && hasAfter && SameEnds(other, chord))
                            {
                                // one line: the corners of both on it
                                MergeChords(other, chord);
                                hasAfter = false;
                            }
                            if (hasBefore)
                                CutBy(cells, ranges, other);
                            if (hasAfter)
                                CutBy(cells, ranges, chord);

                            // the lines each corner is on: sides of the outline, and the lines it is cut by
                            lines.Clear();
                            var nSides = pieces[p].sides.Length;
                            for (int i = outline.start; i < outline.end; i++)
                            {
                                var entry = entries[i];
                                OnLines(lines, entry.corner, new int4(entry.side, entry.point >= 0 && entry.along == 0 ? (entry.side + nSides - 1) % nSides : -1, 0, 0));
                            }
                            for (int i = 0; hasBefore && i < other.Length; i++)
                                OnLines(lines, other[i], new int4(-1, -1, 1, 0));
                            for (int i = 0; hasAfter && i < chord.Length; i++)
                                OnLines(lines, chord[i], new int4(-1, -1, 2, 0));

                            flat.Clear();
                            FlatInside(before, p, false, flat, between);
                            if (after != before)
                                FlatInside(after, p, true, flat, between);

                            var inverse = math.inverse(matrices[Ring(r)]);
                            for (int c = 0; c < ranges.Length; c++)
                                AddCell(cells, ranges[c], inverse, r, p, lines, flat);
                        }
                        trianglesOf[r * pieces.Length + p] = new Range { start = start, end = triangles.Length };
                    }
                }
                if (closed)
                    for (int p = 0; p < pieces.Length; p++)
                        trianglesOf[(rings - 1) * pieces.Length + p] = trianglesOf[p];
            }

            // The line of a step across a piece at its start (or end): from where the outline crosses it to where it crosses it
            // back, with the corners on it in between; false when it doesn't cross the piece there
            readonly bool Chord(int step, int piece, bool atStart, NativeList<int> chord, NativeList<int> between)
            {
                chord.Clear();
                if (!Turns(step, piece))
                    return false;
                var turn = turns[step * pieces.Length + piece];
                if (atStart ? !turn.onLine.x : !turn.onLine.y)
                    return false;
                int from = atStart ? turn.corners.x : turn.corners.z, to = atStart ? turn.corners.y : turn.corners.w;
                if (from == to)
                    return false;
                Between(turn, from, to, between);
                chord.Add(from);
                for (int i = 0; i < between.Length; i++)
                    chord.Add(between[i]);
                chord.Add(to);
                return true;
            }

            static bool SameEnds(NativeList<int> a, NativeList<int> b)
            {
                int a0 = a[0], a1 = a[a.Length - 1], b0 = b[0], b1 = b[b.Length - 1];
                return (a0 == b0 && a1 == b1) || (a0 == b1 && a1 == b0);
            }

            // both lines' corners on the first, in order from its start: each of the second's goes where it is along the first
            readonly void MergeChords(NativeList<int> into, NativeList<int> from)
            {
                var origin    = corners[into[0]];
                var direction = corners[into[into.Length - 1]] - origin;
                for (int i = 1; i + 1 < from.Length; i++)
                {
                    var corner = from[i];
                    var known  = false;
                    for (int j = 0; j < into.Length && !known; j++)
                        known = into[j] == corner;
                    if (known)
                        continue;
                    var along = math.dot(corners[corner] - origin, direction);
                    var at    = into.Length - 1;
                    while (at > 1 && math.dot(corners[into[at - 1]] - origin, direction) > along)
                        at--;
                    into.InsertRangeWithBeginEnd(at, at + 1);
                    into[at] = corner;
                }
            }

            // Cuts the cells along a line through them: where it goes through a corner a cell already has, it is cut from there
            static void CutBy(NativeList<int> cells, NativeList<int2> ranges, NativeList<int> chord)
            {
                var from = 0;
                for (int i = 1; i < chord.Length; i++)
                {
                    if (i + 1 < chord.Length && !OnACell(cells, ranges, chord[i]))
                        continue;
                    CutCell(cells, ranges, chord, from, i);
                    from = i;
                }
            }

            static bool OnACell(NativeList<int> cells, NativeList<int2> ranges, int corner)
            {
                for (int c = 0; c < ranges.Length; c++)
                    for (int i = 0; i < ranges[c].y; i++)
                        if (cells[ranges[c].x + i] == corner)
                            return true;
                return false;
            }

            // cuts the cell that has both ends of a piece of a line (chord[from], chord[to]) on its outline, not next to each other
            static void CutCell(NativeList<int> cells, NativeList<int2> ranges, NativeList<int> chord, int from, int to)
            {
                int u = chord[from], v = chord[to];
                for (int c = 0; c < ranges.Length; c++)
                {
                    var range = ranges[c];
                    int iu = -1, iv = -1;
                    for (int i = 0; i < range.y; i++)
                    {
                        if (cells[range.x + i] == u) iu = i;
                        if (cells[range.x + i] == v) iv = i;
                    }
                    if (iu < 0 || iv < 0)
                        continue;
                    var gap = (iv - iu + range.y) % range.y;
                    if (gap == 1 || gap == range.y - 1)
                        return;
                    // u to v round the cell and back along the line, and v to u round the cell and on along the line
                    var first = cells.Length;
                    for (int i = iu; ; i = (i + 1) % range.y)
                    {
                        cells.Add(cells[range.x + i]);
                        if (i == iv) break;
                    }
                    for (int k = to - 1; k > from; k--)
                        cells.Add(chord[k]);
                    var second = cells.Length;
                    for (int i = iv; ; i = (i + 1) % range.y)
                    {
                        cells.Add(cells[range.x + i]);
                        if (i == iu) break;
                    }
                    for (int k = from + 1; k < to; k++)
                        cells.Add(chord[k]);
                    ranges[c] = new int2(first, second - first);
                    ranges.Add(new int2(second, cells.Length - second));
                    return;
                }
            }

            // adds the lines a corner is on: x, y sides of the outline (-1: none), z which of the lines it is cut by (bits)
            static void OnLines(NativeHashMap<int, int4> lines, int corner, int4 on)
            {
                if (!lines.TryGetValue(corner, out var known))
                {
                    lines.Add(corner, on);
                    return;
                }
                if (on.x >= 0 && known.x != on.x && known.y != on.x)
                {
                    if (known.x < 0) known.x = on.x; else known.y = on.x;
                }
                if (on.y >= 0 && known.x != on.y && known.y != on.y)
                {
                    if (known.x < 0) known.x = on.y; else known.y = on.y;
                }
                known.z |= on.z;
                lines[corner] = known;
            }

            // whether corners are all on one line they are known to be on: a side of the outline, or a line it is cut by
            static bool OnOneLine(NativeHashMap<int, int4> lines, NativeList<int> round, int without)
            {
                var first  = true;
                var common = int4.zero;
                for (int i = 0; i < round.Length; i++)
                {
                    if (i == without)
                        continue;
                    lines.TryGetValue(round[i], out var on);
                    if (first)
                    {
                        common = on;
                        first  = false;
                        continue;
                    }
                    if (common.x >= 0 && common.x != on.x && common.x != on.y) common.x = -1;
                    if (common.y >= 0 && common.y != on.x && common.y != on.y) common.y = -1;
                    common.z &= on.z;
                }
                return common.x >= 0 || common.y >= 0 || common.z != 0;
            }

            // A convex cell of the shape at a matrix into triangles: first those it has to have (flat), then of all ways to cut
            // the rest the one whose thinnest triangle is the least thin, and of those the one whose triangles are the least thin
            // together. Thin: twice the area over the sum of the squared edges. No triangle has its three corners on one line
            // they are known to be on, so a cell with more corners on a side or a line than fit has none of those
            void AddCell(NativeList<int> cells, int2 range, float4x4 inverse, int ring, int piece, NativeHashMap<int, int4> lines, NativeList<int3> flat)
            {
                using var round  = new NativeList<int>(range.y, Allocator.Temp);
                using var flat2D = new NativeList<double2>(range.y, Allocator.Temp);
                for (int i = 0; i < range.y; i++)
                {
                    var corner = cells[range.x + i];
                    if (round.Length > 0 && (round[round.Length - 1] == corner || (i == range.y - 1 && round[0] == corner)))
                        continue;
                    round.Add(corner);
                    flat2D.Add(math.transform(inverse, corners[corner]).xy);
                }
                if (round.Length < 3 || OnOneLine(lines, round, -1))
                    return;
                var sign = Area(flat2D) >= 0 ? 1.0 : -1.0;
                // first the triangles it has to have
                for (var found = true; found && round.Length > 3; )
                {
                    found = false;
                    var n = round.Length;
                    for (int k = 0; k < n && !found; k++)
                    {
                        var three = Key(new int3(round[(k + n - 1) % n], round[k], round[(k + 1) % n]));
                        for (int f = 0; f < flat.Length && !found; f++)
                            found = math.all(Key(flat[f]) == three);
                        if (!found)
                            continue;
                        AddTriangle(new int3(round[(k + n - 1) % n], round[k], round[(k + 1) % n]), (flat2D[(k + n - 1) % n] + flat2D[k] + flat2D[(k + 1) % n]) / 3, ring, piece);
                        round.RemoveAt(k);
                        flat2D.RemoveAt(k);
                    }
                }

                // best[i, j]: the thinnest and the sum of the triangles of corners i to j cut the best way, through: the corner
                // the triangle on the line from i to j has
                var count = round.Length;
                NativeArray<double2> best;
                NativeArray<int> through;
                using var _best    = best    = new NativeArray<double2>(count * count, Allocator.Temp);
                using var _through = through = new NativeArray<int>(count * count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                using var three3   = new NativeList<int>(3, Allocator.Temp);
                for (int i = 0; i + 1 < count; i++)
                    best[i * count + i + 1] = new double2(double.PositiveInfinity, 0);
                for (int gap = 2; gap < count; gap++)
                {
                    for (int i = 0; i + gap < count; i++)
                    {
                        var j      = i + gap;
                        var chosen = new double2(double.NegativeInfinity, 0);
                        var at     = -1;
                        for (int k = i + 1; k < j; k++)
                        {
                            double2 left = best[i * count + k], right = best[k * count + j];
                            if (double.IsNegativeInfinity(left.x) || double.IsNegativeInfinity(right.x))
                                continue;
                            three3.Clear();
                            three3.Add(round[i]);
                            three3.Add(round[k]);
                            three3.Add(round[j]);
                            if (OnOneLine(lines, three3, -1))
                                continue;
                            double2 a = flat2D[i], b = flat2D[k], c = flat2D[j];
                            var twice = sign * Cross(b - a, c - b);
                            if (!(twice > 0))
                                continue;
                            var shape     = twice / (math.lengthsq(b - a) + math.lengthsq(c - b) + math.lengthsq(a - c));
                            var candidate = new double2(math.min(shape, math.min(left.x, right.x)), shape + left.y + right.y);
                            if (candidate.x > chosen.x || (candidate.x == chosen.x && candidate.y > chosen.y))
                            {
                                chosen = candidate;
                                at     = k;
                            }
                        }
                        best[i * count + j]    = chosen;
                        through[i * count + j] = at;
                    }
                }
                if (through[count - 1] < 0)
                    return;
                using var open = new NativeList<int2>(count, Allocator.Temp);
                open.Add(new int2(0, count - 1));
                while (open.Length > 0)
                {
                    var span = open[open.Length - 1];
                    open.RemoveAt(open.Length - 1);
                    if (span.y - span.x < 2)
                        continue;
                    var k = through[span.x * count + span.y];
                    AddTriangle(new int3(round[span.x], round[k], round[span.y]), (flat2D[span.x] + flat2D[k] + flat2D[span.y]) / 3, ring, piece);
                    open.Add(new int2(span.x, k));
                    open.Add(new int2(k, span.y));
                }
            }

            static double Cross(double2 a, double2 b) { return a.x * b.y - a.y * b.x; }

            static double Area(NativeList<double2> round)
            {
                var twice = 0.0;
                for (int i = 0; i < round.Length; i++)
                    twice += Cross(round[i], round[(i + 1) % round.Length]);
                return twice * 0.5;
            }

            // A triangle of the shape at a matrix, with whether it is in front of the line of the step before it (1) and of the
            // step after it (2): whether the step moves it forward. middle: where its middle is in the shape
            void AddTriangle(int3 triangle, double2 middle, int ring, int piece)
            {
                var flags = 0;
                if (Turns(StepBefore(ring), piece) && Travel(travels[ring].c0, (float2)middle) > 0)
                    flags |= 1;
                if (Turns(StepAfter(ring), piece) && Travel(travels[ring].c1, (float2)middle) > 0)
                    flags |= 2;
                triangles.Add(new int4(triangle, flags));
            }

            // Gives each step of each piece its middle, or a step that turns it round a line two. A step next to the shape cut
            // into triangles at a matrix has its own; others the one the step before it has, when it can have it too, else
            // the middle of the piece at the furthest matrix ahead that all steps up to it can have, else one of their own.
            // Only steps of the same segment of the path (from one matrix of segmentStarts to the next) share a middle, but
            // for the middle of the piece at the matrix between two: one segment changed doesn't change the middles, and so
            // the brushes, of others. A segment starts with the middle at its first matrix, as the path does.
            // The middles are what fixes a twisted segment: its pieces are cut lengthwise, along the path from the middle
            // to the shape's corners, so its brushes stay convex and don't twist. Only the path itself cuts a segment
            // across into steps (its curves); a twist never adds steps. Cut per segment, a path has more brushes than with
            // middles shared along the whole path; that is expected, and no reason to share them.
            void AddMiddles(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segmentStarts)
            {
                var last = rings - 1;
                middles.Resize(last * pieces.Length, NativeArrayOptions.ClearMemory);
                using var band = new NativeList<BandTriangle>(32, Allocator.Temp);
                for (int p = 0; p < pieces.Length; p++)
                {
                    var shape = new float3(Middle(in vertices, pieces[p].vertices), 0);
                    int start = -1, end = -1;
                    if (pieces[p].sides.Length >= 3)
                    {
                        if (!IsCut(0, p))
                            start = NewCorner(math.transform(matrices[0], shape));
                        if (closed)
                            end = start;
                        else if (!IsCut(last, p))
                            end = NewCorner(math.transform(matrices[last], shape));
                    }
                    caps.Add(new int2(start, end));
                    if (pieces[p].sides.Length < 3)
                        continue;

                    // the matrix middle is the middle of the piece at, else -1
                    var middle     = start;
                    var middleAt   = start >= 0 ? 0 : -1;
                    var next       = 0;
                    var segmentEnd = SegmentEnd(in segmentStarts, ref next, 0);
                    for (int s = 0, until = kMostSteps; s < last; s++)
                    {
                        if (s == segmentEnd)
                        {
                            // the same corner as the steps before have, when theirs is there
                            if (middleAt != s)
                                middle = IsCut(s, p) ? -1 : NewCorner(math.transform(matrices[s], shape));
                            middleAt   = middle >= 0 ? s : -1;
                            until      = s + kMostSteps;
                            segmentEnd = SegmentEnd(in segmentStarts, ref next, s);
                        }
                        var at = s * pieces.Length + p;
                        if (Turns(s, p))
                        {
                            middles[at] = new int2(PartMiddle(s, p, 0), PartMiddle(s, p, 1));
                            middle   = -1;
                            middleAt = -1;
                            continue;
                        }
                        var own = Halfway(s, shape);
                        if (IsCut(s, p) || IsCut(s + 1, p))
                        {
                            middle   = NewCorner(own);
                            middleAt = -1;
                            until    = s + kMostSteps;
                        } else if (middle < 0 || s >= until || !CanHave(p, s, own, corners[middle], band))
                        {
                            middle   = -1;
                            middleAt = -1;
                            for (int ahead = math.min(segmentEnd, s + kMostSteps); ahead > s && middle < 0; ahead--)
                            {
                                var all = true;
                                for (int b = s; b < ahead && all; b++)
                                    all = !Turns(b, p) && !IsCut(b, p) && !IsCut(b + 1, p);
                                if (!all || (ahead == last && end < 0))
                                    continue;
                                var there = ahead == last ? corners[end] : math.transform(matrices[ahead], shape);
                                for (int b = s; b < ahead && all; b++)
                                    all = CanHave(p, b, Halfway(b, shape), there, band);
                                if (!all)
                                    continue;
                                middle   = ahead == last ? end : NewCorner(there);
                                middleAt = ahead;
                                until    = ahead + kMostSteps;
                            }
                            if (middle < 0)
                            {
                                middle = NewCorner(own);
                                until  = s + kMostSteps;
                            }
                        }
                        middles[at] = new int2(middle, -1);
                    }
                }
            }

            // the first matrix after at that a segment of the path starts at, else the last; next: where segmentStarts is read
            readonly int SegmentEnd(in UnsafeList<int> segmentStarts, ref int next, int at)
            {
                while (segmentStarts.IsCreated && next < segmentStarts.Length && segmentStarts[next] <= at)
                    next++;
                return segmentStarts.IsCreated && next < segmentStarts.Length ? math.min(rings - 1, segmentStarts[next]) : rings - 1;
            }

            // halfway a step, the middle of the shape there
            readonly float3 Halfway(int step, float3 shape)
            {
                return (math.transform(matrices[step], shape) + math.transform(matrices[step + 1], shape)) * 0.5f;
            }

            // The middle of the part of a step that is in front of the line it turns a piece round (0), or behind it: halfway
            // between the middles of that part of the shape at the step's two ends
            int PartMiddle(int step, int piece, int part)
            {
                var turn = turns[step * pieces.Length + piece];
                var atStart = Centroid(Ring(step),     piece, 2, part == 0, turn.onLine.x ? -1 : turn.corners.x);
                var atEnd   = Centroid(Ring(step + 1), piece, 1, part == 0, turn.onLine.y ? -1 : turn.corners.z);
                return NewCorner((atStart + atEnd) * 0.5f);
            }

            // the middle of the corners of the triangles of the shape at a matrix on one side of a line, or else a corner
            readonly float3 Centroid(int ring, int piece, int flag, bool inFront, int otherwise)
            {
                var range = trianglesOf[ring * pieces.Length + piece];
                var sum   = float3.zero;
                var found = 0;
                for (int t = range.start; t < range.end; t++)
                {
                    var triangle = triangles[t];
                    if (((triangle.w & flag) != 0) != inFront)
                        continue;
                    sum   += corners[triangle.x] + corners[triangle.y] + corners[triangle.z];
                    found += 3;
                }
                if (found > 0)
                    return sum / found;
                if (otherwise >= 0)
                    return corners[otherwise];
                // the whole piece is on the other side: where the line crosses it
                var outline = Outline(ring, piece);
                for (int i = outline.start; i < outline.end; i++)
                    sum += corners[entries[i].corner];
                return sum / math.max(1, outline.Length);
            }

            // Whether a step of a piece can have a middle: all its tetrahedra are the way round they are from its own,
            // wherever on the CSG's grid their corners go
            readonly bool CanHave(int piece, int step, float3 own, float3 middle, NativeList<BandTriangle> band)
            {
                band.Clear();
                Band(step, piece, middle, middle, band);
                for (int i = 0; i < band.Length; i++)
                {
                    var triangle = band[i].corners;
                    if (!HasInside(middle, triangle))
                        continue;
                    var way = WayRound(own, triangle);
                    if (way == 0 || WayRound(middle, triangle) != way)
                        return false;
                }
                return true;
            }

            // The band round a piece from its outline at a step's start to its outline at the end, in triangles: between rungs
            // from a corner of the one to a corner of the other. The points of the shape are rungs, and where the step turns
            // the piece round a line, where the outline crosses that line at both ends; triangles along that line are cut
            // at every corner on it, as the shape is at those matrices. front, back: the middles of the parts in front of
            // that line and behind it, or of the step
            readonly void Band(int step, int piece, float3 front, float3 back, NativeList<BandTriangle> band)
            {
                Range from = Outline(step, piece), to = Outline(step + 1, piece);
                int nFrom = from.Length, nTo = to.Length;
                var two  = Turns(step, piece);
                var turn = two ? turns[step * pieces.Length + piece] : default;

                using var endOf = new NativeHashMap<int, int>(nTo, Allocator.Temp);
                for (int j = 0; j < nTo; j++)
                    if (entries[to.start + j].point >= 0)
                        endOf.TryAdd(entries[to.start + j].point, j);

                // the first rung, and where every other one is counted from
                int2 first;
                if (two)
                    first = turn.at.xz;
                else
                {
                    first = int2.zero;
                    for (int i = 0; i < nFrom; i++)
                    {
                        if (entries[from.start + i].point >= 0 && endOf.TryGetValue(entries[from.start + i].point, out var j))
                        {
                            first = new int2(i, j);
                            break;
                        }
                    }
                }
                // where the outline comes back in front of the line
                var second = two ? new int2((turn.at.y - first.x + nFrom) % nFrom, (turn.at.w - first.y + nTo) % nTo) : new int2(-1, -1);

                using var rungs = new NativeList<int2>(nFrom + 2, Allocator.Temp);
                rungs.Add(int2.zero);
                var behind = -1;
                var placed = !two;
                if (two && second.x == 0)
                {
                    behind = rungs.Length;
                    rungs.Add(second);
                    placed = true;
                }
                for (int i = 1; i < nFrom; i++)
                {
                    if (!placed && i >= second.x)
                    {
                        behind = rungs.Length;
                        rungs.Add(second);
                        placed = true;
                        if (i == second.x)
                            continue;
                    }
                    var entry = entries[from.start + (first.x + i) % nFrom];
                    if (entry.point < 0 || !endOf.TryGetValue(entry.point, out var end))
                        continue;
                    var j     = (end - first.y + nTo) % nTo;
                    var last  = rungs[rungs.Length - 1];
                    var bound = placed ? nTo : second.y;
                    if (i > last.x && j > last.y && j < bound)
                        rungs.Add(new int2(i, j));
                }
                if (!placed)
                {
                    behind = rungs.Length;
                    rungs.Add(second);
                }
                rungs.Add(new int2(nFrom, nTo));

                var firstTriangle = band.Length;
                for (int k = 0; k + 1 < rungs.Length; k++)
                {
                    // going round from where the outline crosses the line to where it crosses it back is behind it
                    var part = two && k < behind ? 1 : 0;
                    var flat = int2.zero;
                    if (two && turn.onLine.x && turn.onLine.y)
                        flat = new int2(k == 0 || k == behind ? RungPlane(step, piece, turn, k == 0 ? 0 : 1) : 0,
                                        k + 1 == behind || k + 2 == rungs.Length ? RungPlane(step, piece, turn, k + 2 == rungs.Length ? 0 : 1) : 0);
                    Stitch(piece, from, to, first, rungs[k], rungs[k + 1], flat, part, part == 0 ? front : back, band);
                }

                if (!two || !turn.onLine.x || !turn.onLine.y)
                    return;
                // cut along the line at the corners on it
                using var between = new NativeList<int>(8, Allocator.Temp);
                for (int rung = 0; rung < 2; rung++)
                {
                    int a = rung == 0 ? turn.corners.x : turn.corners.y, b = rung == 0 ? turn.corners.z : turn.corners.w;
                    if (a == b)
                        continue;
                    Between(turn, a, b, between);
                    if (between.Length == 0)
                        continue;
                    for (int t = firstTriangle, end = band.Length; t < end; t++)
                    {
                        var triangle = band[t];
                        var c  = triangle.corners;
                        var ia = c.x == a ? 0 : c.y == a ? 1 : c.z == a ? 2 : -1;
                        var ib = c.x == b ? 0 : c.y == b ? 1 : c.z == b ? 2 : -1;
                        if (ia < 0 || ib < 0)
                            continue;
                        var apex      = c[3 - ia - ib];
                        var apexStart = ((triangle.atStart >> (3 - ia - ib)) & 1) != 0 ? 4 : 0;
                        // the same way round as the triangle: a, b, apex or b, a, apex
                        var forward   = ib == (ia + 1) % 3;
                        var previous  = a;
                        for (int i = 0; i <= between.Length; i++)
                        {
                            var next = i < between.Length ? between[i] : b;
                            var part = triangle;
                            part.corners = forward ? new int3(previous, next, apex) : new int3(next, previous, apex);
                            part.atStart = (previous == a ? (forward ? 1 : 2) : 0) | apexStart;
                            if (i == 0)
                                band[t] = part;
                            else
                                band.Add(part);
                            previous = next;
                        }
                    }
                }
            }

            // A triangle next to a rung on the line a step turns a piece round is flat in the plane of one of the step's ends: that
            // line is in both. It goes along the outline at the end (2) when the rung's corner at the end is inside the shape at
            // the start, along the start (1) when that at the start is inside the shape at the end; else either (3). A rung that
            // is one corner has none (0)
            readonly int Flat(in Turn turn, int rung)
            {
                int start = rung == 0 ? turn.corners.x : turn.corners.y, end = rung == 0 ? turn.corners.z : turn.corners.w;
                if (start == end)
                    return 0;
                int x = AlongIndex(turn, turn.corners.x), y = AlongIndex(turn, turn.corners.y);
                int z = AlongIndex(turn, turn.corners.z), w = AlongIndex(turn, turn.corners.w);
                int atStart = AlongIndex(turn, start), atEnd = AlongIndex(turn, end);
                if (atEnd > math.min(x, y) && atEnd < math.max(x, y))
                    return 2;
                if (atStart > math.min(z, w) && atStart < math.max(z, w))
                    return 1;
                return 3;
            }

            // Which end the triangles next to a rung on the line go along (Flat). On a cut between two pieces both have them,
            // the same: along the end
            readonly int RungPlane(int step, int piece, in Turn turn, int rung)
            {
                int start = rung == 0 ? turn.at.x : turn.at.y, end = rung == 0 ? turn.at.z : turn.at.w;
                Entry a = entries[Outline(step, piece).start + start], b = entries[Outline(step + 1, piece).start + end];
                if (a.corner == b.corner)
                    return 0;
                var range = pieces[piece].sides;
                if (a.point < 0 && b.point < 0 && a.side == b.side && edges[sides[range.start + a.side].edge].shared)
                    return 2;
                return Flat(turn, rung);
            }

            // whether a corner is on the line strictly between two others
            readonly bool IsBetween(in Turn turn, int corner, int from, int to)
            {
                int at = AlongIndex(turn, corner), a = AlongIndex(turn, from), b = AlongIndex(turn, to);
                return at > math.min(a, b) && at < math.max(a, b);
            }

            // The triangles next to the rungs on the line a step turns a piece round that are flat in the plane of one of its ends
            // (atStart) and inside the piece there: the shape there is cut into them, so that the part of the step that has
            // them has them twice, the one way round and the other, and they are none of its faces (Split)
            readonly void FlatInside(int step, int piece, bool atStart, NativeList<int3> flat, NativeList<int> between)
            {
                if (!Turns(step, piece))
                    return;
                var turn = turns[step * pieces.Length + piece];
                if (!turn.onLine.x || !turn.onLine.y)
                    return;
                var outline = Outline(atStart ? step : step + 1, piece);
                for (int rung = 0; rung < 2; rung++)
                {
                    if (RungPlane(step, piece, turn, rung) != (atStart ? 1 : 2))
                        continue;
                    int here  = atStart ? (rung == 0 ? turn.corners.x : turn.corners.y) : (rung == 0 ? turn.corners.z : turn.corners.w);
                    int there = atStart ? (rung == 0 ? turn.corners.z : turn.corners.w) : (rung == 0 ? turn.corners.x : turn.corners.y);
                    if (!(atStart ? IsBetween(turn, there, turn.corners.x, turn.corners.y) : IsBetween(turn, there, turn.corners.z, turn.corners.w)))
                        continue;
                    var at = atStart ? (rung == 0 ? turn.at.x : turn.at.y) : (rung == 0 ? turn.at.z : turn.at.w);
                    var n  = outline.Length;
                    Between(turn, here, there, between);
                    for (int side = 0; side < 2; side++)
                    {
                        var corner   = entries[outline.start + (side == 0 ? at + n - 1 : at + 1) % n].corner;
                        var previous = here;
                        for (int i = 0; i <= between.Length; i++)
                        {
                            var next = i < between.Length ? between[i] : there;
                            flat.Add(new int3(corner, previous, next));
                            previous = next;
                        }
                    }
                }
            }

            readonly int AlongIndex(in Turn turn, int corner)
            {
                for (int i = turn.along.start; i < turn.along.end; i++)
                    if (alongLine[i] == corner)
                        return i;
                return -1;
            }

            // a corner of an outline in a stretch of it: on which side, and how far round from where the stretch starts
            struct Round
            {
                public int      corner, side;
                public float    key;
            }

            // The triangles from one rung to the next (counted from first), going round both outlines in order. Between two
            // corners at each end, the diagonal that folds out seen from the middle; a cut between pieces always the same one.
            // Along one side the edge's own way round, so that both pieces of a cut between them have the same triangles.
            // flat: at the first rung and the last (x, y), which end the triangle next to it is to go along (Flat), 0 for a rung
            // that isn't on the line
            readonly void Stitch(int piece, Range from, Range to, int2 first, int2 rung, int2 next, int2 flat, int part, float3 middle, NativeList<BandTriangle> band)
            {
                int countA = next.x - rung.x, countB = next.y - rung.y;
                var range  = pieces[piece].sides;
                var origin = entries[from.start + (first.x + rung.x) % from.Length].side;
                using var a     = new NativeList<Round>(countA + 1, Allocator.Temp);
                using var b     = new NativeList<Round>(countB + 1, Allocator.Temp);
                using var moves = new NativeList<bool>(countA + countB, Allocator.Temp);   // along the outline at the start
                Collect(from, first.x + rung.x, countA, origin, range.Length, a);
                Collect(to,   first.y + rung.y, countB, origin, range.Length, b);
                var oneSide = true;
                for (int i = 0; i <= countA; i++) oneSide &= a[i].key >= 0 && a[i].key <= 1;
                for (int j = 0; j <= countB; j++) oneSide &= b[j].key >= 0 && b[j].key <= 1;
                var backward = oneSide && sides[range.start + origin].backward;
                if (backward)
                {
                    Reverse(a);
                    Reverse(b);
                    flat = flat.yx;
                }

                if (countA == 1 && countB == 1)
                {
                    int p0 = a[0].corner, q0 = a[1].corner, p1 = b[0].corner, q1 = b[1].corner;
                    bool fromQ;
                    if (oneSide && sides[range.start + origin].vertex.cut)
                        fromQ = false;
                    else
                        fromQ = math.abs(Volume(middle, p0, q0, p1) + Volume(middle, q0, q1, p1)) > math.abs(Volume(middle, p0, q0, q1) + Volume(middle, p0, q1, p1));
                    moves.Add(fromQ);
                    moves.Add(!fromQ);
                } else
                {
                    for (int ia = 0, ib = 0; ia < countA || ib < countB; )
                    {
                        var alongA = ib == countB || (ia < countA && a[ia + 1].key <= b[ib + 1].key);
                        moves.Add(alongA);
                        if (alongA) ia++; else ib++;
                    }
                }
                // a rung that is one corner, which is at both ends, has the same: a triangle from it along one end and then
                // another would have three corners on one side
                Force(moves, true,  flat.x != 0 ? flat.x : a[0].corner == b[0].corner ? 3 : 0);
                Force(moves, false, flat.y != 0 ? flat.y : a[countA].corner == b[countB].corner ? 3 : 0);

                for (int k = 0, ia = 0, ib = 0; k < moves.Length; k++)
                {
                    if (moves[k])
                    {
                        var side = range.start + (oneSide ? origin : a[ia].side);
                        Emit(band, new int3(a[ia].corner, a[ia + 1].corner, b[ib].corner), 0b011, side, part, backward);
                        ia++;
                    } else
                    {
                        var side = range.start + (oneSide ? origin : b[ib].side);
                        Emit(band, new int3(a[ia].corner, b[ib + 1].corner, b[ib].corner), 0b001, side, part, backward);
                        ib++;
                    }
                }
            }

            // At a rung on the line (way not 0), makes the first (or last) triangle go along the outline at the start (way 1),
            // at the end (2) or either (3). The corner of the rung it doesn't go along from is in the plane of the other end, so
            // the next triangle goes along the other way: a second one along there from that corner would be flat in it too. Any
            // order of going along the two gives the triangles between them
            static void Force(NativeList<bool> moves, bool atFirst, int way)
            {
                if (way == 0 || moves.Length < 2)
                    return;
                var at   = atFirst ? 0 : moves.Length - 1;
                var step = atFirst ? 1 : -1;
                if (way != 3)
                    Move(moves, at, step, way == 1);
                Move(moves, at + step, step, !moves[at]);
            }

            // Moves the first move of the wanted kind from at on (going step) to at, keeping the order of the others
            static void Move(NativeList<bool> moves, int at, int step, bool want)
            {
                if (moves[at] == want)
                    return;
                for (int k = at + step; k >= 0 && k < moves.Length; k += step)
                {
                    if (moves[k] != want)
                        continue;
                    for (int j = k; j != at; j -= step)
                        moves[j] = moves[j - step];
                    moves[at] = want;
                    return;
                }
            }

            // count + 1 corners of an outline from one, each with how many sides round from origin it is (key)
            readonly void Collect(Range outline, int start, int count, int origin, int nSides, NativeList<Round> list)
            {
                var n      = outline.Length;
                var side   = entries[outline.start + start % n].side;
                var offset = (side - origin + nSides) % nSides;
                if (offset > nSides / 2)
                    offset -= nSides;
                for (int i = 0; i <= count; i++)
                {
                    var entry = entries[outline.start + (start + i) % n];
                    offset += (entry.side - side + nSides) % nSides;
                    side    = entry.side;
                    list.Add(new Round { corner = entry.corner, side = entry.side, key = offset + entry.along });
                }
            }

            // the other way round, how far from the end
            static void Reverse(NativeList<Round> list)
            {
                for (int i = 0, j = list.Length - 1; i < j; i++, j--)
                    (list[i], list[j]) = (list[j], list[i]);
                for (int i = 0; i < list.Length; i++)
                {
                    var round = list[i];
                    round.key = 1 - round.key;
                    list[i] = round;
                }
            }

            // flip: the other way round, as it is from a stretch gone round backward
            static void Emit(NativeList<BandTriangle> band, int3 corners, int atStart, int side, int part, bool flip)
            {
                if (corners.x == corners.y || corners.y == corners.z || corners.x == corners.z)
                    return;
                if (flip)
                {
                    corners = corners.xzy;
                    atStart = (atStart & 1) | ((atStart & 2) << 1) | ((atStart & 4) >> 1);
                }
                band.Add(new BandTriangle { corners = corners, atStart = atStart, side = side, part = part });
            }

            /// <summary>A copy that shares all Create made, with its own lists for the brushes of a step (Split, Build): steps
            /// of copies are built at the same time. Only its own lists are let go (DisposeStep)</summary>
            public readonly TwistedPath ForStep(Allocator allocator)
            {
                var copy = this;
                copy.tetrahedra = new UnsafeList<Tetrahedron>(64, allocator);
                copy.members    = new UnsafeList<int>(64, allocator);
                copy.brushes    = new UnsafeList<int3>(16, allocator);
                return copy;
            }

            public void DisposeStep()
            {
                if (tetrahedra.IsCreated) tetrahedra.Dispose();
                if (members.IsCreated)    members.Dispose();
                if (brushes.IsCreated)    brushes.Dispose();
            }

            /// <summary>Finds the brushes of the step from a matrix of the path to the next, and returns how many it has</summary>
            public int Split(int step)
            {
                tetrahedra.Clear();
                members.Clear();
                brushes.Clear();
                var last = rings - 1;
                using var band    = new NativeList<BandTriangle>(64, Allocator.Temp);
                using var between = new NativeList<int>(8, Allocator.Temp);
                for (int p = 0; p < pieces.Length; p++)
                {
                    var range = pieces[p].sides;
                    if (range.Length < 3)
                        continue;
                    var inside = new Surface { of = FaceOf.Inside, side = range.start };
                    if (!IsCut(step, p))
                        AddRing(step, p, inside);

                    var two     = Turns(step, p);
                    var middle  = middles[step * pieces.Length + p];
                    band.Clear();
                    var front = corners[middle.x];
                    Band(step, p, front, two ? corners[middle.y] : front, band);
                    for (int part = 0; part < (two ? 2 : 1); part++)
                    {
                        var first = tetrahedra.Length;
                        var apex  = part == 0 ? middle.x : middle.y;
                        for (int t = 0; t < band.Length; t++)
                        {
                            if (band[t].part != part)
                                continue;
                            AddCone(apex, band[t].corners, new Surface { of = FaceOf.Side, side = band[t].side }, inside);
                            CapOf(step, p, apex, band[t]);
                        }
                        for (int end = 0; end < 2; end++)
                        {
                            var ring = step + end;
                            if (!IsCut(ring, p))
                                continue;
                            var of      = !closed && ring == 0 ? FaceOf.Start : !closed && ring == last ? FaceOf.End : FaceOf.Inside;
                            var cells   = trianglesOf[Ring(ring) * pieces.Length + p];
                            var flag    = end == 0 ? 2 : 1;
                            for (int t = cells.start; t < cells.end; t++)
                            {
                                if (two && ((triangles[t].w & flag) != 0) != (part == 0))
                                    continue;
                                // the band goes round the outline at the start the way the shape there does: there the other way
                                AddCone(apex, end == 0 ? triangles[t].xzy : triangles[t].xyz, new Surface { of = of, side = range.start }, inside);
                            }
                        }
                        if (two)
                            AddMeeting(step, p, part, apex, inside, between);
                        Cancel(first);
                        Group(first, tetrahedra.Length);
                    }

                    if (step + 2 == rings && !IsCut(step + 1, p))
                        AddRing(step + 1, p, inside);
                }
                return brushes.Length;
            }

            // Where the line misses the piece at one end of a step, the parts in front of it and behind it meet in triangles
            // from the corner nearest to it there to the line at the other end: for each part the way round the band is
            void AddMeeting(int step, int piece, int part, int apex, Surface inside, NativeList<int> between)
            {
                var turn = turns[step * pieces.Length + piece];
                if (turn.onLine.x == turn.onLine.y)
                    return;
                int corner = turn.onLine.x ? turn.corners.z : turn.corners.x;
                int from   = turn.onLine.x ? turn.corners.x : turn.corners.z;
                int to     = turn.onLine.x ? turn.corners.y : turn.corners.w;
                if (from == to)
                    return;
                Between(turn, from, to, between);
                var previous = from;
                for (int i = 0; i <= between.Length; i++)
                {
                    var next = i < between.Length ? between[i] : to;
                    AddCone(apex, (part == 1) == turn.onLine.x ? new int3(corner, next, previous) : new int3(corner, previous, next), inside, inside);
                    previous = next;
                }
            }

            // a triangle a part has twice, the one way round and the other, is none of its faces
            void Cancel(int first)
            {
                var n = tetrahedra.Length - first;
                using var at   = new NativeHashMap<int3, int>(n, Allocator.Temp);
                NativeArray<bool> gone;
                using var _gone = gone = new NativeArray<bool>(n, Allocator.Temp);
                var any = false;
                for (int t = 0; t < n; t++)
                {
                    var key = Key(tetrahedra[first + t].corners.yzw);
                    if (at.TryGetValue(key, out var other))
                    {
                        gone[other] = gone[t] = any = true;
                        at.Remove(key);
                    } else
                        at.Add(key, t);
                }
                if (!any)
                    return;
                var writeIndex = first;
                for (int t = 0; t < n; t++)
                    if (!gone[t])
                        tetrahedra[writeIndex++] = tetrahedra[first + t];
                tetrahedra.Length = writeIndex;
            }

            void AddCone(int apex, int3 triangle, Surface surface, Surface inside)
            {
                if (apex < 0)
                    return;
                tetrahedra.Add(new Tetrahedron { corners = new int4(apex, triangle), outer = 0, cap = -1, surface = surface, inside = inside });
            }

            // A step whose middle is that of the start or the end of the path: its faces from there to the outline at that end
            // are the start or the end
            void CapOf(int step, int piece, int apex, BandTriangle triangle)
            {
                var cap  = caps[piece];
                var last = rings - 1;
                FaceOf of;
                int atEnd;
                if (apex == cap.x && step == 0 && !closed)
                {
                    of = FaceOf.Start;
                    atEnd = ~triangle.atStart & 7;
                } else if (apex == cap.y && step + 1 == last && !closed)
                {
                    of = FaceOf.End;
                    atEnd = triangle.atStart & 7;
                } else
                    return;
                // the face without the one corner that isn't at that end
                if (math.countbits(atEnd) != 1)
                    return;
                var tetrahedron = tetrahedra[tetrahedra.Length - 1];
                tetrahedron.cap = 1 + math.tzcnt(atEnd);
                tetrahedron.capSurface = new Surface { of = of, side = tetrahedron.inside.side };
                tetrahedra[tetrahedra.Length - 1] = tetrahedron;
            }

            // The tetrahedra round a matrix of the path, between the middles of the steps before and after it, for each part of
            // the outline there; at the start or the end of the path, from its middle there
            void AddRing(int ring, int piece, Surface inside)
            {
                var last   = rings - 1;
                var cap    = caps[piece];
                var before = ring == 0 ? cap.x : middles[(ring - 1) * pieces.Length + piece].x;
                var after  = ring == last ? cap.y : middles[ring * pieces.Length + piece].x;
                if (before < 0 || after < 0 || before == after)
                    return;
                var first   = tetrahedra.Length;
                var outline = Outline(ring, piece);
                for (int i = outline.start; i < outline.end; i++)
                {
                    var next = i + 1 < outline.end ? i + 1 : outline.start;
                    var tetrahedron = new Tetrahedron
                    {
                        corners = new int4(before, after, entries[i].corner, entries[next].corner),
                        outer   = -1,
                        cap     = closed ? -1 : ring == 0 ? 1 : ring == last ? 0 : -1,
                        capSurface = new Surface { of = ring == 0 ? FaceOf.Start : FaceOf.End, side = inside.side },
                        inside  = inside
                    };
                    tetrahedra.Add(tetrahedron);
                }
                Group(first, tetrahedra.Length);
            }

            // the triangle of a tetrahedron without one of its corners: with that corner the three are the same way round as
            // the tetrahedron, whichever it is
            static int3 Face(int4 corners, int without)
            {
                return without == 0 ? corners.ywz : without == 1 ? corners.xzw : without == 2 ? corners.xwy : corners.xyz;
            }

            static int3 Key(int3 face)
            {
                var low  = math.min(face.x, math.min(face.y, face.z));
                var high = math.max(face.x, math.max(face.y, face.z));
                return new int3(low, face.x + face.y + face.z - low - high, high);
            }

            // Puts tetrahedra into brushes: each with as many next to it as are convex together, wherever on the CSG's grid their
            // corners go. One so flat that only the grid has it one way round or the other is built both ways: there one of
            // the two has an inside, and the other is nothing
            void Group(int first, int end)
            {
                var n = end - first;
                if (n == 0)
                    return;
                NativeArray<bool> assigned;
                using var _assigned = assigned = new NativeArray<bool>(n, Allocator.Temp);
                NativeHashMap<int3, int2> neighbors;
                using var _neighbors = neighbors = new NativeHashMap<int3, int2>(n * 4, Allocator.Temp);
                for (int t = 0; t < n; t++)
                {
                    var c = tetrahedra[first + t].corners;
                    for (int f = 0; f < 4; f++)
                    {
                        var key = Key(Face(c, f));
                        if (neighbors.TryGetValue(key, out var of))
                        {
                            if (of.y < 0)
                                neighbors[key] = new int2(of.x, t);
                        } else
                            neighbors.Add(key, new int2(t, -1));
                    }
                }
                using var faces = new NativeList<int3>(32, Allocator.Temp);
                using var own   = new NativeList<int>(32, Allocator.Temp);
                using var queue = new NativeList<int>(32, Allocator.Temp);
                for (int t = 0; t < n; t++)
                {
                    if (assigned[t])
                        continue;
                    assigned[t] = true;
                    var c = tetrahedra[first + t].corners;
                    if (!HasInside(c))
                        continue;
                    var way   = WayRound(c);
                    var start = members.Length;
                    members.Add(first + t);
                    if (way == 0)
                    {
                        brushes.Add(new int3(start, 1, 0));
                        members.Add(first + t);
                        brushes.Add(new int3(start + 1, 1, 1));
                        continue;
                    }
                    faces.Clear();
                    own.Clear();
                    queue.Clear();
                    for (int f = 0; f < 4; f++)
                    {
                        faces.Add(Face(c, f));
                        own.Add(c[f]);
                        Enqueue(neighbors, Face(c, f), t, queue);
                    }
                    for (int q = 0; q < queue.Length; q++)
                    {
                        var o = queue[q];
                        if (assigned[o])
                            continue;
                        var oc = tetrahedra[first + o].corners;
                        if (!HasInside(oc) || WayRound(oc) != way || !Joins(faces, own, oc, way))
                            continue;
                        assigned[o] = true;
                        members.Add(first + o);
                        for (int f = 0; f < 4; f++)
                        {
                            var face = Face(oc, f);
                            var at   = FaceAt(faces, Key(face));
                            if (at >= 0)
                                faces.RemoveAtSwapBack(at);
                            else
                            {
                                faces.Add(face);
                                Enqueue(neighbors, face, o, queue);
                            }
                            if (own.IndexOf(oc[f]) < 0)
                                own.Add(oc[f]);
                        }
                    }
                    brushes.Add(new int3(start, members.Length - start, 0));
                }
            }

            static void Enqueue(NativeHashMap<int3, int2> neighbors, int3 face, int of, NativeList<int> queue)
            {
                if (!neighbors.TryGetValue(Key(face), out var both))
                    return;
                var other = both.x == of ? both.y : both.x;
                if (other >= 0)
                    queue.Add(other);
            }

            static int FaceAt(NativeList<int3> faces, int3 key)
            {
                for (int i = 0; i < faces.Length; i++)
                    if (math.all(Key(faces[i]) == key))
                        return i;
                return -1;
            }

            // Whether a tetrahedron next to a convex brush is convex with it: its corners that the brush doesn't have are
            // behind all faces of the brush it doesn't share, and the brush's corners that it doesn't have behind its own
            readonly bool Joins(NativeList<int3> faces, NativeList<int> own, int4 c, int way)
            {
                var shared = 0;
                for (int f = 0; f < 4; f++)
                    if (FaceAt(faces, Key(Face(c, f))) >= 0)
                        shared |= 1 << f;
                if (shared == 0)
                    return false;
                for (int k = 0; k < 4; k++)
                {
                    if (own.IndexOf(c[k]) >= 0)
                        continue;
                    for (int f = 0; f < faces.Length; f++)
                    {
                        var face = faces[f];
                        var mine = false;
                        for (int g = 0; g < 4 && !mine; g++)
                            mine = ((shared >> g) & 1) != 0 && math.all(Key(Face(c, g)) == Key(face));
                        if (!mine && WayRound(new int4(face, c[k])) != way)
                            return false;
                    }
                }
                for (int i = 0; i < own.Length; i++)
                {
                    var corner = own[i];
                    if (math.any(c == corner))
                        continue;
                    for (int f = 0; f < 4; f++)
                    {
                        if (((shared >> f) & 1) != 0)
                            continue;
                        if (WayRound(new int4(Face(c, f), corner)) != way)
                            return false;
                    }
                }
                return true;
            }

            readonly double Volume(int a, int b, int c, int d) { return Volume(corners[a], b, c, d); }

            readonly double Volume(double3 from, int b, int c, int d)
            {
                return math.dot(corners[b] - from, math.cross(corners[c] - from, corners[d] - from));
            }

            // four corners, none of them where another is
            readonly bool HasInside(int4 c)
            {
                return !Same(c.x, c.y) && !Same(c.x, c.z) && !Same(c.x, c.w) && !Same(c.y, c.z) && !Same(c.y, c.w) && !Same(c.z, c.w);
            }

            readonly bool Same(int a, int b) { return a == b || math.all(corners[a] == corners[b]); }

            // a corner that isn't in the table and a triangle of it
            readonly bool HasInside(float3 apex, int3 c)
            {
                return !math.all(apex == corners[c.x]) && !math.all(apex == corners[c.y]) && !math.all(apex == corners[c.z]) &&
                       !Same(c.x, c.y) && !Same(c.x, c.z) && !Same(c.y, c.z);
            }

            // Which way round four corners are (1 or -1), 0 when the CSG's grid, moving each of them, can turn that round
            readonly int WayRound(int4 c) { return WayRound(corners[c.x], c.yzw); }

            readonly int WayRound(double3 pa, int3 c)
            {
                double3 pb = corners[c.x], pc = corners[c.y], pd = corners[c.z];
                var areas  = math.length(math.cross(pc - pb, pd - pb)) + math.length(math.cross(pc - pa, pd - pa)) +
                             math.length(math.cross(pb - pa, pd - pa)) + math.length(math.cross(pb - pa, pc - pa));
                var volume = Volume(pa, c.x, c.y, c.z);
                return math.abs(volume) <= 2 * kGridMove * areas ? 0 : volume > 0 ? 1 : -1;
            }

            /// <summary>The brushes of a step (Split), as the next of brushMeshes</summary>
            public readonly bool Build(int step, NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, ref int brushMeshIndex, ref ConvexPiece piece,
                                       in UnsafeList<SegmentVertex> vertices, in UnsafeList<float4x4> pathMatrices, uint curveGroups,
                                       in BlobAssetReference<ChiselCurve2DBlob> curveBlob, in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                       ref SideMappings sideMappings, Allocator allocator)
            {
                if (!piece.corners.IsCreated)
                    piece = new ConvexPiece(8, Allocator.Temp);
                NativeList<int> used;
                using var _used = used = new NativeList<int>(16, Allocator.Temp);
                NativeList<int4> faces;
                using var _faces = faces = new NativeList<int4>(32, Allocator.Temp);     // key, and which of the brush's tetrahedra
                var surfaceCount = surfaceDefinitionBlob.Value.surfaces.Length;
                for (int k = 0; k < brushes.Length; k++, brushMeshIndex++)
                {
                    if (brushMeshIndex >= brushMeshes.Length)
                        return false;
                    brushMeshes[brushMeshIndex] = BlobAssetReference<BrushMeshBlob>.Null;
                    var brush = brushes[k];

                    // the faces of only one of its tetrahedra are its own: the others are inside it
                    faces.Clear();
                    for (int m = 0; m < brush.y; m++)
                    {
                        var c = tetrahedra[members[brush.x + m]].corners;
                        for (int f = 0; f < 4; f++)
                        {
                            var key = Key(Face(c, f));
                            var at  = -1;
                            for (int i = 0; i < faces.Length && at < 0; i++)
                                if (math.all(faces[i].xyz == key))
                                    at = i;
                            if (at >= 0)
                                faces[at] = new int4(faces[at].xyz, -1);
                            else
                                faces.Add(new int4(key, m * 4 + f));
                        }
                    }

                    piece.Clear();
                    used.Clear();
                    for (int i = 0; i < faces.Length; i++)
                    {
                        if (faces[i].w < 0)
                            continue;
                        var tetrahedron = tetrahedra[members[brush.x + faces[i].w / 4]];
                        var f           = faces[i].w % 4;
                        var surface     = f == tetrahedron.outer ? tetrahedron.surface : f == tetrahedron.cap ? tetrahedron.capSurface : tetrahedron.inside;
                        var side        = sides[surface.side];
                        var index       = math.clamp(side.vertex.segmentIndex + 2, 0, surfaceCount - 1);
                        switch (surface.of)
                        {
                            case FaceOf.Side:
                                AddTriangle(ref piece, ref used, index, SideGroup(side.vertex, side.source, curveGroups, in curveBlob), side.vertex.cut ? -1 : side.source, Face(tetrahedron.corners, f));
                                break;
                            case FaceOf.Start:
                            case FaceOf.End:
                            {
                                var reversed = Reversed(in vertices, default, pieces[PieceOfSide(surface.side)].vertices, pathMatrices[step], pathMatrices[step + 1]);
                                AddTriangle(ref piece, ref used, (surface.of == FaceOf.Start) == reversed ? 1 : 0, 0, -1, Face(tetrahedron.corners, f));
                                break;
                            }
                            default:
                                AddTriangle(ref piece, ref used, index, 0, -1, Face(tetrahedron.corners, f));
                                break;
                        }
                    }
                    var planes = new TrianglePlanes { corners = piece.corners };
                    if (piece.Build(in surfaceDefinitionBlob, float4x4.identity, allocator, ref sideMappings, ref planes, out var mesh, check: false, insideOut: brush.z != 0))
                        brushMeshes[brushMeshIndex] = mesh;
                }
                return true;
            }

            readonly int PieceOfSide(int side)
            {
                for (int p = 0; p < pieces.Length; p++)
                    if (side >= pieces[p].sides.start && side < pieces[p].sides.end)
                        return p;
                return 0;
            }

            // used has the corners the brush has so far, as numbered in the table
            readonly void AddTriangle(ref ConvexPiece piece, ref NativeList<int> used, int surface, uint group, int side, int3 face)
            {
                Span<int> round = stackalloc int[3];
                for (int i = 0; i < 3; i++)
                {
                    round[i] = used.IndexOf(face[i]);
                    if (round[i] >= 0)
                        continue;
                    round[i] = used.Length;
                    used.Add(face[i]);
                    piece.corners.Add(corners[face[i]]);
                }
                piece.AddFace(surface, group, side, round);
            }

            public void Dispose()
            {
                if (points.IsCreated)      points.Dispose();
                if (edges.IsCreated)       edges.Dispose();
                if (sides.IsCreated)       sides.Dispose();
                if (pieces.IsCreated)      pieces.Dispose();
                if (corners.IsCreated)     corners.Dispose();
                if (sameAs.IsCreated)      sameAs.Dispose();
                if (matrices.IsCreated)    matrices.Dispose();
                if (travels.IsCreated)     travels.Dispose();
                if (turning.IsCreated)     turning.Dispose();
                if (turns.IsCreated)       turns.Dispose();
                if (alongLine.IsCreated)   alongLine.Dispose();
                if (entries.IsCreated)     entries.Dispose();
                if (outlines.IsCreated)    outlines.Dispose();
                if (triangles.IsCreated)   triangles.Dispose();
                if (trianglesOf.IsCreated) trianglesOf.Dispose();
                if (middles.IsCreated)     middles.Dispose();
                if (caps.IsCreated)        caps.Dispose();
                DisposeStep();
            }

            public readonly bool IsCreated => corners.IsCreated;
        }

        // the plane through the corners of a triangle: the same for both brushes that have it (PlaneThrough)
        struct TrianglePlanes : IConvexPiecePlanes
        {
            public NativeList<float3> corners;

            public readonly bool Plane(ReadOnlySpan<int> faceCorners, out double4 plane)
            {
                Span<double3> round = stackalloc double3[faceCorners.Length];
                for (int k = 0; k < faceCorners.Length; k++)
                    round[k] = corners[faceCorners[k]];
                return PlaneThrough(round, out plane);
            }
        }

        /// <summary>Whether a path twists the shape, so it is built from one table of corners (TwistedPath): a side of it is
        /// cut across its width, a cut between its pieces isn't flat, or a step that bends round a line inside the shape moves
        /// that line in it</summary>
        internal static bool TwistsShape(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices, in UnsafeList<SideCuts> cuts)
        {
            for (int p = 0; p < segments.Length; p++)
            {
                var range = new Range { start = p == 0 ? 0 : segments[p - 1], end = segments[p] };
                for (int i = range.start; i < range.end; i++)
                {
                    if (cuts[i].pieces > 1)
                        return true;
                    for (int s = 1; s < matrices.Length && vertices[i].cut; s++)
                        if (!SideIsFlat(cuts[i].from, cuts[i].to, matrices[s - 1], matrices[s]))
                            return true;
                }
                for (int s = 1; s < matrices.Length; s++)
                    if (CrossesItsTurn(in vertices, range, matrices[s - 1], matrices[s]) && StepParts.MovesItsTurn(in vertices, range, matrices[s - 1], matrices[s]))
                        return true;
            }
            return false;
        }
    }
}
