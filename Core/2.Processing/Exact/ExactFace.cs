using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{

    struct ExactPolygonEdge
    {
        public ExactPlane  plane;
        public int         planeId;    // index into the builder's plane table; orientation is not part of identity
        public ExactVertex start;
    }

    struct ExactPolygonRange
    {
        public int offset;
        public int count;
        public bool IsEmpty { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => count < 3; }
    }

    // A brush touching the face's brush, or the brush whose routing a level is (ExactRouting.levels), as the face builder
    // sees it.
    struct ExactTouchingBrush
    {
        public int  planeOffset;        // into the builder's plane table
        public int  planeCount;
        public int  nodeOrder;          // which brush, for the caller's bookkeeping
        public CompactNodeID nodeID;
        public bool losesTie;           // the face's brush loses the tie to this brush's coplanar faces (ContentsRules.LosesTieTo)
        public byte insideCategory;
        public byte alignedCategory;
        public byte reverseAlignedCategory;
        public bool routes;             // whether it has a lookup in its level's routing table
        public int  tieLevel;           // > 0: the face gives way to this brush's face where that routes as drawn at this level
        public MinMaxAABB bounds;       // contains the brush (ExactBrush.bounds)
    }

    // The routing tables a face is routed through: level 0 is the face's brush's own; each further level is that of a
    // brush the face gives way to (ExactTouchingBrush.tieLevel), which routes that brush's coplanar face as its own job
    // would, but with the ties it takes part in left out, the way each face is judged on its own before a tie is decided.
    struct ExactRouting : IDisposable
    {
        public ExactList<ushort> rows;          // ExactFaceBuilder.kCategoryCount values per row
        public ExactList<int>    lookupStart;   // per lookup: its rows, as indices into all rows
        public ExactList<int>    lookupEnd;
        public ExactList<int>    lookupBrush;   // per lookup: index into the touching brushes, -1 when none
        public ExactList<int3>   levels;        // per level: its lookups, from x up to y, and its first row, z

        public static ExactRouting Create()
        {
            return new ExactRouting
            {
                rows        = new ExactList<ushort>(64),
                lookupStart = new ExactList<int>(16),
                lookupEnd   = new ExactList<int>(16),
                lookupBrush = new ExactList<int>(16),
                levels      = new ExactList<int3>(4),
            };
        }

        // Back to the first levelCount levels
        public void Truncate(int levelCount)
        {
            if (levelCount >= levels.Length)
                return;
            int lookupCount = levels[levelCount].x;
            rows.Resize(levels[levelCount].z * ExactFaceBuilder.kCategoryCount);
            lookupStart.Resize(lookupCount);
            lookupEnd.Resize(lookupCount);
            lookupBrush.Resize(lookupCount);
            levels.Resize(levelCount);
        }

        public void Dispose()
        {
            rows.Dispose(); lookupStart.Dispose(); lookupEnd.Dispose(); lookupBrush.Dispose(); levels.Dispose();
        }
    }

    // A point on an output edge, with the exact value the triangulator works on and the float it is emitted as.
    struct ExactOutputVertex
    {
        public ExactVertex vertex;
        public float       x, y, z;
    }

    // An output edge: the drawn region is on its left, seen from the face normal. It lies on lines[line], and runs along
    // n(face) x n(line) when forward is 1, against it when 0.
    struct ExactOutputEdge
    {
        public int  from, to;
        public int  line;
        public byte forward;
    }

    struct ExactLine
    {
        public ExactPlane plane;        // representative: points on the line are (face, plane, other)
        public int        planeId;
    }

    // An edge of region `owner` (0 is the face itself) lies on line `line`; orientation +1 when the owner's edge plane has
    // the same inside as the line's representative, -1 when the opposite.
    struct ExactLineOwner
    {
        public int line;
        public int owner;
        public int orientation;
    }

    struct ExactRegion
    {
        public ExactPolygonRange polygon;
        public int               brush;     // index into the touching brushes; -1 for region 0, the face
    }

    struct ExactLineEvent
    {
        public ExactVertex point;
        public ExactPlane  plane;
        public int         planeId;
        public int         directionSign;
        public int         rank;        // position after sorting; equal points share a rank
        public int         vertexIndex; // output vertex, -1 until one is needed
    }

    // The interval of the current line inside one brush and the face: event indices, or -1 when there is none.
    struct ExactInterval
    {
        public int entry, exit;
        public bool IsEmpty { [MethodImpl(MethodImplOptions.AggressiveInlining)] get => entry < 0; }
    }

    enum ExactFaceFailure : byte
    {
        None,
        InvalidPlane,           // a plane of the face's brush could not be represented (degenerate or out of range)
        FaceOutsideBounds,      // the brush's planes do not close the face within the representable world (+-2^24)
        DegenerateVertex,       // three planes that had to meet in a point did not
    }

    // Scratch memory for building faces, reused from face to face; one per job execution.
    struct ExactFaceBuilder : IDisposable
    {
        // Values per routing row: one destination per category (CategoryRoutingRow.Length).
        public const int kCategoryCount = (int)CategoryIndex.LastCategory + 1;

        // Plane table for the whole brush update: the brush's own face planes first, then every touching brush's, then,
        // for the duration of one face, its four bounding planes. A plane's id is its index here.
        public ExactList<ExactPlane>        planes;

        public ExactList<ExactPolygonEdge>  polygonPool;
        public ExactList<int>               signs;
        public ExactList<ExactRegion>       regions;
        public ExactList<ExactLine>         lines;
        public ExactLineIndex               lineIndex;          // lines by where they lie, for a face with many edges
        public ExactList<ExactLineOwner>    owners;
        public ExactList<ExactLineEvent>    events;
        public ExactList<int>               order;
        public ExactList<ExactInterval>     intervals;          // per touching brush, for the current line
        public ExactList<byte>              nearFace;           // per touching brush: its bounds meet the face's, so it can meet the face
        public ExactList<byte>              coverage;           // per touching brush: kMisses, kCovers or kCuts the face
        public ExactList<byte>              coveredCategory;    // per touching brush: the category it gives the part it covers
        public ExactList<sbyte>             planeSame;          // per plane: SamePlane with the face (Coverage), where it was asked
        public ExactList<int2>              ties;               // the touching brushes (x) the face gives way to, and their level (y)
        public ExactList<int>               regionOrientation;  // per region, for the current line
        public ExactList<int>               lineRegions;        // the regions whose brush meets the current line
        // Route's category for each set of brushes a segment lies inside, kept for the current face when its routing has
        // many lookups (RouteSegment): the set's brushes from start in routeSetBrushes, sorted; errors: the routing errors
        // Route counted for it; next: the entry before it with the same hash
        struct RouteSet { public int start, count, category, errors, next; }
        UnsafeHashMap<ulong, int>   routeSetOf;
        ExactList<RouteSet>         routeSets;
        ExactList<int>              routeSetBrushes, routeKey;
        bool                        usesRouteSets;
        // the vertices by their float position, for a face with many edges (VertexOf): equal points round to equal floats
        UnsafeParallelMultiHashMap<MixedKey<int3>, int> vertexAt;
        bool                        verticesIndexed;
        public ExactList<byte>              leftInside;         // per touching brush: membership of the left side
        public ExactList<byte>              rightInside;

        public ExactList<ExactOutputVertex> vertices;
        public ExactList<ExactOutputEdge>   alignedEdges;       // SelfAligned
        public ExactList<ExactOutputEdge>   reverseAlignedEdges;// SelfReverseAligned
        // what the CSG removed of the face, collected only for the Discarded debug visualization
        public ExactList<ExactOutputEdge>   discardedEdges;
        public bool collectDiscarded;

        public int  routingErrors;

        // a face with more edges than this finds the line each lies on in lineIndex
        const int kIndexedEdges = 32;
        // a face whose routing has more lookups than this keeps Route's category per set of brushes (RouteSegment)
        const int kRouteSetsAbove = 32;

        public static ExactFaceBuilder Create()
        {
            return new ExactFaceBuilder
            {
                planes              = new ExactList<ExactPlane>(64),
                polygonPool         = new ExactList<ExactPolygonEdge>(256),
                signs               = new ExactList<int>(64),
                regions             = new ExactList<ExactRegion>(16),
                lines               = new ExactList<ExactLine>(32),
                lineIndex           = ExactLineIndex.Create(),
                owners              = new ExactList<ExactLineOwner>(64),
                events              = new ExactList<ExactLineEvent>(64),
                order               = new ExactList<int>(64),
                intervals           = new ExactList<ExactInterval>(16),
                nearFace            = new ExactList<byte>(16),
                coverage            = new ExactList<byte>(16),
                coveredCategory     = new ExactList<byte>(16),
                planeSame           = new ExactList<sbyte>(64),
                ties                = new ExactList<int2>(4),
                regionOrientation   = new ExactList<int>(16),
                lineRegions         = new ExactList<int>(16),
                routeSetOf          = new UnsafeHashMap<ulong, int>(64, Allocator.Temp),
                routeSets           = new ExactList<RouteSet>(64),
                routeSetBrushes     = new ExactList<int>(64),
                routeKey            = new ExactList<int>(16),
                vertexAt            = new UnsafeParallelMultiHashMap<MixedKey<int3>, int>(64, Allocator.Temp),
                leftInside          = new ExactList<byte>(16),
                rightInside         = new ExactList<byte>(16),
                vertices            = new ExactList<ExactOutputVertex>(64),
                alignedEdges        = new ExactList<ExactOutputEdge>(64),
                reverseAlignedEdges = new ExactList<ExactOutputEdge>(16),
                discardedEdges      = new ExactList<ExactOutputEdge>(16),
            };
        }

        public void Dispose()
        {
            planes.Dispose(); polygonPool.Dispose(); signs.Dispose(); regions.Dispose(); lines.Dispose(); lineIndex.Dispose(); owners.Dispose();
            events.Dispose(); order.Dispose(); intervals.Dispose(); nearFace.Dispose(); coverage.Dispose(); coveredCategory.Dispose(); planeSame.Dispose(); ties.Dispose(); regionOrientation.Dispose(); lineRegions.Dispose();
            if (routeSetOf.IsCreated) routeSetOf.Dispose();
            routeSets.Dispose(); routeSetBrushes.Dispose(); routeKey.Dispose();
            if (vertexAt.IsCreated) vertexAt.Dispose();
            leftInside.Dispose(); rightInside.Dispose(); vertices.Dispose(); alignedEdges.Dispose(); reverseAlignedEdges.Dispose();
            discardedEdges.Dispose();
        }

        // ---- convex polygons --------------------------------------------------------------------------------------

        // Side of a polygon vertex, knowing which planes made it: a vertex lies on the planes it was made from, and saying
        // so without arithmetic is both faster and the answer arithmetic would give.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int VertexSide(in ExactPlane plane, int planeId, in ExactVertex vertex, int previousId, int currentId)
        {
            if (planeId == previousId || planeId == currentId)
                return 0;
            return ExactPredicates.Side(plane, vertex);
        }

        public ExactPolygonRange BoundingQuad(in ExactPlane face, int firstBoundId, ref ExactFaceFailure failure)
        {
            int dominant = face.DominantAxis();
            long dominantComponent = dominant == 0 ? face.a : (dominant == 1 ? face.b : face.c);
            ExactPredicates.ProjectionAxes(dominant, dominantComponent < 0, out int u, out int v);

            var bottom = WorldPlane(v, -1);
            var right  = WorldPlane(u, +1);
            var top    = WorldPlane(v, +1);
            var left   = WorldPlane(u, -1);
            var offset = polygonPool.Length;
            AddEdge(face, left,   bottom, firstBoundId + 0, ref failure);
            AddEdge(face, bottom, right,  firstBoundId + 1, ref failure);
            AddEdge(face, right,  top,    firstBoundId + 2, ref failure);
            AddEdge(face, top,    left,   firstBoundId + 3, ref failure);
            return new ExactPolygonRange { offset = offset, count = 4 };
        }

        static ExactPlane WorldPlane(int axis, int sign)
        {
            long s = sign * ExactPlane.kMaxNormal;
            // kMaxW over meters is kMaxW kPointScale over grid steps
            return new ExactPlane(axis == 0 ? s : 0, axis == 1 ? s : 0, axis == 2 ? s : 0, Int128.Mul(-ExactPlane.kMaxW, 1L << ExactPlane.kPointShift));
        }

        void AddEdge(in ExactPlane face, in ExactPlane previous, in ExactPlane plane, int planeId, ref ExactFaceFailure failure)
        {
            var start = ExactVertex.Intersect(face, previous, plane);
            if (!start.IsValid)
                failure = ExactFaceFailure.DegenerateVertex;
            polygonPool.Add(new ExactPolygonEdge { plane = plane, planeId = planeId, start = start });
        }

        public ExactPolygonRange Clip(ExactPolygonRange polygon, in ExactPlane face, in ExactPlane plane, int planeId, ref ExactFaceFailure failure)
        {
            if (polygon.IsEmpty)
                return polygon;
            int n = polygon.count;
            signs.Clear();
            int negative = 0, positive = 0;
            for (int j = 0; j < n; j++)
            {
                ref var edge = ref polygonPool[polygon.offset + j];
                int previousId = polygonPool[polygon.offset + (j + n - 1) % n].planeId;
                int s = VertexSide(plane, planeId, edge.start, previousId, edge.planeId);
                signs.Add(s);
                if (s < 0) negative++; else if (s > 0) positive++;
            }
            if (positive == 0)
                return polygon;
            if (negative == 0)
                return default;

            int exit = -1;
            for (int j = 0; j < n; j++)
            {
                int sj = signs[j], sn = signs[(j + 1) % n], snn = signs[(j + 2) % n];
                if (!(sj < 0 || sn < 0))
                    continue;
                bool nextInside = sn < 0 || snn < 0;
                if (sn > 0 || (sn == 0 && !nextInside))
                {
                    exit = j;
                    break;
                }
            }
            if (exit < 0)
            {
                failure = ExactFaceFailure.DegenerateVertex;
                return default;
            }
            int entry = (exit + 1) % n;
            while (!(signs[entry] < 0 || signs[(entry + 1) % n] < 0))
                entry = (entry + 1) % n;

            var offset    = polygonPool.Length;
            var exitPlane = polygonPool[polygon.offset + exit].plane;
            var cutStart  = ExactVertex.Intersect(face, exitPlane, plane);
            if (!cutStart.IsValid) failure = ExactFaceFailure.DegenerateVertex;
            polygonPool.Add(new ExactPolygonEdge { plane = plane, planeId = planeId, start = cutStart });

            var entryEdge  = polygonPool[polygon.offset + entry];
            var entryStart = ExactVertex.Intersect(face, plane, entryEdge.plane);
            if (!entryStart.IsValid) failure = ExactFaceFailure.DegenerateVertex;
            polygonPool.Add(new ExactPolygonEdge { plane = entryEdge.plane, planeId = entryEdge.planeId, start = entryStart });

            // the kept edges after the entry edge, up to and including the exit edge, keep their start vertices
            for (int j = (entry + 1) % n; entry != exit; j = (j + 1) % n)
            {
                polygonPool.Add(polygonPool[polygon.offset + j]);
                if (j == exit)
                    break;
            }
            return new ExactPolygonRange { offset = offset, count = polygonPool.Length - offset };
        }

        // ---- the face ---------------------------------------------------------------------------------------------

        public ExactFaceFailure BuildFace(int faceId, ref ExactBrush own, ref ExactList<ExactTouchingBrush> touching, ref ExactRouting routing)
        {
            var failure = ExactFaceFailure.None;
            vertices.Clear(); alignedEdges.Clear(); reverseAlignedEdges.Clear(); discardedEdges.Clear();
            regions.Clear(); lines.Clear(); owners.Clear(); polygonPool.Clear();

            var face = planes[faceId];
            if (!face.IsValid)
                return ExactFaceFailure.InvalidPlane;

            int boundBase = planes.Length;
            failure = BuildRegions(faceId, ref own, ref touching, out bool uniform);
            if (failure == ExactFaceFailure.None && regions.Length > 0)
            {
                // No brush cuts the face, so all of it routes the same way: one that is not drawn has nothing to write
                bool drawn = true;
                if (uniform && !collectDiscarded)
                {
                    for (int t = 0; t < touching.Length; t++)
                        leftInside[t] = (byte)(coverage[t] == kCovers ? 1 : 0);
                    drawn = IsDrawn(Route(ref leftInside, ref routing));
                }
                if (drawn)
                    failure = CutRegions(faceId, ref touching);
                else
                    regions.Clear();
            }
            if (failure != ExactFaceFailure.None || regions.Length == 0)
            {
                planes.Resize(boundBase);
                return failure;
            }

            // A brush without a region covers no segment; the ones with a region are set per segment (ProcessLine)
            for (int t = 0; t < touching.Length; t++)
                leftInside[t] = rightInside[t] = 0;

            // Every distinct line an edge of the face or of a region lies on, and who owns an edge there. With many edges the
            // line an edge lies on is looked up (ExactLineIndex) instead of compared with every line: the same line either way.
            int edgeCount = 0;
            for (int r = 0; r < regions.Length; r++)
                edgeCount += regions[r].polygon.count;
            bool indexed = edgeCount > kIndexedEdges;
            verticesIndexed = indexed;
            if (indexed)
            {
                lineIndex.Clear();
                vertexAt.Clear();
            }
            for (int r = 0; r < regions.Length; r++)
            {
                var polygon = regions[r].polygon;
                for (int e = 0; e < polygon.count; e++)
                {
                    ref var edge = ref polygonPool[polygon.offset + e];
                    int line = -1, orientation = 0;
                    if (indexed)
                        line = lineIndex.Find(face, ref lines, edge.plane, edge.planeId, out orientation);
                    else
                    {
                        for (int l = 0; l < lines.Length; l++)
                        {
                            orientation = ExactLineIndex.Match(face, lines[l], edge.plane, edge.planeId);
                            if (orientation != 0) { line = l; break; }
                        }
                    }
                    if (line < 0)
                    {
                        line = lines.Length;
                        orientation = 1;
                        lines.Add(new ExactLine { plane = edge.plane, planeId = edge.planeId });
                        if (indexed)
                            lineIndex.Add(face, edge.plane, line);
                    }
                    owners.Add(new ExactLineOwner { line = line, owner = r, orientation = orientation });
                }
            }

            regionOrientation.Resize(regions.Length);
            StartRouteSets(ref routing);
            for (int l = 0; l < lines.Length; l++)
            {
                var result = ProcessLine(l, faceId, ref touching, ref routing);
                if (result != ExactFaceFailure.None) { failure = result; break; }
            }
            planes.Resize(boundBase);
            return failure;
        }

        public ExactFaceFailure FacePolygon(int faceId, int faceCount, int boundBase, out ExactPolygonRange polygon)
        {
            polygon = default;
            var failure = ExactFaceFailure.None;
            var face = planes[faceId];
            var quad = BoundingQuad(face, boundBase, ref failure);
            for (int e = 0; e < 4; e++)
                planes.Add(polygonPool[quad.offset + e].plane);

            var current = quad;
            for (int p = 0; p < faceCount && !current.IsEmpty; p++)
            {
                if (p == faceId)
                    continue;
                var other = planes[p];
                if (!other.IsValid)
                    return ExactFaceFailure.InvalidPlane;
                int same = ExactPredicates.SamePlane(face, other);
                if (same > 0 && p < faceId) return ExactFaceFailure.None;
                if (same < 0) return ExactFaceFailure.None;
                if (same > 0) continue;
                current = Clip(current, face, other, p, ref failure);
            }
            if (failure != ExactFaceFailure.None || current.IsEmpty)
                return failure;
            for (int e = 0; e < current.count; e++)
            {
                if (polygonPool[current.offset + e].planeId >= boundBase)
                    return ExactFaceFailure.FaceOutsideBounds;
            }
            polygon = current;
            return ExactFaceFailure.None;
        }

        // The corners of the polytope the planes enclose, and each face's polygon (offset and count into faceEdges; none
        // when the face has no area)
        public ExactFaceFailure PolytopeCorners(ref ExactList<ExactVertex> corners, ref ExactList<int2> faces, ref ExactList<ExactPolygonEdge> faceEdges)
        {
            int first = corners.Length;
            int faceCount = planes.Length;
            var failure = ExactFaceFailure.None;
            for (int f = 0; f < faceCount; f++)
            {
                polygonPool.Clear();
                var result = FacePolygon(f, faceCount, faceCount, out var polygon);
                planes.Resize(faceCount);
                faces.Add(new int2(faceEdges.Length, result == ExactFaceFailure.None ? polygon.count : 0));
                if (result != ExactFaceFailure.None)
                {
                    if (failure == ExactFaceFailure.None)
                        failure = result;
                    continue;
                }
                for (int e = 0; e < polygon.count; e++)
                {
                    faceEdges.Add(polygonPool[polygon.offset + e]);
                    var start = polygonPool[polygon.offset + e].start;
                    bool known = false;
                    for (int c = first; c < corners.Length && !known; c++)
                        known = ExactPredicates.SamePoint(corners[c], start);
                    if (!known)
                        corners.Add(start);
                }
            }
            polygonPool.Clear();
            return failure;
        }

        // Region 0 is the face, as the brush's exact input made it (ExactBrush.faces); the regions of the brushes that cut
        // it are added by CutRegions.
        ExactFaceFailure BuildRegions(int faceId, ref ExactBrush own, ref ExactList<ExactTouchingBrush> touching, out bool uniform)
        {
            uniform = false;
            var range = own.faces[faceId];
            if (range.y < 3)
                return ExactFaceFailure.None;
            var polygon = new ExactPolygonRange { offset = polygonPool.Length, count = range.y };
            for (int e = 0; e < range.y; e++)
                polygonPool.Add(own.faceEdges[range.x + e]);
            var face = planes[faceId];
            regions.Add(new ExactRegion { polygon = polygon, brush = -1 });

            // A brush whose bounds miss the face's misses the face: it cuts no region and has no interval on its lines
            var faceBounds = own.faceBounds[faceId];
            nearFace.Clear();
            for (int t = 0; t < touching.Length; t++)
            {
                var bounds = touching[t].bounds;
                nearFace.Add((byte)(math.all(bounds.Min <= faceBounds.Max) && math.all(bounds.Max >= faceBounds.Min) ? 1 : 0));
            }

            // Whether each brush misses, covers or cuts the face, from where the face's corners lie; a brush the face
            // gives way to does, even when it does not route, so where its face lies is known
            uniform = true;
            coverage.Clear(); coveredCategory.Clear(); ties.Clear();
            planeSame.Resize(planes.Length);
            leftInside.Resize(touching.Length);
            rightInside.Resize(touching.Length);
            for (int t = 0; t < touching.Length; t++)
            {
                byte kind = kMisses, category = 0;
                ref var brush = ref touching[t];
                if ((brush.routes || brush.tieLevel > 0) && nearFace[t] != 0)
                    kind = Coverage(face, polygon, ref brush, out category);
                coverage.Add(kind);
                coveredCategory.Add(category);
                if (kind == kCuts)
                    uniform = false;
                if (kind != kMisses && brush.tieLevel > 0)
                    ties.Add(new int2(t, brush.tieLevel));
            }
            return ExactFaceFailure.None;
        }

        const byte kMisses = 0, kCovers = 1, kCuts = 2;

        // A brush covers the face when every corner is within all its planes that do not lie in the face, and misses it
        // when all corners are on the outside of one of them: then it makes no region, or one that is all of the face
        // (clipping the face to its planes, CutRegions, would keep all of it or none). category: what the part it covers
        // carries, when it covers or cuts the face.
        byte Coverage(in ExactPlane face, ExactPolygonRange polygon, ref ExactTouchingBrush brush, out byte category)
        {
            category = 0;
            int coplanar = 0;
            for (int p = 0; p < brush.planeCount; p++)
            {
                int same = ExactPredicates.SamePlane(face, planes[brush.planeOffset + p]);
                planeSame[brush.planeOffset + p] = (sbyte)same;
                if (same == 0) continue;
                if (coplanar != 0 && coplanar != same) return kMisses;     // flat brush: covers nothing
                coplanar = same;
            }
            bool covers = true;
            for (int p = 0; p < brush.planeCount; p++)
            {
                var plane = planes[brush.planeOffset + p];
                if (planeSame[brush.planeOffset + p] != 0)
                    continue;
                bool anyInside = false, allInside = true;
                for (int e = 0; e < polygon.count; e++)
                {
                    int side = ExactPredicates.Side(plane, polygonPool[polygon.offset + e].start);
                    if (side < 0) anyInside = true;
                    if (side > 0) allInside = false;
                }
                if (!anyInside)
                    return kMisses;
                if (!allInside)
                    covers = false;
            }
            category = coplanar > 0 ? brush.alignedCategory : (coplanar < 0 ? brush.reverseAlignedCategory : brush.insideCategory);
            return covers ? kCovers : kCuts;
        }

        // Region 0 is the face, made by BuildRegions; after it, one region per touching brush that covers part of it: all
        // of the face for one that covers it, the face clipped to the planes (that are not the face's) of one that cuts
        // it (BuildRegions found which).
        ExactFaceFailure CutRegions(int faceId, ref ExactList<ExactTouchingBrush> touching)
        {
            var failure = ExactFaceFailure.None;
            var face = planes[faceId];
            for (int t = 0; t < touching.Length; t++)
            {
                if (coverage[t] == kMisses)
                    continue;
                ref var brush = ref touching[t];
                var region = regions[0].polygon;
                if (coverage[t] == kCuts)
                {
                    for (int p = 0; p < brush.planeCount && !region.IsEmpty; p++)
                    {
                        int id = brush.planeOffset + p;
                        if (planeSame[id] != 0)
                            continue;
                        region = Clip(region, face, planes[id], id, ref failure);
                    }
                    if (failure != ExactFaceFailure.None)
                        return failure;
                    if (region.IsEmpty)
                        continue;
                }
                regions.Add(new ExactRegion { polygon = region, brush = t });
            }
            return ExactFaceFailure.None;
        }

        // ---- one line ---------------------------------------------------------------------------------------------

        // A candidate end of an interval: kept outside the event list until the interval is known not to be empty, so an
        // event is only ever a point where the line really enters or leaves something.
        struct Candidate
        {
            public ExactVertex point;
            public ExactPlane  plane;
            public int         planeId;
            public int         directionSign;
            public bool        valid;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int CompareCandidates(in Candidate a, in Candidate b)
        {
            if (a.planeId == b.planeId)
                return 0;
            return ExactPredicates.CompareAlongLine(a.point, b.plane, b.directionSign);
        }

        // Both ends of the segment strictly outside one of the brush's planes: the segment misses the brush
        bool Separated(ref ExactTouchingBrush brush, in ExactVertex from, in ExactVertex to)
        {
            for (int p = 0; p < brush.planeCount; p++)
            {
                var plane = planes[brush.planeOffset + p];
                if (ExactPredicates.Side(plane, from) > 0 && ExactPredicates.Side(plane, to) > 0)
                    return true;
            }
            return false;
        }

        bool Bounds(in ExactPlane face, in ExactLine line, int offset, int count, bool skipLinePlanes, in ExactVertex reference,
                    ref Candidate entry, ref Candidate exit, ref ExactFaceFailure failure)
        {
            for (int p = 0; p < count; p++)
            {
                int id = offset + p;
                var plane = planes[id];
                int direction = ExactPredicates.DirectionSign(plane, face, line.plane);
                if (direction == 0)
                {
                    // parallel to the line: the line lies in it (no constraint), or wholly on one side of it
                    if (skipLinePlanes && ExactPredicates.SameLine(face, line.plane, plane) != 0)
                        continue;
                    if (ExactPredicates.Side(plane, reference) > 0)
                        return false;
                    continue;
                }
                var point = ExactVertex.Intersect(face, line.plane, plane);
                if (!point.IsValid) { failure = ExactFaceFailure.DegenerateVertex; continue; }
                var candidate = new Candidate { point = point, plane = plane, planeId = id, directionSign = direction, valid = true };
                if (direction < 0)
                {
                    if (!entry.valid || CompareCandidates(candidate, entry) > 0)
                        entry = candidate;
                }
                else
                {
                    if (!exit.valid || CompareCandidates(candidate, exit) < 0)
                        exit = candidate;
                }
            }
            return true;
        }

        int AddEvent(in Candidate candidate)
        {
            events.Add(new ExactLineEvent
            {
                point = candidate.point, plane = candidate.plane, planeId = candidate.planeId,
                directionSign = candidate.directionSign, vertexIndex = -1
            });
            return events.Length - 1;
        }

        ExactFaceFailure ProcessLine(int lineIndex, int faceId, ref ExactList<ExactTouchingBrush> touching, ref ExactRouting routing)
        {
            var failure = ExactFaceFailure.None;
            var face = planes[faceId];
            var line = lines[lineIndex];
            events.Clear();

            var facePolygon = regions[0].polygon;
            var faceEntry = new Candidate(); var faceExit = new Candidate();
            for (int e = 0; e < facePolygon.count; e++)
            {
                ref var edge = ref polygonPool[facePolygon.offset + e];
                int direction = ExactPredicates.DirectionSign(edge.plane, face, line.plane);
                if (direction == 0)
                    continue;
                var point = ExactVertex.Intersect(face, line.plane, edge.plane);
                if (!point.IsValid) return ExactFaceFailure.DegenerateVertex;
                var candidate = new Candidate { point = point, plane = edge.plane, planeId = edge.planeId, directionSign = direction, valid = true };
                if (direction < 0) { if (!faceEntry.valid || CompareCandidates(candidate, faceEntry) > 0) faceEntry = candidate; }
                else               { if (!faceExit.valid  || CompareCandidates(candidate, faceExit)  < 0) faceExit  = candidate; }
            }
            if (!faceEntry.valid || !faceExit.valid)
                return ExactFaceFailure.None;       // the face is bounded, so this means the line misses it
            for (int e = 0; e < facePolygon.count; e++)
            {
                ref var edge = ref polygonPool[facePolygon.offset + e];
                if (ExactPredicates.DirectionSign(edge.plane, face, line.plane) != 0)
                    continue;
                if (ExactPredicates.SameLine(face, line.plane, edge.plane) != 0)
                    continue;
                if (ExactPredicates.Side(edge.plane, faceEntry.point) > 0)
                    return ExactFaceFailure.None;   // the line runs outside the face
            }
            if (CompareCandidates(faceEntry, faceExit) >= 0)
                return ExactFaceFailure.None;       // touches the face in one point at most: no segment
            var faceInterval = new ExactInterval { entry = AddEvent(faceEntry), exit = AddEvent(faceExit) };

            // Every touching brush's interval on the line, within the face. These are the points every face along this
            // line agrees on.
            intervals.Clear();
            for (int t = 0; t < touching.Length; t++)
            {
                ref var brush = ref touching[t];
                if (nearFace[t] == 0)
                {
                    intervals.Add(new ExactInterval { entry = -1, exit = -1 });
                    continue;
                }
                if (Separated(ref brush, faceEntry.point, faceExit.point))
                {
                    intervals.Add(new ExactInterval { entry = -1, exit = -1 });
                    continue;
                }
                var entry = faceEntry; var exit = faceExit;
                bool meets = Bounds(face, line, brush.planeOffset, brush.planeCount, false, faceEntry.point, ref entry, ref exit, ref failure);
                if (failure != ExactFaceFailure.None)
                    return failure;
                // Bounds only ever moves the entry later and the exit earlier, so this is the interval within the face.
                if (!meets || CompareCandidates(entry, exit) > 0)
                {
                    intervals.Add(new ExactInterval { entry = -1, exit = -1 });
                    continue;
                }
                int entryEvent = entry.planeId == faceEntry.planeId ? faceInterval.entry : AddEvent(entry);
                int exitEvent  = exit.planeId  == faceExit.planeId  ? faceInterval.exit  : AddEvent(exit);
                intervals.Add(new ExactInterval { entry = entryEvent, exit = exitEvent });
            }

            // Sort the events along the line and give equal points one rank.
            order.Clear();
            for (int i = 0; i < events.Length; i++)
                order.Add(i);
            for (int i = 1; i < order.Length; i++)
            {
                int item = order[i];
                int j = i - 1;
                while (j >= 0 && CompareEvents(item, order[j]) < 0)
                {
                    order[j + 1] = order[j];
                    j--;
                }
                order[j + 1] = item;
            }
            int rank = 0;
            for (int i = 0; i < order.Length; i++)
            {
                if (i > 0 && CompareEvents(order[i], order[i - 1]) != 0)
                    rank++;
                events[order[i]].rank = rank;
            }
            int faceEntryRank = events[faceInterval.entry].rank;
            int faceExitRank  = events[faceInterval.exit].rank;

            // Which side of this line each region lies on, where it has an edge here (0: no edge on this line).
            for (int r = 0; r < regions.Length; r++)
                regionOrientation[r] = 0;
            for (int o = 0; o < owners.Length; o++)
                if (owners[o].line == lineIndex)
                    regionOrientation[owners[o].owner] = owners[o].orientation;
            // The face's own edge on this line puts the face on one side only; the other side is not surface at all.
            bool leftInFace  = regionOrientation[0] >= 0;
            bool rightInFace = regionOrientation[0] <= 0;

            // A region whose brush does not meet this line covers none of its segments: its brush is outside on both
            // sides of every one. Only the others are looked at per segment.
            lineRegions.Clear();
            for (int r = 1; r < regions.Length; r++)
            {
                int brush = regions[r].brush;
                if (intervals[brush].IsEmpty)
                    leftInside[brush] = rightInside[brush] = 0;
                else
                    lineRegions.Add(r);
            }

            // The elementary segments inside the face, in order along the line (whose negative side is its left).
            for (int i = 0; i + 1 < order.Length; i++)
            {
                int a = order[i], b = order[i + 1];
                int rankA = events[a].rank, rankB = events[b].rank;
                if (rankA == rankB || rankA < faceEntryRank || rankB > faceExitRank)
                    continue;

                for (int k = 0; k < lineRegions.Length; k++)
                {
                    int r = lineRegions[k];
                    int brush = regions[r].brush;
                    var interval = intervals[brush];
                    bool covers = !interval.IsEmpty && events[interval.entry].rank <= rankA && events[interval.exit].rank >= rankB;
                    int orientation = regionOrientation[r];
                    // a region with an edge on this line lies on the side where that edge plane is negative
                    leftInside[brush]  = (byte)(covers && orientation >= 0 ? 1 : 0);
                    rightInside[brush] = (byte)(covers && orientation <= 0 ? 1 : 0);
                }

                int leftCategory  = leftInFace  ? RouteSegment(ref leftInside,  ref routing) : -1;
                int rightCategory = rightInFace ? RouteSegment(ref rightInside, ref routing) : -1;
                if (leftCategory == rightCategory)
                    continue;
                Emit(leftCategory, rightCategory, (int)CategoryIndex.SelfAligned,        a, b, lineIndex, ref alignedEdges);
                Emit(leftCategory, rightCategory, (int)CategoryIndex.SelfReverseAligned, a, b, lineIndex, ref reverseAlignedEdges);
                if (collectDiscarded)
                    EmitDiscarded(leftCategory, rightCategory, a, b, lineIndex);
            }
            return failure;
        }

        // Order of two events along the current line.
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        int CompareEvents(int i, int j)
        {
            ref var ei = ref events[i];
            ref var ej = ref events[j];
            if (ei.planeId == ej.planeId)
                return 0;
            return ExactPredicates.CompareAlongLine(ei.point, ej.plane, ej.directionSign);
        }

        // A drawn category on exactly one side makes the segment an edge, running so the drawn side is on its left.
        void Emit(int leftCategory, int rightCategory, int category, int a, int b, int line, ref ExactList<ExactOutputEdge> edges)
        {
            bool left = leftCategory == category, right = rightCategory == category;
            if (left == right)
                return;
            int from = VertexOf(a), to = VertexOf(b);
            if (left)
                edges.Add(new ExactOutputEdge { from = from, to = to, line = line, forward = 1 });
            else
                edges.Add(new ExactOutputEdge { from = to, to = from, line = line, forward = 0 });
        }

        // The same for the face's parts that are not drawn (a category, but neither drawn one)
        void EmitDiscarded(int leftCategory, int rightCategory, int a, int b, int line)
        {
            bool left = IsDiscarded(leftCategory), right = IsDiscarded(rightCategory);
            if (left == right)
                return;
            int from = VertexOf(a), to = VertexOf(b);
            if (left)
                discardedEdges.Add(new ExactOutputEdge { from = from, to = to, line = line, forward = 1 });
            else
                discardedEdges.Add(new ExactOutputEdge { from = to, to = from, line = line, forward = 0 });
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool IsDiscarded(int category)
        {
            return category >= 0 && category != (int)CategoryIndex.SelfAligned && category != (int)CategoryIndex.SelfReverseAligned;
        }

        int VertexOf(int eventIndex)
        {
            ref var e = ref events[eventIndex];
            if (e.vertexIndex >= 0)
                return e.vertexIndex;
            // an event at the same point on this line may already have one
            for (int i = 0; i < events.Length; i++)
            {
                if (i != eventIndex && events[i].rank == e.rank && events[i].vertexIndex >= 0)
                {
                    e.vertexIndex = events[i].vertexIndex;
                    return e.vertexIndex;
                }
            }
            float x = ExactPredicates.RoundToFloat(e.point.X, e.point.W);
            float y = ExactPredicates.RoundToFloat(e.point.Y, e.point.W);
            float z = ExactPredicates.RoundToFloat(e.point.Z, e.point.W);
            // the same point reached along another line: equal points round to equal floats, so only those are compared;
            // the vertices are distinct points, so at most one is the same
            if (verticesIndexed)
            {
                var key = new MixedKey<int3>(math.asint(new float3(x, y, z) + 0.0f));
                if (vertexAt.TryGetFirstValue(key, out int v, out var it))
                {
                    do
                    {
                        if (ExactPredicates.SamePoint(vertices[v].vertex, e.point))
                        {
                            e.vertexIndex = v;
                            return v;
                        }
                    } while (vertexAt.TryGetNextValue(out v, ref it));
                }
                vertexAt.Add(key, vertices.Length);
            } else
            {
                for (int v = 0; v < vertices.Length; v++)
                {
                    ref var existing = ref vertices[v];
                    if (existing.x != x || existing.y != y || existing.z != z)
                        continue;
                    if (ExactPredicates.SamePoint(existing.vertex, e.point))
                    {
                        e.vertexIndex = v;
                        return v;
                    }
                }
            }
            e.vertexIndex = vertices.Length;
            vertices.Add(new ExactOutputVertex { vertex = e.point, x = x, y = y, z = z });
            return e.vertexIndex;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool IsDrawn(int category)
        {
            return category == (int)CategoryIndex.SelfAligned || category == (int)CategoryIndex.SelfReverseAligned;
        }

        // The category routing gives a piece of the face, from its membership in each touching brush. A piece drawn
        // where a face it gives way to is drawn the same way is not drawn: of two coplanar faces of different types,
        // facing the same way, only the winner's is.
        internal int Route(ref ExactList<byte> inside, ref ExactRouting routing)
        {
            int category = RouteLevel(0, ref inside, ref routing);
            if (!IsDrawn(category))
                return category;
            for (int i = 0; i < ties.Length; i++)
            {
                if (inside[ties[i].x] != 0 && RouteLevel(ties[i].y, ref inside, ref routing) == category)
                    return (int)CategoryIndex.Inside;
            }
            return category;
        }

        // The face's routing, for RouteSegment: its categories are kept per set of brushes when it has many lookups
        internal void StartRouteSets(ref ExactRouting routing)
        {
            usesRouteSets = routing.levels[0].y - routing.levels[0].x > kRouteSetsAbove;
            if (usesRouteSets)
            {
                routeSetOf.Clear(); routeSets.Clear(); routeSetBrushes.Clear();
            }
        }

        // Route for a segment of the current line. Its category depends only on which brushes it lies inside, all of them
        // brushes of regions that meet this line (lineRegions; every other brush is outside), so with many lookups it is
        // looked up by that set and routed only the first time; the routing errors that counted are counted again each time.
        internal int RouteSegment(ref ExactList<byte> inside, ref ExactRouting routing)
        {
            if (!usesRouteSets)
                return Route(ref inside, ref routing);
            routeKey.Clear();
            for (int k = 0; k < lineRegions.Length; k++)
            {
                int brush = regions[lineRegions[k]].brush;
                if (inside[brush] == 0)
                    continue;
                // sorted, each brush once (a brush can have several regions)
                int at = routeKey.Length;
                while (at > 0 && routeKey[at - 1] > brush) at--;
                if (at > 0 && routeKey[at - 1] == brush)
                    continue;
                routeKey.Add(brush);
                for (int m = routeKey.Length - 1; m > at; m--)
                    routeKey[m] = routeKey[m - 1];
                routeKey[at] = brush;
            }
            ulong hash = 0xcbf29ce484222325ul;
            for (int k = 0; k < routeKey.Length; k++)
                hash = (hash ^ (uint)routeKey[k]) * 0x100000001b3ul;
            if (routeSetOf.TryGetValue(hash, out int head))
            {
                for (int e = head; e >= 0; e = routeSets[e].next)
                {
                    var set = routeSets[e];
                    if (set.count != routeKey.Length)
                        continue;
                    bool same = true;
                    for (int k = 0; k < set.count && same; k++)
                        same = routeSetBrushes[set.start + k] == routeKey[k];
                    if (!same)
                        continue;
                    routingErrors += set.errors;
                    return set.category;
                }
            } else
                head = -1;
            int errorsBefore = routingErrors;
            int category = Route(ref inside, ref routing);
            routeSets.Add(new RouteSet { start = routeSetBrushes.Length, count = routeKey.Length, category = category,
                                         errors = routingErrors - errorsBefore, next = head });
            for (int k = 0; k < routeKey.Length; k++)
                routeSetBrushes.Add(routeKey[k]);
            routeSetOf[hash] = routeSets.Length - 1;
            return category;
        }

        int RouteLevel(int level, ref ExactList<byte> inside, ref ExactRouting routing)
        {
            var lookups = routing.levels[level];
            int input = 0;
            for (int k = lookups.x; k < lookups.y; k++)
            {
                int start = routing.lookupStart[k];
                int row = start + input;
                if (row < start || row >= routing.lookupEnd[k])
                {
                    // a lookup without a row for this input leaves the input as it is
                    routingErrors++;
                    continue;
                }
                int brush = routing.lookupBrush[k];
                int category = brush >= 0 && inside[brush] != 0 ? coveredCategory[brush] : (int)CategoryIndex.Outside;
                input = routing.rows[row * kCategoryCount + category];
            }
            return input;
        }
    }
}
