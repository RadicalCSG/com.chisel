using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    // A triangle divided into triangles that keep given lines as their edges, decided exactly. Its points are whole
    // numbers: the triangle is (0, 0), (kSize, 0), (0, kSize), whatever its shape in space, so points on one of its sides
    // are exactly on one line, and which way three points turn is worked out in 64 bits without rounding. No triangle it
    // makes is flat or turned over, every point is a corner of the triangles round it, and the points on the outline are
    // those it was given: what is cut on the other side of a side, with the same points, meets it without gaps.
    //
    // 1. The outline: the triangle's corners and the points on its sides, in order, filled with triangles (FillOutline).
    // 2. Points inside it (AddPoint), each dividing the triangle or the edge it lies on.
    // 3. Lines between points (AddConstraint), made edges by flipping the edges across them (Sloan); a line through a point
    //    is two lines, and where it crosses a line that stays they get a point in common.
    // 4. Edges that aren't kept are flipped where that makes the triangles less thin in space (Improve).
    internal unsafe struct ConstrainedTriangulation : IDisposable
    {
        // Points are kSize apart along a side; a side longer than this many times the distance between two points on it
        // can't tell them apart (2^30: a millimeter on a side of a thousand kilometers)
        public const int kSize = 1 << 30;
        // A flip has to make the thinnest triangle's smallest angle this much larger
        const double kFlipGain = 1.05;

        public UnsafeList<int2> points;
        // where each point is in space, to tell thin triangles from others
        UnsafeList<double3>     positions;
        // Counter-clockwise
        public UnsafeList<int3> triangles;
        // The triangle each edge is an edge of, by the way the triangle runs it
        UnsafeHashMap<long, int> triangleOf;
        // The edges that stay, either way round
        UnsafeHashSet<long>      constraints;
        UnsafeList<int>          ring;
        UnsafeList<int2>         crossed;
        UnsafeList<int2>         pending;
        // the triangle's first corner in space, and a step along its first and its last side
        double3 origin, alongX, alongY;

        public readonly bool IsCreated => points.IsCreated;

        public static ConstrainedTriangulation Create(Allocator allocator)
        {
            return new ConstrainedTriangulation
            {
                points      = new UnsafeList<int2>(32, allocator),
                positions   = new UnsafeList<double3>(32, allocator),
                triangles   = new UnsafeList<int3>(64, allocator),
                triangleOf  = new UnsafeHashMap<long, int>(256, allocator),
                constraints = new UnsafeHashSet<long>(64, allocator),
                ring        = new UnsafeList<int>(32, allocator),
                crossed     = new UnsafeList<int2>(32, allocator),
                pending     = new UnsafeList<int2>(16, allocator)
            };
        }

        public void Dispose()
        {
            if (points.IsCreated)      points.Dispose();
            if (positions.IsCreated)   positions.Dispose();
            if (triangles.IsCreated)   triangles.Dispose();
            if (triangleOf.IsCreated)  triangleOf.Dispose();
            if (constraints.IsCreated) constraints.Dispose();
            if (ring.IsCreated)        ring.Dispose();
            if (crossed.IsCreated)     crossed.Dispose();
            if (pending.IsCreated)     pending.Dispose();
            this = default;
        }

        /// <summary>Starts over, for a triangle with these corners in space: (0, 0), (kSize, 0) and (0, kSize)</summary>
        public void Begin(double3 a, double3 b, double3 c)
        {
            points.Clear();
            positions.Clear();
            triangles.Clear();
            triangleOf.Clear();
            constraints.Clear();
            origin = a;
            alongX = (b - a) / kSize;
            alongY = (c - a) / kSize;
        }

        /// <summary>The next point of the outline, counter-clockwise from (0, 0): a corner, or a point on a side</summary>
        public int AddOutlinePoint(int2 point)
        {
            points.Add(point);
            positions.Add(PositionOf(point));
            return points.Length - 1;
        }

        /// <summary>Fills the outline with triangles</summary>
        public void FillOutline()
        {
            ring.Clear();
            for (int i = 0; i < points.Length; i++)
                ring.Add(i);
            Fill();
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public readonly double3 PositionOf(int2 point) => origin + alongX * point.x + alongY * point.y;

        // Twice the area of a to b to c: above zero when they turn left. Exact: the differences are at most kSize, their
        // products 2^60
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static long Orientation(int2 a, int2 b, int2 c)
        {
            return (long)(b.x - a.x) * (c.y - a.y) - (long)(b.y - a.y) * (c.x - a.x);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static long Directed(int from, int to) => ((long)from << 32) | (uint)to;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static long Undirected(int a, int b) => a < b ? Directed(a, b) : Directed(b, a);

        public readonly bool IsConstraint(int a, int b) => constraints.Contains(Undirected(a, b));

        /// <summary>The triangle on the other side of an edge that a triangle runs from a to b; -1 on the outline</summary>
        public readonly int TriangleAcross(int a, int b) => triangleOf.TryGetValue(Directed(b, a), out var triangle) ? triangle : -1;

        void Link(int index, int3 triangle)
        {
            triangles[index] = triangle;
            triangleOf[Directed(triangle.x, triangle.y)] = index;
            triangleOf[Directed(triangle.y, triangle.z)] = index;
            triangleOf[Directed(triangle.z, triangle.x)] = index;
        }

        void Append(int3 triangle)
        {
            triangles.Add(triangle);
            Link(triangles.Length - 1, triangle);
        }

        // How far from thin a triangle is in space: the sine of its smallest angle
        readonly double Quality(int a, int b, int c)
        {
            double3 pa = positions[a], pb = positions[b], pc = positions[c];
            var lengths = new double3(math.lengthsq(pb - pa), math.lengthsq(pc - pb), math.lengthsq(pa - pc));
            var longest = math.cmax(lengths);
            // the two longest sides are at its smallest angle
            var product = lengths.x * lengths.y * lengths.z / math.cmin(lengths);
            if (!(product > 0) || !(longest > 0))
                return 0;
            return math.length(math.cross(pb - pa, pc - pa)) / math.sqrt(product);
        }

        // Fills ring, the corners of a polygon counter-clockwise, with triangles: the corner that makes the least thin
        // triangle with the two beside it is cut off, when it turns left there and no other corner lies in that triangle or
        // on its sides, until three are left. A polygon whose corners are not all on one line always has one.
        void Fill()
        {
            while (ring.Length > 3)
            {
                var best    = -1;
                var quality = -1.0;
                for (int i = 0; i < ring.Length; i++)
                {
                    int previous = ring[(i + ring.Length - 1) % ring.Length], current = ring[i], next = ring[(i + 1) % ring.Length];
                    if (!IsEar(previous, current, next))
                        continue;
                    var found = Quality(previous, current, next);
                    if (found > quality)
                    {
                        quality = found;
                        best    = i;
                    }
                }
                if (best < 0)
                    return;
                Append(new int3(ring[(best + ring.Length - 1) % ring.Length], ring[best], ring[(best + 1) % ring.Length]));
                ring.RemoveAt(best);
            }
            if (ring.Length == 3 && Orientation(points[ring[0]], points[ring[1]], points[ring[2]]) > 0)
                Append(new int3(ring[0], ring[1], ring[2]));
        }

        readonly bool IsEar(int previous, int current, int next)
        {
            int2 a = points[previous], b = points[current], c = points[next];
            if (Orientation(a, b, c) <= 0)
                return false;
            for (int i = 0; i < ring.Length; i++)
            {
                var other = ring[i];
                if (other == previous || other == current || other == next)
                    continue;
                var p = points[other];
                if (Orientation(a, b, p) >= 0 && Orientation(b, c, p) >= 0 && Orientation(c, a, p) >= 0)
                    return false;
            }
            return true;
        }

        /// <summary>A point inside the outline, as a corner of the triangles round it: the triangle it lies in becomes three,
        /// the edge it lies on two on either side. The point it is at when there is one already; -1 outside the outline.</summary>
        public int AddPoint(int2 point)
        {
            // the last triangles first: a point is mostly near the one added before it
            for (int t = triangles.Length - 1; t >= 0; t--)
            {
                var triangle = triangles[t];
                long ab = Orientation(points[triangle.x], points[triangle.y], point);
                if (ab < 0) continue;
                long bc = Orientation(points[triangle.y], points[triangle.z], point);
                if (bc < 0) continue;
                long ca = Orientation(points[triangle.z], points[triangle.x], point);
                if (ca < 0) continue;

                if (ab == 0 && ca == 0) return triangle.x;
                if (ab == 0 && bc == 0) return triangle.y;
                if (bc == 0 && ca == 0) return triangle.z;

                var added = points.Length;
                points.Add(point);
                positions.Add(PositionOf(point));
                if (ab == 0)      SplitEdge(t, triangle.x, triangle.y, triangle.z, added);
                else if (bc == 0) SplitEdge(t, triangle.y, triangle.z, triangle.x, added);
                else if (ca == 0) SplitEdge(t, triangle.z, triangle.x, triangle.y, added);
                else
                {
                    // its three edges are each an edge of one of the three
                    Link(t, new int3(triangle.x, triangle.y, added));
                    Append(new int3(triangle.y, triangle.z, added));
                    Append(new int3(triangle.z, triangle.x, added));
                }
                return added;
            }
            return -1;
        }

        // The edge from a to b of triangle t (its third corner c) in two at a point on it, and the triangle across it too
        void SplitEdge(int t, int a, int b, int c, int at)
        {
            var across = TriangleAcross(a, b);
            var d      = across < 0 ? -1 : ThirdCorner(across, b, a);
            // the other edges of the two triangles are each an edge of one of the four
            triangleOf.Remove(Directed(a, b));
            triangleOf.Remove(Directed(b, a));
            Link(t, new int3(a, at, c));
            Append(new int3(at, b, c));
            if (across >= 0)
            {
                Link(across, new int3(b, at, d));
                Append(new int3(at, a, d));
            }
            if (constraints.Remove(Undirected(a, b)))
            {
                constraints.Add(Undirected(a, at));
                constraints.Add(Undirected(at, b));
            }
        }

        readonly int ThirdCorner(int t, int a, int b)
        {
            var triangle = triangles[t];
            return triangle.x != a && triangle.x != b ? triangle.x : (triangle.y != a && triangle.y != b ? triangle.y : triangle.z);
        }

        // Whether a to b and c to d cross between their ends
        static bool Cross(int2 a, int2 b, int2 c, int2 d)
        {
            long sc = Orientation(a, b, c), sd = Orientation(a, b, d);
            if (!((sc > 0 && sd < 0) || (sc < 0 && sd > 0)))
                return false;
            long sa = Orientation(c, d, a), sb = Orientation(c, d, b);
            return (sa > 0 && sb < 0) || (sa < 0 && sb > 0);
        }

        /// <summary>Makes the line between two points edges that stay. It ends at each point it runs through, and goes on from
        /// there; where it crosses a line that stays, the point nearest the crossing becomes a point of both. A line that
        /// can't be made (more crossings than a shape has) is left out: the triangles are whole without it.</summary>
        public void AddConstraint(int from, int to)
        {
            pending.Clear();
            pending.Add(new int2(from, to));
            // every crossing adds a point, and three lines to make
            var crossings = 16 + points.Length;
            while (pending.Length > 0)
            {
                var line = pending[pending.Length - 1];
                pending.RemoveAt(pending.Length - 1);
                int u = line.x, v = line.y;
                if (u == v || u < 0 || v < 0)
                    continue;
                int2 pu = points[u], pv = points[v];

                if (triangleOf.ContainsKey(Directed(u, v)) || triangleOf.ContainsKey(Directed(v, u)))
                {
                    constraints.Add(Undirected(u, v));
                    continue;
                }

                // the triangle at its start that it runs into: across the side that faces the start, from the corner on
                // its right to the one on its left, or along a side to a point it runs through
                int right = -1, left = -1, through = -1;
                for (int t = 0; t < triangles.Length && right < 0 && through < 0; t++)
                {
                    var triangle = triangles[t];
                    int a, b;
                    if (triangle.x == u)      { a = triangle.y; b = triangle.z; }
                    else if (triangle.y == u) { a = triangle.z; b = triangle.x; }
                    else if (triangle.z == u) { a = triangle.x; b = triangle.y; }
                    else continue;
                    long sideA = Orientation(pu, points[a], pv), sideB = Orientation(pu, points[b], pv);
                    if (sideA > 0 && sideB < 0)
                    {
                        right = a;
                        left  = b;
                    }
                    else if (sideA == 0 && Ahead(pu, pv, points[a])) through = a;
                    else if (sideB == 0 && Ahead(pu, pv, points[b])) through = b;
                }
                // from there across the edges on its way, until it ends, runs through a point, or meets an edge that stays
                crossed.Clear();
                var kept = new int2(-1, -1);
                while (right >= 0)
                {
                    if (constraints.Contains(Undirected(right, left)))
                    {
                        kept = new int2(right, left);
                        break;
                    }
                    crossed.Add(new int2(right, left));
                    if (!triangleOf.TryGetValue(Directed(left, right), out var across))
                    {
                        // out of the outline: nothing to make
                        crossed.Clear();
                        break;
                    }
                    var corner = ThirdCorner(across, right, left);
                    if (corner == v)
                        break;
                    var side = Orientation(pu, pv, points[corner]);
                    if (side == 0)
                    {
                        through = corner;
                        break;
                    }
                    if (side > 0) left  = corner;
                    else          right = corner;
                }
                if (through >= 0)
                {
                    pending.Add(new int2(through, v));
                    pending.Add(new int2(u, through));
                    continue;
                }
                if (kept.x >= 0)
                {
                    if (--crossings < 0)
                        continue;
                    int2 pa = points[kept.x], pb = points[kept.y];
                    double sideU = Orientation(pa, pb, pu), sideV = Orientation(pa, pb, pv);
                    var where = (double2)pu + ((double2)pv - pu) * (sideU / (sideU - sideV));
                    // inside the outline, as both lines are
                    var x = (int)math.clamp(math.round(where.x), 1, kSize - 2);
                    var y = (int)math.clamp(math.round(where.y), 1, kSize - 1 - x);
                    var at = AddPoint(new int2(x, y));
                    // at an end of this line: the line that stays runs through it, and this one has no way across
                    if (at < 0 || at == u || at == v)
                        continue;
                    if (at != kept.x && at != kept.y && constraints.Remove(Undirected(kept.x, kept.y)))
                    {
                        pending.Add(new int2(kept.x, at));
                        pending.Add(new int2(at, kept.y));
                    }
                    pending.Add(new int2(at, v));
                    pending.Add(new int2(u, at));
                    continue;
                }

                // each flipped when the four corners round it turn the same way; one that doesn't yet waits for the others
                var steps = 64 + crossed.Length * crossed.Length * 8;
                var first = 0;
                while (first < crossed.Length && --steps >= 0)
                {
                    var edge = crossed[first++];
                    if (!triangleOf.TryGetValue(Directed(edge.x, edge.y), out var one) || !triangleOf.TryGetValue(Directed(edge.y, edge.x), out var other))
                        continue;
                    int c = ThirdCorner(one, edge.x, edge.y), d = ThirdCorner(other, edge.x, edge.y);
                    if (Orientation(points[edge.x], points[d], points[c]) <= 0 || Orientation(points[d], points[edge.y], points[c]) <= 0)
                    {
                        crossed.Add(edge);
                        continue;
                    }
                    Flip(one, other, edge.x, edge.y, c, d);
                    if (!((c == u && d == v) || (c == v && d == u)) && Cross(pu, pv, points[c], points[d]))
                        crossed.Add(c < d ? new int2(c, d) : new int2(d, c));
                }
                if (triangleOf.ContainsKey(Directed(u, v)) || triangleOf.ContainsKey(Directed(v, u)))
                    constraints.Add(Undirected(u, v));
            }
        }

        // The edge between a to b to c and b to a to d becomes the one between c and d
        void Flip(int one, int other, int a, int b, int c, int d)
        {
            // the other edges of the two triangles are each an edge of one of the new ones
            triangleOf.Remove(Directed(a, b));
            triangleOf.Remove(Directed(b, a));
            Link(one,   new int3(a, d, c));
            Link(other, new int3(d, b, c));
        }

        // Whether a point on the line from a through b lies past a, on b's side
        static bool Ahead(int2 a, int2 b, int2 point)
        {
            var along  = b - a;
            var offset = point - a;
            return (long)offset.x * along.x + (long)offset.y * along.y > 0;
        }

        /// <summary>Flips the edges that don't stay where that makes the two triangles on them less thin in space: each
        /// triangle is looked at once, and again when one of its edges was flipped</summary>
        public void Improve()
        {
            if (triangles.Length < 2)
                return;
            ring.Clear();
            for (int t = 0; t < triangles.Length; t++)
                ring.Add(t);
            // a flip makes its two triangles a set amount less thin, so they end; this many is far more than they take
            var flips = triangles.Length * 16 + 64;
            while (ring.Length > 0 && flips > 0)
            {
                var t = ring[ring.Length - 1];
                ring.RemoveAt(ring.Length - 1);
                var triangle = triangles[t];
                for (int e = 0; e < 3; e++)
                {
                    int a = triangle[e], b = triangle[(e + 1) % 3], c = triangle[(e + 2) % 3];
                    if (!triangleOf.TryGetValue(Directed(b, a), out var other) || constraints.Contains(Undirected(a, b)))
                        continue;
                    var d = ThirdCorner(other, a, b);
                    if (Orientation(points[a], points[d], points[c]) <= 0 || Orientation(points[d], points[b], points[c]) <= 0)
                        continue;
                    var before = math.min(Quality(a, b, c), Quality(b, a, d));
                    var after  = math.min(Quality(a, d, c), Quality(d, b, c));
                    if (!(after > before * kFlipGain))
                        continue;
                    Flip(t, other, a, b, c, d);
                    flips--;
                    ring.Add(t);
                    ring.Add(other);
                    break;
                }
            }
        }

        /// <summary>Which part each triangle is in: triangles are in one part when no edge that stays lies between them.
        /// Returns how many parts there are.</summary>
        public int FindParts(ref UnsafeList<int> partOf)
        {
            partOf.Resize(triangles.Length);
            for (int t = 0; t < triangles.Length; t++)
                partOf[t] = -1;
            var parts = 0;
            for (int start = 0; start < triangles.Length; start++)
            {
                if (partOf[start] >= 0)
                    continue;
                ring.Clear();
                ring.Add(start);
                partOf[start] = parts;
                while (ring.Length > 0)
                {
                    var t = ring[ring.Length - 1];
                    ring.RemoveAt(ring.Length - 1);
                    var triangle = triangles[t];
                    for (int e = 0; e < 3; e++)
                    {
                        int a = triangle[e], b = triangle[(e + 1) % 3];
                        if (constraints.Contains(Undirected(a, b)) || !triangleOf.TryGetValue(Directed(b, a), out var other) || partOf[other] >= 0)
                            continue;
                        partOf[other] = parts;
                        ring.Add(other);
                    }
                }
                parts++;
            }
            return parts;
        }
    }
}
