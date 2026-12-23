using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    // A part of a surface's edge where another drawn surface, of any brush, turns away from it
    internal struct DecalEdgeJoin
    {
        public double3                  start, end;
        public double3                  normal;         // unit, of the other surface's visible side
        public double3                  inward;         // unit, from the edge into the other surface
        public double3                  point;          // on the other surface
        public ulong                    brushEntityID;
        public int                      surfaceIndex;   // its descriptionIndex
        public SurfaceDestinationFlags  flags;

        public readonly bool IsOn(double3 position)
        {
            var along = end - start;
            var t     = math.saturate(math.dot(position - start, along) / math.lengthsq(along));
            return math.distancesq(position, start + along * t) <= DecalVolume.kPlaneEpsilon * DecalVolume.kPlaneEpsilon;
        }
    }

    // Finds where the surfaces a transparent decal is lifted off turn away from each other, so its pieces can go on until
    // they meet. The other surfaces are looked up as the CSG last built them (ExactFaceCache), which a brush that isn't
    // updated keeps.
    internal unsafe struct DecalEdgeJoins
    {
        // Corners are exact points rounded to floats, each the same way in every brush
        const double kOnEdge    = DecalVolume.kPlaneEpsilon * 2;
        // a plane made from a float transformation is less exact than the corners, far from the origin
        const double kOnPlane   = 1e-3;
        const double kParallel  = 1e-4;
        // how far into the other surface a decal has to be to be drawn there
        const double kReach     = 1e-3;

        public NativeList<BlobAssetReference<BasePolygonsBlob>>       basePolygonCache;
        public NativeList<NodeTransformations>                        transformationCache;
        public NativeList<MinMaxAABB>                                 brushTreeSpaceBounds;
        public NativeList<BlobAssetReference<BrushesTouchedByBrush>>  brushesTouchedByBrushCache;
        public NativeList<ExactFaceCache>                             faceCache;
        public CompactHierarchyManagerInstance.ReadOnlyEntityIDLookup entityIDLookup;
        public bool                                                   subtractiveWorkflow;

        struct Edge
        {
            public double3 start, end;
            public double3 inward;      // unit, from the edge into the surface
        }

        struct Face
        {
            public int                     nodeOrder, dataStart;
            public double4                 plane;       // not turned round
            public ulong                   entityID;
            public int                     descriptionIndex;
            public SurfaceDestinationFlags flags;
        }

        // Every part of the surface's edges in the box where another surface turns away from it. normal is the unit normal of
        // the surface's visible side.
        public readonly void Find(int nodeOrder, int surface, NativeList<int> triangles, NativeList<RenderVertex> vertices, double3 normal,
                                  MinMaxAABB box, ref UnsafeList<DecalEdgeJoin> joins)
        {
            joins.Clear();
            using var edges = new NativeList<Edge>(16, Allocator.Temp);
            FindEdges(triangles, vertices, normal, box, edges);
            if (edges.Length == 0)
                return;

            using var faces = new NativeList<Face>(16, Allocator.Temp);
            AddFaces(nodeOrder, surface, box, edges, faces);
            if (nodeOrder < brushesTouchedByBrushCache.Length && brushesTouchedByBrushCache[nodeOrder].IsCreated)
            {
                ref var touching = ref brushesTouchedByBrushCache[nodeOrder].Value.brushIntersections;
                for (int i = 0; i < touching.Length; i++)
                {
                    var other = touching[i].nodeIndexOrder;
                    if (other.nodeOrder >= 0 && other.nodeOrder != nodeOrder && other.nodeOrder < faceCache.Length &&
                        faceCache[other.nodeOrder].nodeID == other.compactNodeID)
                        AddFaces(other.nodeOrder, -1, box, edges, faces);
                }
            }

            for (int e = 0; e < edges.Length; e++)
            {
                for (int f = 0; f < faces.Length; f++)
                {
                    if (IsOnPlane(faces[f].plane, edges[e]))
                        JoinFace(edges[e], normal, faces[f], ref joins);
                }
            }
        }

        // The sides only one triangle has
        static void FindEdges(NativeList<int> triangles, NativeList<RenderVertex> vertices, double3 normal, MinMaxAABB box, NativeList<Edge> edges)
        {
            using var sides = new NativeHashSet<int2>(math.max(1, triangles.Length), Allocator.Temp);
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                sides.Add(new int2(triangles[t],     triangles[t + 1]));
                sides.Add(new int2(triangles[t + 1], triangles[t + 2]));
                sides.Add(new int2(triangles[t + 2], triangles[t]));
            }
            for (int t = 0; t + 2 < triangles.Length; t += 3)
            {
                for (int i = 0; i < 3; i++)
                {
                    int a = triangles[t + i], b = triangles[t + (i + 1) % 3], c = triangles[t + (i + 2) % 3];
                    if (sides.Contains(new int2(b, a)))
                        continue;
                    float3 start = vertices[a].position, end = vertices[b].position;
                    if (math.any(math.max(start, end) < box.Min) || math.any(math.min(start, end) > box.Max) ||
                        !(math.distance((double3)start, end) > kOnEdge))
                        continue;
                    var inward = math.normalizesafe(math.cross(normal, (double3)end - start));
                    if (math.dot(inward, (double3)vertices[c].position - start) < 0)
                        inward = -inward;
                    edges.Add(new Edge { start = start, end = end, inward = inward });
                }
            }
        }

        static bool IsOnPlane(double4 plane, in Edge edge)
        {
            return math.abs(math.dot(plane.xyz, edge.start) + plane.w) <= kOnPlane &&
                   math.abs(math.dot(plane.xyz, edge.end)   + plane.w) <= kOnPlane;
        }

        // The drawn faces of a brush that have any of the edges in their plane
        readonly void AddFaces(int nodeOrder, int except, MinMaxAABB box, NativeList<Edge> edges, NativeList<Face> faces)
        {
            if (nodeOrder >= basePolygonCache.Length || !basePolygonCache[nodeOrder].IsCreated ||
                nodeOrder >= faceCache.Length || !faceCache[nodeOrder].IsCreated)
                return;
            var bounds = brushTreeSpaceBounds[nodeOrder];
            if (math.any(bounds.Max + (float)kOnPlane < box.Min) || math.any(bounds.Min - (float)kOnPlane > box.Max))
                return;
            ref var surfaces = ref basePolygonCache[nodeOrder].Value.surfaces;
            var records  = faceCache[nodeOrder].faces;
            var toTree   = new double4x4(math.transpose(transformationCache[nodeOrder].treeToNode));
            var entityID = entityIDLookup.SafeGetNodeEntityID(faceCache[nodeOrder].nodeID);
            for (int s = 0; s < surfaces.Length && s < records.Length; s++)
            {
                if (s == except || records[s].dataCount <= 1 || (surfaces[s].destinationFlags & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var plane  = math.mul(toTree, new double4(surfaces[s].localPlane));
                var length = math.length(plane.xyz);
                if (!(length > 0))
                    continue;
                plane /= length;
                for (int e = 0; e < edges.Length; e++)
                {
                    if (!IsOnPlane(plane, edges[e]))
                        continue;
                    faces.Add(new Face
                    {
                        nodeOrder        = nodeOrder,
                        dataStart        = records[s].dataStart,
                        plane            = plane,
                        entityID         = entityID,
                        descriptionIndex = surfaces[s].descriptionIndex,
                        flags            = surfaces[s].destinationFlags
                    });
                    break;
                }
            }
        }

        // The sides of a face's triangles along an edge (the data is as ExactCSGJob.BuildFaceData writes it)
        readonly void JoinFace(in Edge edge, double3 normal, in Face face, ref UnsafeList<DecalEdgeJoin> joins)
        {
            var data      = faceCache[face.nodeOrder].data.Ptr + face.dataStart;
            var read      = 0;
            var partCount = data[read++];
            if (partCount <= 0)
                return;
            var vertexCount = data[read++];
            var corners     = (float3*)(data + read);
            read += vertexCount * 3;

            var along    = edge.end - edge.start;
            var length   = math.length(along);
            along       /= length;
            // back to back, or the surface going on past its edge
            if (math.lengthsq(math.cross(face.plane.xyz, normal)) < kParallel * kParallel)
                return;
            for (int p = 0; p < partCount; p++)
            {
                var category   = (CategoryIndex)data[read++];
                var indexCount = data[read++];
                var indices    = data + read;
                read += indexCount;
                // what the CSG removed is only there to be looked at
                if (category != CategoryIndex.ValidAligned && category != CategoryIndex.ValidReverseAligned)
                    continue;
                var faceNormal = (category == CategoryIndex.ValidReverseAligned) != subtractiveWorkflow ? -face.plane.xyz : face.plane.xyz;
                for (int t = 0; t + 2 < indexCount; t += 3)
                {
                    for (int i = 0; i < 3; i++)
                    {
                        double3 a = corners[indices[t + i]], b = corners[indices[t + (i + 1) % 3]];
                        var from = math.dot(a - edge.start, along);
                        var to   = math.dot(b - edge.start, along);
                        if (math.distancesq(a, edge.start + along * from) > kOnEdge * kOnEdge ||
                            math.distancesq(b, edge.start + along * to)   > kOnEdge * kOnEdge)
                            continue;
                        if (from > to)
                            (from, to) = (to, from);
                        from = math.max(from, 0);
                        to   = math.min(to, length);
                        if (!(to - from > kOnEdge))
                            continue;

                        double3 c  = corners[indices[t + (i + 2) % 3]];
                        var inward = math.normalizesafe(math.cross(faceNormal, along));
                        if (math.dot(inward, c - edge.start) < 0)
                            inward = -inward;
                        // it rises from the surface, or faces its side of the edge: nothing solid is between the two
                        if (math.dot(inward, normal) > 0 || math.dot(edge.inward, faceNormal) > 0)
                            continue;
                        joins.Add(new DecalEdgeJoin
                        {
                            start         = edge.start + along * from,
                            end           = edge.start + along * to,
                            normal        = faceNormal,
                            inward        = inward,
                            point         = (a + b + c) / 3.0,
                            brushEntityID = face.entityID,
                            surfaceIndex  = face.descriptionIndex,
                            flags         = face.flags
                        });
                    }
                }
            }
        }

        // Whether a transparent decal is drawn on both sides of a join
        public static bool Crosses(in DecalVolume volume, NativeArray<DecalWall> walls, NativeArray<ChiselDecalTarget> targets, in DecalEdgeJoin join)
        {
            if (volume.GetDestinationFlags(join.flags) == SurfaceDestinationFlags.None || !volume.Accepts(join.normal, join.point) ||
                !volume.Targets(targets, join.brushEntityID, join.surfaceIndex))
                return false;
            if (!Crosses(volume.planes, join, out var from, out var to))
                return false;
            if (!volume.IsPolygon)
                return true;

            // a polygon covers the join between the places where it crosses the edges round its shape: one of those
            // stretches has to be covered just inside the edge too
            var shape  = walls.GetSubArray(volume.wallStart, volume.wallCount);
            var places = new NativeList<double>(8, Allocator.Temp);
            places.Add(from);
            places.Add(to);
            for (int w = 0; w < shape.Length; w++)
            {
                double a = shape[w].Distance(join.start), b = shape[w].Distance(join.end);
                if ((a < 0) == (b < 0))
                    continue;
                var t     = a / (a - b);
                var along = shape[w].Along(math.lerp(join.start, join.end, t));
                if (t > from && t < to && along >= 0 && along <= shape[w].length)
                    places.Add(t);
            }
            places.Sort();
            var crosses = false;
            for (int i = 0; i + 1 < places.Length && !crosses; i++)
            {
                var middle = math.lerp(join.start, join.end, (places[i] + places[i + 1]) * 0.5);
                crosses = DecalWalls.Cover(shape, volume.treeToDecal, middle) && DecalWalls.Cover(shape, volume.treeToDecal, middle + join.inward * kReach);
            }
            places.Dispose();
            return crosses;
        }

        // from, to: the stretch of the join in the volume's box
        static bool Crosses(in DecalPlanes planes, in DecalEdgeJoin join, out double from, out double to)
        {
            from = 0;
            to   = 1;
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                var plane = planes[i];
                var a = math.dot(plane.xyz, join.start) + plane.w + DecalVolume.kPlaneEpsilon;
                var b = math.dot(plane.xyz, join.end)   + plane.w + DecalVolume.kPlaneEpsilon;
                if (a < 0 && b < 0)
                    return false;
                if (a < 0)
                    from = math.max(from, a / (a - b));
                else if (b < 0)
                    to = math.min(to, a / (a - b));
            }
            if (!(from <= to))
                return false;
            // a decal that ends at the edge isn't drawn past it
            var inside = math.lerp(join.start, join.end, (from + to) * 0.5) + join.inward * kReach;
            for (int i = 0; i < DecalPlanes.kCount; i++)
            {
                var plane = planes[i];
                if (math.dot(plane.xyz, inside) + plane.w < -DecalVolume.kPlaneEpsilon)
                    return false;
            }
            return true;
        }
    }
}
