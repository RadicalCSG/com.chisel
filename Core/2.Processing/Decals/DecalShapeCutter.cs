using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    // Cuts a piece of a surface triangle by a polygon decal, once: into the triangles inside what the decal covers and
    // those outside it. What it covers is a volume with a wall through each edge round its shape (DecalWall) and a cap at
    // its near and far plane; its walls and caps are its faces.
    //
    // Two faces meet in a line: two walls along a corner of the shape, a wall and a cap along the wall's rim.
    //
    // 1. The points on the piece's sides are worked out from each side alone, walked from its lower end (by x, y and z):
    //    where it crosses a face, and where one of those lines passes within kNear of it. A point within kNear of an end
    //    of the side is that end, and points that close together are one. The triangle on the other side of the side gets
    //    the same numbers, so the two always meet in the same points.
    // 2. Each of those lines that runs through the piece, and has no point on a side, has a point inside it. So every
    //    such line has exactly one point in the piece, and each face that ends on it ends in that point.
    // 3. Every point knows the faces it is on. A face crosses the piece in one line; the points on it, in order along that
    //    line, are joined, each to the next.
    // 4. The piece is divided into triangles that keep those lines (ConstrainedTriangulation), exactly: no flat triangles,
    //    and no other points on its sides than those of step 1.
    // 5. What lies between the lines is inside or outside as one point of it is.
    // The tolerances decide where the decal's edge runs, to within their size. They can't open the mesh: the points on a
    // side depend on nothing but the side, and step 4 doesn't round.
    internal unsafe struct DecalShapeCutter : IDisposable
    {
        const double kEpsilon = DecalVolume.kPlaneEpsilon;
        // No point closer than this to a corner of the piece, to another point, or to a side it isn't on: the model's weld
        // and the mesh cleanup take corners that close together for one, and a corner that close to an edge for one on it
        const double kNear = OutputMeshCleanup.kJunctionDistance;
        // Walls are left out by where the piece's corners are; a point worked out on a side can differ from that by rounding
        const double kMargin = 1e-9;
        const int    kSize = ConstrainedTriangulation.kSize;

        // A place on a side: where it crosses a face, or where a corner of the shape or a wall's rim passes it
        struct Crossing
        {
            public double t;
            public int    face;     // crossed there, or -1
            public int    corner;   // the shape's corner there, or -1
            public int    rim;      // the wall whose rim is there (twice, plus one for the far cap's), or -1
        }

        struct SidePoint
        {
            public DecalClipVertex at;
            // how far along its side, from the side's first corner
            public double          along;
            public int             side;
        }

        struct ByFace : IComparer<int2>
        {
            public readonly int Compare(int2 a, int2 b) => a.x != b.x ? a.x.CompareTo(b.x) : a.y.CompareTo(b.y);
        }

        ConstrainedTriangulation    mesh;
        // by the triangulation's points
        UnsafeList<DecalClipVertex> vertices;
        // the sides of the piece each point is on, a bit each; none for a point inside
        UnsafeList<byte>            onSides;
        // the walls of the decal near the piece
        UnsafeList<int>             active;
        UnsafeList<Crossing>        crossings;
        UnsafeList<SidePoint>       sidePoints;
        // a face a point is on: (the point, the face). The point is a point on a side (by its place in sidePoints), or a
        // corner of the piece (-1, -2, -3), until they are in the triangulation
        UnsafeList<int2>            marks;
        // (face, point)
        UnsafeList<int2>            faces;
        // a corner of the shape that has a point: (the point, the corner), the point as in marks
        UnsafeList<int2>            cornerMarks;
        // the same for a wall's rim: (the point, the rim)
        UnsafeList<int2>            rimMarks;
        // the point of the piece at each corner of the decal; -1 not looked at, -2 none
        UnsafeList<int>             cornerPoint;
        UnsafeList<int>             cornersSeen;
        // (rim, its point)
        UnsafeList<int2>            rimPoints;
        // where each point on a side is in the outline
        UnsafeList<int>             sideVertex;
        UnsafeList<int>             line;
        UnsafeList<double>          lineKeys;
        UnsafeList<int>             partOf;
        UnsafeList<byte>            partInside;

        public readonly bool IsCreated => vertices.IsCreated;

        public static DecalShapeCutter Create(Allocator allocator)
        {
            return new DecalShapeCutter
            {
                mesh        = ConstrainedTriangulation.Create(allocator),
                vertices    = new UnsafeList<DecalClipVertex>(32, allocator),
                onSides     = new UnsafeList<byte>(32, allocator),
                active      = new UnsafeList<int>(32, allocator),
                crossings   = new UnsafeList<Crossing>(16, allocator),
                sidePoints  = new UnsafeList<SidePoint>(16, allocator),
                marks       = new UnsafeList<int2>(32, allocator),
                faces       = new UnsafeList<int2>(32, allocator),
                cornerMarks = new UnsafeList<int2>(8, allocator),
                rimMarks    = new UnsafeList<int2>(8, allocator),
                cornerPoint = new UnsafeList<int>(32, allocator),
                cornersSeen = new UnsafeList<int>(32, allocator),
                rimPoints   = new UnsafeList<int2>(8, allocator),
                sideVertex  = new UnsafeList<int>(16, allocator),
                line        = new UnsafeList<int>(16, allocator),
                lineKeys    = new UnsafeList<double>(16, allocator),
                partOf      = new UnsafeList<int>(64, allocator),
                partInside  = new UnsafeList<byte>(8, allocator)
            };
        }

        public void Dispose()
        {
            mesh.Dispose();
            if (vertices.IsCreated)    vertices.Dispose();
            if (onSides.IsCreated)     onSides.Dispose();
            if (active.IsCreated)      active.Dispose();
            if (crossings.IsCreated)   crossings.Dispose();
            if (sidePoints.IsCreated)  sidePoints.Dispose();
            if (marks.IsCreated)       marks.Dispose();
            if (faces.IsCreated)       faces.Dispose();
            if (cornerMarks.IsCreated) cornerMarks.Dispose();
            if (rimMarks.IsCreated)    rimMarks.Dispose();
            if (cornerPoint.IsCreated) cornerPoint.Dispose();
            if (cornersSeen.IsCreated) cornersSeen.Dispose();
            if (rimPoints.IsCreated)   rimPoints.Dispose();
            if (sideVertex.IsCreated)  sideVertex.Dispose();
            if (line.IsCreated)        line.Dispose();
            if (lineKeys.IsCreated)    lineKeys.Dispose();
            if (partOf.IsCreated)      partOf.Dispose();
            if (partInside.IsCreated)  partInside.Dispose();
            this = default;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool IsLess(double3 a, double3 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            return a.z < b.z;
        }

        // What the cut is of, for the piece being cut
        struct Shape
        {
            public DecalVolume            volume;
            public NativeArray<DecalWall> walls;    // the volume's own
            public bool                   nearCuts, farCuts;

            public readonly int NearFace => walls.Length;
            public readonly int FarFace  => walls.Length + 1;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly bool InDepth(double3 point) => volume.Distance(4, point) >= -kEpsilon && volume.Distance(5, point) >= -kEpsilon;

            // Within kPlaneEpsilon of a wall, between its ends and the caps
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly bool OnWall(int wall, double3 point)
            {
                var along = walls[wall].Along(point);
                return math.abs(walls[wall].Distance(point)) <= kEpsilon && along >= -kEpsilon && along <= walls[wall].length + kEpsilon && InDepth(point);
            }

            public readonly bool InBounds(double3 point) => math.all(point >= volume.boundsMin) && math.all(point <= volume.boundsMax);
        }

        // Inside what the shape covers, or on one of the walls near the piece
        readonly bool CoversOrTouches(in Shape shape, double3 point)
        {
            for (int i = 0; i < active.Length; i++)
            {
                if (shape.OnWall(active[i], point))
                    return true;
            }
            return DecalWalls.Cover(shape.walls, shape.volume.treeToDecal, point);
        }

        // A point on the line along a corner of the shape: where a wall starts (end 0) or ends (end 1)
        static double3 OnCorner(in DecalWall wall, int end)
        {
            return wall.plane.xyz * -wall.plane.w + wall.along.xyz * ((end == 0 ? 0 : wall.length) - wall.along.w);
        }

        // A point on the line along a wall's rim at a cap; the line runs along the wall
        static double3 OnRim(in DecalWall wall, double4 cap)
        {
            return wall.plane.xyz * -wall.plane.w + cap.xyz * -cap.w;
        }

        // How far a point is from a line through origin along a unit direction
        static double DistanceToLine(double3 point, double3 origin, double3 direction)
        {
            var offset = point - origin;
            return math.length(offset - direction * math.dot(offset, direction));
        }

        // Where the side from p to q comes nearest a line through origin along a unit direction, between the side's ends:
        // how far along the side (t), and how far apart they are there. False when it does so past an end, or runs along it
        static bool Nearest(double3 p, double3 q, double3 origin, double3 direction, out double t, out double distance)
        {
            var side   = q - p;
            var offset = p - origin;
            double sideSide = math.dot(side, side), sideLine = math.dot(side, direction);
            double sideOffset = math.dot(side, offset), lineOffset = math.dot(direction, offset);
            var determinant = sideSide - sideLine * sideLine;
            t        = 0;
            distance = double.PositiveInfinity;
            if (!(determinant > 1e-12 * sideSide))
                return false;
            t = (sideLine * lineOffset - sideOffset) / determinant;
            if (!(t >= 0 && t <= 1))
                return false;
            distance = DistanceToLine(p + side * t, origin, direction);
            return true;
        }

        // The faces a corner of the piece is on
        void MarkCorner(in Shape shape, int point, double3 position)
        {
            var inDepth = shape.InDepth(position);
            for (int i = 0; i < active.Length; i++)
            {
                var wall = shape.walls[active[i]];
                // at a corner of the shape: on every wall that starts or ends there
                for (int end = 0; end < 2 && inDepth; end++)
                {
                    if (DistanceToLine(position, OnCorner(wall, end), shape.volume.axis) <= kNear)
                        cornerMarks.Add(new int2(point, end == 0 ? wall.fromCorner : wall.toCorner));
                }
                var along = wall.Along(position);
                for (int cap = 0; cap < 2 && along >= -kEpsilon && along <= wall.length + kEpsilon; cap++)
                {
                    if ((cap == 0 ? shape.nearCuts : shape.farCuts) && DistanceToLine(position, OnRim(wall, shape.volume.planes[4 + cap]), wall.along.xyz) <= kNear)
                        rimMarks.Add(new int2(point, active[i] * 2 + cap));
                }
                if (shape.OnWall(active[i], position))
                    marks.Add(new int2(point, active[i]));
            }
            for (int cap = 0; cap < 2; cap++)
            {
                if ((cap == 0 ? shape.nearCuts : shape.farCuts) && math.abs(shape.volume.Distance(4 + cap, position)) <= kEpsilon && CoversOrTouches(shape, position))
                    marks.Add(new int2(point, shape.NearFace + cap));
            }
        }

        // The points on a side of the piece, from its corner a to b, in that order, with the faces they are on; a point
        // within kNear of a corner is that corner, which is then on its faces
        void AddSidePoints(in Shape shape, int side, in DecalClipVertex a, in DecalClipVertex b)
        {
            // from its lower end, so the triangle on its other side works out the same numbers
            var swapped = IsLess(b.position, a.position);
            var p = swapped ? b.position : a.position;
            var q = swapped ? a.position : b.position;
            var length = math.length(q - p);
            if (!(length > 0))
                return;

            crossings.Clear();
            for (int i = 0; i < active.Length; i++)
            {
                var wall = shape.walls[active[i]];
                double dp = wall.Distance(p), dq = wall.Distance(q);
                if ((dp < -kEpsilon && dq > kEpsilon) || (dp > kEpsilon && dq < -kEpsilon))
                {
                    var t     = dp / (dp - dq);
                    var at    = p + (q - p) * t;
                    var along = wall.Along(at);
                    if (along >= -kEpsilon && along <= wall.length + kEpsilon && shape.InDepth(at) && shape.InBounds(at))
                        crossings.Add(new Crossing { t = t, face = active[i], corner = -1, rim = -1 });
                }
                // the corners of the shape it starts and ends at
                for (int end = 0; end < 2; end++)
                {
                    if (!Nearest(p, q, OnCorner(wall, end), shape.volume.axis, out var t, out var distance) || distance > kNear)
                        continue;
                    var at = p + (q - p) * t;
                    if (shape.InDepth(at) && shape.InBounds(at))
                        crossings.Add(new Crossing { t = t, face = -1, corner = end == 0 ? wall.fromCorner : wall.toCorner, rim = -1 });
                }
                // its rims
                for (int cap = 0; cap < 2; cap++)
                {
                    if (!(cap == 0 ? shape.nearCuts : shape.farCuts) ||
                        !Nearest(p, q, OnRim(wall, shape.volume.planes[4 + cap]), wall.along.xyz, out var t, out var distance) || distance > kNear)
                        continue;
                    var at    = p + (q - p) * t;
                    var along = wall.Along(at);
                    if (along >= -kEpsilon && along <= wall.length + kEpsilon && shape.InBounds(at))
                        crossings.Add(new Crossing { t = t, face = -1, corner = -1, rim = active[i] * 2 + cap });
                }
            }
            for (int cap = 0; cap < 2; cap++)
            {
                if (!(cap == 0 ? shape.nearCuts : shape.farCuts))
                    continue;
                double dp = shape.volume.Distance(4 + cap, p), dq = shape.volume.Distance(4 + cap, q);
                if (!((dp < -kEpsilon && dq > kEpsilon) || (dp > kEpsilon && dq < -kEpsilon)))
                    continue;
                var t  = dp / (dp - dq);
                var at = p + (q - p) * t;
                if (!shape.InBounds(at) || !CoversOrTouches(shape, at))
                    continue;
                crossings.Add(new Crossing { t = t, face = shape.NearFace + cap, corner = -1, rim = -1 });
            }
            // in order along the side
            for (int i = 1; i < crossings.Length; i++)
            {
                var crossing = crossings[i];
                var j = i - 1;
                for (; j >= 0 && crossings[j].t > crossing.t; j--)
                    crossings[j + 1] = crossings[j];
                crossings[j + 1] = crossing;
            }

            var tolerance = kNear / length;
            var first     = sidePoints.Length;
            var last      = double.NegativeInfinity;
            var firstMark = new int3(marks.Length, cornerMarks.Length, rimMarks.Length);
            for (int i = 0; i < crossings.Length; i++)
            {
                var crossing = crossings[i];
                int point;
                if (crossing.t <= tolerance)
                    point = swapped ? -1 - (side + 1) % 3 : -1 - side;
                else if (crossing.t >= 1.0 - tolerance)
                    point = swapped ? -1 - side : -1 - (side + 1) % 3;
                else if (crossing.t - last <= tolerance)
                    point = sidePoints.Length - 1;
                else
                {
                    last  = crossing.t;
                    point = sidePoints.Length;
                    // its place from p to q, what it carries from a to b
                    var fromA = swapped ? 1.0 - crossing.t : crossing.t;
                    sidePoints.Add(new SidePoint
                    {
                        at    = new DecalClipVertex { position = p + (q - p) * crossing.t, barycentric = a.barycentric + (b.barycentric - a.barycentric) * fromA },
                        along = fromA,
                        side  = side
                    });
                }
                if (crossing.face >= 0)   marks.Add(new int2(point, crossing.face));
                if (crossing.corner >= 0) cornerMarks.Add(new int2(point, crossing.corner));
                if (crossing.rim >= 0)    rimMarks.Add(new int2(point, crossing.rim));
            }
            // from a to b
            if (swapped)
            {
                for (int low = first, high = sidePoints.Length - 1; low < high; low++, high--)
                    (sidePoints[low], sidePoints[high]) = (sidePoints[high], sidePoints[low]);
                var end = first + sidePoints.Length - 1;
                for (int m = firstMark.x; m < marks.Length; m++)
                {
                    if (marks[m].x >= 0) marks[m] = new int2(end - marks[m].x, marks[m].y);
                }
                for (int m = firstMark.y; m < cornerMarks.Length; m++)
                {
                    if (cornerMarks[m].x >= 0) cornerMarks[m] = new int2(end - cornerMarks[m].x, cornerMarks[m].y);
                }
                for (int m = firstMark.z; m < rimMarks.Length; m++)
                {
                    if (rimMarks[m].x >= 0) rimMarks[m] = new int2(end - rimMarks[m].x, rimMarks[m].y);
                }
            }
        }

        /// <summary>
        /// Cuts a piece by a polygon decal's volume: its triangles go to the sink, those the decal covers as inside. With
        /// divide false the piece only gets the points on its sides, and all of it is outside: for a surface that doesn't
        /// take the decal, which still has to meet the pieces next to it that do.
        /// </summary>
        public void Cut<TSink>(in DecalVolume volume, NativeArray<DecalWall> allWalls, in DecalPiece piece, bool divide, ref TSink sink)
            where TSink : struct, IDecalPieceSink
        {
            double3 p0 = piece.v0.position, p1 = piece.v1.position, p2 = piece.v2.position;
            // further outside the box round the decal than any point of a side is from what it is taken to be on
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                if (volume.Distance(i, p0) < -kNear && volume.Distance(i, p1) < -kNear && volume.Distance(i, p2) < -kNear)
                {
                    sink.Add(piece, false);
                    return;
                }
            }
            var shape = new Shape { volume = volume, walls = allWalls.GetSubArray(volume.wallStart, volume.wallCount) };

            // the walls that reach the piece
            active.Clear();
            for (int w = 0; w < shape.walls.Length; w++)
            {
                var wall = shape.walls[w];
                var distances = new double3(wall.Distance(p0), wall.Distance(p1), wall.Distance(p2));
                if (math.all(distances > kNear + kMargin) || math.all(distances < -kNear - kMargin))
                    continue;
                var along = new double3(wall.Along(p0), wall.Along(p1), wall.Along(p2));
                if (math.cmax(along) < -kNear - kMargin || math.cmin(along) > wall.length + kNear + kMargin)
                    continue;
                active.Add(w);
            }
            // a cap cuts a piece with corners on both sides of it
            var near = new double3(volume.Distance(4, p0), volume.Distance(4, p1), volume.Distance(4, p2));
            var far  = new double3(volume.Distance(5, p0), volume.Distance(5, p1), volume.Distance(5, p2));
            shape.nearCuts = math.cmin(near) < -kEpsilon && math.cmax(near) > kEpsilon;
            shape.farCuts  = math.cmin(far)  < -kEpsilon && math.cmax(far)  > kEpsilon;

            sidePoints.Clear();
            marks.Clear();
            cornerMarks.Clear();
            rimMarks.Clear();
            if (active.Length > 0 || shape.nearCuts || shape.farCuts)
            {
                AddSidePoints(shape, 0, piece.v0, piece.v1);
                AddSidePoints(shape, 1, piece.v1, piece.v2);
                AddSidePoints(shape, 2, piece.v2, piece.v0);
            }
            if (sidePoints.Length == 0 && (!divide || (active.Length == 0 && !shape.nearCuts && !shape.farCuts)))
            {
                // nothing to cut it with: all of it is inside, or none
                sink.Add(piece, divide && shape.InDepth((p0 + p1 + p2) / 3.0) && DecalWalls.Cover(shape.walls, volume.treeToDecal, (p0 + p1 + p2) / 3.0));
                return;
            }

            // the outline: each corner, then the points on the side from it
            mesh.Begin(p0, p1, p2);
            vertices.Clear();
            onSides.Clear();
            faces.Clear();
            sideVertex.Clear();
            var corners = new int3(-1);
            var next    = 0;
            for (int side = 0; side < 3; side++)
            {
                corners[side] = mesh.AddOutlinePoint(side == 0 ? new int2(0, 0) : (side == 1 ? new int2(kSize, 0) : new int2(0, kSize)));
                vertices.Add(side == 0 ? piece.v0 : (side == 1 ? piece.v1 : piece.v2));
                onSides.Add((byte)((1 << side) | (1 << ((side + 2) % 3))));
                var step = 0;
                for (; next < sidePoints.Length && sidePoints[next].side == side; next++)
                {
                    // further along than the one before, and before the side's end
                    step = math.max(step + 1, (int)math.round(sidePoints[next].along * kSize));
                    step = math.min(step, kSize - CountOnSide(next, side));
                    var point = side == 0 ? new int2(step, 0) : (side == 1 ? new int2(kSize - step, step) : new int2(0, kSize - step));
                    sideVertex.Add(mesh.AddOutlinePoint(point));
                    vertices.Add(sidePoints[next].at);
                    onSides.Add((byte)(1 << side));
                }
            }
            mesh.FillOutline();

            if (divide)
                Divide(shape, piece, corners);
            else
                mesh.Improve();

            for (int t = 0; t < mesh.triangles.Length; t++)
            {
                var triangle = mesh.triangles[t];
                sink.Add(new DecalPiece
                {
                    v0     = vertices[triangle.x],
                    v1     = vertices[triangle.y],
                    v2     = vertices[triangle.z],
                    owner  = piece.owner,
                    region = piece.region
                }, divide && partInside[partOf[t]] != 0);
            }
        }

        // how many points on a side there are from this one on
        readonly int CountOnSide(int from, int side)
        {
            var count = 0;
            for (int i = from; i < sidePoints.Length && sidePoints[i].side == side; i++)
                count++;
            return count;
        }

        // Where three planes meet; false when two of them all but run along each other
        static bool Meet(double4 a, double4 b, double4 c, out double3 point)
        {
            var bc = math.cross(b.xyz, c.xyz);
            var determinant = math.dot(a.xyz, bc);
            point = default;
            if (math.abs(determinant) <= 1e-9)
                return false;
            point = (bc * -a.w + math.cross(c.xyz, a.xyz) * -b.w + math.cross(a.xyz, b.xyz) * -c.w) / determinant;
            return math.all(math.isfinite(point));
        }

        // The points inside the piece, the lines of the faces across it, and which of its parts the decal covers
        void Divide(in Shape shape, in DecalPiece piece, int3 corners)
        {
            double3 p0 = piece.v0.position, p1 = piece.v1.position, p2 = piece.v2.position;
            MarkCorner(shape, -1, p0);
            MarkCorner(shape, -2, p1);
            MarkCorner(shape, -3, p2);
            // what was found on the sides and at the corners, by their places in the outline
            for (int m = 0; m < marks.Length; m++)
                faces.Add(new int2(marks[m].y, VertexOf(marks[m].x, corners)));
            cornersSeen.Clear();
            if (cornerPoint.Length < shape.volume.cornerCount)
            {
                var before = cornerPoint.Length;
                cornerPoint.Resize(shape.volume.cornerCount);
                for (int c = before; c < cornerPoint.Length; c++)
                    cornerPoint[c] = -1;
            }
            for (int m = 0; m < cornerMarks.Length; m++)
            {
                var corner = cornerMarks[m].y;
                if (cornerPoint[corner] != -1)
                    continue;
                cornerPoint[corner] = VertexOf(cornerMarks[m].x, corners);
                cornersSeen.Add(corner);
            }
            rimPoints.Clear();
            for (int m = 0; m < rimMarks.Length; m++)
            {
                if (RimPoint(rimMarks[m].y) < 0)
                    rimPoints.Add(new int2(rimMarks[m].y, VertexOf(rimMarks[m].x, corners)));
            }

            var normal = math.cross(p1 - p0, p2 - p0);
            var area   = math.length(normal);
            // a piece without area has no inside for points or lines to be in
            if (area > 1e-30)
            {
                normal /= area;
                var plane = new double4(normal, -math.dot(normal, p0));
                var inside = new Inside(p0, p1, p2, normal);

                // where a corner of the shape runs through the piece, when it has no point on a side
                for (int i = 0; i < active.Length; i++)
                {
                    var wall = shape.walls[active[i]];
                    for (int end = 0; end < 2; end++)
                    {
                        var corner = end == 0 ? wall.fromCorner : wall.toCorner;
                        if (cornerPoint[corner] != -1)
                            continue;
                        cornersSeen.Add(corner);
                        cornerPoint[corner] = -2;
                        var across = new double4(wall.along.xyz, wall.along.w - (end == 0 ? 0 : wall.length));
                        if (Meet(wall.plane, across, plane, out var at) && shape.InDepth(at) && inside.By(at) > 0)
                            cornerPoint[corner] = AddInside(piece, inside, at);
                    }
                }
                // where a wall's rim runs through the piece, likewise
                for (int cap = 0; cap < 2; cap++)
                {
                    if (!(cap == 0 ? shape.nearCuts : shape.farCuts))
                        continue;
                    for (int i = 0; i < active.Length; i++)
                    {
                        var wall = shape.walls[active[i]];
                        var rim  = active[i] * 2 + cap;
                        if (RimPoint(rim) >= 0 || !Meet(wall.plane, shape.volume.planes[4 + cap], plane, out var at))
                            continue;
                        var along = wall.Along(at);
                        if (along < -kEpsilon || along > wall.length + kEpsilon || !(inside.By(at) > 0))
                            continue;
                        var point = AddInside(piece, inside, at);
                        if (point >= 0)
                            rimPoints.Add(new int2(rim, point));
                    }
                }
            }
            // every wall is on the points of its corners, every wall and cap on those of the wall's rims
            for (int i = 0; i < active.Length; i++)
            {
                var wall = shape.walls[active[i]];
                if (cornerPoint[wall.fromCorner] >= 0) faces.Add(new int2(active[i], cornerPoint[wall.fromCorner]));
                if (cornerPoint[wall.toCorner]   >= 0) faces.Add(new int2(active[i], cornerPoint[wall.toCorner]));
            }
            for (int i = 0; i < cornersSeen.Length; i++)
                cornerPoint[cornersSeen[i]] = -1;
            for (int r = 0; r < rimPoints.Length; r++)
            {
                faces.Add(new int2(rimPoints[r].x / 2, rimPoints[r].y));
                faces.Add(new int2(shape.NearFace + rimPoints[r].x % 2, rimPoints[r].y));
            }
            if (area > 1e-30)
                AddLines(shape, normal);
            FinishVertices(piece);
            mesh.Improve();

            // each part is inside when a point of its largest triangle is, or lies on a wall: a surface along a side of the
            // decal is in it, as one along a side of a box decal is
            var parts = mesh.FindParts(ref partOf);
            partInside.Resize(parts);
            for (int part = 0; part < parts; part++)
            {
                var  largest = -1;
                long size    = -1;
                for (int t = 0; t < mesh.triangles.Length; t++)
                {
                    if (partOf[t] != part)
                        continue;
                    var triangle = mesh.triangles[t];
                    var found    = ConstrainedTriangulation.Orientation(mesh.points[triangle.x], mesh.points[triangle.y], mesh.points[triangle.z]);
                    if (found > size)
                    {
                        size    = found;
                        largest = t;
                    }
                }
                var corner = mesh.triangles[largest];
                var middle = (vertices[corner.x].position + vertices[corner.y].position + vertices[corner.z].position) / 3.0;
                partInside[part] = (byte)(shape.InDepth(middle) && CoversOrTouches(shape, middle) ? 1 : 0);
            }
        }

        // How far inside a triangle a point of its plane is, and what its corners weigh there
        readonly struct Inside
        {
            readonly double3 origin, edge1, edge2;
            readonly double  e11, e12, e22, determinant;
            readonly double4 side0, side1, side2;

            public Inside(double3 p0, double3 p1, double3 p2, double3 normal)
            {
                origin = p0;
                edge1  = p1 - p0;
                edge2  = p2 - p0;
                e11 = math.dot(edge1, edge1);
                e12 = math.dot(edge1, edge2);
                e22 = math.dot(edge2, edge2);
                determinant = e11 * e22 - e12 * e12;
                side0 = SidePlane(p0, p1, normal);
                side1 = SidePlane(p1, p2, normal);
                side2 = SidePlane(p2, p0, normal);
            }

            static double4 SidePlane(double3 from, double3 to, double3 normal)
            {
                var inward = math.normalizesafe(math.cross(normal, to - from));
                return new double4(inward, -math.dot(inward, from));
            }

            // the distance to the nearest side, below zero outside
            public double By(double3 point)
            {
                var at = new double4(point, 1);
                return math.min(math.dot(side0, at), math.min(math.dot(side1, at), math.dot(side2, at)));
            }

            // the weights of the second and third corner
            public double2 Weights(double3 point)
            {
                var offset = point - origin;
                double d1 = math.dot(offset, edge1), d2 = math.dot(offset, edge2);
                return new double2(d1 * e22 - d2 * e12, d2 * e11 - d1 * e12) / determinant;
            }
        }

        // The place in the outline of a point on a side (by its place in sidePoints) or of a corner of the piece (-1, -2, -3)
        readonly int VertexOf(int point, int3 corners) => point >= 0 ? sideVertex[point] : corners[-1 - point];

        // The point a wall's rim has, or -1
        readonly int RimPoint(int rim)
        {
            for (int r = 0; r < rimPoints.Length; r++)
            {
                if (rimPoints[r].x == rim)
                    return rimPoints[r].y;
            }
            return -1;
        }

        // A point inside the piece; the point there is when one is that close already
        int AddInside(in DecalPiece piece, in Inside inside, double3 position)
        {
            var weights = inside.Weights(position);
            if (!math.all(math.isfinite(weights)))
                return -1;
            var point = -1;
            for (int v = 0; v < vertices.Length; v++)
            {
                if (onSides[v] == 0 && math.distancesq(vertices[v].position, position) <= kNear * kNear)
                {
                    point = v;
                    break;
                }
            }
            if (point < 0)
            {
                // strictly inside: only the points the sides were given are on them
                var x = (int)math.clamp(math.round(weights.x * kSize), 1, kSize - 2);
                var y = (int)math.clamp(math.round(weights.y * kSize), 1, kSize - 1 - x);
                point = mesh.AddPoint(new int2(x, y));
                if (point < 0)
                    return -1;
                if (point == vertices.Length)
                {
                    vertices.Add(new DecalClipVertex
                    {
                        position    = position,
                        barycentric = piece.v0.barycentric + (piece.v1.barycentric - piece.v0.barycentric) * weights.x +
                                      (piece.v2.barycentric - piece.v0.barycentric) * weights.y
                    });
                    onSides.Add(0);
                }
            }
            return point;
        }

        // The points the triangulation added where lines crossed, as vertices
        void FinishVertices(in DecalPiece piece)
        {
            for (int v = vertices.Length; v < mesh.points.Length; v++)
            {
                var weights = (double2)mesh.points[v] / kSize;
                vertices.Add(new DecalClipVertex
                {
                    position    = piece.v0.position + (piece.v1.position - piece.v0.position) * weights.x + (piece.v2.position - piece.v0.position) * weights.y,
                    barycentric = piece.v0.barycentric + (piece.v1.barycentric - piece.v0.barycentric) * weights.x +
                                  (piece.v2.barycentric - piece.v0.barycentric) * weights.y
                });
                onSides.Add(0);
            }
        }

        // Each face's line across the piece: the points on the face, in order along it, each joined to the next. Not along a
        // side of the piece, and on a cap only where the shape covers the middle between them, or a wall runs there
        void AddLines(in Shape shape, double3 normal)
        {
            faces.Sort(new ByFace());
            for (int start = 0, end; start < faces.Length; start = end)
            {
                var face = faces[start].x;
                end = start + 1;
                while (end < faces.Length && faces[end].x == face)
                    end++;
                if (end - start < 2)
                    continue;
                var isCap     = face >= shape.walls.Length;
                var across    = isCap ? shape.volume.planes[4 + face - shape.walls.Length].xyz : shape.walls[face].plane.xyz;
                var direction = math.cross(across, normal);
                // a face along the piece has no line across it
                if (math.lengthsq(direction) < 1e-12)
                    continue;

                line.Clear();
                lineKeys.Clear();
                for (int i = start; i < end; i++)
                {
                    var point = faces[i].y;
                    if (i > start && point == faces[i - 1].y)
                        continue;
                    var key = math.dot(direction, vertices[point].position);
                    var at  = line.Length;
                    line.Add(point);
                    lineKeys.Add(key);
                    for (; at > 0 && lineKeys[at - 1] > key; at--)
                    {
                        line[at]     = line[at - 1];
                        lineKeys[at] = lineKeys[at - 1];
                    }
                    line[at]     = point;
                    lineKeys[at] = key;
                }
                for (int i = 0; i + 1 < line.Length; i++)
                {
                    int from = line[i], to = line[i + 1];
                    if ((onSides[from] & onSides[to]) != 0)
                        continue;
                    if (isCap && !CoversOrTouches(shape, (vertices[from].position + vertices[to].position) * 0.5))
                        continue;
                    mesh.AddConstraint(from, to);
                }
            }
        }
    }
}
