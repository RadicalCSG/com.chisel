using System;
using System.Collections.Generic;
using System.Runtime.CompilerServices;

using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        public ref struct BrushMeshArrays
        {
            public BlobBuilderArray<float3>                 localVertices;
            public BlobBuilderArray<BrushMeshBlob.Polygon>  polygons;
            public BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static float4 CalculatePlane(in BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<float3> vertices)
        {
            // Newell's algorithm to create a plane for concave polygons.
            // NOTE: doesn't work well for self-intersecting polygons
            var lastEdge	= polygon.firstEdge + polygon.edgeCount;
            var normal		= double3.zero;
            var prevVertex	= (double3)vertices[halfEdges[lastEdge - 1].vertexIndex];
            for (int n = polygon.firstEdge; n < lastEdge; n++)
            {
                var currVertex = (double3)vertices[halfEdges[n].vertexIndex];
                normal.x += ((prevVertex.y - currVertex.y) * (prevVertex.z + currVertex.z));
                normal.y += ((prevVertex.z - currVertex.z) * (prevVertex.x + currVertex.x));
                normal.z += ((prevVertex.x - currVertex.x) * (prevVertex.y + currVertex.y));
                prevVertex = currVertex;
            }
            normal = math.normalize(normal);

            var d = 0.0;
            for (int n = polygon.firstEdge; n < lastEdge; n++)
                d -= math.dot(normal, vertices[halfEdges[n].vertexIndex]);
            d /= polygon.edgeCount;

            return new float4((float3)normal, (float)d);
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void UpdateHalfEdgePolygonIndices(BlobBuilderArray<int> halfEdgePolygonIndices, in BlobBuilderArray<BrushMeshBlob.Polygon> polygons)
        {
            for (int p = 0; p < polygons.Length; p++)
            {
                var firstEdge = polygons[p].firstEdge;
                var edgeCount = polygons[p].edgeCount;
                var lastEdge  = firstEdge + edgeCount;
                for (int e = firstEdge; e < lastEdge; e++)
                    halfEdgePolygonIndices[e] = p;
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static MinMaxAABB CalculateBounds(in BlobBuilderArray<float3> vertices)
        {
            var min = new float3(float.PositiveInfinity, float.PositiveInfinity, float.PositiveInfinity);
            var max = new float3(float.NegativeInfinity, float.NegativeInfinity, float.NegativeInfinity);
            for (int i = 0; i < vertices.Length; i++)
            {
                min = math.min(min, vertices[i]);
                max = math.max(max, vertices[i]);
            }
            return new MinMaxAABB { Min = min, Max = max };
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void FitXZ(BlobBuilderArray<float3> vertices, int firstVertex, int vertexCount, float2 expectedSize)
        {
            if (math.any(expectedSize == float2.zero))
                return;
            
            var min     = vertices[firstVertex].xz;
            var max     = vertices[firstVertex].xz;
            var last    = firstVertex + vertexCount;
            for (int v = firstVertex + 1; v < last; v++)
            {
                min = math.min(min, vertices[v].xz);
                max = math.max(max, vertices[v].xz);
            }

            var size = math.abs(max - min);
            if (math.any(size == float2.zero))
                return;
            
            var translation = (max + min) * 0.5f;
            var resize = expectedSize / size;
            for (int v = firstVertex; v < last; v++)
            {
                vertices[v].xz -= translation;
                vertices[v].xz = vertices[v].xz * resize;
            }
        }

        // A convex brush built from its corners in mirrored order faces in: its middle is in front of its faces. Turned
        // to face out, each face going round the other way with its plane turned around; faces keep their surfaces
        public static BlobAssetReference<BrushMeshBlob> FacingOut(BlobAssetReference<BrushMeshBlob> brushMesh)
        {
            if (!brushMesh.IsCreated)
                return brushMesh;
            ref var mesh = ref brushMesh.Value;
            if (mesh.localVertices.Length == 0)
                return brushMesh;
            var middle = float3.zero;
            for (int v = 0; v < mesh.localVertices.Length; v++)
                middle += mesh.localVertices[v];
            middle /= mesh.localVertices.Length;
            var inFront = 0.0f;
            for (int p = 0; p < mesh.localPlanes.Length; p++)
                inFront += math.dot(mesh.localPlanes[p].xyz, middle) + mesh.localPlanes[p].w;
            if (!(inFront > 0))
                return brushMesh;

            // an edge ends in a corner: going the other way it ends where its twin does
            ref var halfEdges = ref mesh.halfEdges;
            for (int e = 0; e < halfEdges.Length; e++)
            {
                var twin = halfEdges[e].twinIndex;
                if (twin <= e)
                    continue;
                var vertex = halfEdges[e].vertexIndex;
                halfEdges[e].vertexIndex    = halfEdges[twin].vertexIndex;
                halfEdges[twin].vertexIndex = vertex;
            }
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                var first = mesh.polygons[p].firstEdge;
                var last  = first + mesh.polygons[p].edgeCount - 1;
                for (int a = first, b = last; a < b; a++, b--)
                {
                    var swap = halfEdges[a];
                    halfEdges[a] = halfEdges[b];
                    halfEdges[b] = swap;
                }
                // the twins of the edges that moved, whose own polygon may move them again
                for (int e = first; e <= last; e++)
                {
                    var twin = halfEdges[e].twinIndex;
                    if (twin >= 0)
                        halfEdges[twin].twinIndex = e;
                }
            }
            for (int p = 0; p < mesh.localPlanes.Length; p++)
                mesh.localPlanes[p] = -mesh.localPlanes[p];
            return brushMesh;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static void CalculatePlanes(BlobBuilderArray<float4> planes, in BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<float3> vertices)
        {
            for (int p = 0; p < polygons.Length; p++)
                planes[p] = CalculatePlane(in polygons[p], in halfEdges, in vertices);
        }

        // The middle of a polygon's corners
        public static float3 PolygonCenter(in BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<float3> vertices)
        {
            var center = float3.zero;
            for (int e = 0; e < polygon.edgeCount; e++)
                center += vertices[halfEdges[polygon.firstEdge + e].vertexIndex];
            return center / math.max(1, polygon.edgeCount);
        }

        // Gives a polygon the surface at this place in the generator's surface array
        public static void SetSurface(ref BrushMeshBlob.Polygon polygon, int index, ref InternalChiselSurfaceArray surfaceArray)
        {
            index = math.clamp(index, 0, surfaceArray.surfaces.Length - 1);
            polygon.descriptionIndex = index;
            polygon.surface          = surfaceArray.surfaces[index];
        }

        public static BrushMeshArrays GenerateSegmentedSubMesh(int horzSegments, int vertSegments, bool topCap, bool bottomCap, int topVertex, int bottomVertex,
                                                                      BlobBuilderArray<float3> segmentVertices,
                                                                      ref InternalChiselSurfaceArray internalSurfaceArray,
                                                                      in BlobBuilder builder,
                                                                      ref BrushMeshBlob root)
        {
            // The counts below are written for one more than the given number of vertical segments
            vertSegments++;

            //if (bottomCap || topCap)
            //	vertSegments++;

            int triangleCount, quadCount, capCount, extraVertices;

            capCount		= 0;
            triangleCount	= 0;
            extraVertices	= 0;
            if (topCap)
            {
                capCount			+= 1;
            } else
            {
                extraVertices		+= 1;
                triangleCount		+= horzSegments;
            }

            if (bottomCap)
            {
                capCount			+= 1;
            } else
            {
                extraVertices		+= 1;
                triangleCount		+= horzSegments;
            }

            quadCount = horzSegments * (vertSegments - 2);

            var vertexCount			= (horzSegments * (vertSegments - 1)) + extraVertices;
            var assetPolygonCount	= triangleCount + quadCount + capCount;
            var halfEdgeCount		= (triangleCount * 3) + (quadCount * 4) + (capCount * horzSegments);

            if (segmentVertices.Length != vertexCount)
            {
                Debug.LogError($"segmentVertices.Length ({segmentVertices.Length}) != expectedVertexCount ({vertexCount})");
                return default;
            }

            var polygons        = builder.Allocate(ref root.polygons, assetPolygonCount);
            var halfEdges	    = builder.Allocate(ref root.halfEdges, halfEdgeCount);

            Span<int> twins	= stackalloc int[horzSegments];

            var edgeIndex		= 0;
            var polygonIndex	= 0;
            var startVertex		= extraVertices;
            var startSegment	= topCap ? 1 : 0;
            var lastVertSegment	= vertSegments - 1;
            var endSegment		= bottomCap ? lastVertSegment : vertSegments;
            
            if (topCap)
            {
                var polygonEdgeCount	= horzSegments;
                for (int h = 0, p = horzSegments - 1; h < horzSegments; p = h, h++)
                {
                    var currEdgeIndex = edgeIndex + (horzSegments - 1) - h;
                    halfEdges[currEdgeIndex] = new BrushMeshBlob.HalfEdge { twinIndex = -1, vertexIndex = startVertex + (horzSegments - 1) - p };
                    twins[h] = currEdgeIndex;
                }
                polygons[polygonIndex] = new BrushMeshBlob.Polygon { firstEdge = edgeIndex, edgeCount = polygonEdgeCount, descriptionIndex = 0, surface = internalSurfaceArray.surfaces[0] };
                edgeIndex += polygonEdgeCount;
                polygonIndex++;
            }

            for (int v = startSegment; v < endSegment; v++)
            {
                var startEdge   = edgeIndex;
                for (int h = 0, p = horzSegments - 1; h < horzSegments; p=h, h++)
                {
                    var n = (h + 1) % horzSegments; 
                    int polygonEdgeCount;
                    if (v == 0) // top
                    {
                        //          0
                        //          *
                        //         ^ \
                        //     p1 /0 1\ n0 
                        //       /  2  v
                        //		*<------*  
                        //     2    t    1
                        polygonEdgeCount = 3;
                        var p1 = (p * 3) + 1;
                        var n0 = (n * 3) + 0;
                        halfEdges[edgeIndex + 0] = new BrushMeshBlob.HalfEdge { twinIndex = p1, vertexIndex = topVertex };
                        halfEdges[edgeIndex + 1] = new BrushMeshBlob.HalfEdge { twinIndex = n0, vertexIndex = startVertex + (horzSegments - 1) - h};
                        halfEdges[edgeIndex + 2] = new BrushMeshBlob.HalfEdge { twinIndex = -1, vertexIndex = startVertex + (horzSegments - 1) - p};
                        twins[h] = edgeIndex + 2;
                    } else
                    if (v == lastVertSegment) // bottom
                    {
                        //     0    t    1
                        //		*------>*
                        //       ^  1  /  
                        //     p2 \0 2/ n0
                        //         \ v
                        //          *
                        //          2
                        polygonEdgeCount = 3;
                        var p2 = startEdge + (p * 3) + 2;
                        var n0 = startEdge + (n * 3) + 0;
                        var t  = twins[h];
                        halfEdges[twins[h]].twinIndex = edgeIndex + 1;
                        halfEdges[edgeIndex + 0] = new BrushMeshBlob.HalfEdge { twinIndex = p2, vertexIndex = startVertex + (horzSegments - 1) - p};
                        halfEdges[edgeIndex + 1] = new BrushMeshBlob.HalfEdge { twinIndex =  t, vertexIndex = startVertex + (horzSegments - 1) - h};
                        halfEdges[edgeIndex + 2] = new BrushMeshBlob.HalfEdge { twinIndex = n0, vertexIndex = bottomVertex };
                    } else
                    {
                        //     0    t3   1
                        //		*------>*
                        //      ^   1   |  
                        //   p1 |0     2| n0
                        //      |   3   v
                        //		*<------*
                        //     3    t1   2
                        polygonEdgeCount = 4;
                        var p1 = startEdge + (p * 4) + 2;
                        var n0 = startEdge + (n * 4) + 0;
                        var t  = twins[h];
                        halfEdges[twins[h]].twinIndex = edgeIndex + 1;
                        halfEdges[edgeIndex + 0] = new BrushMeshBlob.HalfEdge { twinIndex = p1, vertexIndex = startVertex + (horzSegments - 1) - p};
                        halfEdges[edgeIndex + 1] = new BrushMeshBlob.HalfEdge { twinIndex =  t, vertexIndex = startVertex + (horzSegments - 1) - h};
                        halfEdges[edgeIndex + 2] = new BrushMeshBlob.HalfEdge { twinIndex = n0, vertexIndex = startVertex + (horzSegments - 1) - h + horzSegments};
                        halfEdges[edgeIndex + 3] = new BrushMeshBlob.HalfEdge { twinIndex = -1, vertexIndex = startVertex + (horzSegments - 1) - p + horzSegments};
                        twins[h] = edgeIndex + 3;
                    }
                    polygons[polygonIndex] = new BrushMeshBlob.Polygon { firstEdge = edgeIndex, edgeCount = polygonEdgeCount, descriptionIndex = 0, surface = internalSurfaceArray.surfaces[0] };
                    edgeIndex += polygonEdgeCount;
                    polygonIndex++;
                }
                if (v > 0)
                    startVertex += horzSegments;
            }
            if (bottomCap)
            {
                var polygonEdgeCount	= horzSegments;
                for (int h = 0; h < horzSegments; h++)
                {
                    var currEdgeIndex = edgeIndex + h; 
                    halfEdges[twins[h]].twinIndex = currEdgeIndex;
                    halfEdges[currEdgeIndex] = new BrushMeshBlob.HalfEdge { twinIndex = twins[h], vertexIndex = startVertex + (horzSegments - 1) - h };
                }
                polygons[polygonIndex] = new BrushMeshBlob.Polygon { firstEdge = edgeIndex, edgeCount = polygonEdgeCount, descriptionIndex = 0, surface = internalSurfaceArray.surfaces[0] };
            }
            return new BrushMeshArrays { localVertices = segmentVertices, polygons = polygons, halfEdges = halfEdges };
        }


        // For a generator that maps its faces as parts of one map, so the texture goes on from one to the next. halfEdgeUVs
        // has the place on the map of each of the face's corners (its uvs are interpolated between them, so faces meet
        // exactly): the surface's own uv settings are applied to them, and to the flat mapping closest to them, which the
        // face gets for its tangents, decals and lightmap. A surface mapped in world space keeps its own mapping.
        static void ApplyCornerMap(ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                   in BlobBuilderArray<float3> localVertices, float4 localPlane, BlobBuilderArray<float2> halfEdgeUVs)
        {
            if ((polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) != 0)
                return;
            ref var uv0 = ref polygon.surface.details.UV0;
            float4 givenU = uv0.U, givenV = uv0.V;

            // least squares over (x, y, 1) in the plane's space, which the uv settings work in, from the face's middle
            // (exact for a triangle)
            var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(localPlane);
            var middle  = math.transform(toPlane, PolygonCenter(in polygon, in halfEdges, in localVertices)).xy;
            var normalMatrix = float3x3.zero;
            var targetU = float3.zero;
            var targetV = float3.zero;
            for (int e = polygon.firstEdge; e < polygon.firstEdge + polygon.edgeCount; e++)
            {
                var row = new float3(math.transform(toPlane, localVertices[halfEdges[e].vertexIndex]).xy - middle, 1);
                var map = halfEdgeUVs[e];
                normalMatrix += new float3x3(row * row.x, row * row.y, row * row.z);
                targetU += row * map.x;
                targetV += row * map.y;
                halfEdgeUVs[e] = new float2(math.dot(givenU.xy, map) + givenU.w, math.dot(givenV.xy, map) + givenV.w);
            }
            if (math.abs(math.determinant(normalMatrix)) < 1e-12f)
                return;
            var inverse = math.inverse(normalMatrix);
            var fitU = math.mul(inverse, targetU);
            var fitV = math.mul(inverse, targetV);
            var u = new float4(fitU.xy, 0, fitU.z - math.dot(fitU.xy, middle));
            var v = new float4(fitV.xy, 0, fitV.z - math.dot(fitV.xy, middle));
            uv0.U = givenU.x * u + givenU.y * v + new float4(0, 0, 0, givenU.w);
            uv0.V = givenV.x * u + givenV.y * v + new float4(0, 0, 0, givenV.w);
        }

        public static BrushMeshArrays CreateExtrudedSubMesh(int segments, int segmentTopIndex, int segmentBottomIndex,
                                                                   BlobBuilderArray<float3>                          localVertices,
                                                                   in BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob,
                                                                   in BlobBuilder builder, ref BrushMeshBlob root)
        {
            return CreateExtrudedSubMesh(segments, default(ReadOnlySpan<int>), 0, segmentTopIndex, segmentBottomIndex, localVertices, in internalSurfaceArrayBlob, in builder, ref root);
        }

        public static BrushMeshArrays CreateExtrudedSubMesh(int segments, [ReadOnly] NativeArray<int> segmentDescriptionIndices, int segmentDescriptionLength, int segmentTopIndex, int segmentBottomIndex,
                                                                   BlobBuilderArray<float3>                          localVertices,
                                                                   in BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob,
                                                                   in BlobBuilder builder, ref BrushMeshBlob root)
        {
            return CreateExtrudedSubMesh(segments, segmentDescriptionIndices.AsReadOnlySpan(), segmentDescriptionLength, segmentTopIndex, segmentBottomIndex,
                                         localVertices, in internalSurfaceArrayBlob, in builder, ref root);
        }

        static BrushMeshArrays CreateExtrudedSubMesh(int segments, ReadOnlySpan<int> segmentDescriptionIndices, int segmentDescriptionLength, int segmentTopIndex, int segmentBottomIndex,
                                                            BlobBuilderArray<float3>                          localVertices,
                                                            in BlobAssetReference<InternalChiselSurfaceArray> internalSurfaceArrayBlob,
                                                            in BlobBuilder builder, ref BrushMeshBlob root)
        {
            ref var surfaceArray = ref internalSurfaceArrayBlob.Value;

            Span<SegmentTopology> segmentTopology = stackalloc SegmentTopology[segments];
            Span<int> edgeIndices     = stackalloc int[segments * 2];
            var polygonCount    = 2;
            var edgeOffset      = segments + segments;
            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                //			 	  t0	 
                //	 ------>   ------->   -----> 
                //        v0 *          * v1
                //	 <-----    <-------   <-----
                //			^ |   e2   ^ |
                //          | |        | |
                //	   q1 p0| |e3 q2 e5| |n0 q3
                //          | |        | |
                //			| v   e4   | v
                //	 ------>   ------->   ----->
                //        v3 *          * v2
                //	 <-----    <-------   <-----  
                //			      b0    
                //
                var v0 = localVertices[p];
                var v1 = localVertices[e];
                var v2 = localVertices[e + segments];
                var v3 = localVertices[p + segments];

                var equals03 = math.lengthsq(v0 - v3) < 0.0001f;
                var equals12 = math.lengthsq(v1 - v2) < 0.0001f;
                if (equals03)
                {
                    if (equals12)
                        segmentTopology[n] = SegmentTopology.None;
                    else
                        segmentTopology[n] = SegmentTopology.TriangleNegative;
                } else
                if (equals12)
                {
                    segmentTopology[n] = SegmentTopology.TrianglePositive;
                } else
                {

                    var plane = new Plane(v0, v1, v3);
                    var dist = plane.GetDistanceToPoint(v2);
                    if (math.abs(dist) < kSideOutOfPlane)
                        segmentTopology[n] = SegmentTopology.Quad;
                    else
                        segmentTopology[n] = (SegmentTopology)math.sign(dist);
                }
                
                switch (segmentTopology[n])
                {
                    case SegmentTopology.Quad:
                    {
                        edgeIndices[(n * 2) + 0] = edgeOffset + 1;
                        polygonCount++;
                        edgeOffset += 4;
                        edgeIndices[(n * 2) + 1] = edgeOffset - 1;
                        break;
                    }
                    case SegmentTopology.TrianglesNegative:
                    case SegmentTopology.TrianglesPositive:
                    {
                        edgeIndices[(n * 2) + 0] = edgeOffset + 1;
                        polygonCount += 2;
                        edgeOffset += 6;
                        edgeIndices[(n * 2) + 1] = edgeOffset - 1;
                        break;
                    }
                    case SegmentTopology.TriangleNegative:
                    case SegmentTopology.TrianglePositive:
                    {
                        edgeIndices[(n * 2) + 0] = edgeOffset + 1;
                        polygonCount++;
                        edgeOffset += 3;
                        edgeIndices[(n * 2) + 1] = edgeOffset - 1;
                        break;
                    }
                    case SegmentTopology.None:
                        edgeIndices[(n * 2) + 0] = 0;
                        edgeIndices[(n * 2) + 1] = 0;
                        break;
                }
            }

            var polygons = builder.Allocate(ref root.polygons, polygonCount);

            var surfaceTop      = surfaceArray.surfaces[segmentTopIndex];
            var surfaceBottom   = surfaceArray.surfaces[segmentBottomIndex];
            
            polygons[0] = new BrushMeshBlob.Polygon { firstEdge = 0,        edgeCount = segments, descriptionIndex = segmentTopIndex, surface = surfaceTop };
            polygons[1] = new BrushMeshBlob.Polygon { firstEdge = segments, edgeCount = segments, descriptionIndex = segmentBottomIndex, surface = surfaceBottom };

            for (int s = 0, surfaceID = 2; s < segments; s++)
            {
                // side s runs from vertex s - 2 to vertex s - 1 (see the loop above); it takes the surface of the vertex it starts at
                var from = (s + segments - 2) % segments;
                var descriptionIndex = (from >= segmentDescriptionLength) ? from + 2 : (segmentDescriptionIndices[from]);
                // a generator with fewer surfaces than sides gives its faces their surfaces itself, after this
                descriptionIndex = math.clamp(descriptionIndex, 0, surfaceArray.surfaces.Length - 1);
                var firstEdge = edgeIndices[(s * 2) + 0] - 1;
                switch (segmentTopology[s])
                {
                    case SegmentTopology.Quad:
                    {
                        polygons[surfaceID] = new BrushMeshBlob.Polygon { firstEdge = firstEdge, edgeCount = 4, descriptionIndex = descriptionIndex, surface = surfaceArray.surfaces[descriptionIndex] };
                        surfaceID++;
                        break;
                    }
                    case SegmentTopology.TrianglesNegative:
                    case SegmentTopology.TrianglesPositive:
                    {
                        var smoothingGroup = surfaceID + 1;

                        polygons[surfaceID + 0] = new BrushMeshBlob.Polygon { firstEdge = firstEdge,     edgeCount = 3, descriptionIndex = descriptionIndex, surface = surfaceArray.surfaces[descriptionIndex] };
                        polygons[surfaceID + 1] = new BrushMeshBlob.Polygon { firstEdge = firstEdge + 3, edgeCount = 3, descriptionIndex = descriptionIndex, surface = surfaceArray.surfaces[descriptionIndex] };
                        surfaceID += 2;
                        break;
                    }
                    case SegmentTopology.TriangleNegative:
                    case SegmentTopology.TrianglePositive:
                    {
                        Debug.Assert(surfaceID < polygons.Length);
                        Debug.Assert(descriptionIndex < surfaceArray.surfaces.Length);
                        polygons[surfaceID] = new BrushMeshBlob.Polygon { firstEdge = firstEdge, edgeCount = 3, descriptionIndex = descriptionIndex, surface = surfaceArray.surfaces[descriptionIndex] };
                        surfaceID++;
                        break;
                    }
                    case SegmentTopology.None:
                    {
                        break;
                    }
                }
            }

            var halfEdges = builder.Allocate(ref root.halfEdges, edgeOffset);
            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                //var vi0 = p;
                var vi1 = e;
                var vi2 = e + segments;
                var vi3 = p + segments;

                var t0 = e;
                var b0 = ((segments - 1) - e) + segments;

                switch (segmentTopology[n])
                {
                    case SegmentTopology.None:
                    {
                        halfEdges[t0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                        halfEdges[b0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = t0 };
                        break;
                    }
                    case SegmentTopology.TrianglePositive:
                    {
                        halfEdges[t0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = -1 };
                        halfEdges[b0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = -1 };
                        break;
                    }
                    case SegmentTopology.TriangleNegative:
                    default:
                    {
                        halfEdges[t0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = -1 };
                        halfEdges[b0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = -1 };
                        break;
                    }
                }
            }

            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                var vi0 = p;
                var vi1 = e;
                var vi2 = e + segments;
                var vi3 = p + segments;

                var t0 = e;
                var b0 = ((segments - 1) - e) + segments;

                var nn = (n + 1) % segments;

                var p0 = edgeIndices[(e  * 2) + 1];
                var n0 = edgeIndices[(nn * 2) + 0];

                switch (segmentTopology[n])
                {
                    case SegmentTopology.None:
                    {
                        continue;
                    }
                    case SegmentTopology.Quad:
                    {
                        //			 	  t0	 
                        //	 ------>   ------->   -----> 
                        //        v0 *          * v1
                        //	 <-----    <-------   <-----
                        //			^ |   e2   ^ |
                        //          | |        | |
                        //	   q1 p0| |e3 q2 e5| |n0 q3
                        //          | |        | |
                        //			| v   e4   | v
                        //	 ------>   ------->   ----->
                        //        v3 *          * v2
                        //	 <-----    <-------   <-----  
                        //			      b0    
                        //

                        var q2 = edgeIndices[(n * 2) + 0];
                        var e2 = q2 - 1;
                        var e3 = q2 + 0;
                        var e4 = q2 + 1;
                        var e5 = q2 + 2;

                        halfEdges[t0].twinIndex = e2;
                        halfEdges[b0].twinIndex = e4;

                        halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                        halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };

                        halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                        halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                        break;
                    }
                    case SegmentTopology.TrianglesNegative:
                    {
                        //			 	    t0	 
                        //	 ------>   ----------->   -----> 
                        //        v0 *              * v1
                        //	 <-----    <-----------   <-----
                        //			^ |     e2   ^ ^ |
                        //          | |        / / | |
                        //          | |    e4/ /   | |
                        //	   q1 p0| |e3   / /  e7| |n0 q3
                        //          | |   / /e5    | |
                        //          | | / /        | |
                        //			| v/v   e6     | v
                        //	 ------>   ----------->   ----->
                        //        v3 *              * v2
                        //	 <-----    <-----------   <-----  
                        //			        b0    
                        //

                        var q2 = edgeIndices[(n * 2) + 0];
                        var e2 = q2 - 1;
                        var e3 = q2 + 0;
                        var e4 = q2 + 1;
                        var e5 = q2 + 2;
                        var e6 = q2 + 3;
                        var e7 = q2 + 4;

                        halfEdges[t0].twinIndex = e2;
                        halfEdges[b0].twinIndex = e6;

                        halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                        halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };
                        halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = e5 };

                        halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = e4 };
                        halfEdges[e6] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                        halfEdges[e7] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                        break;
                    }
                    case SegmentTopology.TrianglesPositive:
                    {
                        //			 	    t0	 
                        //	 ------>   ----------->   -----> 
                        //        v0 *              * v1
                        //	 <-----    <-----------   <-----
                        //			^ |^\   e5     ^ |
                        //          | | \ \        | |
                        //          | |   \ \ e6   | |
                        //	   q1 p0| |e3 e2\ \  e7| |n0 q3
                        //          | |       \ \  | |
                        //          | |        \ \ | |
                        //			| v   e4    \ v| v
                        //	 ------>   ----------->   ----->
                        //        v3 *              * v2
                        //	 <-----    <-----------   <-----  
                        //			        b0    
                        //

                        var q2 = edgeIndices[(n * 2) + 0];
                        var e2 = q2 - 1;
                        var e3 = q2 + 0;
                        var e4 = q2 + 1;
                        var e5 = q2 + 2;
                        var e6 = q2 + 3;
                        var e7 = q2 + 4;

                        halfEdges[t0].twinIndex = e5;
                        halfEdges[b0].twinIndex = e4;

                        halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = e6 };
                        halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };
                        halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };

                        halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                        halfEdges[e6] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = e2 };
                        halfEdges[e7] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                        break;
                    }
                    case SegmentTopology.TriangleNegative:
                    {
                        //			 	  t0	 
                        //	 --->                      -------> 
                        //       \                  ^ * v1
                        //	 <--- \                /  ^   <-----
                        //	     \ \              / / | |
                        //	      \ \            / /  | |
                        //	       \ \      t0  / /   | |
                        //	        \ \        / /e2  | | n0
                        //           \ \      / /     | |
                        //	          \ \    / / q2 e4| |   q3
                        //             \ \  / /       | |
                        //	            v \/ v   e3   | v
                        //	 ------------>   ------->   ----->
                        //              v3 *          * v2
                        //	 <-----------    <-------   <-----  
                        //			            b0    
                        //

                        var q2 = edgeIndices[(n * 2) + 0];
                        var e2 = q2 - 1;
                        var e3 = q2 + 0;
                        var e4 = q2 + 1;

                        halfEdges[t0].twinIndex = e2;
                        halfEdges[b0].twinIndex = e3;

                        // vi0 / vi3
                        halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = t0 };

                        halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                        halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                        break;
                    }
                    case SegmentTopology.TrianglePositive:
                    {
                        //			 	      	 
                        //	 ------->                            ---->
                        //        v0 * \                       ^ 
                        //	 <-----     \                     /  <---
                        //			^ |^ \                   / /
                        //          | | \ \                 / /
                        //          | |  \ \               / /
                        //          | |   \ \ t0          / /
                        //   q1     | | e2 \ \           / /
                        //          | |     \ \         / /
                        //	      p0| |e3    \ \       / /
                        //          | |   q2  \ \     / /
                        //          | |        \ \   / /
                        //			| v   e4    \ v / v 
                        //	 ------>   ----------->    ----->
                        //        v3 *              * v2
                        //	 <-----    <-----------    <-----  
                        //			        b0    
                        //

                        var q2 = edgeIndices[(n * 2) + 0];
                        var e2 = q2 - 1;
                        var e3 = q2 + 0;
                        var e4 = q2 + 1;

                        halfEdges[t0].twinIndex = e2;
                        halfEdges[b0].twinIndex = e4;

                        halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                        halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };

                        // vi1 / vi2
                        halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                        break;
                    }
                }
            }
            return new BrushMeshArrays { localVertices = localVertices, polygons = polygons, halfEdges = halfEdges };
        }

        public static BrushMeshArrays CreateExtrudedSubMesh([ReadOnly] NativeArray<float3> sideVertices, float3 extrusion,
                                                                   [ReadOnly] NativeArray<int> segmentDescriptionIndices,
                                                                   ref InternalChiselSurfaceArray internalSurfaceArray,
                                                                   in BlobBuilder builder, ref BrushMeshBlob root)
        {
            int sideVerticesLength = sideVertices.Length;
            
            /*
            const float kDistanceEpsilon = 0.0000001f;
            for (int i = sideVerticesLength - 1; i >= 0; i--)
            {
                var j = (i - 1 + sideVerticesLength) % sideVerticesLength;
                var magnitude = math.lengthsq(sideVertices[j] - sideVertices[i]);
                if (magnitude < kDistanceEpsilon)
                {
                    NativeListExtensions.MemMove(sideVertices, sideVerticesLength, i, i + 1, sideVerticesLength - (i + 1));
                    sideVerticesLength--;
                }
            }*/

            if (sideVerticesLength < 3)
                return default;

            var segments		= sideVerticesLength;
            Span<sbyte> isSegmentConvex = stackalloc sbyte[segments];
            Span<int> edgeIndices		= stackalloc int[segments * 2];

            var localVertices = builder.Allocate(ref root.localVertices, segments * 2);

            var polygonCount	= 2;
            var edgeOffset		= segments + segments;
            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                //			 	  t0	 
                //	 ------>   ------->   -----> 
                //        v0 *          * v1
                //	 <-----    <-------   <-----
                //			^ |   e2   ^ |
                //          | |        | |
                //	   q1 p0| |e3 q2 e5| |n0 q3
                //          | |        | |
                //			| v   e4   | v
                //	 ------>   ------->   ----->
                //        v3 *          * v2
                //	 <-----    <-------   <-----  
                //			      b0    
                //

                var v0 = sideVertices[p];
                var v1 = sideVertices[e];
                var v2 = sideVertices[e] + extrusion;
                var v3 = sideVertices[p] + extrusion;

                localVertices[p] = v0;
                localVertices[e] = v1;
                localVertices[e + segments] = v2;
                localVertices[p + segments] = v3;

                var plane = new Plane(v0, v1, v3);
                var dist = plane.GetDistanceToPoint(v2);

                if (math.abs(dist) < kSideOutOfPlane)
                    isSegmentConvex[n] = 0;
                else
                    isSegmentConvex[n] = (sbyte)math.sign(dist);

                edgeIndices[(n * 2) + 0] = edgeOffset + 1;

                if (isSegmentConvex[n] == 0)
                {
                    polygonCount++;
                    edgeOffset += 4;
                } else
                {
                    polygonCount += 2;
                    edgeOffset += 6;
                }
                edgeIndices[(n * 2) + 1] = edgeOffset - 1;
            }

            var polygons = builder.Allocate(ref root.polygons, polygonCount);

            var surfaceIndex0 = (segmentDescriptionIndices == null || 0 >= segmentDescriptionIndices.Length) ? 0 : (segmentDescriptionIndices[0]);
            var surfaceIndex1 = (segmentDescriptionIndices == null || 1 >= segmentDescriptionIndices.Length) ? 1 : (segmentDescriptionIndices[1]);
            var surface0 = internalSurfaceArray.surfaces[surfaceIndex0];
            var surface1 = internalSurfaceArray.surfaces[surfaceIndex1];

            polygons[0] = new BrushMeshBlob.Polygon { firstEdge =        0, edgeCount = segments, descriptionIndex = surfaceIndex0, surface = surface0 };
            polygons[1] = new BrushMeshBlob.Polygon { firstEdge = segments, edgeCount = segments, descriptionIndex = surfaceIndex1, surface = surface1 };

            for (int s = 0, surfaceID = 2; s < segments; s++)
            {
                var descriptionIndex = (segmentDescriptionIndices == null || (s + 2) >= segmentDescriptionIndices.Length) ? s + 2 : (segmentDescriptionIndices[s + 2]);
                var firstEdge		 = edgeIndices[(s * 2) + 0] - 1;
                if (isSegmentConvex[s] == 0)
                {
                    polygons[surfaceID] = new BrushMeshBlob.Polygon { firstEdge = firstEdge, edgeCount = 4, descriptionIndex = descriptionIndex, surface = internalSurfaceArray.surfaces[descriptionIndex] };
                    surfaceID++;
                } else
                {
                    var smoothingGroup = surfaceID + 1;

                    polygons[surfaceID + 0] = new BrushMeshBlob.Polygon { firstEdge = firstEdge, edgeCount = 3, descriptionIndex = descriptionIndex, surface = internalSurfaceArray.surfaces[descriptionIndex] };
                    polygons[surfaceID + 1] = new BrushMeshBlob.Polygon { firstEdge = firstEdge + 3, edgeCount = 3, descriptionIndex = descriptionIndex, surface = internalSurfaceArray.surfaces[descriptionIndex] };
                    surfaceID += 2;
                }
            }

            var halfEdges = builder.Allocate(ref root.halfEdges, edgeOffset);
            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                var vi1 = e;
                var vi3 = p + segments;

                var t0 = e;
                var b0 = ((segments - 1) - e) + segments;

                halfEdges[t0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = -1 };
                halfEdges[b0] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = -1 };
            }

            for (int p = segments - 2, e = segments - 1, n = 0; n < segments; p = e, e = n, n++)
            {
                var vi0 = p;
                var vi1 = e;
                var vi2 = e + segments;
                var vi3 = p + segments;

                var t0 = e;
                var b0 = ((segments - 1) - e) + segments;

                var p0 = edgeIndices[(p * 2) + 1];
                var n0 = edgeIndices[(n * 2) + 0];

                if (isSegmentConvex[e] == 0)
                {
                    //			 	  t0	 
                    //	 ------>   ------->   -----> 
                    //        v0 *          * v1
                    //	 <-----    <-------   <-----
                    //			^ |   e2   ^ |
                    //          | |        | |
                    //	   q1 p0| |e3 q2 e5| |n0 q3
                    //          | |        | |
                    //			| v   e4   | v
                    //	 ------>   ------->   ----->
                    //        v3 *          * v2
                    //	 <-----    <-------   <-----  
                    //			      b0    
                    //

                    var q2 = edgeIndices[(e * 2) + 0];
                    var e2 = q2 - 1;
                    var e3 = q2 + 0;
                    var e4 = q2 + 1;
                    var e5 = q2 + 2;

                    halfEdges[t0].twinIndex = e2;
                    halfEdges[b0].twinIndex = e4;

                    halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                    halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };

                    halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                    halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                } else
                if (isSegmentConvex[e] == -1)
                {
                    //			 	    t0	 
                    //	 ------>   ----------->   -----> 
                    //        v0 *              * v1
                    //	 <-----    <-----------   <-----
                    //			^ |     e2   ^ ^ |
                    //          | |        / / | |
                    //          | |    e4/ /   | |
                    //	   q1 p0| |e3   / /  e7| |n0 q3
                    //          | |   / /e5    | |
                    //          | | / /        | |
                    //			| v/v   e6     | v
                    //	 ------>   ----------->   ----->
                    //        v3 *              * v2
                    //	 <-----    <-----------   <-----  
                    //			        b0    
                    //

                    var q2 = edgeIndices[(e * 2) + 0];
                    var e2 = q2 - 1;
                    var e3 = q2 + 0;
                    var e4 = q2 + 1;
                    var e5 = q2 + 2;
                    var e6 = q2 + 3;
                    var e7 = q2 + 4;

                    halfEdges[t0].twinIndex = e2;
                    halfEdges[b0].twinIndex = e6;

                    halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                    halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };
                    halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = e5 };

                    halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = e4 };
                    halfEdges[e6] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };
                    halfEdges[e7] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                } else
                if (isSegmentConvex[e] == 1)
                {
                    //			 	    t0	 
                    //	 ------>   ----------->   -----> 
                    //        v0 *              * v1
                    //	 <-----    <-----------   <-----
                    //			^ |^\   e5     ^ |
                    //          | | \ \        | |
                    //          | |   \ \ e6   | |
                    //	   q1 p0| |e3 e2\ \  e7| |n0 q3
                    //          | |       \ \  | |
                    //          | |        \ \ | |
                    //			| v   e4    \ v| v
                    //	 ------>   ----------->   ----->
                    //        v3 *              * v2
                    //	 <-----    <-----------   <-----  
                    //			        b0    
                    //

                    var q2 = edgeIndices[(e * 2) + 0];
                    var e2 = q2 - 1;
                    var e3 = q2 + 0;
                    var e4 = q2 + 1;
                    var e5 = q2 + 2;
                    var e6 = q2 + 3;
                    var e7 = q2 + 4;

                    halfEdges[t0].twinIndex = e5;
                    halfEdges[b0].twinIndex = e4;

                    halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = e6 };
                    halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = vi3, twinIndex = p0 };
                    halfEdges[e4] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = b0 };

                    halfEdges[e5] = new BrushMeshBlob.HalfEdge { vertexIndex = vi0, twinIndex = t0 };
                    halfEdges[e6] = new BrushMeshBlob.HalfEdge { vertexIndex = vi2, twinIndex = e2 };
                    halfEdges[e7] = new BrushMeshBlob.HalfEdge { vertexIndex = vi1, twinIndex = n0 };
                }
            }

            return new BrushMeshArrays { localVertices = localVertices, polygons = polygons, halfEdges = halfEdges };
        }

        enum SegmentTopology : sbyte
        {
            Quad = 0, 
            TrianglesNegative = -1,
            TrianglesPositive = 1,
            TriangleNegative = -2,
            TrianglePositive = 2,
            None = 3
        }


        public static bool Validate(in BlobBuilderArray<float3> vertices, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<BrushMeshBlob.Polygon> polygons, bool logErrors = false)
        {
            if (vertices.Length == 0)
            {
                if (logErrors) Debug.LogError("BrushMesh has no vertices set");
                return false;
            }

            if (halfEdges.Length == 0)
            {
                if (logErrors) Debug.LogError("BrushMesh has no halfEdges set");
                return false;
            }

            if (polygons.Length == 0)
            {
                if (logErrors) Debug.LogError("BrushMesh has no polygons set");
                return false;
            }

            bool fail = false;

            for (int h = 0; h < halfEdges.Length; h++)
            {
                if (halfEdges[h].vertexIndex < 0)
                {
                    if (logErrors) Debug.LogError($"halfEdges[{h}].vertexIndex is {halfEdges[h].vertexIndex}");
                    fail = true;
                } else
                if (halfEdges[h].vertexIndex >= vertices.Length)
                {
                    if (logErrors) Debug.LogError($"halfEdges[{h}].vertexIndex is {halfEdges[h].vertexIndex}, but there are {vertices.Length} vertices.");
                    fail = true;
                }

                if (halfEdges[h].twinIndex < 0)
                {
                    if (logErrors) Debug.LogError($"halfEdges[{h}].twinIndex is {halfEdges[h].twinIndex}");
                    fail = true;
                    continue;
                } else
                if (halfEdges[h].twinIndex >= halfEdges.Length)
                {
                    if (logErrors) Debug.LogError($"halfEdges[{h}].twinIndex is {halfEdges[h].twinIndex}, but there are {halfEdges.Length} edges.");
                    fail = true;
                    continue;
                }

                var twinIndex	= halfEdges[h].twinIndex;
                var twin		= halfEdges[twinIndex];
                if (twin.twinIndex != h)
                {
                    if (logErrors) Debug.LogError($"halfEdges[{h}].twinIndex is {halfEdges[h].twinIndex}, but the twinIndex of its twin is {twin.twinIndex} instead of {h}.");
                    fail = true;
                }
            }

            for (int p = 0; p < polygons.Length; p++)
            {
                var firstEdge = polygons[p].firstEdge;
                var count     = polygons[p].edgeCount;
                var polygonFail = false;
                if (firstEdge < 0)
                {
                    if (logErrors) Debug.LogError($"polygons[{p}].firstEdge is {firstEdge}");
                    polygonFail = true;
                } else
                if (firstEdge >= halfEdges.Length)
                {
                    if (logErrors) Debug.LogError($"polygons[{p}].firstEdge is {firstEdge}, but there are {halfEdges.Length} edges.");
                    polygonFail = true;
                }
                if (count <= 2)
                {
                    if (logErrors) Debug.LogError($"polygons[{p}].edgeCount is {count}");
                    polygonFail = true;
                } else
                if (firstEdge + count - 1 >= halfEdges.Length)
                {
                    if (logErrors) Debug.LogError($"polygons[{p}].firstEdge + polygons[{p}].edgeCount is {(firstEdge + count)}, but there are {halfEdges.Length} edges.");
                    polygonFail = true;
                } else
                if (p < polygons.Length - 1 &&
                    polygons[p + 1].firstEdge != firstEdge + count)
                {
                    if (logErrors) Debug.LogError($"polygons[{(p + 1)}].firstEdge does not equal polygons[{p}].firstEdge + polygons[{p}].edgeCount.");
                    polygonFail = true;
                }

                fail = fail || polygonFail;
                if (polygonFail)
                    continue;
                
                for (int i0 = count - 1, i1 = 0; i1 < count; i0 = i1, i1++)
                {
                    var h0 = halfEdges[i0 + firstEdge];	// curr
                    var h1 = halfEdges[i1 + firstEdge]; // curr.next
                    if (h1.twinIndex < 0 || h1.twinIndex >= halfEdges.Length)
                    {
                        fail = true;
                        continue;
                    }
                    var t1 = halfEdges[h1.twinIndex];   // curr.next.twin

                    if (h0.vertexIndex != t1.vertexIndex)
                    {
                        if (logErrors)
                        {
                            Debug.LogError($"halfEdges[{(i0 + firstEdge)}].vertexIndex ({h0.vertexIndex}) is not equal to halfEdges[halfEdges[{(i1 + firstEdge)}].twinIndex({h1.twinIndex})].vertexIndex ({t1.vertexIndex}).");
                        }
                        fail = true;
                    }
                }
            }
            if (fail)
                return false;

            // A piece of a generator with no volume (an extruded shape without area, a wall with no depth) is nothing to
            // build, not a mistake: it is left out without an error
            if (!HasVolume(in vertices, in halfEdges, in polygons))
                return false;

            if (IsSelfIntersecting(in vertices, in halfEdges, in polygons))
            {
                if (logErrors)
                {
                    Debug.LogError("Brush faces cross or fold over each other");
                }
                return false;
            }

            return true;
        }

        /// <summary>Whether its faces cross or fold over each other (BrushShapeChecks.IsSelfIntersecting)</summary>
        public static bool IsSelfIntersecting(in BlobBuilderArray<float3> vertices, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<BrushMeshBlob.Polygon> polygons)
        {
            return BrushShapeChecks.IsSelfIntersecting(new BrushBlobShape(in vertices, in halfEdges, in polygons));
        }

        /// <summary>Whether its corners span a volume, rather than lying on one plane, line or point</summary>
        public static bool HasVolume(in BlobBuilderArray<float3> vertices, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges, in BlobBuilderArray<BrushMeshBlob.Polygon> polygons)
        {
            if (polygons.Length == 0)
                return false;
            if (vertices.Length == 0)
                return false;
            if (halfEdges.Length == 0)
                return false;
            return BrushShapeChecks.HasVolume(new BrushBlobShape(in vertices, in halfEdges, in polygons));
        }


        /// <summary>
        /// Creates a brush out of a set of planes. A brush consists of several faces, each of which can be defined by a plane (of which there must be at least four).
        /// Each plane defines a half space, that is, an infinite set of points that is bounded by a plane. The intersection of these half spaces forms a convex polyhedron.
        /// The brush geometry is not centered unless your planes are, use <seealso cref="BrushMesh.CenterAndSnapPlanes"/> to center and position the game object to match.
        /// <para>Note: The current algorithm only works within a limited working area, specified by the <paramref name="bounds"/> parameter.
        /// If you do not know the size of the resulting brush beforehand, this can also be oversized. For example +-4096 world units from the world center.
        /// If possible, perform your operations near the center of the world for optimal accuracy.</para>
        /// </summary>
        public static void CreateFromPlanes(float4[] planes, Bounds bounds, ref ChiselSurfaceArray surfaceArray, out BrushMesh brushMesh)
        {
            Debug.Assert(planes != null && planes.Length >= 4);

            // create a box brush with the size of the specified bounds.
            surfaceArray.EnsureSize(planes.Length);
            CreateBox(bounds.min, bounds.max, out brushMesh);

            for (int p = 0; p < brushMesh.polygons.Length; p++)
            {
                brushMesh.polygons[p].descriptionIndex = -1;
			}

            // cut the brush using the given planes.
            brushMesh.Cut(planes);

            AssignCuttingPlanes(brushMesh, planes);
        }

        // Every face the cut created, or found lying on a cutting plane, has that plane's index as its
        // descriptionIndex; the faces of the initial box, which are all -1, are left alone.
        static void AssignCuttingPlanes(BrushMesh brushMesh, float4[] planes)
        {
            if (brushMesh.polygons == null || brushMesh.planes == null)
                return;

            for (int p = 0; p < brushMesh.polygons.Length && p < brushMesh.planes.Length; p++)
            {
                var descriptionIndex = brushMesh.polygons[p].descriptionIndex;
                if (descriptionIndex < 0 || descriptionIndex >= planes.Length)
                    continue;

                var plane = planes[descriptionIndex];
                var length = math.length(plane.xyz);
                if (!(length > 0))
                    continue;
                if (math.abs(length - 1) > 1e-5f)
                    plane /= length;

                // The cut keeps the inside of every plane, so a face faces the same way as its plane; compare with
                // the derived plane anyway rather than assume it, in case a face ended up the other way around.
                if (math.dot(brushMesh.planes[p].xyz, plane.xyz) < 0)
                    plane = -plane;
                brushMesh.planes[p] = plane;
            }
        }

        /// <summary>
        /// Creates a brush out of a set of points. A convex hull is generated that encompasses all points (of which there must be at least four).
        /// The brush geometry is not centered unless your points are, use <seealso cref="BrushMesh.CenterAndSnapPlanes"/> to center and position the game object to match.
        /// <para>If possible, place your points near the center of the world for optimal accuracy.</para>
        /// </summary>
        public static void CreateFromPoints(Vector3[] points, ref ChiselSurfaceArray surfaceArray, out BrushMesh brushMesh)
        {
            Debug.Assert(points != null && points.Length >= 4);

            // guess a capacity that's large enough to hold the planes, division by 6 due to triangulation.
            // the convex hull has duplicate polygons, degenerate triangles and T-Junctions.
            // as such this should be more than we will need to store a handful of unique planes.
            var planes = new List<float4>(points.Length / 6);

            // calculate a convex hull out of the points.
            ConvexHullCalculator convexHullCalculator = new ConvexHullCalculator();
            convexHullCalculator.GenerateHull(points, ref planes, out Bounds bounds);

            // create a brush out of the convex hull.
            CreateFromPlanes(planes.ToArray(), bounds, ref surfaceArray, out brushMesh);
        }
    }
}