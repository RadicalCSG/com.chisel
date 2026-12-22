using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // what a sphere or a hemisphere is made of
    public enum SphereShape : byte
    {
        [InspectorName("UV Sphere"), Tooltip("Rings round it, coming together at its poles")]
        [EnumToggleIcon("sphere_rings", "UV Sphere: rings round it, coming together at its poles")]
        UVSphere,
        [InspectorName("Cube Sphere"), Tooltip("The sides of a cube rounded into it, each a surface of its own")]
        [EnumToggleIcon("sphere_cube", "Cube Sphere: the sides of a cube rounded into it, each a surface of its own")]
        CubeSphere
    }

    // A grid on each side of a cube, its corners pushed out onto a sphere; or, as a dome, its upper half and a flat base.
    // Its corners are places on a lattice, (0, 0, 0) to segments, that have a coordinate at its edge
    internal readonly struct CubeSphere
    {
        // its sides, as their surfaces are numbered; a dome's base is at Bottom's place
        public const int kBottom = 0, kTop = 1, kLeft = 2, kRight = 3, kFront = 4, kBack = 5;
        public const int kSides  = 6;

        public const int kMaxSegments = 32;

        public readonly int  segments;  // along each side; even for a dome, so its rim is on the grid
        public readonly bool dome;

        public CubeSphere(int segments, bool dome)
        {
            this.segments = segments;
            this.dome     = dome;
        }

        public static string NameOf(int side)
        {
            switch (side)
            {
                case kBottom: return ChiselSurfaceNames.Bottom;
                case kTop:    return ChiselSurfaceNames.Top;
                case kLeft:   return ChiselSurfaceNames.Left;
                case kRight:  return ChiselSurfaceNames.Right;
                case kFront:  return ChiselSurfaceNames.Front;
                case kBack:   return ChiselSurfaceNames.Back;
                default:      return null;
            }
        }

        public static int ValidSegments(int segments, bool dome)
        {
            segments = math.clamp(segments, dome ? 2 : 1, kMaxSegments);
            return dome ? (segments + 1) & ~1 : segments;
        }

        // the first row of a side's grid, going up
        public readonly int FirstRow(int side) { return dome && side > kTop ? segments / 2 : 0; }

        readonly int GridCount   => (segments + 1) * (segments + 1);
        readonly int FirstRing   => dome ? segments / 2 : 1;
        readonly int BottomCount => dome ? 0 : GridCount;
        readonly int RingLength  => segments * 4;
        public readonly int VertexCount => BottomCount + (segments - FirstRing) * RingLength + GridCount;

        // the place of a corner of a side's grid, column to the right and row up seen from outside
        public readonly int3 Place(int side, int column, int row)
        {
            switch (side)
            {
                case kTop:    return new int3(column, segments, row);
                case kBottom: return new int3(column, 0, segments - row);
                case kLeft:   return new int3(0, row, segments - column);
                case kRight:  return new int3(segments, row, column);
                case kFront:  return new int3(segments - column, row, segments);
                default:      return new int3(column, row, 0); // back
            }
        }

        // the bottom's grid, then the rings round the sides, then the top's grid
        public readonly int VertexOf(int3 place)
        {
            if (place.y == segments)
                return VertexCount - GridCount + place.z * (segments + 1) + place.x;
            if (!dome && place.y == 0)
                return place.z * (segments + 1) + place.x;
            int along;
            if (place.z == 0 && place.x < segments)  along = place.x;
            else if (place.x == segments && place.z < segments) along = segments + place.z;
            else if (place.z == segments && place.x > 0)        along = segments * 3 - place.x;
            else                                                along = segments * 4 - place.z;
            return BottomCount + (place.y - FirstRing) * RingLength + along;
        }

        // on a sphere with a radius of 1
        public readonly float3 PositionOf(int3 place)
        {
            // evenly round the sphere along the middle of a side, so its squares are about as large
            var cube = math.tan(((float3)place * 2 / segments - 1) * (math.PI * 0.25f));
            // exactly on the rim, which is where a dome's base is
            cube = math.select(cube, 0, place * 2 == segments);
            return math.normalize(cube);
        }
    }

    public sealed partial class BrushMeshFactory
    {
        struct CubeSphereCorner
        {
            public int    vertex;
            public float2 uv;
        }

        struct CubeSphereFace
        {
            public int side;
            public int firstCorner;
        }

        // how far, on a sphere with a radius of 1, a square's fourth corner may be from the plane of the others to be one face
        const float kFlatSquare = 1e-5f;

        // A sphere, or a dome along y (downwards when its radius along y is negative), made as a cube. Its squares aren't
        // flat, and a brush's faces are, so each is two triangles, split the way that is convex
        internal static bool GenerateCubeSphere(in CubeSphere cube, float3 center, float3 radius, bool fitTexture,
                                       ref InternalChiselSurfaceArray surfaceDefinition,
                                       out BlobAssetReference<BrushMeshBlob> brushMesh, Allocator allocator)// Indirect
        {
            brushMesh = BlobAssetReference<BrushMeshBlob>.Null;
            var segments = cube.segments;
            var down     = radius.y < 0;

            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<BrushMeshBlob>();
            var vertices = builder.Allocate(ref root.localVertices, cube.VertexCount);

            var squares = segments * segments * CubeSphere.kSides;
            using var faces   = new NativeList<CubeSphereFace>(squares * 2, Allocator.Temp);
            using var corners = new NativeList<CubeSphereCorner>(squares * 6, Allocator.Temp);

            if (cube.dome)
            {
                // round its rim; its mapping is its surface's own
                faces.Add(new CubeSphereFace { side = CubeSphere.kBottom, firstCorner = 0 });
                for (int i = 0; i < segments * 4; i++)
                    corners.Add(new CubeSphereCorner { vertex = i });
            }
            for (int side = cube.dome ? CubeSphere.kTop : CubeSphere.kBottom; side < CubeSphere.kSides; side++)
            {
                var firstRow = cube.FirstRow(side);
                var rows     = segments - firstRow;
                for (int row = firstRow; row < segments; row++)
                for (int column = 0; column < segments; column++)
                {
                    // clockwise seen from outside
                    var placeA = cube.Place(side, column,     row);
                    var placeB = cube.Place(side, column,     row + 1);
                    var placeC = cube.Place(side, column + 1, row + 1);
                    var placeD = cube.Place(side, column + 1, row);
                    var positionA = cube.PositionOf(placeA);
                    var positionB = cube.PositionOf(placeB);
                    var positionC = cube.PositionOf(placeC);
                    var positionD = cube.PositionOf(placeD);

                    // what part of the side it is on
                    var from = new float2(column,     row - firstRow) / new float2(segments, rows);
                    var to   = new float2(column + 1, row - firstRow + 1) / new float2(segments, rows);
                    var a = new CubeSphereCorner { vertex = cube.VertexOf(placeA), uv = CubeSphereUV(in cube, side, new float2(from.x, from.y), radius, fitTexture) };
                    var b = new CubeSphereCorner { vertex = cube.VertexOf(placeB), uv = CubeSphereUV(in cube, side, new float2(from.x, to.y),   radius, fitTexture) };
                    var c = new CubeSphereCorner { vertex = cube.VertexOf(placeC), uv = CubeSphereUV(in cube, side, new float2(to.x,   to.y),   radius, fitTexture) };
                    var d = new CubeSphereCorner { vertex = cube.VertexOf(placeD), uv = CubeSphereUV(in cube, side, new float2(to.x,   from.y), radius, fitTexture) };

                    vertices[a.vertex] = positionA;
                    vertices[b.vertex] = positionB;
                    vertices[c.vertex] = positionC;
                    vertices[d.vertex] = positionD;

                    var first  = corners.Length;
                    var normal = math.normalize(math.cross(positionB - positionA, positionC - positionA));
                    var above  = math.dot(normal, positionD - positionA);
                    faces.Add(new CubeSphereFace { side = side, firstCorner = first });
                    if (math.abs(above) < kFlatSquare)
                    {
                        corners.Add(a); corners.Add(b); corners.Add(c); corners.Add(d);
                    } else
                    if (above < 0)
                    {
                        corners.Add(a); corners.Add(b); corners.Add(c);
                        faces.Add(new CubeSphereFace { side = side, firstCorner = first + 3 });
                        corners.Add(a); corners.Add(c); corners.Add(d);
                    } else
                    {
                        corners.Add(a); corners.Add(b); corners.Add(d);
                        faces.Add(new CubeSphereFace { side = side, firstCorner = first + 3 });
                        corners.Add(b); corners.Add(c); corners.Add(d);
                    }
                }
            }

            for (int v = 0; v < vertices.Length; v++)
                vertices[v] = vertices[v] * radius + center;

            var polygons  = builder.Allocate(ref root.polygons, faces.Length);
            var halfEdges = builder.Allocate(ref root.halfEdges, corners.Length);
            using var uvs = new NativeArray<float2>(corners.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            var cornerUVs = uvs;
            // the edge from one vertex to another, to find the one going back
            using var edges = new NativeHashMap<int2, int>(corners.Length, Allocator.Temp);
            for (int f = 0; f < faces.Length; f++)
            {
                var firstEdge = faces[f].firstCorner;
                var lastEdge  = (f + 1 < faces.Length ? faces[f + 1].firstCorner : corners.Length) - 1;
                polygons[f] = new BrushMeshBlob.Polygon { firstEdge = firstEdge, edgeCount = lastEdge + 1 - firstEdge };
                SetSurface(ref polygons[f], faces[f].side, ref surfaceDefinition);
                for (int e = firstEdge; e <= lastEdge; e++)
                {
                    // upside down, they go round the other way
                    var corner = corners[down ? lastEdge - (e - firstEdge) : e];
                    halfEdges[e] = new BrushMeshBlob.HalfEdge { vertexIndex = corner.vertex, twinIndex = -1 };
                    cornerUVs[e] = corner.uv;
                }
                // an edge ends in its vertex
                for (int e = firstEdge, previous = lastEdge; e <= lastEdge; previous = e, e++)
                    edges.TryAdd(new int2(halfEdges[previous].vertexIndex, halfEdges[e].vertexIndex), e);
            }
            // a dome's base is never smoothed with the faces round it, whatever smoothing groups its surface has
            if (cube.dome)
                polygons[0].surface.details.smoothingGroup = 0;
            foreach (var edge in edges)
            {
                if (edges.TryGetValue(edge.Key.yx, out var twin))
                    halfEdges[edge.Value].twinIndex = twin;
            }

            if (!Validate(in vertices, in halfEdges, in polygons, logErrors: true))
                return false;

            var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
            root.localPlaneCount = polygons.Length;
            var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
            CalculatePlanes(localPlanes, in polygons, in halfEdges, in vertices);
            var straightenings = builder.Allocate(ref root.straightenings, polygons.Length);
            for (int p = 0; p < polygons.Length; p++)
            {
                straightenings[p] = default;
                // a dome's base keeps its surface's own mapping
                if (cube.dome && p == 0)
                    continue;
                if (fitTexture)
                    IgnoreTextureScale(ref polygons[p]);
                straightenings[p] = MapStraightened(ref polygons[p], in halfEdges, in vertices, localPlanes[p],
                                                    cornerUVs.AsReadOnlySpan().Slice(polygons[p].firstEdge, polygons[p].edgeCount));
            }
            UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
            root.localBounds = CalculateBounds(in vertices);
            brushMesh = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Allocator.Persistent / Confirmed to dispose
            return true;
        }

        // The lines of its grid, as pairs of points
        internal static void GetCubeSphereLines(in CubeSphere cube, float3 center, float3 radius, System.Collections.Generic.List<Vector3> lines)
        {
            lines.Clear();
            var segments = cube.segments;
            for (int side = cube.dome ? CubeSphere.kTop : CubeSphere.kBottom; side < CubeSphere.kSides; side++)
            {
                // where two sides meet is one's only: of the top or the bottom, or of the side it is to the left of
                var capped   = side <= CubeSphere.kTop;
                var firstRow = cube.FirstRow(side);
                for (int column = 0; column < (capped ? segments + 1 : segments); column++)
                for (int row = firstRow; row < segments; row++)
                    AddLine(in cube, cube.Place(side, column, row), cube.Place(side, column, row + 1), center, radius, lines);
                for (int row = capped || cube.dome ? firstRow : 1; row < (capped ? segments + 1 : segments); row++)
                for (int column = 0; column < segments; column++)
                    AddLine(in cube, cube.Place(side, column, row), cube.Place(side, column + 1, row), center, radius, lines);
            }
        }

        static void AddLine(in CubeSphere cube, int3 from, int3 to, float3 center, float3 radius, System.Collections.Generic.List<Vector3> lines)
        {
            lines.Add(cube.PositionOf(from) * radius + center);
            lines.Add(cube.PositionOf(to)   * radius + center);
        }

        // The uvs of a place on a side of a cube sphere, (0, 0) to (1, 1): fitted, all of the texture,
        // else in units. A dome's sides are half as high as a sphere's, and have the half of the texture a sphere's have there
        static float2 CubeSphereUV(in CubeSphere cube, int side, float2 place, float3 radius, bool fit)
        {
            var halfSide = cube.dome && side > CubeSphere.kTop;
            // downwards the dome's top is seen from below, and its sides' texture still goes up
            var down = cube.dome && radius.y < 0;
            if (down)
                place.y = 1 - place.y;
            radius = math.abs(radius);
            if (fit)
            {
                if (halfSide)
                    place.y = (place.y + (down ? 0 : 1)) * 0.5f;
                return place + SphereMap.kFitStart;
            }
            // how far it is along the sphere over the middle of the side
            var across = side == CubeSphere.kLeft || side == CubeSphere.kRight ? radius.z : radius.x;
            var depth  = side <= CubeSphere.kTop ? radius.y : side <= CubeSphere.kRight ? radius.x : radius.z;
            var up     = side <= CubeSphere.kTop ? radius.z : radius.y;
            var size   = new float2(across + depth, up + depth) * (math.PI * 0.25f);
            if (halfSide)
                size.y *= 0.5f;
            return (place - new float2(0.5f, halfSide ? 0 : 0.5f)) * size;
        }
    }
}
