using System;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        /// <summary>
        /// Names the faces of a convex piece (<see cref="ConvexPiece.AddHullFaces"/>): from a face's corners, numbered as
        /// they were added to the piece, and where they are, the surface it takes, whether it is shown (a face inside what
        /// several pieces make together isn't), its smoothing group (0 for none) and the side of the generator's shape it is
        /// of, for its mapping (IBrushMappings; -1 for none). epsilon is how near a
        /// corner is to a plane, or to another corner, to be on it.
        /// </summary>
        internal interface IConvexPieceFaces
        {
            void Name(ReadOnlySpan<int> faceCorners, ReadOnlySpan<float3> corners, double epsilon, out int surface, out bool shown, out uint smoothingGroup, out int side);
        }

        /// <summary>
        /// Gives a built brush's faces their mappings (their surfaces' UV0), once its corners and planes are where the brush
        /// has them. sides has, for each face, the side of the generator's shape it is of (-1 for none). A face is one flat
        /// mapping: the CSG makes a brush's faces in one plane one face
        /// </summary>
        internal interface IBrushMappings
        {
            void Add(BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                     in BlobBuilderArray<float3> localVertices, in BlobBuilderArray<float4> localPlanes, ReadOnlySpan<int> sides);
        }

        // the faces keep their own mappings
        internal struct NoBrushMappings : IBrushMappings
        {
            public readonly void Add(BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                     in BlobBuilderArray<float3> localVertices, in BlobBuilderArray<float4> localPlanes, ReadOnlySpan<int> sides) { }
        }

        /// <summary>
        /// The plane a face of a built brush is in, where the generator makes it itself (where the brush is moved to), from
        /// the corners of the face numbered as they were added to the piece, going round it: the same plane for every brush
        /// with that face, so brushes that meet there meet exactly. False to keep the plane made from the face's corners.
        /// Either way round: the brush turns it to face out.
        /// </summary>
        internal interface IConvexPiecePlanes
        {
            bool Plane(ReadOnlySpan<int> faceCorners, out double4 plane);
        }

        // the planes made from the faces' corners
        internal struct NoPiecePlanes : IConvexPiecePlanes
        {
            public bool Plane(ReadOnlySpan<int> faceCorners, out double4 plane) { plane = default; return false; }
        }

        /// <summary>A plane given for a face (IConvexPiecePlanes), facing the way the face does</summary>
        internal static float4 FacingLike(double4 inputPlane, float4 plane)
        {
            return (float4)(math.dot(inputPlane.xyz, (double3)plane.xyz) < 0 ? -inputPlane : inputPlane);
        }

        /// <summary>
        /// A convex brush from its corners: the faces of their convex hull, each named by whoever makes the piece. A corner
        /// inside the hull, or in the middle of one of its faces or edges, is no corner of the brush, and corners given
        /// twice are one.
        /// </summary>
        internal struct ConvexPiece : IDisposable
        {
            public NativeList<float3> corners;
            NativeList<int>  faceCorners;
            NativeList<int3> faces;     // first corner in faceCorners, corner count, surface
            NativeList<bool> shown;
            NativeList<uint> smoothing;
            NativeList<int>  sides;     // the side of the shape each face is of (IConvexPieceFaces), -1 for none

            public ConvexPiece(int capacity, Allocator allocator)
            {
                corners     = new NativeList<float3>(capacity, allocator);
                faceCorners = new NativeList<int>(capacity * 4, allocator);
                faces       = new NativeList<int3>(capacity * 2, allocator);
                shown       = new NativeList<bool>(capacity * 2, allocator);
                smoothing   = new NativeList<uint>(capacity * 2, allocator);
                sides       = new NativeList<int>(capacity * 2, allocator);
            }

            public void Clear() { ClearFaces(0); }

            /// <summary>No faces, and only its first count corners (those it had before it was cut)</summary>
            public void ClearFaces(int count)
            {
                corners.Resize(count, NativeArrayOptions.UninitializedMemory);
                faceCorners.Clear(); faces.Clear(); shown.Clear(); smoothing.Clear(); sides.Clear();
            }

            public void CopyFrom(in ConvexPiece other)
            {
                corners.CopyFrom(other.corners);
                faceCorners.CopyFrom(other.faceCorners);
                faces.CopyFrom(other.faces);
                shown.CopyFrom(other.shown);
                smoothing.CopyFrom(other.smoothing);
                sides.CopyFrom(other.sides);
            }

            /// <summary>How near corners are to be on one plane, or one line, or one corner: far above the rounding of the
            /// floats the corners are (corners moved by a matrix onto one plane are off it by a few of their steps), far below
            /// anything a brush is built at, and within what a brush's corners may be off its faces (BrushShapeChecks). Close
            /// to their rounding, some four of the corners of one face would be flat and others not, and faces found from
            /// different edges would disagree on which corners they have</summary>
            public double Epsilon
            {
                get { return EpsilonOf(corners.AsArray()); }
            }

            /// <summary>The <see cref="Epsilon"/> of a piece with these corners</summary>
            public static double EpsilonOf(NativeArray<float3> corners)
            {
                var extent = 1.0;
                for (int i = 0; i < corners.Length; i++)
                    extent = math.max(extent, math.cmax(math.abs((double3)corners[i])));
                return 1e-6 * extent;
            }

            /// <summary>Whether a piece takes these four corners to be in one plane</summary>
            public static bool AreFlat(double3 a, double3 b, double3 c, double3 d, double epsilon)
            {
                return Side(a, b, c, math.cross(b - a, c - a), d, epsilon) == 0;
            }

            /// <summary>
            /// The part of the piece behind a plane (normal, offset: behind where the dot of the normal with a point, plus
            /// offset, is negative) into part: each face cut off at it, keeping its surface, and a face where it was cut, taking
            /// surface, isShown, smoothingGroup and side. A corner within epsilon of the plane is on it; an edge across it is
            /// cut once, at a corner both faces along it share. False when nothing with an inside is left.
            /// </summary>
            public bool CutInto(ref ConvexPiece part, double4 plane, double epsilon, int surface, bool isShown, uint smoothingGroup, int side)
            {
                part.Clear();
                for (int i = 0; i < corners.Length; i++)
                    part.corners.Add(corners[i]);

                NativeArray<double> distance;
                using var _distance = distance = new NativeArray<double>(corners.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                var length = math.length(plane.xyz);
                for (int i = 0; i < corners.Length; i++)
                {
                    var d = (math.dot(plane.xyz, (double3)corners[i]) + plane.w) / length;
                    distance[i] = math.abs(d) <= epsilon ? 0 : d;
                }

                using var cutAt  = new NativeHashMap<int2, int>(faceCorners.Length, Allocator.Temp);
                NativeList<int> onCut;
                using var _onCut = onCut = new NativeList<int>(faceCorners.Length, Allocator.Temp);
                using var loop   = new NativeList<int>(16, Allocator.Temp);
                var faceOnPlane = false;
                for (int f = 0; f < faces.Length; f++)
                {
                    var face = faces[f];
                    var allOn = true;
                    for (int i = 0; i < face.y && allOn; i++)
                        allOn = distance[faceCorners[face.x + i]] == 0;
                    faceOnPlane |= allOn;
                    loop.Clear();
                    var behind = false;
                    for (int i = 0; i < face.y; i++)
                    {
                        var from = faceCorners[face.x + i];
                        var to   = faceCorners[face.x + (i + 1) % face.y];
                        if (distance[from] <= 0)
                            loop.Add(from);
                        behind |= distance[from] < 0;
                        if ((distance[from] < 0 && distance[to] > 0) || (distance[from] > 0 && distance[to] < 0))
                        {
                            var key = new int2(math.min(from, to), math.max(from, to));
                            if (!cutAt.TryGetValue(key, out var corner))
                            {
                                var t = distance[from] / (distance[from] - distance[to]);
                                corner = part.corners.Length;
                                part.corners.Add((float3)math.lerp((double3)corners[from], (double3)corners[to], t));
                                cutAt.Add(key, corner);
                            }
                            loop.Add(corner);
                        }
                    }
                    // a face with only corners on the plane left, but not on it itself, crosses it at so small an angle
                    // that what is left of it is part of the face where it was cut
                    if (loop.Length < 3 || (!behind && !allOn))
                        continue;
                    part.BeginFace(face.z, shown[f], smoothing[f], sides[f]);
                    for (int i = 0; i < loop.Length; i++)
                    {
                        part.Corner(loop[i]);
                        if ((loop[i] >= corners.Length || distance[loop[i]] == 0) && !onCut.Contains(loop[i]))
                            onCut.Add(loop[i]);
                    }
                }

                // the face where it was cut: the corners on the plane, going round their middle (Build turns it to face out);
                // none when a face of the piece is on the plane already
                if (onCut.Length >= 3 && !faceOnPlane)
                {
                    var middle = double3.zero;
                    for (int i = 0; i < onCut.Length; i++)
                        middle += part.corners[onCut[i]];
                    middle /= onCut.Length;
                    var normal = plane.xyz / length;
                    var axisX  = math.normalize((double3)part.corners[onCut[0]] - middle);
                    var axisY  = math.cross(normal, axisX);
                    NativeArray<double> angles;
                    using var _angles = angles = new NativeArray<double>(onCut.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                    for (int i = 0; i < onCut.Length; i++)
                    {
                        var offset = (double3)part.corners[onCut[i]] - middle;
                        angles[i] = math.atan2(math.dot(offset, axisY), math.dot(offset, axisX));
                    }
                    for (int i = 1; i < onCut.Length; i++)
                    {
                        for (int j = i; j > 0 && angles[j] < angles[j - 1]; j--)
                        {
                            (angles[j], angles[j - 1]) = (angles[j - 1], angles[j]);
                            (onCut[j], onCut[j - 1])   = (onCut[j - 1], onCut[j]);
                        }
                    }
                    part.BeginFace(surface, isShown, smoothingGroup, side);
                    for (int i = 0; i < onCut.Length; i++)
                        part.Corner(onCut[i]);
                }
                return part.faces.Length >= 4;
            }

            /// <summary>A face of corners of the piece, going round it, for a piece whose faces are known</summary>
            public void AddFace(int surface, uint smoothingGroup, int side, ReadOnlySpan<int> round)
            {
                BeginFace(surface, true, smoothingGroup, side);
                for (int i = 0; i < round.Length; i++)
                    Corner(round[i]);
            }

            void BeginFace(int surface, bool isShown, uint smoothingGroup, int side)
            {
                faces.Add(new int3(faceCorners.Length, 0, surface));
                shown.Add(isShown);
                smoothing.Add(smoothingGroup);
                sides.Add(side);
            }

            void Corner(int corner)
            {
                faceCorners.Add(corner);
                var face = faces[faces.Length - 1];
                face.y++;
                faces[faces.Length - 1] = face;
            }

            /// <summary>
            /// The faces of the convex hull of the corners, found by wrapping round them: from a face through the lowest
            /// corner, over each of its edges to the face on the other side. Corners on one plane are one face, going round
            /// the outside of them. False when the corners have no inside (fewer than four, or all in one plane).
            /// </summary>
            public bool AddHullFaces<T>(ref T names) where T : struct, IConvexPieceFaces
            {
                return AddHullFaces(ref names, default);
            }

            /// <summary>
            /// The faces of the convex hull of the corners numbered in used (all of them when it is empty), keeping the
            /// numbers the corners have. A corner can be within epsilon of the planes of two faces that meet at a small angle
            /// and further than that from their edge: the faces don't agree on it, and there is no hull. It is looked for
            /// again with a wider epsilon, where the corner is on the edge, up to the width a plane is given on either side of
            /// it (CSGConstants.kFatPlaneWidthEpsilon).
            /// </summary>
            public bool AddHullFaces<T>(ref T names, ReadOnlySpan<int> used) where T : struct, IConvexPieceFaces
            {
                var epsilon = Epsilon;
                do
                {
                    if (AddHullFaces(ref names, used, epsilon))
                        return true;
                    epsilon *= 4;
                }
                while (epsilon < CSGConstants.kFatPlaneWidthEpsilon);
                return false;
            }

            // adds no faces when it finds no hull
            bool AddHullFaces<T>(ref T names, ReadOnlySpan<int> used, double epsilon) where T : struct, IConvexPieceFaces
            {
                var count = corners.Length;
                var usedCount = used.IsEmpty ? count : used.Length;
                if (usedCount < 4)
                    return false;

                NativeArray<double3> points;
                using var _points = points = new NativeArray<double3>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                using var unique = new NativeList<int>(usedCount, Allocator.Temp);
                for (int i = 0; i < count; i++)
                    points[i] = corners[i];
                for (int k = 0; k < usedCount; k++)
                {
                    var i = used.IsEmpty ? k : used[k];
                    var duplicate = false;
                    for (int u = 0; u < unique.Length && !duplicate; u++)
                        duplicate = math.distancesq(points[i], points[unique[u]]) <= epsilon * epsilon;
                    if (!duplicate)
                        unique.Add(i);
                }
                if (unique.Length < 4)
                    return false;

                if (!FirstEdge(points, unique.AsArray(), epsilon, out var first, out var second))
                    return false;

                using var faceOfEdge = new NativeHashMap<int2, int>(count * 4, Allocator.Temp);
                using var open       = new NativeList<int2>(count * 4, Allocator.Temp);
                using var hull       = new NativeList<int>(count, Allocator.Temp);
                using var hullFaces  = new NativeList<int2>(count * 2, Allocator.Temp);  // first corner in hullCorners, count
                using var hullCorners = new NativeList<int>(count * 4, Allocator.Temp);

                // the first face, through the line from the first corner to the second: one way round or the other (when
                // the line lies across a face, only that face is found, and the line isn't one of its edges)
                if (!FaceOverEdge(points, unique.AsArray(), first, second, epsilon, hull) &&
                    !FaceOverEdge(points, unique.AsArray(), second, first, epsilon, hull))
                    return false;
                var maxFaces = count * 4;
                while (true)
                {
                    var faceIndex = hullFaces.Length;
                    hullFaces.Add(new int2(hullCorners.Length, hull.Length));
                    for (int i = 0; i < hull.Length; i++)
                    {
                        var from = hull[i];
                        var to   = hull[(i + 1) % hull.Length];
                        hullCorners.Add(from);
                        if (!faceOfEdge.TryAdd(new int2(from, to), faceIndex))
                            return false;
                        open.Add(new int2(to, from));
                    }

                    // the next edge without a face on its side yet: the face over it goes along it
                    var found = false;
                    while (open.Length > 0 && !found)
                    {
                        var edge = open[open.Length - 1];
                        open.RemoveAt(open.Length - 1);
                        if (faceOfEdge.ContainsKey(edge))
                            continue;
                        if (!FaceOverEdge(points, unique.AsArray(), edge.x, edge.y, epsilon, hull))
                            return false;
                        var along = false;
                        for (int i = 0; i < hull.Length && !along; i++)
                            along = hull[i] == edge.x && hull[(i + 1) % hull.Length] == edge.y;
                        if (!along || hullFaces.Length >= maxFaces)
                            return false;
                        found = true;
                    }
                    if (!found)
                        break;
                }
                if (hullFaces.Length < 4)
                    return false;

                var positions = corners.AsArray().AsReadOnlySpan();
                for (int f = 0; f < hullFaces.Length; f++)
                {
                    var face = hullFaces[f];
                    var faceSpan = hullCorners.AsArray().AsReadOnlySpan().Slice(face.x, face.y);
                    names.Name(faceSpan, positions, epsilon, out var surface, out var isShown, out var smoothingGroup, out var side);
                    BeginFace(surface, isShown, smoothingGroup, side);
                    for (int i = 0; i < face.y; i++)
                        Corner(faceSpan[i]);
                }
                return true;
            }

            /// <summary>
            /// Each of flat, four corners that are to be one face (a side twisted less than the width a plane is given, its
            /// plane made from all four, IConvexPiecePlanes), as one face where the hull has it as two triangles: along
            /// either diagonal, whichever it found convex. The first triangle's name is kept. A corner of the diagonal left in
            /// one other face is on the edge where the two meet (three of the four corners are in that face's plane, all but
            /// on one line): it is no corner, as it isn't in the hull on the other side of the face, and the face is a
            /// triangle.
            /// </summary>
            public void JoinFlat(ReadOnlySpan<int4> flat)
            {
                var joined = false;
                for (int q = 0; q < flat.Length; q++)
                {
                    var quad = flat[q];
                    int first = -1, second = -1, found = 0;
                    for (int f = 0; f < faces.Length && found <= 2; f++)
                    {
                        var face = faces[f];
                        var all  = true;
                        for (int i = 0; i < face.y && all; i++)
                            all = math.any(quad == faceCorners[face.x + i]);
                        if (!all)
                            continue;
                        found++;
                        if (first < 0) first = f; else second = f;
                    }
                    if (found != 2 || faces[first].y != 3 || faces[second].y != 3)
                        continue;

                    // first goes u, v, w and second v, u, x round the edge they share: as one, u, x, v, w
                    var a = faces[first];
                    var b = faces[second];
                    int u = -1, v = -1, w = -1, x = -1;
                    for (int i = 0; i < 3 && u < 0; i++)
                    {
                        var from = faceCorners[a.x + i];
                        var to   = faceCorners[a.x + (i + 1) % 3];
                        for (int k = 0; k < 3; k++)
                        {
                            if (faceCorners[b.x + k] == to && faceCorners[b.x + (k + 1) % 3] == from)
                            {
                                u = from;
                                v = to;
                                w = faceCorners[a.x + (i + 2) % 3];
                                x = faceCorners[b.x + (k + 2) % 3];
                                break;
                            }
                        }
                    }
                    if (u < 0)
                        continue;

                    // the other faces u and v are in
                    int uFaces = 0, uOther = -1, vFaces = 0, vOther = -1;
                    for (int f = 0; f < faces.Length; f++)
                    {
                        if (f == first || f == second)
                            continue;
                        if (HasCorner(faces[f], u)) { uFaces++; uOther = f; }
                        if (HasCorner(faces[f], v)) { vFaces++; vOther = f; }
                    }
                    var dropU = uFaces == 1;
                    var dropV = vFaces == 1;
                    if ((dropU && dropV) || uFaces == 0 || vFaces == 0 ||
                        (dropU && faces[uOther].y < 4) || (dropV && faces[vOther].y < 4))
                        continue;
                    // round an edge of the four corners, not a diagonal, they aren't its halves: with all four they fold over
                    // each other (the corners are so close to one line that the hull has them in another order)
                    if (!dropU && !dropV && !IsDiagonal(quad.xz, u, v) && !IsDiagonal(quad.yw, u, v))
                        continue;
                    var start = faceCorners.Length;
                    if (!dropU) faceCorners.Add(u);
                    faceCorners.Add(x);
                    if (!dropV) faceCorners.Add(v);
                    faceCorners.Add(w);
                    faces[first] = new int3(start, faceCorners.Length - start, a.z);
                    if (dropU) WithoutCorner(uOther, u);
                    if (dropV) WithoutCorner(vOther, v);
                    faces.RemoveAt(second);
                    shown.RemoveAt(second);
                    smoothing.RemoveAt(second);
                    sides.RemoveAt(second);
                    joined = true;
                }
                if (!joined)
                    return;

                // the faces' corners together again, in the order of the faces (Build makes an edge of each)
                using var together = new NativeList<int>(faceCorners.Length, Allocator.Temp);
                for (int f = 0; f < faces.Length; f++)
                {
                    var face = faces[f];
                    var start = together.Length;
                    for (int i = 0; i < face.y; i++)
                        together.Add(faceCorners[face.x + i]);
                    faces[f] = new int3(start, face.y, face.z);
                }
                faceCorners.CopyFrom(together);
            }

            static bool IsDiagonal(int2 diagonal, int u, int v) { return math.all(diagonal == new int2(u, v)) || math.all(diagonal == new int2(v, u)); }

            bool HasCorner(int3 face, int corner)
            {
                for (int i = 0; i < face.y; i++)
                    if (faceCorners[face.x + i] == corner)
                        return true;
                return false;
            }

            // a face's corners but one, after the others (JoinFlat puts them together again)
            void WithoutCorner(int f, int corner)
            {
                var face  = faces[f];
                var start = faceCorners.Length;
                for (int i = 0; i < face.y; i++)
                {
                    var c = faceCorners[face.x + i];
                    if (c != corner)
                        faceCorners.Add(c);
                }
                faces[f] = new int3(start, faceCorners.Length - start, face.z);
            }

            // An edge of the hull: the lowest corner (along z, then y, then x), and the corner the hull goes on to from it
            // as seen along x, so that the plane through them along x has every corner on one side
            static bool FirstEdge(NativeArray<double3> points, NativeArray<int> unique, double epsilon, out int first, out int second)
            {
                first = unique[0];
                for (int u = 1; u < unique.Length; u++)
                {
                    var p = points[unique[u]];
                    var a = points[first];
                    if (p.z < a.z || (p.z == a.z && (p.y < a.y || (p.y == a.y && p.x < a.x))))
                        first = unique[u];
                }
                var start = points[first].yz;
                second = -1;
                var secondOffset = double2.zero;
                for (int u = 0; u < unique.Length; u++)
                {
                    var offset = points[unique[u]].yz - start;
                    var length = math.length(offset);
                    if (length <= epsilon)
                        continue;
                    if (second < 0)
                    {
                        second = unique[u];
                        secondOffset = offset;
                        continue;
                    }
                    // to the right of the line so far: the line turns on to it; on the line: the furthest
                    var turn = secondOffset.x * offset.y - secondOffset.y * offset.x;
                    var scale = math.length(secondOffset);
                    if (turn < -epsilon * scale ||
                        (math.abs(turn) <= epsilon * scale && length > scale))
                    {
                        second = unique[u];
                        secondOffset = offset;
                    }
                }
                return second >= 0;
            }

            // The face of the hull going from corner from to corner to: the plane through them with every corner behind it,
            // found by turning round the line through them; its corners, those on it, going round them seen from outside
            static bool FaceOverEdge(NativeArray<double3> points, NativeArray<int> unique, int from, int to, double epsilon, NativeList<int> hull)
            {
                hull.Clear();
                var a = points[from];
                var b = points[to];
                var along = b - a;
                var alongLength = math.length(along);
                if (alongLength <= epsilon)
                    return false;
                var best = -1;
                var normal = double3.zero;
                for (int u = 0; u < unique.Length; u++)
                {
                    var p = unique[u];
                    if (p == from || p == to)
                        continue;
                    var candidate = math.cross(along, points[p] - a);
                    // on the line through the edge (OnALine)
                    if (OnALine(math.lengthsq(candidate), alongLength * alongLength, math.lengthsq(points[p] - a), math.lengthsq(points[p] - b), epsilon))
                        continue;
                    // in front of the plane so far: the face turns on to it. On it: the face's plane is the one through the
                    // corner furthest from the edge (one just off the line through the edge would tilt it)
                    var side = best < 0 ? 1 : Side(a, b, points[best], normal, points[p], epsilon);
                    if (side > 0 || (side == 0 && math.lengthsq(candidate) > math.lengthsq(normal)))
                    {
                        best = p;
                        normal = candidate;
                    }
                }
                if (best < 0)
                    return false;
                // every corner behind it, or it isn't a face of the hull
                var c = points[best];
                for (int u = 0; u < unique.Length; u++)
                {
                    if (Side(a, b, c, normal, points[unique[u]], epsilon) > 0)
                        return false;
                }

                // the corners on it, going round their outline facing out (along the normal, x along the edge)
                var axisX = along / alongLength;
                var axisY = math.cross(math.normalize(normal), axisX);
                using var onPlane = new NativeList<int>(unique.Length, Allocator.Temp);
                using var flat    = new NativeList<double2>(unique.Length, Allocator.Temp);
                for (int u = 0; u < unique.Length; u++)
                {
                    var offset = points[unique[u]] - a;
                    if (Side(a, b, c, normal, points[unique[u]], epsilon) != 0)
                        continue;
                    onPlane.Add(unique[u]);
                    flat.Add(new double2(math.dot(offset, axisX), math.dot(offset, axisY)));
                }
                Outline(onPlane, flat, epsilon, hull);
                return hull.Length >= 3;
            }

            // Whether d is in front of the plane through a, b and c (1), behind it (-1) or on it (0), normal the cross product
            // of b - a and c - a. On it when the four are flat: their smallest height, from one of them to the plane through
            // the other three, is within epsilon. That is the same whichever three the plane is through, so the faces found
            // from different edges agree on which corners are in one plane; and it is a distance, which the volume they make
            // isn't (through a long thin triangle, a corner far from its plane would be on it)
            static int Side(double3 a, double3 b, double3 c, double3 normal, double3 d, double epsilon)
            {
                var volume  = math.dot(normal, d - a);
                var largest = math.max(math.max(math.lengthsq(normal),                      math.lengthsq(math.cross(b - a, d - a))),
                                       math.max(math.lengthsq(math.cross(c - a, d - a)), math.lengthsq(math.cross(c - b, d - b))));
                if (volume * volume <= epsilon * epsilon * largest)
                    return 0;
                return volume > 0 ? 1 : -1;
            }

            // Whether three corners are on one line: the smallest height of their triangle, from one of them to the line through
            // the other two, is within epsilon; given the squared length of the cross product of two of its sides and the
            // squared lengths of its three sides. The same whichever corner is the one in the middle, and in every face that
            // has the three, so the faces on either side of an edge agree on which corners are in the middle of it
            static bool OnALine(double crossSq, double sideSq0, double sideSq1, double sideSq2, double epsilon)
            {
                return crossSq <= epsilon * epsilon * math.max(sideSq0, math.max(sideSq1, sideSq2));
            }

            // The convex outline of points in a plane, going round counterclockwise, without points in the middle of its sides
            // (Andrew's monotone chain)
            static void Outline(NativeList<int> indices, NativeList<double2> flat, double epsilon, NativeList<int> outline)
            {
                var count = indices.Length;
                for (int i = 1; i < count; i++)
                {
                    for (int j = i; j > 0; j--)
                    {
                        var p = flat[j];
                        var q = flat[j - 1];
                        if (p.x > q.x || (p.x == q.x && p.y >= q.y))
                            break;
                        (flat[j], flat[j - 1])       = (flat[j - 1], flat[j]);
                        (indices[j], indices[j - 1]) = (indices[j - 1], indices[j]);
                    }
                }
                using var chain = new NativeList<int>(count * 2, Allocator.Temp);
                for (int pass = 0; pass < 2; pass++)
                {
                    var start = chain.Length;
                    for (int k = 0; k < count; k++)
                    {
                        var i = pass == 0 ? k : count - 1 - k;
                        while (chain.Length - start >= 2)
                        {
                            var o = flat[chain[chain.Length - 2]];
                            var p = flat[chain[chain.Length - 1]];
                            var q = flat[i];
                            var turn = (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x);
                            if (turn > 0 && !OnALine(turn * turn, math.lengthsq(p - o), math.lengthsq(q - o), math.lengthsq(q - p), epsilon))
                                break;
                            chain.RemoveAt(chain.Length - 1);
                        }
                        chain.Add(i);
                    }
                    // the last of each half is the first of the other
                    chain.RemoveAt(chain.Length - 1);
                }

                // the chain keeps the first and the last point in the order they're taken in, even one that is in the
                // middle of a side (just past the corners at its ends)
                for (int i = 0; i < chain.Length && chain.Length > 3;)
                {
                    var o = flat[chain[(i + chain.Length - 1) % chain.Length]];
                    var p = flat[chain[i]];
                    var q = flat[chain[(i + 1) % chain.Length]];
                    var turn = (p.x - o.x) * (q.y - o.y) - (p.y - o.y) * (q.x - o.x);
                    if (OnALine(turn * turn, math.lengthsq(p - o), math.lengthsq(q - o), math.lengthsq(q - p), epsilon))
                    {
                        chain.RemoveAt(i);
                        i = 0;
                        continue;
                    }
                    i++;
                }
                outline.Clear();
                for (int i = 0; i < chain.Length; i++)
                    outline.Add(indices[chain[i]]);
            }

            /// <summary>The brush made of the faces found: facing out of it, each edge joined to the same edge of the face on its
            /// other side, only the corners its faces use</summary>
            public bool Build(in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, Allocator allocator,
                              out BlobAssetReference<BrushMeshBlob> brushMesh)
            {
                return Build(in surfaceDefinitionBlob, float4x4.identity, allocator, out brushMesh);
            }

            /// <summary>The brush made of the faces found, its corners moved by transform. It is checked where its faces were
            /// found: moved, the corners of a thin face can round to either side of it</summary>
            public bool Build(in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, float4x4 transform, Allocator allocator,
                              out BlobAssetReference<BrushMeshBlob> brushMesh)
            {
                var none = default(NoBrushMappings);
                return Build(in surfaceDefinitionBlob, transform, allocator, ref none, out brushMesh);
            }

            /// <summary>The same, its faces mapped as mappings has them once the brush is moved</summary>
            public bool Build<T>(in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, float4x4 transform, Allocator allocator,
                                 ref T mappings, out BlobAssetReference<BrushMeshBlob> brushMesh) where T : struct, IBrushMappings
            {
                var none = default(NoPiecePlanes);
                return Build(in surfaceDefinitionBlob, transform, allocator, ref mappings, ref none, out brushMesh);
            }

            /// <summary>The same, its faces in the planes inputPlanes has for them. Without logErrors it says nothing of a
            /// brush that isn't valid; without check it is built however thin it is, for
            /// faces that can't be wrong, and insideOut has them all face in</summary>
            public bool Build<T, P>(in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, float4x4 transform, Allocator allocator,
                                    ref T mappings, ref P inputPlanes, out BlobAssetReference<BrushMeshBlob> brushMesh, bool logErrors = true, bool check = true, bool insideOut = false)
                where T : struct, IBrushMappings
                where P : struct, IConvexPiecePlanes
            {
                brushMesh = default;

                // the corners the faces use, numbered again in order
                NativeArray<int> vertexOf;
                using var _vertexOf = vertexOf = new NativeArray<int>(corners.Length, Allocator.Temp);
                for (int i = 0; i < vertexOf.Length; i++)
                    vertexOf[i] = -1;
                var vertexCount = 0;
                for (int i = 0; i < faceCorners.Length; i++)
                {
                    if (vertexOf[faceCorners[i]] < 0)
                        vertexOf[faceCorners[i]] = vertexCount++;
                }
                var middle = double3.zero;
                for (int i = 0; i < corners.Length; i++)
                {
                    if (vertexOf[i] >= 0)
                        middle += corners[i];
                }
                middle /= math.max(1, vertexCount);
                var mirrors = math.determinant(new float3x3(transform.c0.xyz, transform.c1.xyz, transform.c2.xyz)) < 0;

                // facing out: Newell's normal of a face points away from the middle
                for (int f = 0; f < faces.Length; f++)
                {
                    var face   = faces[f];
                    var normal = double3.zero;
                    var center = double3.zero;
                    for (int i = 0; i < face.y; i++)
                    {
                        double3 curr = corners[faceCorners[face.x + i]];
                        double3 next = corners[faceCorners[face.x + (i + 1) % face.y]];
                        normal += new double3((curr.y - next.y) * (curr.z + next.z),
                                              (curr.z - next.z) * (curr.x + next.x),
                                              (curr.x - next.x) * (curr.y + next.y));
                        center += curr;
                    }
                    // a transform that mirrors turns a face inside out: wound the other way round, it faces out once moved
                    if ((math.dot(normal, center / face.y - middle) < 0) != (mirrors != insideOut))
                    {
                        for (int i = 0, j = face.y - 1; i < j; i++, j--)
                            (faceCorners[face.x + i], faceCorners[face.x + j]) = (faceCorners[face.x + j], faceCorners[face.x + i]);
                    }
                }

                ref var surfaces = ref surfaceDefinitionBlob.Value;
                using var builder = new BlobBuilder(Allocator.Temp);
                ref var root = ref builder.ConstructRoot<BrushMeshBlob>();
                var localVertices = builder.Allocate(ref root.localVertices, vertexCount);
                for (int i = 0; i < corners.Length; i++)
                {
                    if (vertexOf[i] >= 0)
                        localVertices[vertexOf[i]] = corners[i];
                }
                var polygons  = builder.Allocate(ref root.polygons, faces.Length);
                var halfEdges = builder.Allocate(ref root.halfEdges, faceCorners.Length);
                // a half edge ends at its corner: the one after the corner it starts at
                using var edgeOf = new NativeHashMap<int2, int>(faceCorners.Length, Allocator.Temp);
                for (int f = 0; f < faces.Length; f++)
                {
                    var face    = faces[f];
                    var surface = surfaces.surfaces[face.z];
                    if (!shown[f])
                        surface.destinationFlags = SurfaceDestinationFlags.None;
                    if (smoothing[f] != 0)
                        surface.details.smoothingGroup = smoothing[f];
                    polygons[f] = new BrushMeshBlob.Polygon { firstEdge = face.x, edgeCount = face.y, descriptionIndex = face.z, surface = surface };
                    for (int i = 0; i < face.y; i++)
                    {
                        var from = vertexOf[faceCorners[face.x + i]];
                        var to   = vertexOf[faceCorners[face.x + (i + 1) % face.y]];
                        halfEdges[face.x + i] = new BrushMeshBlob.HalfEdge { vertexIndex = to, twinIndex = -1 };
                        edgeOf.TryAdd(new int2(from, to), face.x + i);
                    }
                }
                for (int f = 0; f < faces.Length; f++)
                {
                    var face = faces[f];
                    for (int i = 0; i < face.y; i++)
                    {
                        var from = vertexOf[faceCorners[face.x + i]];
                        var to   = vertexOf[faceCorners[face.x + (i + 1) % face.y]];
                        if (edgeOf.TryGetValue(new int2(to, from), out var twin))
                        {
                            var halfEdge = halfEdges[face.x + i];
                            halfEdge.twinIndex = twin;
                            halfEdges[face.x + i] = halfEdge;
                        }
                    }
                }

                if (check && !Validate(in localVertices, in halfEdges, in polygons, logErrors))
                    return false;

                // the planes too are made where the faces were found, and moved: made again from the moved corners, the
                // plane of a thin face would tilt by their rounding
                var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
                root.localPlaneCount = polygons.Length;
                var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
                CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
                var movePlane = math.transpose(math.inverse(new double4x4(transform)));
                for (int p = 0; p < localPlanes.Length; p++)
                {
                    var plane = math.mul(movePlane, (double4)localPlanes[p]);
                    plane /= math.length(plane.xyz);
                    localPlanes[p] = (float4)(mirrors ? -plane : plane);
                    var face = faces[p];
                    if (inputPlanes.Plane(faceCorners.AsArray().AsReadOnlySpan().Slice(face.x, face.y), out var inputPlane))
                        localPlanes[p] = FacingLike(inputPlane, localPlanes[p]);
                }
                for (int i = 0; i < localVertices.Length; i++)
                    localVertices[i] = math.transform(transform, localVertices[i]);
                UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
                root.localBounds = CalculateBounds(in localVertices);
                mappings.Add(polygons, in halfEdges, in localVertices, in localPlanes, sides.AsArray().AsReadOnlySpan());
                brushMesh = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Confirmed to dispose
                return true;
            }

            public void Dispose()
            {
                if (corners.IsCreated)     corners.Dispose();
                if (faceCorners.IsCreated) faceCorners.Dispose();
                if (faces.IsCreated)       faces.Dispose();
                if (shown.IsCreated)       shown.Dispose();
                if (smoothing.IsCreated)   smoothing.Dispose();
                if (sides.IsCreated)       sides.Dispose();
            }
        }
    }
}
