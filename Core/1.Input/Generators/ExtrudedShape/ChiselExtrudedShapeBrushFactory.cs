using System.Runtime.CompilerServices;
using System.Collections.Generic;
using Unity.Mathematics;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        static BlobBuilderArray<float3> GetExtrudedVertices(UnsafeList<SegmentVertex> shapeVertices, Range range, Matrix4x4 matrix0, Matrix4x4 matrix1, in BlobBuilder builder, ref BrushMeshBlob root, out NativeArray<int> segmentIndices, Allocator allocator)
        {
            const int pathSegments = 2;
            var rangeLength = range.Length;
            var vertexCount = rangeLength * pathSegments;

            segmentIndices = default;
            if (range.Length <= 0)
            {
                Debug.LogError($"range.Length <= 0");
                return default;
            }

            if (range.start < 0)
            {
                Debug.LogError($"range.start < 0");
                return default;
            }

            if (range.end > shapeVertices.Length)
            {
                Debug.LogError($"range.end {range.end} > shapeVertices.length {shapeVertices.Length}");
                return default;
            }


            var localVertices = builder.Allocate(ref root.localVertices, vertexCount);
            segmentIndices = new NativeArray<int>(vertexCount, allocator);

            for (int s = range.start, v = 0; s < range.end; s++, v++)
            {
                Debug.Assert(s < shapeVertices.Length);
                var srcPoint   = shapeVertices[s].position;
                var srcSegment = shapeVertices[s].segmentIndex;
                var srcPoint3  = new float3(srcPoint.x, srcPoint.y, 0);
                localVertices[              v] = matrix0.MultiplyPoint(srcPoint3);
                localVertices[rangeLength + v] = matrix1.MultiplyPoint(srcPoint3);
                segmentIndices[              v] = srcSegment + 2;
                segmentIndices[rangeLength + v] = srcSegment + 2;
                Debug.Assert(rangeLength + v < vertexCount);
            }
            return localVertices;
        }

        // The faces of the sides of a piece built by CreateExtrudedSubMesh get their smoothing group (SideGroup), and in sides
        // the side of the shape each face is of (as ExtrudedPieceFaces has them; -1 for the ends and cuts)
        static void SmoothSides(BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                in UnsafeList<SegmentVertex> polygonVerticesArray, Range range, in UnsafeList<CornerSource> sources, uint curveGroups,
                                in BlobAssetReference<ChiselCurve2DBlob> curve, System.Span<int> sides)
        {
            var segments = range.Length;
            for (int p = 0; p < polygons.Length; p++)
                sides[p] = -1;
            for (int p = 2; p < polygons.Length; p++)
            {
                // a side's corners are those of the edge it runs along, at either end of the brush: from one corner to the next
                var a = -1;
                var b = -1;
                var firstEdge = polygons[p].firstEdge;
                for (int e = firstEdge; e < firstEdge + polygons[p].edgeCount && b < 0; e++)
                {
                    var corner = halfEdges[e].vertexIndex % segments;
                    if (a < 0) a = corner;
                    else if (corner != a) b = corner;
                }
                if (b < 0)
                    continue;
                var from   = ((a + 1) % segments == b) ? a : b;
                var vertex = polygonVerticesArray[range.start + from];
                var source = Source(in sources, range.start + from);
                var group  = SideGroup(vertex, source, curveGroups, in curve);
                if (group != 0)
                    polygons[p].surface.details.smoothingGroup = group;
                sides[p] = vertex.cut ? -1 : source;
            }
        }

        // the group the shape's smooth sides are in: along the whole path, which turns in small steps (ChiselPathBlob)
        const uint kSmoothSidesGroup = 1;

        // The first of the smoothing groups the sides of the shape (one each, by corner) are in along a step of a curve of
        // the path (ChiselPathBlob.GetUnsafeMatrices): none on a straight segment
        static uint CurveGroups(in UnsafeList<ushort> pathCurves, int step, int corners)
        {
            if (!pathCurves.IsCreated || step >= pathCurves.Length || pathCurves[step] == 0)
                return 0;
            return kSmoothSidesGroup + 1 + (uint)((pathCurves[step] - 1) * corners);
        }

        // The smoothing group of the side of the shape from a corner of it (source, the corner of the whole shape): its
        // smooth sides' when it is smooth, else along a curve of the path one of its own (curveGroups, CurveGroups), so its
        // corners with the other sides stay sharp; none for a cut between pieces
        static uint SideGroup(SegmentVertex vertex, int source, uint curveGroups, in BlobAssetReference<ChiselCurve2DBlob> curve)
        {
            if (vertex.cut)
                return 0;
            if (curve.IsCreated && vertex.segmentIndex >= 0 && vertex.segmentIndex < curve.Value.controlPoints.Length &&
                curve.Value.controlPoints[vertex.segmentIndex].smoothSide)
                return kSmoothSidesGroup;
            return curveGroups == 0 ? 0 : curveGroups + (uint)source;
        }

        // the fold (radians) a piece of a twisted side may have across its diagonal, its twist over how far it travels
        internal const float kSideFold = math.PI / 90;

        /// <summary>
        /// How many pieces the side of the shape from a to b is cut into across its width along the step from matrix0 to
        /// matrix1. A twisted side (its corners at one end out of the plane of those at the other) is two triangles,
        /// folded across their diagonal by about its twist over how far it travels one way, and over how wide it is the
        /// other. Cut in k, each piece is k times narrower and k times less twisted: the first fold goes down k times, the
        /// second doesn't (only more steps of the path take it down). So it is cut until the first is kSideFold for each
        /// piece, or no more than the second, into no more than maxPieces
        /// </summary>
        internal static int SidePieceCount(float2 a, float2 b, float4x4 matrix0, float4x4 matrix1, int maxPieces)
        {
            if (maxPieces <= 1 || SideIsFlat(a, b, matrix0, matrix1))
                return 1;
            var a0 = math.transform(matrix0, new float3(a, 0)); var b0 = math.transform(matrix0, new float3(b, 0));
            var a1 = math.transform(matrix1, new float3(a, 0)); var b1 = math.transform(matrix1, new float3(b, 0));
            var normal = math.cross(b0 - a0, a1 - a0);
            var area   = math.length(normal);
            if (area <= 1e-12f)
                return 1;
            var twist = math.abs(math.dot(normal / area, b1 - a0));
            if (twist <= kTravelEpsilon)
                return 1;
            // each point of the side travels a blend of what its corners do (the step moves the shape's plane as a whole)
            var travelA = a1 - a0;
            var change  = (b1 - b0) - travelA;
            var least   = math.length(travelA + change * math.saturate(-math.dot(travelA, change) / math.max(math.lengthsq(change), 1e-12f)));
            var width   = (math.distance(a0, b0) + math.distance(a1, b1)) * 0.5f;
            var travel  = math.max(least, kTravelEpsilon);
            var pieces  = (int)math.clamp(math.ceil(math.min(twist / (travel * kSideFold), width / travel)), 1, maxPieces);
            // each piece's plane is turned a little from the whole side's, and its twist with it: the fewest that are enough
            while (pieces < maxPieces && !PiecesFoldLittle(a0, b0, a1, b1, pieces))
                pieces++;
            while (pieces > 1 && PiecesFoldLittle(a0, b0, a1, b1, pieces - 1))
                pieces--;
            return pieces;
        }

        // Whether each of the pieces the side a0 b0 (at a step's start) to a1 b1 (at its end) is cut into folds by no more
        // than kSideFold, or is no wider than it travels (SidePieceCount)
        static bool PiecesFoldLittle(float3 a0, float3 b0, float3 a1, float3 b1, int pieces)
        {
            for (int j = 0; j < pieces; j++)
            {
                float from = j / (float)pieces, to = (j + 1) / (float)pieces;
                var p0 = math.lerp(a0, b0, from); var q0 = math.lerp(a0, b0, to);
                var p1 = math.lerp(a1, b1, from); var q1 = math.lerp(a1, b1, to);
                var normal = math.cross(q0 - p0, p1 - p0);
                var area   = math.length(normal);
                if (area <= 1e-12f)
                    continue;
                var twist   = math.abs(math.dot(normal / area, q1 - p0));
                var travelP = p1 - p0;
                var change  = (q1 - q0) - travelP;
                var travel  = math.max(math.length(travelP + change * math.saturate(-math.dot(travelP, change) / math.max(math.lengthsq(change), 1e-12f))), kTravelEpsilon);
                var width   = (math.distance(p0, q0) + math.distance(p1, q1)) * 0.5f;
                if (twist > travel * kSideFold && width > travel)
                    return false;
            }
            return true;
        }

        // Whether a side of the piece of the shape from matrix0 to matrix1 doesn't lie in a plane (by more than
        // kTravelEpsilon): the path turns the shape round the way it goes, or a revolved shape's side is
        // slanted
        static bool IsWarped(in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix0, float4x4 matrix1)
        {
            // the squared distance within which CreateExtrudedSubMesh takes a corner at both ends to be one
            const float kSameCorner = 0.0001f;
            for (int i = range.start; i < range.end; i++)
            {
                var a  = shapeVertices[i].position;
                var b  = shapeVertices[i + 1 < range.end ? i + 1 : range.start].position;
                var v0 = math.transform(matrix0, new float3(a, 0));
                var v1 = math.transform(matrix0, new float3(b, 0));
                var v2 = math.transform(matrix1, new float3(b, 0));
                var v3 = math.transform(matrix1, new float3(a, 0));
                // a side that is a triangle, or nothing, lies in a plane. CreateExtrudedSubMesh makes a side whose corners at its
                // two ends are within kSameCorner a triangle, but keeps both: only right when they're one corner (as BuildHull
                // has it), else the one it leaves out can be off the triangle's plane
                var corner03 = math.lengthsq(v0 - v3);
                var corner12 = math.lengthsq(v1 - v2);
                var same     = kTravelEpsilon * kTravelEpsilon;
                if ((corner03 < kSameCorner && corner03 > same) || (corner12 < kSameCorner && corner12 > same))
                    return true;
                if (corner03 <= same || corner12 <= same)
                    continue;
                // a twisted side is two triangles, as the piece beside it has it
                if (SideTwist(a, b, matrix0, matrix1) > kTwisted)
                    return true;
            }
            return false;
        }

        // how far apart the diagonals of a side may be for it to be flat (Twist): one further out of its plane is two
        // triangles (TwistedPath)
        const float kTwisted = kTravelEpsilon;

        // How far apart the two diagonals of the side a0 b0 (at a step's start) to a1 b1 (at its end) are: how far it is
        // out of a plane, the same whichever way round it is given. A side that crosses the line the step turns round
        // (where the shape is wider than the bend) is flat but crossed, its diagonals close to parallel: then no further
        // than a corner is from the plane through the other three, measured on the largest of those triangles. For a side
        // that isn't crossed, and is close to flat, that is no closer than the diagonals are. In doubles, as the diagonals'
        // cross product is small where a corner hardly moves
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Twist(double3 a0, double3 b0, double3 a1, double3 b1)
        {
            var across = math.lengthsq(math.cross(b1 - a0, a1 - b0));
            var largest = math.max(math.max(across, math.lengthsq(math.cross(b0 - a0, a1 - a0))),
                                   math.max(math.max(math.lengthsq(math.cross(b0 - a0, b1 - a0)), math.lengthsq(math.cross(a1 - a0, b1 - a0))),
                                            math.lengthsq(math.cross(b0 - b1, a1 - b1))));
            if (!(largest > 1e-24))
                return 0;
            var volume = math.abs(math.dot(b0 - a0, math.cross(a1 - a0, b1 - a0)));
            return (float)(volume / math.sqrt(largest));
        }

        // How far the side of the shape from a to b is out of a plane in the step from matrix0 to matrix1 (Twist)
        internal static float SideTwist(float2 a, float2 b, float4x4 matrix0, float4x4 matrix1) { return SideTwist(a, b, a, b, matrix0, matrix1); }

        // the same for one from a to b at the step's start and from aEnd to bEnd at its end
        static float SideTwist(float2 a, float2 b, float2 aEnd, float2 bEnd, float4x4 matrix0, float4x4 matrix1)
        {
            var m0 = (double4x4)matrix0;
            var m1 = (double4x4)matrix1;
            return Twist(math.transform(m0, new double3(a, 0)),    math.transform(m0, new double3(b, 0)),
                         math.transform(m1, new double3(aEnd, 0)), math.transform(m1, new double3(bEnd, 0)));
        }

        // The faces of a piece made as a convex hull (IsWarped): its first corners the shape at one end, then the same
        // corners at the other, those at matrix0 (the second ones when reversed) on z = 0. The ends are the caps, as
        // CreateExtrudedSubMesh has them, a face on z = 0 being matrix0's even with corners of the other end on it (on the
        // line the step turns the shape round, put exactly on it by BuildHull); any other face is of the side
        // along the edge of the shape it runs over, from the shape's corner the edge starts at, in its group (SideGroup),
        // and of no side when that edge is a cut between pieces
        struct ExtrudedPieceFaces : IConvexPieceFaces, IConvexPiecePlanes
        {
            public UnsafeList<SegmentVertex>                shapeVertices;
            public UnsafeList<CornerSource>                 sources;
            public Range                                    range;
            public float4x4                                 matrix0;    // the step's start, its brushes' space
            public float4x4                                 matrix1;    // the step's end
            public float4x4                                 toEnd;      // from the start's space to the end's
            public BlobAssetReference<ChiselCurve2DBlob>    curve;
            public int                                      surfaceCount;
            public uint                                     curveGroups;
            public bool                                     reversed;

            public void Name(System.ReadOnlySpan<int> faceCorners, System.ReadOnlySpan<float3> corners, double epsilon, out int surface, out bool shown, out uint smoothingGroup, out int side)
            {
                var count = range.Length;
                shown          = true;
                smoothingGroup = 0;
                side           = -1;

                // a corner the path doesn't move (on a revolved shape's axis) is at both ends, given only once
                bool atStart = true, atEnd = true, onMatrix0 = true;
                for (int q = 0; q < faceCorners.Length; q++)
                {
                    var corner = faceCorners[q];
                    var first = corner < count;
                    var both  = first && math.distancesq((double3)corners[corner], corners[corner + count]) <= epsilon * epsilon;
                    atStart   &= first;
                    atEnd     &= !first || both;
                    onMatrix0 &= first != reversed || math.abs(corners[corner].z) <= epsilon;
                }
                if (atStart || atEnd || onMatrix0)
                {
                    surface = onMatrix0 ? (reversed ? 1 : 0) : atStart ? 0 : 1;
                    return;
                }

                var from = faceCorners[0] % count;
                for (int q = 0; q < faceCorners.Length; q++)
                {
                    var a = faceCorners[q] % count;
                    var b = faceCorners[(q + 1) % faceCorners.Length] % count;
                    if ((a + 1) % count == b) { from = a; break; }
                    if ((b + 1) % count == a) { from = b; break; }
                }
                var vertex = shapeVertices[range.start + from];
                var source = Source(in sources, range.start + from);
                surface = math.clamp(vertex.segmentIndex + 2, 0, surfaceCount - 1);
                smoothingGroup = SideGroup(vertex, source, curveGroups, in curve);
                side = vertex.cut ? -1 : source;
            }

            // Every brush of a step with a face makes its plane the same way (PlaneThrough): from the face's corners that are
            // corners of the piece, moved by the step's start. A face of corners at an end is in that end's plane, made from
            // its matrix, as the step on its other side has it. The corners where the piece was cut (KeepBetweenItsEnds) are
            // left out
            public readonly bool Plane(System.ReadOnlySpan<int> faceCorners, out double4 plane)
            {
                plane = default;
                var count = range.Length;
                System.Span<double3> points = stackalloc double3[faceCorners.Length];
                var n = 0;
                bool atStart = true, atEnd = true;
                for (int q = 0; q < faceCorners.Length; q++)
                {
                    var corner = faceCorners[q];
                    if (corner >= count * 2)
                        continue;
                    // a corner of the end put on the start's plane (EndCorner) is on it, one the step doesn't move is at
                    // both ends
                    var i     = range.start + corner % count;
                    var start = new float3(shapeVertices[i].position, 0);
                    var end   = EndCorner(toEnd, new float3(EndPosition(in shapeVertices, in sources, i), 0));
                    var isEnd = (corner < count) == reversed;
                    atStart &= !isEnd || end.z == 0;
                    atEnd   &= isEnd || math.all(end == start);
                    points[n++] = math.transform(matrix0, isEnd ? end : start);
                }
                if (n < 3)
                    return false;
                if (atStart || atEnd)
                {
                    plane = EndsPlane(atStart ? matrix0 : matrix1);
                    return true;
                }
                return PlaneThrough(points.Slice(0, n), out plane);
            }
        }

        // The plane through the points of a face, given in order round it: the same to the last bit whichever point they're
        // given from and whichever way round, going round from the lowest (by x, y, then z) to the lower of its neighbors
        static bool PlaneThrough(System.ReadOnlySpan<double3> points, out double4 plane)
        {
            var n      = points.Length;
            var lowest = 0;
            for (int k = 1; k < n; k++)
                if (IsLower(points[k], points[lowest])) lowest = k;
            var step   = IsLower(points[(lowest + 1) % n], points[(lowest + n - 1) % n]) ? 1 : n - 1;
            var normal = double3.zero;
            var center = double3.zero;
            for (int k = 0, index = lowest; k < n; k++)
            {
                var current = points[index];
                index = (index + step) % n;
                var next = points[index];
                normal += new double3((current.y - next.y) * (current.z + next.z),
                                      (current.z - next.z) * (current.x + next.x),
                                      (current.x - next.x) * (current.y + next.y));
                center += current;
            }
            plane = default;
            var length = math.length(normal);
            if (!(length > 0))
                return false;
            normal /= length;
            plane = new double4(normal, -math.dot(normal, center / n));
            return true;
        }

        static bool IsLower(double3 a, double3 b)
        {
            if (a.x != b.x) return a.x < b.x;
            if (a.y != b.y) return a.y < b.y;
            return a.z < b.z;
        }

        // the plane the shape is in at a matrix of the path
        static double4 EndsPlane(float4x4 matrix)
        {
            var normal = math.normalize(math.cross((double3)matrix.c0.xyz, (double3)matrix.c1.xyz));
            return new double4(normal, -math.dot(normal, (double3)matrix.c3.xyz));
        }

        // A piece of the shape from matrix0 to matrix1 as the convex hull of its two ends (see ExtrudedPieceFaces), its start
        // cap at matrix1 when reversed; hull is made the first time it is needed and kept for the next piece.
        // Its faces are found, and the brush checked, in matrix0's space, where the shape at matrix0 is exactly on z = 0: a
        // corner at matrix1 that doesn't go along the path (on the line a step turns the shape round, CrossesItsTurn) is put
        // exactly on it too, and one that doesn't move at all is one corner at both ends. In the world they'd be off it by a
        // rounding, and the corners on that plane couldn't be told from corners just in front of or behind it
        static bool BuildHull(ref ConvexPiece hull, in UnsafeList<SegmentVertex> shapeVertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1, bool reversed,
                              uint curveGroups, in BlobAssetReference<ChiselCurve2DBlob> curveBlob, in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                              ref SideMappings mappings, Allocator allocator, out BlobAssetReference<BrushMeshBlob> brushMesh)
        {
            brushMesh = default;
            var count = range.Length;
            if (!hull.corners.IsCreated)
                hull = new ConvexPiece(count * 2, Allocator.Temp);
            hull.Clear();
            hull.corners.Resize(count * 2, NativeArrayOptions.UninitializedMemory);
            var names   = PieceFaces(in shapeVertices, range, in sources, matrix0, matrix1, reversed, curveGroups, in curveBlob, in surfaceDefinitionBlob);
            var startAt = reversed ? count : 0;
            var endAt   = reversed ? 0 : count;
            for (int i = 0; i < count; i++)
            {
                hull.corners[startAt + i] = new float3(shapeVertices[range.start + i].position, 0);
                hull.corners[endAt   + i] = EndCorner(names.toEnd, new float3(EndPosition(in shapeVertices, in sources, range.start + i), 0));
            }

            // Its flat sides are one face each (JoinFlatSides), and it is cut where it goes past the step's ends
            // (KeepBetweenItsEnds). A flat side with a corner all but on one of its edges can fold as one face: then the brush
            // has its flat sides as the hull has them. If it can't be cut either, with too little past an end to leave faces
            // there, it is the hull: that is less than the width CSG takes as touching
            const int kJoined = 0, kHull = 2;
            for (int attempt = kJoined; attempt <= kHull; attempt++)
            {
                hull.ClearFaces(count * 2);
                if (!hull.AddHullFaces(ref names))
                    return false;
                if (attempt == kJoined)
                    JoinFlatSides(ref hull, in shapeVertices, range, in sources, matrix0, matrix1, startAt, endAt);
                if (attempt != kHull && !KeepBetweenItsEnds(ref hull, names.toEnd, startAt, endAt, count, reversed))
                    return false;
                if (hull.Build(in surfaceDefinitionBlob, matrix0, allocator, ref mappings, ref names, out brushMesh, logErrors: attempt == kHull))
                    return true;
            }
            return false;
        }

        // Whether the side of the shape from a to b is flat in the step from matrix0 to matrix1 (in the order the path
        // goes, so the pieces on both sides of it find the same): one face, not two triangles. A triangle, where a corner
        // doesn't move, or twisted no more than kTwisted
        static bool SideIsFlat(float2 a, float2 b, float4x4 matrix0, float4x4 matrix1) { return SideIsFlat(a, b, a, b, matrix0, matrix1); }

        static bool SideIsFlat(float2 a, float2 b, float2 aEnd, float2 bEnd, float4x4 matrix0, float4x4 matrix1)
        {
            var a0 = math.transform(matrix0, new float3(a, 0));    var b0 = math.transform(matrix0, new float3(b, 0));
            var a1 = math.transform(matrix1, new float3(aEnd, 0)); var b1 = math.transform(matrix1, new float3(bEnd, 0));
            if (math.distancesq(a0, a1) <= kTravelEpsilon * kTravelEpsilon || math.distancesq(b0, b1) <= kTravelEpsilon * kTravelEpsilon)
                return true;
            return SideTwist(a, b, aEnd, bEnd, matrix0, matrix1) <= kTwisted;
        }

        // The flat sides of a piece of the shape from matrix0 to matrix1 (SideIsFlat) that its hull has as two triangles,
        // as one face each; its corners at the start from startAt, at the end from endAt
        static void JoinFlatSides(ref ConvexPiece hull, in UnsafeList<SegmentVertex> shapeVertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1, int startAt, int endAt)
        {
            var count = range.Length;
            NativeArray<int4> flat;
            using var _flat = flat = new NativeArray<int4>(count, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var found = 0;
            for (int i = 0; i < count; i++)
            {
                var j = i + 1 < count ? i + 1 : 0;
                if (SideIsFlat(in shapeVertices, in sources, range.start + i, range.start + j, matrix0, matrix1))
                    flat[found++] = new int4(startAt + i, startAt + j, endAt + j, endAt + i);
            }
            if (found > 0)
                hull.JoinFlat(flat.AsReadOnlySpan().Slice(0, found));
        }

        // how a step's piece names its faces and makes their planes (ExtrudedPieceFaces)
        static ExtrudedPieceFaces PieceFaces(in UnsafeList<SegmentVertex> shapeVertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1,
                                             bool reversed, uint curveGroups,
                                             in BlobAssetReference<ChiselCurve2DBlob> curveBlob, in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob)
        {
            return new ExtrudedPieceFaces
            {
                shapeVertices = shapeVertices,
                sources       = sources,
                range         = range,
                matrix0       = matrix0,
                matrix1       = matrix1,
                toEnd         = math.mul(math.inverse(matrix0), matrix1),
                curve         = curveBlob,
                surfaceCount  = surfaceDefinitionBlob.Value.surfaces.Length,
                curveGroups   = curveGroups,
                reversed      = reversed
            };
        }

        // A step's parts are each on one side of the planes its ends are in (StepParts), but for corners within the width
        // they're cut at (kTravelEpsilon): such a corner past the other end's plane would have the hull's faces there off
        // it, and off the faces the next step has in it, and the CSG would leave the slivers between them. The hull is cut
        // at that plane, the face there taking that end's surface
        static bool KeepBetweenItsEnds(ref ConvexPiece hull, float4x4 toEnd, int startAt, int endAt, int count, bool reversed)
        {
            var epsilon = hull.Epsilon;
            EndPlane(toEnd, out var endNormal, out var endOffset);
            PastItsEnds(in hull.corners, startAt, endAt, count, endNormal, endOffset, epsilon, out var pastStart, out var pastEnd, out var startSide, out var endSide);
            if (!pastStart && !pastEnd)
                return true;

            var part = new ConvexPiece(hull.corners.Length * 2, Allocator.Temp);
            try
            {
                if (pastStart)
                {
                    var plane = new double4(0, 0, -startSide, 0);
                    if (!hull.CutInto(ref part, plane, epsilon, reversed ? 1 : 0, true, 0, -1))
                        return false;
                    hull.CopyFrom(in part);
                }
                if (pastEnd)
                {
                    var plane = -endSide * new double4(endNormal, endOffset);
                    if (!hull.CutInto(ref part, plane, epsilon, reversed ? 0 : 1, true, 0, -1))
                        return false;
                    hull.CopyFrom(in part);
                }
                return true;
            }
            finally
            {
                part.Dispose();
            }
        }

        // the plane the end of a step is in, in its start's space (where the start is on z = 0)
        static void EndPlane(float4x4 toEnd, out double3 normal, out double offset)
        {
            normal = math.normalize((double3)math.cross(toEnd.c0.xyz, toEnd.c1.xyz));
            offset = -math.dot(normal, (double3)toEnd.c3.xyz);
        }

        // Whether a corner of a step (corners at its start from startAt, at its end from endAt) is past its start's plane
        // (z = 0), or past its end's plane, by more than epsilon; and which way the step goes from each (1 or -1): where
        // its corners at the other end are furthest from it
        static void PastItsEnds(in NativeList<float3> corners, int startAt, int endAt, int count, double3 endNormal, double endOffset, double epsilon,
                                out bool pastStart, out bool pastEnd, out double startSide, out double endSide)
        {
            double furthestFromStart = 0, furthestFromEnd = 0;
            for (int i = 0; i < count; i++)
            {
                var fromStart = (double)corners[endAt + i].z;
                var fromEnd   = math.dot(endNormal, (double3)corners[startAt + i]) + endOffset;
                if (math.abs(fromStart) > math.abs(furthestFromStart)) furthestFromStart = fromStart;
                if (math.abs(fromEnd)   > math.abs(furthestFromEnd))   furthestFromEnd   = fromEnd;
            }
            startSide = furthestFromStart < 0 ? -1 : 1;
            endSide   = furthestFromEnd   < 0 ? -1 : 1;
            // any corner: one put on the start's plane is moved off the end's a little
            pastStart = false;
            pastEnd   = false;
            for (int i = 0; i < count * 2; i++)
            {
                pastStart |= startSide * corners[i].z < -epsilon;
                pastEnd   |= endSide * (math.dot(endNormal, (double3)corners[i]) + endOffset) < -epsilon;
            }
        }

        // whether a piece of the shape from matrix0 to matrix1 has a corner past the plane of the step's other end (to be
        // cut off there, KeepBetweenItsEnds), as its hull would have it
        static bool GoesPastItsEnds(ref ConvexPiece hull, in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix0, float4x4 matrix1)
        {
            var count = range.Length;
            if (!hull.corners.IsCreated)
                hull = new ConvexPiece(count * 2, Allocator.Temp);
            hull.Clear();
            var toEnd = math.mul(math.inverse(matrix0), matrix1);
            for (int i = 0; i < count; i++)
                hull.corners.Add(new float3(shapeVertices[range.start + i].position, 0));
            for (int i = 0; i < count; i++)
            {
                var end = math.transform(toEnd, hull.corners[i]);
                if (math.abs(end.z) <= kTravelEpsilon)
                    end.z = 0;
                hull.corners.Add(end);
            }
            EndPlane(toEnd, out var endNormal, out var endOffset);
            PastItsEnds(in hull.corners, 0, count, count, endNormal, endOffset, hull.Epsilon, out var pastStart, out var pastEnd, out _, out _);
            return pastStart || pastEnd;
        }

        /// <summary>Where a side of the shape is cut across its width in every step that twists it: pieces of equal width,
        /// the same along the whole path, so the steps have the same corners where they meet</summary>
        internal struct SideCuts
        {
            public float2   from, to;
            public int      pieces;
        }

        // The cuts of each side of the shape (by the corner it starts from): as many as the step that twists it most needs
        // (SidePieceCount), none for a cut between pieces
        internal static UnsafeList<SideCuts> CutSides(in UnsafeList<SegmentVertex> polygonVerticesArray, in UnsafeList<int> polygonVerticesSegments, in UnsafeList<float4x4> pathMatrices,
                                                      int maxSidePieces, Allocator allocator)
        {
            var cuts = new UnsafeList<SideCuts>(polygonVerticesArray.Length, allocator);
            for (int p = 0; p < polygonVerticesSegments.Length; p++)
            {
                var start = p == 0 ? 0 : polygonVerticesSegments[p - 1];
                var end   = polygonVerticesSegments[p];
                for (int i = start; i < end; i++)
                {
                    var side = new SideCuts { from = polygonVerticesArray[i].position, to = polygonVerticesArray[i + 1 < end ? i + 1 : start].position, pieces = 1 };
                    if (!polygonVerticesArray[i].cut)
                    {
                        for (int s = 1; s < pathMatrices.Length && side.pieces < maxSidePieces; s++)
                            side.pieces = math.max(side.pieces, SidePieceCount(side.from, side.to, pathMatrices[s - 1], pathMatrices[s], maxSidePieces));
                    }
                    cuts.Add(side);
                }
            }
            return cuts;
        }

        // A corner of a step's start moved to its end, in the start's space (BuildHull): put on the start's plane, or left
        // where it is, when the step moves it no further than the width a plane is given
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 EndCorner(float4x4 toEnd, float3 start)
        {
            var end = math.transform(toEnd, start);
            if (math.abs(end.z) <= kTravelEpsilon)
                end.z = 0;
            if (math.distancesq(end, start) <= kTravelEpsilon * kTravelEpsilon)
                end = start;
            return end;
        }

        // The pieces of the shape, from each matrix of the path to the next (CountExtrudedBrushes), its smooth sides in one
        // smoothing group, and its other sides along a curve of the path (pathCurves, see ChiselPathBlob.GetUnsafeMatrices)
        // in one each. With mapSides its sides are textured and shaded as one strip along the path (SideMap). The matrices
        // the path's segments start at (pathSegmentStarts, none when it has no points) keep a twisted path's steps apart
        // (TwistedPath)
        public static bool GenerateExtrudedShape(NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes,
                                                        in UnsafeList<SegmentVertex>    polygonVerticesArray,
                                                        in UnsafeList<int>              polygonVerticesSegments,
                                                        in UnsafeList<float4x4>         pathMatrices,
                                                        in UnsafeList<ushort>           pathCurves,
                                                        in UnsafeList<int>              pathSegmentStarts,
                                                        int                             maxSidePieces,
                                                        bool                            mapSides,
                                                        in BlobAssetReference<ChiselCurve2DBlob> curveBlob,
                                                        in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                        Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (!brushMeshes.IsCreated)
            {
                Debug.Log($"brushMeshes.IsCreated {brushMeshes.IsCreated}");
                return false;
            }

            var brushes = ExtrudedBrushes.Prepare(in polygonVerticesArray, in polygonVerticesSegments, in pathMatrices, in pathSegmentStarts, maxSidePieces,
                                                  mapSides, true, in curveBlob, Allocator.Temp);
            try
            {
                return brushes.Build(brushMeshes, in polygonVerticesArray, in polygonVerticesSegments, in pathMatrices, in pathCurves, in curveBlob,
                                     in surfaceDefinitionBlob, allocator);
            }
            finally
            {
                brushes.Dispose();
            }
        }

        /// <summary>
        /// An extruded shape (or a revolved one) made ready to be built (GenerateExtrudedShape). Where its path twists it,
        /// its TwistedPath, so each step can be built on its own and at the same time as the others (BuildStep); how many
        /// brushes a step has is known once it is split, so they are counted only with countSteps. Otherwise its brushes
        /// counted. With the strip its sides are mapped on (SideMap) when they are. Its lists are made with the allocator it
        /// is prepared with; the shape, path and curves are not its own and are given to it again to build
        /// </summary>
        internal struct ExtrudedBrushes : System.IDisposable
        {
            TwistedPath     path;
            UnsafeList<int> stepStarts;     // with countSteps, [step]: its first brush, then how many there are
            SideMap         map;
            int             steps;
            // how many brushes there are; where the path twists the shape, only with countSteps
            public int      count;

            // the steps that are built each on their own (BuildStep); none where the path doesn't twist the shape
            public readonly int Steps => steps;

            public static ExtrudedBrushes Prepare(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices,
                                                  in UnsafeList<int> segmentStarts, int maxSidePieces, bool mapSides, bool countSteps,
                                                  in BlobAssetReference<ChiselCurve2DBlob> curveBlob, Allocator allocator)
            {
                var brushes = new ExtrudedBrushes();
                var cuts    = CutSides(in vertices, in segments, in matrices, maxSidePieces, Allocator.Temp);
                if (TwistsShape(in vertices, in segments, in matrices, in cuts))
                {
                    brushes.path       = TwistedPath.Create(in vertices, in segments, in matrices, in segmentStarts, in cuts, allocator);
                    brushes.steps      = math.max(0, matrices.Length - 1);
                    if (countSteps)
                    {
                        brushes.stepStarts = new UnsafeList<int>(matrices.Length, allocator);
                        for (int s = 0; s < brushes.steps; s++)
                        {
                            brushes.stepStarts.Add(brushes.count);
                            brushes.count += brushes.path.Split(s);
                        }
                        brushes.stepStarts.Add(brushes.count);
                    }
                } else
                {
                    var counting = new CountStepPieces();
                    ForEachStepPiece(ref counting, in vertices, in segments, in matrices);
                    brushes.count = counting.count;
                }
                cuts.Dispose();
                if (mapSides)
                    brushes.map = SideMap.Create(in vertices, in segments, in matrices, in curveBlob, allocator);
                return brushes;
            }

            /// <summary>All brushes, from brushMeshes[0] on, which has room for as many as were counted</summary>
            public readonly bool Build(NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments,
                                       in UnsafeList<float4x4> matrices, in UnsafeList<ushort> pathCurves, in BlobAssetReference<ChiselCurve2DBlob> curveBlob,
                                       in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, Allocator allocator)
            {
                if (steps > 0)
                {
                    if (!stepStarts.IsCreated)
                        return false;
                    NativeList<BlobAssetReference<BrushMeshBlob>> stepMeshes;
                    using var _stepMeshes = stepMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(Allocator.Temp);
                    for (int s = 0; s < steps; s++)
                    {
                        stepMeshes.Clear();
                        var built = BuildStep(s, stepMeshes, in vertices, in matrices, in pathCurves, in curveBlob, in surfaceDefinitionBlob, allocator);
                        // also what a step that failed made, to be let go of with the rest; no more than was counted for it
                        for (int i = 0; i < stepMeshes.Length; i++)
                            brushMeshes[stepStarts[s] + i] = stepMeshes[i];
                        if (!built)
                            return false;
                    }
                    return true;
                }
                var build = new BuildStepPieces
                {
                    brushMeshes           = brushMeshes,
                    pathCurves            = pathCurves,
                    corners               = vertices.Length,
                    sideMappings          = new SideMappings { map = map },
                    curveBlob             = curveBlob,
                    surfaceDefinitionBlob = surfaceDefinitionBlob,
                    allocator             = allocator
                };
                try
                {
                    return ForEachStepPiece(ref build, in vertices, in segments, in matrices);
                }
                finally
                {
                    build.hull.Dispose();
                }
            }

            /// <summary>Adds the brushes of a step of a twisted path (Steps) to brushMeshes, also those made before it failed.
            /// Reads only what Prepare made, so steps are built at the same time</summary>
            public readonly bool BuildStep(int step, NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, in UnsafeList<SegmentVertex> vertices,
                                           in UnsafeList<float4x4> matrices, in UnsafeList<ushort> pathCurves, in BlobAssetReference<ChiselCurve2DBlob> curveBlob,
                                           in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, Allocator allocator)
            {
                var own      = path.ForStep(Allocator.Temp);
                var hull     = default(ConvexPiece);
                var mappings = new SideMappings { map = map, step = step };
                try
                {
                    var count = own.Split(step);
                    // the same split as Prepare counted, when it counted
                    if (stepStarts.IsCreated && count != stepStarts[step + 1] - stepStarts[step])
                        return false;
                    var index = brushMeshes.Length;
                    brushMeshes.Resize(index + count, NativeArrayOptions.ClearMemory);
                    return own.Build(step, brushMeshes, ref index, ref hull, in vertices, in matrices, CurveGroups(in pathCurves, step, vertices.Length),
                                     in curveBlob, in surfaceDefinitionBlob, ref mappings, allocator);
                }
                finally
                {
                    own.DisposeStep();
                    hull.Dispose();
                }
            }

            public void Dispose()
            {
                path.Dispose();
                if (stepStarts.IsCreated) stepStarts.Dispose();
                map.Dispose();
                steps = 0;
                count = 0;
            }
        }

        // the smallest a corner's travel along the path is, either way, for it to be on one side of the line the step turns
        // the shape round
        const float kTravelEpsilon = CSGConstants.kFatPlaneWidthEpsilon;

        // How far a point (x, y) of the shape goes along the path from matrix0 to matrix1, along matrix0's z: x * travel.x +
        // y * travel.y + travel.z. Where the path bends round a point inside the shape, the part beyond it goes back
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 DistanceAlongPath(float4x4 matrix0, float4x4 matrix1)
        {
            var direction = math.normalizesafe(matrix0.c2.xyz);
            return new float3(math.dot(matrix1.c0.xyz - matrix0.c0.xyz, direction),
                              math.dot(matrix1.c1.xyz - matrix0.c1.xyz, direction),
                              math.dot(matrix1.c3.xyz - matrix0.c3.xyz, direction));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Travel(float3 travel, float2 point) { return travel.x * point.x + travel.y * point.y + travel.z; }

        // Whether the shape's points (range) are some on one side of the line a travel along the path is zero on, and some
        // on the other
        static bool Crosses(in UnsafeList<SegmentVertex> shapeVertices, Range range, float3 travel)
        {
            bool forward = false, back = false;
            for (int i = range.start; i < range.end; i++)
            {
                var along = Travel(travel, shapeVertices[i].position);
                forward |= along >  kTravelEpsilon;
                back    |= along < -kTravelEpsilon;
            }
            return forward && back;
        }

        // Whether the path bends round a point inside the piece from matrix0 to matrix1: its copy at matrix1 is partly in
        // front of matrix0's plane and partly behind it, or its copy at matrix0 is partly on either side of matrix1's.
        // The two ends of such a step cross, and their hull isn't the step: it is built in parts (StepParts)
        internal static bool CrossesItsTurn(in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix0, float4x4 matrix1)
        {
            return Crosses(in shapeVertices, range, DistanceAlongPath(matrix0, matrix1)) ||
                   Crosses(in shapeVertices, range, DistanceAlongPath(matrix1, matrix0));
        }

        /// <summary>What a corner of a part of the shape's piece has besides its vertex (StepParts)</summary>
        internal struct CornerSource
        {
            public int      corner; // the corner of the shape whose side the edge from it is part of
            public float2   end;    // where it is in the shape at the step's end: its vertex has where it is at the start
        }

        /// <summary>
        /// The two parts a piece of the shape is built in along a step that bends round a line through it (CrossesItsTurn):
        /// the planes of the step's two ends cross in that line, and the part in front of it goes forward, the one behind it
        /// back. The piece is cut where the line is in it: at the same place at both ends, as a path that moves the line in
        /// the shape is built by TwistedPath. So each part is on one side of both planes, and the parts have only the line
        /// in common.
        /// </summary>
        internal struct StepParts : System.IDisposable
        {
            public UnsafeList<SegmentVertex>    vertices;
            public UnsafeList<CornerSource>     sources;
            public FixedList64Bytes<Range>      ranges;

            public void Split(in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix0, float4x4 matrix1)
            {
                if (!vertices.IsCreated)
                {
                    vertices = new UnsafeList<SegmentVertex>(range.Length * 2 + 4, Allocator.Temp);
                    sources  = new UnsafeList<CornerSource>(range.Length * 2 + 4, Allocator.Temp);
                }
                vertices.Clear();
                sources.Clear();
                ranges.Clear();
                var endAlong   = DistanceAlongPath(matrix0, matrix1);
                var startAlong = DistanceAlongPath(matrix1, matrix0);
                var startToEnd = math.mul(math.inverse(matrix1), matrix0);
                AddPart(in shapeVertices, range, -startAlong,  endAlong, startToEnd);
                AddPart(in shapeVertices, range,  startAlong, -endAlong, startToEnd);
            }

            public static bool MovesItsTurn(in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix0, float4x4 matrix1)
            {
                return MovesItsTurn(in shapeVertices, range, DistanceAlongPath(matrix1, matrix0), math.mul(math.inverse(matrix1), matrix0));
            }

            // whether the step moves the line it turns round in the shape, by more than a tenth of a mm across the piece: it
            // rolls the shape, or scales it
            static bool MovesItsTurn(in UnsafeList<SegmentVertex> shapeVertices, Range range, float3 along, float4x4 startToEnd)
            {
                const float kMoved = 1e-4f;
                var middle = Middle(in shapeVertices, range);
                var extent = 0f;
                for (int i = range.start; i < range.end; i++)
                    extent = math.max(extent, math.distance(middle, shapeVertices[i].position));
                var onLine = middle - along.xy * (Travel(along, middle) / math.max(math.lengthsq(along.xy), 1e-24f));
                var across = math.normalizesafe(new float2(-along.y, along.x)) * extent;
                return math.distance(math.transform(startToEnd, new float3(onLine + across, 0)).xy, onLine + across) > kMoved ||
                       math.distance(math.transform(startToEnd, new float3(onLine - across, 0)).xy, onLine - across) > kMoved;
            }

            // The part where startAlong is positive at the start, and endAlong at the end; none when it has no inside, going
            // along the path no further than the width a plane is given. startToEnd has where a point of the start is in the
            // shape at the end
            void AddPart(in UnsafeList<SegmentVertex> shapeVertices, Range range, float3 startAlong, float3 endAlong, float4x4 startToEnd)
            {
                // the corner to go round from: at both ends it or the one after it isn't in the part, so the corners that
                // are come one after another
                var count = range.Length;
                int from = 0, most = -1;
                for (int i = 0; i < count; i++)
                {
                    var corner = shapeVertices[range.start + i].position;
                    var next   = shapeVertices[range.start + (i + 1) % count].position;
                    var ends   = (math.min(Travel(startAlong, corner), Travel(startAlong, next)) <= kTravelEpsilon ? 1 : 0) +
                                 (math.min(Travel(endAlong,   corner), Travel(endAlong,   next)) <= kTravelEpsilon ? 1 : 0);
                    if (ends > most) { most = ends; from = i; }
                }
                if (!Clip(in shapeVertices, range, from, startAlong, out var inStart, out var enterStart, out var leaveStart) ||
                    !Clip(in shapeVertices, range, from, endAlong,   out var inEnd,   out var enterEnd,   out var leaveEnd))
                    return;
                // a cut between pieces that crosses the line goes to one point of it from both ends, a triangle
                if (inStart.x == inEnd.x && IsClippedCut(in shapeVertices, range, from + inStart.x - 1, from + inStart.x, startAlong, endAlong))
                    enterEnd = math.transform(startToEnd, new float3(enterStart, 0)).xy;
                if (inStart.y == inEnd.y && IsClippedCut(in shapeVertices, range, from + inStart.y, from + inStart.y + 1, startAlong, endAlong))
                    leaveEnd = math.transform(startToEnd, new float3(leaveStart, 0)).xy;
                // and a side of the shape, where the two are no further apart than rounding puts them
                if (math.distancesq(enterStart, enterEnd) <= kTravelEpsilon * kTravelEpsilon) enterEnd = enterStart;
                if (math.distancesq(leaveStart, leaveEnd) <= kTravelEpsilon * kTravelEpsilon) leaveEnd = leaveStart;

                var first = vertices.Length;
                Add(first, shapeVertices[range.start + from], range.start + from, enterStart, enterEnd);
                for (int k = 1; k <= count; k++)
                {
                    var i      = range.start + (from + k) % count;
                    var vertex = shapeVertices[i];
                    Add(first, vertex, i, k < inStart.x ? enterStart : k > inStart.y ? leaveStart : vertex.position,
                                          k < inEnd.x   ? enterEnd   : k > inEnd.y   ? leaveEnd   : vertex.position);
                }
                // the edge along the line is no side of the shape
                var cut = shapeVertices[range.start + from];
                cut.cut = true;
                Add(first, cut, range.start + from, leaveStart, leaveEnd);
                var last = vertices.Length - 1;
                if (last > first && math.all(vertices[last].position == vertices[first].position) && math.all(sources[last].end == sources[first].end))
                {
                    vertices.Length = last;
                    sources.Length  = last;
                }

                // within the width a plane is given on either side of one of the step's ends it has no inside
                float fromStart = 0, fromEnd = 0;
                for (int i = first; i < vertices.Length; i++)
                {
                    fromStart = math.max(fromStart, math.abs(Travel(endAlong,   sources[i].end)));
                    fromEnd   = math.max(fromEnd,   math.abs(Travel(startAlong, vertices[i].position)));
                }
                if (math.min(fromStart, fromEnd) > 2 * kTravelEpsilon)
                    ranges.Add(new Range { start = first, end = vertices.Length });
            }

            // whether the edge from a corner of the piece to the next is a cut between pieces that crosses the line at both ends
            static bool IsClippedCut(in UnsafeList<SegmentVertex> shapeVertices, Range range, int corner, int next, float3 atStart, float3 atEnd)
            {
                var a = shapeVertices[range.start + corner % range.Length];
                var b = shapeVertices[range.start + next   % range.Length].position;
                return a.cut && math.min(Travel(atStart, a.position), Travel(atStart, b)) < -kTravelEpsilon
                             && math.min(Travel(atEnd,   a.position), Travel(atEnd,   b)) < -kTravelEpsilon;
            }

            // a corner that is where the last one is, at both ends, takes its place
            void Add(int first, SegmentVertex vertex, int corner, float2 start, float2 end)
            {
                vertex.position = start;
                var source = new CornerSource { corner = corner, end = end };
                var last   = vertices.Length - 1;
                if (last >= first && math.all(vertices[last].position == start) && math.all(sources[last].end == end))
                {
                    vertices[last] = vertex;
                    sources[last]  = source;
                    return;
                }
                vertices.Add(vertex);
                sources.Add(source);
            }

            // The corners of the piece, going round it from the one after from, where along is positive: the first and the
            // last (from 1 to the number of corners), and where its edges cross the line before and after them. All of them
            // when it has none on the line or behind it, then both are from. False when there are none
            static bool Clip(in UnsafeList<SegmentVertex> shapeVertices, Range range, int from, float3 along, out int2 inside, out float2 enter, out float2 leave)
            {
                var count = range.Length;
                var found = 0;
                inside = new int2(count + 1, 0);
                for (int k = 1; k <= count; k++)
                {
                    if (Travel(along, shapeVertices[range.start + (from + k) % count].position) <= kTravelEpsilon)
                        continue;
                    found++;
                    inside.x = math.min(inside.x, k);
                    inside.y = k;
                }
                enter = leave = shapeVertices[range.start + from].position;
                if (found == 0)
                    return false;
                if (found < count)
                {
                    enter = Crossing(in shapeVertices, range, from + inside.x, from + inside.x - 1, along);
                    leave = Crossing(in shapeVertices, range, from + inside.y, from + inside.y + 1, along);
                }
                return true;
            }

            // where the edge from a corner in front of the line to the one next to it crosses it: from the first of the two
            // (by x, then y), so the part on the other side, and the piece on the other side of the edge, have the same point
            static float2 Crossing(in UnsafeList<SegmentVertex> shapeVertices, Range range, int corner, int other, float3 along)
            {
                var a      = shapeVertices[range.start + corner % range.Length].position;
                var b      = shapeVertices[range.start + other  % range.Length].position;
                var alongA = Travel(along, a);
                var alongB = Travel(along, b);
                if (alongB >= -kTravelEpsilon)
                    return b;
                return a.x < b.x || (a.x == b.x && a.y < b.y) ? math.lerp(a, b, alongA / (alongA - alongB))
                                                              : math.lerp(b, a, alongB / (alongB - alongA));
            }

            public void Dispose()
            {
                if (vertices.IsCreated) vertices.Dispose();
                if (sources.IsCreated)  sources.Dispose();
            }
        }

        // What is done with each convex piece the steps of the path are built of (ForEachStepPiece)
        internal interface IStepPiece
        {
            bool Piece(in UnsafeList<SegmentVertex> vertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1, int step);
        }

        // Each convex piece each step of the path is built of, for each piece of the shape: the piece, or its parts where
        // the step bends round a point inside it (StepParts). A piece scaled to nothing at both ends of a step has no
        // volume there, and is left out. sources has, for each corner of a piece, the corner of the shape whose side the
        // edge from it is part of (none: itself). Not of a path that twists the shape (TwistsShape)
        internal static bool ForEachStepPiece<T>(ref T piece, in UnsafeList<SegmentVertex> polygonVerticesArray, in UnsafeList<int> polygonVerticesSegments,
                                                 in UnsafeList<float4x4> pathMatrices) where T : struct, IStepPiece
        {
            var parts = default(StepParts);
            try
            {
                for (int p = 0; p < polygonVerticesSegments.Length; p++)
                {
                    var range = new Range { start = p == 0 ? 0 : polygonVerticesSegments[p - 1], end = polygonVerticesSegments[p] };
                    for (int s = 1; s < pathMatrices.Length; s++)
                    {
                        var matrix0 = pathMatrices[s - 1];
                        var matrix1 = pathMatrices[s];
                        if (IsAPoint(in polygonVerticesArray, range, matrix0) && IsAPoint(in polygonVerticesArray, range, matrix1))
                            continue;
                        if (!CrossesItsTurn(in polygonVerticesArray, range, matrix0, matrix1))
                        {
                            if (!piece.Piece(in polygonVerticesArray, range, default, matrix0, matrix1, s - 1))
                                return false;
                            continue;
                        }
                        parts.Split(in polygonVerticesArray, range, matrix0, matrix1);
                        for (int r = 0; r < parts.ranges.Length; r++)
                            if (!piece.Piece(in parts.vertices, parts.ranges[r], in parts.sources, matrix0, matrix1, s - 1))
                                return false;
                    }
                }
                return true;
            }
            finally
            {
                parts.Dispose();
            }
        }

        // counts the pieces: each is one brush
        struct CountStepPieces : IStepPiece
        {
            public int count;

            public bool Piece(in UnsafeList<SegmentVertex> vertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1, int step)
            {
                count++;
                return true;
            }
        }

        // builds each piece as the next brush (GenerateExtrudedStep)
        struct BuildStepPieces : IStepPiece
        {
            public NativeList<BlobAssetReference<BrushMeshBlob>>    brushMeshes;
            public int                                              brushMeshIndex;
            public ConvexPiece                                      hull;
            public UnsafeList<ushort>                               pathCurves;
            public int                                              corners;
            public SideMappings                                     sideMappings;
            public BlobAssetReference<ChiselCurve2DBlob>            curveBlob;
            public BlobAssetReference<InternalChiselSurfaceArray>   surfaceDefinitionBlob;
            public Allocator                                        allocator;

            public bool Piece(in UnsafeList<SegmentVertex> vertices, Range range, in UnsafeList<CornerSource> sources, float4x4 matrix0, float4x4 matrix1, int step)
            {
                var curveGroups = CurveGroups(in pathCurves, step, corners);
                sideMappings.step = step;
                return GenerateExtrudedStep(brushMeshes, ref brushMeshIndex, ref hull, in vertices, range, matrix0, matrix1,
                                            in sources, curveGroups, in curveBlob, in surfaceDefinitionBlob, ref sideMappings, allocator);
            }
        }

        /// <summary>The brushes an extruded shape (or a revolved one) is built of: a piece of the shape for each step of its
        /// path, in two parts where the step bends round a point inside the piece (StepParts); or, where the path twists
        /// the shape, those of a TwistedPath, its sides cut into up to maxSidePieces pieces</summary>
        internal static int CountExtrudedBrushes(in UnsafeList<SegmentVertex> polygonVerticesArray, in UnsafeList<int> polygonVerticesSegments, in UnsafeList<float4x4> pathMatrices,
                                                 in UnsafeList<int> pathSegmentStarts, int maxSidePieces)
        {
            var brushes = ExtrudedBrushes.Prepare(in polygonVerticesArray, in polygonVerticesSegments, in pathMatrices, in pathSegmentStarts, maxSidePieces,
                                                  false, true, default, Allocator.Temp);
            var count   = brushes.count;
            brushes.Dispose();
            return count;
        }

        static bool SideIsFlat(in UnsafeList<SegmentVertex> shapeVertices, in UnsafeList<CornerSource> sources, int i, int j, float4x4 matrix0, float4x4 matrix1)
        {
            return SideIsFlat(shapeVertices[i].position, shapeVertices[j].position, EndPosition(in shapeVertices, in sources, i), EndPosition(in shapeVertices, in sources, j), matrix0, matrix1);
        }

        // the middle of the corners of a piece of the shape
        static float2 Middle(in UnsafeList<SegmentVertex> shapeVertices, Range range)
        {
            var middle = float2.zero;
            for (int i = range.start; i < range.end; i++)
                middle += shapeVertices[i].position;
            return middle / math.max(1, range.Length);
        }

        // the same at a step's end
        static float2 EndMiddle(in UnsafeList<SegmentVertex> shapeVertices, in UnsafeList<CornerSource> sources, Range range)
        {
            var middle = float2.zero;
            for (int i = range.start; i < range.end; i++)
                middle += EndPosition(in shapeVertices, in sources, i);
            return middle / math.max(1, range.Length);
        }

        // which way round a piece of the shape goes (positive counterclockwise)
        static float Winding(in UnsafeList<SegmentVertex> shapeVertices, Range range)
        {
            var winding = 0.0f;
            for (int i = range.start; i < range.end; i++)
            {
                var point = shapeVertices[i].position;
                var next  = shapeVertices[i + 1 < range.end ? i + 1 : range.start].position;
                winding += (point.x * next.y) - (next.x * point.y);
            }
            return winding;
        }

        // the corner of the shape whose side the side from corner i is part of: itself, or for a half, its source
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int Source(in UnsafeList<CornerSource> sources, int i) { return sources.IsCreated ? sources[i].corner : i; }

        // where a corner is in the shape at a step's end: where it is at the start, but in a part of a piece (StepParts)
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float2 EndPosition(in UnsafeList<SegmentVertex> shapeVertices, in UnsafeList<CornerSource> sources, int i)
        {
            return sources.IsCreated ? sources[i].end : shapeVertices[i].position;
        }

        // whether a piece has a corner that isn't at the same place in the shape at both ends of the step
        static bool EndsDiffer(in UnsafeList<SegmentVertex> shapeVertices, in UnsafeList<CornerSource> sources, Range range)
        {
            for (int i = range.start; i < range.end; i++)
                if (math.any(EndPosition(in shapeVertices, in sources, i) != shapeVertices[i].position))
                    return true;
            return false;
        }

        // Whether a piece of the shape is built from matrix1 to matrix0: built going along matrix0's z with the polygon
        // wound one way, a mirrored matrix (an extrusion's path), going the other way, or the polygon wound the other way
        // round (the half of a revolved shape across its axis) each turn it inside out, so the ends are swapped when they do
        static bool Reversed(in UnsafeList<SegmentVertex> shapeVertices, in UnsafeList<CornerSource> sources, Range range, float4x4 matrix0, float4x4 matrix1)
        {
            // the middle: a point of the piece on the axis a shape is revolved round doesn't move
            var middle     = EndMiddle(in shapeVertices, in sources, range);
            var travel     = math.mul(math.inverse(matrix0), math.mul(matrix1, new float4(middle, 0, 1))).z;
            var handedness = math.determinant(new float3x3(matrix0.c0.xyz, matrix0.c1.xyz, matrix0.c2.xyz));
            return travel * handedness * Winding(in shapeVertices, range) > 0;
        }

        // whether the shape's piece (range) is scaled to (next to) nothing by a matrix of the path: its corners all on it
        static bool IsAPoint(in UnsafeList<SegmentVertex> shapeVertices, Range range, float4x4 matrix)
        {
            for (int i = range.start; i < range.end; i++)
            {
                var position = shapeVertices[i].position;
                if (math.lengthsq(matrix.c0.xyz * position.x + matrix.c1.xyz * position.y) > kTravelEpsilon * kTravelEpsilon)
                    return false;
            }
            return true;
        }

        // A convex polygon of the shape (range of polygonVerticesArray) from matrix0 to matrix1, as the next brush; its sides
        // along a curve of the path in the groups from curveGroups (CurveGroups), its faces mapped as mappings has them
        // (SideMappings, set to the piece)
        internal static bool GenerateExtrudedStep(NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, ref int brushMeshIndex, ref ConvexPiece hull,
                                         in UnsafeList<SegmentVertex> polygonVerticesArray, Range range, float4x4 matrix0, float4x4 matrix1,
                                         in UnsafeList<CornerSource> sources, uint curveGroups,
                                         in BlobAssetReference<ChiselCurve2DBlob> curveBlob,
                                         in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                         ref SideMappings mappings, Allocator allocator)
        {
            var from     = matrix0;
            var to       = matrix1;
            var reversed = Reversed(in polygonVerticesArray, in sources, range, from, to);
            if (reversed) { matrix0 = to; matrix1 = from; }

            if (brushMeshIndex >= brushMeshes.Length)
            {
                Debug.Log($"{brushMeshIndex} >= {brushMeshes.Length}");
                return false;
            }
            brushMeshes[brushMeshIndex] = BlobAssetReference<BrushMeshBlob>.Null;

            // a side out of its plane: the piece is the convex hull of its two ends, as a warped cylinder is (folding
            // each side into two triangles would fold the brush in where they meet); so is one with a corner past the
            // other end's plane, to be cut off there, and one cut in other places at its two ends (StepParts)
            if (EndsDiffer(in polygonVerticesArray, in sources, range) || IsWarped(in polygonVerticesArray, range, from, to) || GoesPastItsEnds(ref hull, in polygonVerticesArray, range, from, to))
            {
                if (!BuildHull(ref hull, in polygonVerticesArray, range, in sources, from, to, reversed, curveGroups, in curveBlob, in surfaceDefinitionBlob, ref mappings, allocator, out var hullMesh))
                    return false;
                brushMeshes[brushMeshIndex] = hullMesh;
                brushMeshIndex++;
                return true;
            }

            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<BrushMeshBlob>();

            var localVertices = GetExtrudedVertices(polygonVerticesArray, range, matrix0, matrix1, in builder, ref root, out var segmentIndices, Allocator.Temp);
            if (localVertices.Length == 0)
                return true;

            using (segmentIndices)
            {
                var arrays = CreateExtrudedSubMesh(range.Length, segmentIndices, segmentIndices.Length, 0, 1, localVertices, in surfaceDefinitionBlob, in builder, ref root);
                var polygons = arrays.polygons;
                var halfEdges = arrays.halfEdges;
                NativeArray<int> sides;
                using var _sides = sides = new NativeArray<int>(polygons.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                SmoothSides(polygons, in halfEdges, in polygonVerticesArray, range, in sources, curveGroups, in curveBlob, sides.AsSpan());

                // the shape turned far from the way the path goes: a step between two of its turns isn't convex (its
                // corners on the inside of the turn hardly move along the path), its two ends' hull is
                if (!Validate(in localVertices, in halfEdges, in polygons, logErrors: false))
                {
                    if (!BuildHull(ref hull, in polygonVerticesArray, range, in sources, from, to, reversed, curveGroups, in curveBlob, in surfaceDefinitionBlob, ref mappings, allocator, out var hullMesh))
                        return false;
                    brushMeshes[brushMeshIndex] = hullMesh;
                    brushMeshIndex++;
                    return true;
                }

                var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
                root.localPlaneCount = polygons.Length;
                var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
                CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
                // its corners are numbered as BuildHull's are: the faces it has in common with other brushes are in the
                // planes those have them in
                var names = PieceFaces(in polygonVerticesArray, range, in sources, from, to, reversed, curveGroups, in curveBlob, in surfaceDefinitionBlob);
                NativeArray<int> faceCorners;
                using var _faceCorners = faceCorners = new NativeArray<int>(halfEdges.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
                for (int p = 0; p < polygons.Length; p++)
                {
                    var firstEdge = polygons[p].firstEdge;
                    var edgeCount = polygons[p].edgeCount;
                    for (int e = 0; e < edgeCount; e++)
                        faceCorners[e] = halfEdges[firstEdge + e].vertexIndex;
                    if (names.Plane(faceCorners.AsReadOnlySpan().Slice(0, edgeCount), out var inputPlane))
                        localPlanes[p] = FacingLike(inputPlane, localPlanes[p]);
                }
                UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
                root.localBounds = CalculateBounds(in localVertices);
                mappings.Add(polygons, in halfEdges, in localVertices, in localPlanes, sides.AsReadOnlySpan());
                brushMeshes[brushMeshIndex] = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Allocator.Persistent / Confirmed to dispose
                brushMeshIndex++;
            }
            return true;
        }
    }
}