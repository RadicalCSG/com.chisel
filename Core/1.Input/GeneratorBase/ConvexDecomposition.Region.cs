using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    static partial class ConvexDecomposition
    {
        // The pieces of a region with holes, from the edges of its boundary, the region on their left, that only meet at
        // their corners: as Decompose makes them of an outline
        public static bool DecomposeRegion(NativeList<float2> corners, NativeList<ShapeRegion.Edge> boundary, ref UnsafeList<SegmentVertex> pieceVertices,
                                           ref UnsafeList<int> pieceEnds)
        {
            var triangles    = new NativeList<int>(corners.Length * 3, Allocator.Temp);
            var vertices     = new NativeList<SegmentVertex>(corners.Length, Allocator.Temp);
            var triangulator = RegionTriangulator.Create(corners, boundary.Length);
            try
            {
                if (!triangulator.Run(boundary, triangles))
                    return false;
                for (int c = 0; c < corners.Length; c++)
                    vertices.Add(new SegmentVertex { position = corners[c] });
                // a cut has the segment of an edge of the boundary at the corner it starts from
                for (int e = 0; e < boundary.Length; e++)
                    vertices[boundary[e].from] = new SegmentVertex { position = corners[boundary[e].from], segmentIndex = boundary[e].segment };
                var merger = Merger.Create(vertices);
                try
                {
                    return merger.Run(triangles, boundary, ref pieceVertices, ref pieceEnds);
                }
                finally
                {
                    merger.Dispose();
                }
            }
            finally
            {
                triangles.Dispose();
                vertices.Dispose();
                triangulator.Dispose();
            }
        }

        // The triangles of a region: its boundary joined up into loops, each hole joined to the loop around it by a bridge,
        // and the loops clipped ear by ear. ExactTriangulator's steps, for corners at float positions
        struct RegionTriangulator
        {
            struct Node
            {
                public int corner;
                public int prev, next;
                public int loop;
            }

            NativeList<float2> corners;
            NativeList<Node>   nodes;
            NativeList<int>    loopStart;       // a node on each loop
            NativeList<int>    loopLeftmost;    // the node at each loop's lowest corner, by x, then y
            NativeList<bool>   isHole;          // by loop: a hole not joined to the loop around it yet

            public static RegionTriangulator Create(NativeList<float2> corners, int edgeCount)
            {
                return new RegionTriangulator
                {
                    corners      = corners,
                    nodes        = new NativeList<Node>(edgeCount * 2, Allocator.Temp),
                    loopStart    = new NativeList<int>(4, Allocator.Temp),
                    loopLeftmost = new NativeList<int>(4, Allocator.Temp),
                    isHole       = new NativeList<bool>(4, Allocator.Temp)
                };
            }

            public void Dispose()
            {
                nodes.Dispose(); loopStart.Dispose(); loopLeftmost.Dispose(); isHole.Dispose();
            }

            float2 P(int node) => corners[nodes[node].corner];

            public bool Run(NativeList<ShapeRegion.Edge> boundary, NativeList<int> triangles)
            {
                if (!BuildLoops(boundary))
                    return false;
                FindHoles();
                return BridgeHoles() && ClipEars(triangles);
            }

            // ---- loops -----------------------------------------------------------------------------------------------

            struct Ray
            {
                public int  edge;
                public bool outgoing;
            }

            // Each edge goes on with the one that has the same part of the region on its left: at a corner several loops go
            // through, the next edge clockwise from the one that comes in
            bool BuildLoops(NativeList<ShapeRegion.Edge> boundary)
            {
                var count     = boundary.Length;
                var following = new NativeArray<int>(count, Allocator.Temp);
                var nodeOf    = new NativeArray<int>(count, Allocator.Temp);
                // the edges at each corner, those of corner c from firstRay[c] on
                var firstRay  = new NativeArray<int>(corners.Length + 1, Allocator.Temp);
                var rays      = new NativeArray<Ray>(count * 2, Allocator.Temp);
                try
                {
                    for (int e = 0; e < count; e++)
                    {
                        firstRay[boundary[e].from]++;
                        firstRay[boundary[e].to]++;
                    }
                    for (int c = 0, sum = 0; c <= corners.Length; c++)
                    {
                        sum += firstRay[c];
                        firstRay[c] = sum;
                    }
                    for (int e = 0; e < count; e++)
                    {
                        rays[--firstRay[boundary[e].from]] = new Ray { edge = e, outgoing = true };
                        rays[--firstRay[boundary[e].to]]   = new Ray { edge = e, outgoing = false };
                    }
                    for (int c = 0; c < corners.Length; c++)
                    {
                        int first = firstRay[c], end = firstRay[c + 1];
                        // counter-clockwise round the corner
                        for (int i = first + 1; i < end; i++)
                        {
                            var ray = rays[i];
                            var at  = i - 1;
                            while (at >= first && ComesBefore(corners[c], FarEnd(ray, boundary), FarEnd(rays[at], boundary)))
                            {
                                rays[at + 1] = rays[at];
                                at--;
                            }
                            rays[at + 1] = ray;
                        }
                        for (int i = first; i < end; i++)
                        {
                            if (rays[i].outgoing)
                                continue;
                            var clockwise = rays[i == first ? end - 1 : i - 1];
                            if (!clockwise.outgoing)
                                return false;
                            following[rays[i].edge] = clockwise.edge;
                        }
                    }

                    for (int e = 0; e < count; e++)
                        nodeOf[e] = -1;
                    for (int e = 0; e < count; e++)
                    {
                        if (nodeOf[e] >= 0)
                            continue;
                        var first = nodes.Length;
                        for (int at = e; nodeOf[at] < 0; at = following[at])
                        {
                            nodeOf[at] = nodes.Length;
                            nodes.Add(new Node { corner = boundary[at].from, prev = nodes.Length - 1, next = nodes.Length + 1, loop = loopStart.Length });
                        }
                        Link(nodes.Length - 1, first);
                        loopStart.Add(first);
                    }
                    return true;
                }
                finally
                {
                    following.Dispose();
                    nodeOf.Dispose();
                    firstRay.Dispose();
                    rays.Dispose();
                }
            }

            float2 FarEnd(Ray ray, NativeList<ShapeRegion.Edge> boundary) => corners[ray.outgoing ? boundary[ray.edge].to : boundary[ray.edge].from];

            // Whether the way from c to a comes before the way from c to b, counter-clockwise from +x
            static bool ComesBefore(float2 c, float2 a, float2 b)
            {
                bool aBelow = a.y < c.y || (a.y == c.y && a.x < c.x), bBelow = b.y < c.y || (b.y == c.y && b.x < c.x);
                return aBelow != bBelow ? bBelow : ExactFloat2.Orientation(c, a, b) > 0;
            }

            void Link(int from, int to)
            {
                var node = nodes[from];
                node.next = to;
                nodes[from] = node;
                node = nodes[to];
                node.prev = from;
                nodes[to] = node;
            }

            // ---- holes -----------------------------------------------------------------------------------------------

            static bool Lower(float2 a, float2 b) => a.x < b.x || (a.x == b.x && a.y < b.y);

            int Turn(int n) => ExactFloat2.Orientation(P(nodes[n].prev), P(n), P(nodes[n].next));

            // A loop is a hole when the region is on the outside of it at its lowest corner: where it turns right there, at
            // any of the times it goes through that corner
            void FindHoles()
            {
                for (int l = 0; l < loopStart.Length; l++)
                {
                    var start  = loopStart[l];
                    var lowest = start;
                    for (int n = nodes[start].next; n != start; n = nodes[n].next)
                    {
                        if (Lower(P(n), P(lowest)))
                            lowest = n;
                    }
                    var hole = false;
                    var m    = start;
                    do
                    {
                        hole |= nodes[m].corner == nodes[lowest].corner && Turn(m) < 0;
                        m = nodes[m].next;
                    } while (m != start);
                    loopLeftmost.Add(lowest);
                    isHole.Add(hole);
                }
            }

            // From left to right, so what is left of a hole is joined up by the time it is bridged
            bool BridgeHoles()
            {
                while (true)
                {
                    var hole = -1;
                    for (int l = 0; l < isHole.Length; l++)
                    {
                        if (isHole[l] && (hole < 0 || Lower(P(loopLeftmost[l]), P(loopLeftmost[hole]))))
                            hole = l;
                    }
                    if (hole < 0)
                        return true;
                    if (!Bridge(hole))
                        return false;
                }
            }

            // Joins a hole to the nearest corner left of it that it sees, by x
            bool Bridge(int hole)
            {
                var from       = loopLeftmost[hole];
                var candidates = new NativeList<int>(nodes.Length, Allocator.Temp);
                try
                {
                    for (int n = 0; n < nodes.Length; n++)
                    {
                        if (!isHole[nodes[n].loop] && nodes[n].corner != nodes[from].corner && P(n).x <= P(from).x)
                            candidates.Add(n);
                    }
                    while (candidates.Length > 0)
                    {
                        var best = 0;
                        for (int c = 1; c < candidates.Length; c++)
                        {
                            if (P(candidates[c]).x > P(candidates[best]).x)
                                best = c;
                        }
                        var to = candidates[best];
                        candidates.RemoveAt(best);
                        if (!Sees(from, to))
                            continue;
                        Splice(from, to);
                        isHole[hole] = false;
                        return true;
                    }
                    return false;
                }
                finally
                {
                    candidates.Dispose();
                }
            }

            // Whether the way from a node to target starts inside the region: counter-clockwise from the way to the next
            // node to the way to the previous one
            bool InSector(int n, float2 target)
            {
                var at        = P(n);
                var turn      = Turn(n);
                var leftOfOut = ExactFloat2.Orientation(at, P(nodes[n].next), target) > 0;
                var inFrontOfIn = ExactFloat2.Orientation(at, P(nodes[n].prev), target) < 0;
                if (turn > 0) return leftOfOut && inFrontOfIn;
                if (turn < 0) return leftOfOut || inFrontOfIn;
                return leftOfOut;
            }

            bool Sees(int from, int to)
            {
                if (!InSector(from, P(to)) || !InSector(to, P(from)))
                    return false;
                for (int n = 0; n < nodes.Length; n++)
                {
                    if (Meet(nodes[from].corner, nodes[to].corner, nodes[n].corner, nodes[nodes[n].next].corner))
                        return false;
                }
                return true;
            }

            // Whether the line from p to q and the edge from r to s have a place in common that isn't an end of both
            bool Meet(int p, int q, int r, int s)
            {
                float2 a = corners[p], b = corners[q], c = corners[r], d = corners[s];
                if (math.any(math.max(a, b) < math.min(c, d)) || math.any(math.max(c, d) < math.min(a, b)))
                    return false;
                if ((r == p && s == q) || (r == q && s == p))
                    return true;
                if (InsideSegment(c, a, b) || InsideSegment(d, a, b) || InsideSegment(a, c, d) || InsideSegment(b, c, d))
                    return true;
                return ExactFloat2.Orientation(a, b, c) * ExactFloat2.Orientation(a, b, d) < 0 &&
                       ExactFloat2.Orientation(c, d, a) * ExactFloat2.Orientation(c, d, b) < 0;
            }

            // The loop through `to` goes on to the hole at `from`, round it, and back
            void Splice(int from, int to)
            {
                var loop = nodes[to].loop;
                var n    = from;
                do
                {
                    var node = nodes[n];
                    node.loop = loop;
                    nodes[n] = node;
                    n = node.next;
                } while (n != from);

                int toNext = nodes[to].next, fromPrev = nodes[from].prev;
                var fromAgain = nodes.Length;
                nodes.Add(new Node { corner = nodes[from].corner, loop = loop });
                var toAgain = nodes.Length;
                nodes.Add(new Node { corner = nodes[to].corner, loop = loop });
                Link(to, from);
                Link(fromPrev, fromAgain);
                Link(fromAgain, toAgain);
                Link(toAgain, toNext);
            }

            // ---- triangles -------------------------------------------------------------------------------------------

            bool ClipEars(NativeList<int> triangles)
            {
                for (int l = 0; l < loopStart.Length; l++)
                {
                    var current = loopStart[l];
                    // a hole's nodes are clipped with the loop it was joined to
                    if (nodes[current].loop != l)
                        continue;
                    var left = 0;
                    var n    = current;
                    do { left++; n = nodes[n].next; } while (n != current);

                    for (int tries = 0; left > 3; )
                    {
                        int prev = nodes[current].prev, next = nodes[current].next;
                        if (!IsEar(current))
                        {
                            if (++tries > left)
                                return false;
                            current = next;
                            continue;
                        }
                        AddTriangle(prev, current, next, triangles);
                        Link(prev, next);
                        left--;
                        tries   = 0;
                        current = prev;
                    }
                    var turn = Turn(current);
                    if (turn < 0)
                        return false;
                    if (turn > 0)
                        AddTriangle(nodes[current].prev, current, nodes[current].next, triangles);
                }
                return true;
            }

            void AddTriangle(int a, int c, int b, NativeList<int> triangles)
            {
                triangles.Add(nodes[a].corner);
                triangles.Add(nodes[c].corner);
                triangles.Add(nodes[b].corner);
            }

            // A corner that turns left, whose neighbors see each other past it, with no other corner in its triangle or on
            // the edges of it
            bool IsEar(int n)
            {
                int prev = nodes[n].prev, next = nodes[n].next;
                int ia = nodes[prev].corner, ic = nodes[n].corner, ib = nodes[next].corner;
                if (ia == ib || Turn(n) <= 0)
                    return false;
                float2 a = corners[ia], c = corners[ic], b = corners[ib];
                if (!InSector(prev, b) || !InSector(next, a))
                    return false;
                var low  = math.min(a, math.min(b, c));
                var high = math.max(a, math.max(b, c));
                for (int m = nodes[next].next; m != prev; m = nodes[m].next)
                {
                    var corner = nodes[m].corner;
                    if (corner == ia || corner == ib || corner == ic)
                        continue;
                    var q = corners[corner];
                    if (math.any(q < low) || math.any(q > high))
                        continue;
                    if (ExactFloat2.Orientation(a, c, q) >= 0 && ExactFloat2.Orientation(c, b, q) >= 0 && ExactFloat2.Orientation(b, a, q) >= 0)
                        return false;
                }
                return true;
            }
        }
    }
}
