using System;
using System.Runtime.CompilerServices;
using Unity.Mathematics;
using Unity.Collections;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        [Serializable]
        public struct ChiselCircleDefinition
        {
            public float diameterX;
            public float diameterZ;
            public float height;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool GenerateCylinderSubMesh(float    diameter,
                                                   float    topHeight, 
                                                   float    bottomHeight, 
                                                   int      sides, 
                                                   bool     fitToBounds, 
                                                   in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                   out BlobAssetReference<BrushMeshBlob> brushMesh,
                                                   Allocator allocator = Allocator.Persistent)// Indirect
		{
            return GenerateConicalFrustumSubMesh(new float2(diameter, diameter), topHeight, 
                                                 new float2(diameter, diameter), bottomHeight, 
                                                 sides, fitToBounds,
                                                 in surfaceDefinitionBlob, out brushMesh, allocator);// Indirect
		}

        public static bool GenerateConicalFrustumSubMesh(float2 topDiameter,    float topHeight,
                                                         float2 bottomDiameter, float bottomHeight, 
                                                         int                    segments, 
                                                         bool                   fitToBounds, 
                                                         in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                         out BlobAssetReference<BrushMeshBlob>             brushMesh,
                                                         Allocator                                         allocator = Allocator.Persistent)// Indirect
		{
            brushMesh = BlobAssetReference<BrushMeshBlob>.Null;
            if (topHeight > bottomHeight) 
            {
                (bottomHeight, topHeight) = (topHeight, bottomHeight);
				(bottomDiameter, topDiameter) = (topDiameter, bottomDiameter);
			}
            if (segments < 3 || (topHeight - bottomHeight) == 0 || (bottomDiameter.x == 0 && topDiameter.x == 0) || (bottomDiameter.y == 0 && topDiameter.y == 0))
                return false;

            ref var surfaceDefinition = ref surfaceDefinitionBlob.Value;
            if (surfaceDefinition.surfaces.Length < segments + 2)
                return false;

			using var builder = new BlobBuilder(Allocator.Temp);
			ref var root = ref builder.ConstructRoot<BrushMeshBlob>();
			var arrays = CreateConicalFrustumArrays(topDiameter, topHeight, bottomDiameter, bottomHeight, segments, fitToBounds,
													in surfaceDefinitionBlob, in builder, ref root);
			var localVertices = arrays.localVertices;
			var polygons = arrays.polygons;
			var halfEdges = arrays.halfEdges;

			if (!Validate(in localVertices, in halfEdges, in polygons, logErrors: true))
				return false;

			var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
			root.localPlaneCount = polygons.Length;
			var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
			CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
			UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
			root.localBounds = CalculateBounds(in localVertices);
			brushMesh = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Allocator.Persistent / Confirmed to dispose
			return true;
		}

        static BrushMeshArrays CreateConicalFrustumArrays(float2 topDiameter,    float topHeight,
                                                          float2 bottomDiameter, float bottomHeight,
                                                          int segments, bool fitToBounds,
                                                          in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                          in BlobBuilder builder, ref BrushMeshBlob root)
        {

            // a cone where a ring is a point
            if (math.all(topDiameter == 0))
            {
                var localVertices = GetConeFrustumVertices(topHeight,
                                                           bottomDiameter, bottomHeight,
                                                           segments,
                                                           in builder, ref root, fitToBounds: fitToBounds);

                return CreateConeSubMesh(segments, topHeight > bottomHeight, localVertices, in surfaceDefinitionBlob, in builder, ref root);
            }

            if (math.all(bottomDiameter == 0))
            {
                var localVertices = GetConeFrustumVertices(bottomHeight,
                                                           topDiameter, topHeight,
                                                           segments,
                                                           in builder, ref root, fitToBounds: fitToBounds);

                return CreateConeSubMesh(segments, bottomHeight > topHeight, localVertices, in surfaceDefinitionBlob, in builder, ref root);
            }

            {
                var localVertices = GetConicalFrustumVertices(topDiameter, topHeight,
                                                              bottomDiameter, bottomHeight,
                                                              segments,
                                                              in builder, ref root, fitToBounds: fitToBounds);

                return CreateExtrudedSubMesh(segments, 0, 1, localVertices, in surfaceDefinitionBlob, in builder, ref root);
            }
        }

        // The corners of a cone: its tip, then the ring of its base. The ring goes round the other way when the tip is below
        // it, so that the faces CreateConeSubMesh makes of them face out either way up
        public static BlobBuilderArray<float3> GetConeFrustumVertices(float topHeight, float2 bottomDiameter, float bottomHeight, int segments,
                                                                      in BlobBuilder builder, ref BrushMeshBlob root,
                                                                      bool fitToBounds = false)
        {
            var bottomRadiusX	= new float3(bottomDiameter.x * 0.5f, 0, 0);
            var bottomRadiusZ	= new float3(0, 0, bottomDiameter.y * 0.5f);
            var topY			= new float3(0, topHeight, 0);
            var bottomY			= new float3(0, bottomHeight, 0);

            var localVertices = builder.Allocate(ref root.localVertices, segments + 1);
            localVertices[0] = topY;
            var tipUp = topHeight > bottomHeight;

            const float doublePI = (math.PI * 2);
            var angleStep     = doublePI / segments;
            var angleOffset = ((segments & 1) == 1) ? 0.0f : angleStep * 0.5f;
            var angle = angleOffset;
            for (int v = 0; v < segments; v++, angle += angleStep)
            {
                var s = math.sin(angle);
                var c = math.cos(angle);

                var bottomVertex = (bottomRadiusX * c) + (bottomRadiusZ * s);
                bottomVertex += bottomY;

                var vi = tipUp ? (v + 1) : (segments - v);
                localVertices[vi] = bottomVertex;
            }

            if (fitToBounds)
                FitXZ(localVertices, 1, localVertices.Length - 1, bottomDiameter);
            return localVertices;
        }

        public static BlobBuilderArray<float3> GetConicalFrustumVertices(float2 topDiameter, float topHeight,
                                                                         float2 bottomDiameter, float bottomHeight,
                                                                         int segments,
                                                                         in BlobBuilder builder, ref BrushMeshBlob root,
                                                                         bool fitToBounds = false)
        {
            var localVertices = builder.Allocate(ref root.localVertices, segments * 2);
            using var rings = new NativeArray<float3>(segments * 2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            ConicalFrustumRings(topDiameter, topHeight, bottomDiameter, bottomHeight, segments, fitToBounds, rings);
            for (int v = 0; v < rings.Length; v++)
                localVertices[v] = rings[v];
            return localVertices;
        }

        // The two rings of a conical frustum: the lower one, then the higher one, a corner per segment at the same
        // angles in each, so corner v of one is below or above corner v of the other
        static void ConicalFrustumRings(float2 topDiameter, float topHeight, float2 bottomDiameter, float bottomHeight,
                                        int segments, bool fitToBounds, NativeArray<float3> rings)
        {
            if (topHeight > bottomHeight)
            {
                { var temp = topHeight;   topHeight   = bottomHeight;   bottomHeight   = temp; }
                { var temp = topDiameter; topDiameter = bottomDiameter; bottomDiameter = temp; }
            }

            var topAxisX	= new float3(topDiameter.x * 0.5f, 0, 0);
            var topAxisZ	= new float3(0, 0, topDiameter.y * 0.5f);
            var bottomAxisX = new float3(bottomDiameter.x * 0.5f, 0, 0);
            var bottomAxisZ = new float3(0, 0, bottomDiameter.y * 0.5f);
            var topY		= new float3(0, topHeight, 0);
            var bottomY		= new float3(0, bottomHeight, 0);

            const float doublePI = (math.PI * 2);
            var angleStep   = doublePI / segments;
            var angleOffset = ((segments & 1) == 1) ? 0.0f : angleStep * 0.5f;
            var angle       = angleOffset;
            for (int v = 0; v < segments; v++, angle += angleStep)
            {
                var s = Mathf.Sin(angle);
                var c = Mathf.Cos(angle);

                var topVertex = (topAxisX * c) + (topAxisZ * s);
                var bottomVertex = (bottomAxisX * c) + (bottomAxisZ * s);
                topVertex += topY;
                bottomVertex += bottomY;
                rings[v] = topVertex;
                rings[v + segments] = bottomVertex;
            }

            if (fitToBounds)
            {
                FitXZ(rings, 0, segments, topDiameter);
                FitXZ(rings, segments, segments, bottomDiameter);
            }
        }

        static void FitXZ(NativeArray<float3> vertices, int firstVertex, int vertexCount, float2 expectedSize)
        {
            if (math.any(expectedSize == float2.zero))
                return;
            var min  = vertices[firstVertex].xz;
            var max  = vertices[firstVertex].xz;
            var last = firstVertex + vertexCount;
            for (int v = firstVertex + 1; v < last; v++)
            {
                min = math.min(min, vertices[v].xz);
                max = math.max(max, vertices[v].xz);
            }
            var size = math.abs(max - min);
            if (math.any(size == float2.zero))
                return;
            var translation = (max + min) * 0.5f;
            var resize      = expectedSize / size;
            for (int v = firstVertex; v < last; v++)
            {
                var vertex = vertices[v];
                vertex.xz   = (vertex.xz - translation) * resize;
                vertices[v] = vertex;
            }
        }

        // How far a side of an extruded mesh (CreateExtrudedSubMesh) can be out of its plane and still be one face, in metres
        const float kSideOutOfPlane = 0.001f;

        /// <summary>
        /// Whether a side of the conical frustum between these ellipses isn't flat, as the pieces it would be made of take it
        /// (<see cref="ConvexPiece.Epsilon"/>): the top isn't the bottom scaled the same along x and z. Then the frustum
        /// isn't convex, which no brush can be however little it is, and is made of several brushes
        /// (<see cref="GenerateWarpedConicalFrustum"/>). A cone never is.
        /// </summary>
        public static bool IsWarpedConicalFrustum(float2 topDiameter, float topHeight, float2 bottomDiameter, float bottomHeight,
                                                  int segments, bool fitToBounds)
        {
            if (segments < 3 || math.all(topDiameter == 0) || math.all(bottomDiameter == 0))
                return false;
            using var rings = new NativeArray<float3>(segments * 2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            ConicalFrustumRings(topDiameter, topHeight, bottomDiameter, bottomHeight, segments, fitToBounds, rings);
            var epsilon = ConvexPiece.EpsilonOf(rings);
            for (int v = 0; v < segments; v++)
            {
                var n = (v + 1) % segments;
                if (!ConvexPiece.AreFlat(rings[v], rings[n], rings[v + segments], rings[n + segments], epsilon))
                    return true;
            }
            return false;
        }

        /// <summary>The brushes a warped conical frustum is made of: one for each side</summary>
        public static int GetWarpedConicalFrustumBrushCount(int segments) { return segments; }

        /// <summary>
        /// A warped conical frustum (<see cref="IsWarpedConicalFrustum"/>) as convex brushes, one for each side: the convex
        /// hull of the side's corners and the middles of the two rings. Together they are the frustum, with each side
        /// out of its plane folded out in two triangles; they overlap inside it. Only the caps and sides are output: the
        /// faces inside take a copy of their side's surface that isn't. The surfaces are as on the frustum as one brush:
        /// the lower ring's first, the higher ring's second, then the sides, each from its corner to the next.
        /// </summary>
        public static bool GenerateWarpedConicalFrustum(float2 topDiameter, float topHeight, float2 bottomDiameter, float bottomHeight,
                                                        int segments, bool fitToBounds,
                                                        in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                        NativeArray<BlobAssetReference<BrushMeshBlob>> brushMeshes,
                                                        Allocator allocator = Allocator.Persistent)// Indirect
        {
            if (segments < 3 || brushMeshes.Length != GetWarpedConicalFrustumBrushCount(segments) ||
                surfaceDefinitionBlob.Value.surfaces.Length < segments + 2)
                return false;

            using var rings = new NativeArray<float3>(segments * 2, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            ConicalFrustumRings(topDiameter, topHeight, bottomDiameter, bottomHeight, segments, fitToBounds, rings);
            var lowerY  = rings[0].y;
            var higherY = rings[segments].y;

            var piece = new ConvexPiece(6, Allocator.Temp);
            try
            {
                for (int v = 0; v < segments; v++)
                {
                    var n = (v + 1) % segments;
                    piece.Clear();
                    piece.corners.Add(new float3(0, lowerY, 0));
                    piece.corners.Add(new float3(0, higherY, 0));
                    piece.corners.Add(rings[v]);
                    piece.corners.Add(rings[n]);
                    piece.corners.Add(rings[v + segments]);
                    piece.corners.Add(rings[n + segments]);
                    var names = new FrustumSideFaces { lowerY = lowerY, higherY = higherY, sideSurface = v + 2 };
                    if (!piece.AddHullFaces(ref names) ||
                        !piece.Build(in surfaceDefinitionBlob, allocator, out var brushMesh))
                        return DisposeAll(brushMeshes);
                    brushMeshes[v] = brushMesh;
                }
                return true;
            }
            finally
            {
                piece.Dispose();
            }
        }

        // The faces of a side's piece, its first two corners the middles of the rings: a face on the lower or higher plane
        // is that cap, one of only the side's corners the side, and the others are inside the frustum and not shown
        struct FrustumSideFaces : IConvexPieceFaces
        {
            public float lowerY, higherY;
            public int   sideSurface;

            const int kLower = 0, kHigher = 1;

            public void Name(ReadOnlySpan<int> faceCorners, ReadOnlySpan<float3> corners, double epsilon, out int surface, out bool shown, out uint smoothingGroup, out int side)
            {
                side = -1;
                bool onLower = true, onHigher = true, onSide = true;
                for (int q = 0; q < faceCorners.Length; q++)
                {
                    var corner = corners[faceCorners[q]];
                    onLower  &= math.abs(corner.y - lowerY)  <= epsilon;
                    onHigher &= math.abs(corner.y - higherY) <= epsilon;
                    onSide   &= faceCorners[q] >= 2;
                }
                surface        = onLower ? kLower : onHigher ? kHigher : sideSurface;
                shown          = onLower || onHigher || onSide;
                smoothingGroup = 0;
            }
        }

        static bool DisposeAll(NativeArray<BlobAssetReference<BrushMeshBlob>> brushMeshes)
        {
            for (int i = 0; i < brushMeshes.Length; i++)
            {
                if (brushMeshes[i].IsCreated)
                    brushMeshes[i].Dispose();
                brushMeshes[i] = default;
            }
            return false;
        }

        // A cone from GetConeFrustumVertices. Its faces have the surfaces they have on a frustum: the base the lower cap's
        // when the tip is up, else the higher cap's, and each side that of the ring's corner it starts at
        static BrushMeshArrays CreateConeSubMesh(int segments, bool tipUp,
                                                 BlobBuilderArray<float3>                           localVertices,
                                                 in BlobAssetReference<InternalChiselSurfaceArray>  surfaceDefinitionBlob,
                                                 in BlobBuilder builder, ref BrushMeshBlob root)
        {
            ref var surfaceDefinition   = ref surfaceDefinitionBlob.Value;
            var descriptionIndex0       = tipUp ? 0 : 1;
            ref var chiselSurface0      = ref surfaceDefinition.surfaces[descriptionIndex0];

            var polygons = builder.Allocate(ref root.polygons, segments + 1);
            polygons[0] = new BrushMeshBlob.Polygon { firstEdge = 0, edgeCount = segments, descriptionIndex = descriptionIndex0, surface = chiselSurface0 };

            for (int s = 0, surfaceID = 1; s < segments; s++)
            {
                var from             = tipUp ? (s + segments - 1) % segments : segments - 1 - s;
                var descriptionIndex = from + 2;
                polygons[surfaceID] = new BrushMeshBlob.Polygon 
                { 
                    firstEdge           = segments + (s * 3), 
                    edgeCount           = 3, 
                    descriptionIndex    = descriptionIndex,
                    surface             = surfaceDefinition.surfaces[descriptionIndex] 
                };
                surfaceID++;
            }

            var halfEdges = builder.Allocate(ref root.halfEdges, 4 * segments);
            for (int n = 0, e = segments - 1; n < segments; e=n, n++)
            {
                var p = (n + 1) % segments;
                //			 	    v0	 
                //	                 *             
                //                ^ /^ \
                //               / /  \ \
                //			    / / e2 \ \   
                //             / /      \ \  
                //	       t2 / /e3 q2 e2\ \ t3
                //           / /          \ \  
                //			/ v     e1     \ v
                //	 ------>   ----------->   ----->
                //        v2 *              * v1
                //	 <-----    <----------    <-----  
                //			        e0    

                var v0 = 0;
                var v1 = n + 1;
                var v2 = e + 1;
                
                var e0 = n;
                var e1 = ((n * 3) + segments) + 0;
                var e2 = ((n * 3) + segments) + 1;
                var e3 = ((n * 3) + segments) + 2;

                var t3 = ((e * 3) + segments) + 2;
                var t2 = ((p * 3) + segments) + 1;

                // bottom polygon
                halfEdges[e0] = new BrushMeshBlob.HalfEdge { vertexIndex = v1, twinIndex = e1 };

                // triangle
                halfEdges[e1] = new BrushMeshBlob.HalfEdge { vertexIndex = v2, twinIndex = e0 };
                halfEdges[e2] = new BrushMeshBlob.HalfEdge { vertexIndex = v0, twinIndex = t3 };
                halfEdges[e3] = new BrushMeshBlob.HalfEdge { vertexIndex = v1, twinIndex = t2 };
            }
            return new BrushMeshArrays { localVertices = localVertices, polygons = polygons, halfEdges = halfEdges };
        }

        public static void FitXZ(float3[] vertices, int offset, int count, float2 expectedSize)
        {
            if (math.any(expectedSize == float2.zero))
                return;
            float2 min = vertices[offset].xz, max = vertices[offset].xz;
            var last = offset + count;
            for (int v = offset + 1; v < last; v++)
            {
                min = math.min(min, vertices[v].xz);
                max = math.max(max, vertices[v].xz);
            }

            var size = math.abs(max - min);
            if (math.any(size == float2.zero))
                return;
            var translation = (max + min) * 0.5f;
            var resize = expectedSize / size;
            for (int v = offset; v < last; v++)
            {
                vertices[v].xz -= translation;
                vertices[v].xz = vertices[v].xz * resize;
            }
        }

        public static void FitXZ(Vector3[] vertices, int offset, int count, float diameterX, float diameterZ)
        {
            float2 min = ((float3)vertices[offset]).xz, max = ((float3)vertices[offset]).xz;
            var last = offset + count;
            for (int v = offset + 1; v < last; v++)
            {
                var vert = (float3)vertices[v];
                min = math.min(min, vert.xz);
                max = math.min(max, vert.xz);
            }

            var expectedSize = new float2(diameterX, diameterZ);
            var size = math.abs(max - min);
            for (int v = offset; v < last; v++)
            {
                var vert = vertices[v];
                var newXZ = (((float3)vert).xz / size) * expectedSize;
                vertices[v] = new Vector3(newXZ.x, vert.y, newXZ.y);
            }
        }

        public static void GetCircleVertices(float radiusX, float radiusZ, int segments, ref float3[] vertices, bool fitToBounds = false)
        {
            var circleAxisX = Vector3.right	* radiusX;
            var circleAxisZ = Vector3.forward	* radiusZ;

            if (vertices == null ||
                vertices.Length != segments)
                vertices = new float3[segments];

            for (int v = 0; v < segments; v++)
            {
                var r = ((v * 360.0f) / (float)segments) * Mathf.Deg2Rad;
                var s = Mathf.Sin(r);
                var c = Mathf.Cos(r);

                var bottomVertex = (circleAxisX * c) + (circleAxisZ * s);
                vertices[v] = bottomVertex;
            }

            if (fitToBounds)
                FitXZ(vertices, 0, vertices.Length, new float2(radiusX, radiusZ) * 2.0f);
        }
        
        public static Vector3[] GetConicalFrustumVertices(ChiselCircleDefinition  bottom, ChiselCircleDefinition  top, int segments, ref Vector3[] vertices, bool fitToBounds = false)
        {
            if (top.height > bottom.height) { var temp = top; top = bottom; bottom = temp; }

            var topAxisX	= Vector3.right	* top.diameterX * 0.5f;
            var topAxisZ	= Vector3.forward	* top.diameterZ * 0.5f;
            var bottomAxisX = Vector3.right	* bottom.diameterX * 0.5f;
            var bottomAxisZ = Vector3.forward	* bottom.diameterZ * 0.5f;
            var topY		= Vector3.up * top.height;
            var bottomY		= Vector3.up * bottom.height;

            if (vertices == null ||
                vertices.Length != segments * 2)
                vertices = new Vector3[segments * 2];

            float angleOffset = ((segments & 1) == 1) ? 0.0f : ((360.0f / segments) * 0.5f);

            for (int v = 0; v < segments; v++)
            {
                var r = (((v * 360.0f) / (float)segments) + angleOffset) * Mathf.Deg2Rad;
                var s = Mathf.Sin(r);
                var c = Mathf.Cos(r);

                var topVertex = (topAxisX * c) + (topAxisZ * s);
                var bottomVertex = (bottomAxisX * c) + (bottomAxisZ * s);
                topVertex += topY;
                bottomVertex += bottomY;
                vertices[v] = topVertex;
                vertices[v + segments] = bottomVertex;
            }

            if (fitToBounds)
            {
                FitXZ(vertices, 0, segments, top.diameterX, top.diameterZ);
                FitXZ(vertices, segments, segments, bottom.diameterX, bottom.diameterZ);
            }

            return vertices;
        }

    }
}