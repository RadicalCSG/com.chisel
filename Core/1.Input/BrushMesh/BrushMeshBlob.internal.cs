using System;
using System.ComponentModel;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;

namespace Chisel.Core
{
    public struct BrushMeshBlob
    {
        public struct Polygon
        {
            public Int32                 firstEdge;
            public Int32                 edgeCount;
            public Int32                 descriptionIndex; // An ID that can be used to identify the material of a generator
            public InternalChiselSurface surface;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public override int GetHashCode() { unchecked { return (int)GetHashCode(ref this); } }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public static uint GetHashCode([ReadOnly] ref Polygon polygon) { return polygon.Hash(); }

			[EditorBrowsable(EditorBrowsableState.Never)]
			public override readonly string ToString() { return $"{{ firstEdge = {firstEdge}, edgeCount = {edgeCount}, descriptionIndex = {descriptionIndex}, surface = {surface} }}"; }
		}

        /// <summary>Defines a half edge of a <see cref="BrushMeshBlob"/>.</summary>
        /// <seealso cref="BrushMeshBlob"/>
        public struct HalfEdge
        {
            /// <value>The index to the vertex of this <seealso cref="HalfEdge"/>.</value>
            public Int32 vertexIndex;

            /// <value>The index to the twin <seealso cref="HalfEdge"/> of this <seealso cref="HalfEdge"/>.</value>
            public Int32 twinIndex;

            [EditorBrowsable(EditorBrowsableState.Never)]
            public override readonly string ToString() { return $"{{ twinIndex = {twinIndex}, vertexIndex = {vertexIndex} }}"; }
        }


        public MinMaxAABB           localBounds;

        public BlobArray<float3>    localVertices;
        public BlobArray<HalfEdge>	halfEdges;
        public BlobArray<int>       halfEdgePolygonIndices;
        public BlobArray<Polygon>   polygons;
        public BlobArray<float4>    localPlanes;        // surface planes + edge planes (to reject vertices at sharp plane intersections)
        public int                  localPlaneCount;    // number of surface planes
        // By polygon, how its texture's mapping straightens it, when the generator gives them (empty otherwise)
        public BlobArray<FaceStraightening> straightenings;

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int CalculateHashCode([NoAlias, ReadOnly] ref BrushMeshBlob blob)
        {
            CalculateHashCodes(ref blob, out var hash, out _);
            return hash;
        }

        /// <summary>
        /// hash: <see cref="CalculateHashCode"/>. geometryHash: of the vertices and half edges only, so the same for meshes
        /// that only map their surfaces another way (<see cref="SameGeometry"/>); a key to find a mesh's brush again by,
        /// meshes with the same key need not be the same geometry.
        /// </summary>
        public static void CalculateHashCodes([NoAlias, ReadOnly] ref BrushMeshBlob blob, out int hash, out int geometryHash)
        {
            unchecked
            {
                var polygonsHash  = blob.polygons.Length      == 0 ? 0 : blob.polygons.Hash();
                var verticesHash  = blob.localVertices.Length == 0 ? 0 : blob.localVertices.Hash();
                var halfEdgesHash = blob.halfEdges.Length     == 0 ? 0 : blob.halfEdges.Hash();
                hash         = (int)math.hash(new uint3(polygonsHash, verticesHash, halfEdgesHash));
                geometryHash = (int)math.hash(new uint2(verticesHash, halfEdgesHash));
            }
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public override int GetHashCode() { return CalculateHashCode(ref this); }

        public static bool SameContent([NoAlias, ReadOnly] ref BrushMeshBlob a, [NoAlias, ReadOnly] ref BrushMeshBlob b)
        {
            return a.localPlaneCount == b.localPlaneCount &&
                   SameBits(ref a.localVertices, ref b.localVertices) &&
                   SameBits(ref a.halfEdges, ref b.halfEdges) &&
                   SameBits(ref a.halfEdgePolygonIndices, ref b.halfEdgePolygonIndices) &&
                   SameBits(ref a.polygons, ref b.polygons) &&
                   SameBits(ref a.localPlanes, ref b.localPlanes) &&
                   SameBits(ref a.straightenings, ref b.straightenings);
        }

        /// <summary>
        /// Whether two meshes have the same shape and the CSG takes them the same way: everything the same but the texture
        /// mapping (UV0, textureScale) of surfaces not on a hotspot layout, which maps the faces the CSG makes, and how
        /// the textures straighten (straightenings). A brush given one for the other keeps what the CSG made of it and of
        /// the brushes it touches; only its surfaces are made again.
        /// </summary>
        public static bool SameGeometry([NoAlias, ReadOnly] ref BrushMeshBlob a, [NoAlias, ReadOnly] ref BrushMeshBlob b)
        {
            if (a.localPlaneCount != b.localPlaneCount ||
                a.polygons.Length != b.polygons.Length ||
                !SameBits(ref a.localVertices, ref b.localVertices) ||
                !SameBits(ref a.halfEdges, ref b.halfEdges) ||
                !SameBits(ref a.halfEdgePolygonIndices, ref b.halfEdgePolygonIndices) ||
                !SameBits(ref a.localPlanes, ref b.localPlanes))
                return false;
            for (int p = 0; p < a.polygons.Length; p++)
            {
                ref var polygonA = ref a.polygons[p];
                ref var polygonB = ref b.polygons[p];
                if (polygonA.firstEdge        != polygonB.firstEdge ||
                    polygonA.edgeCount        != polygonB.edgeCount ||
                    polygonA.descriptionIndex != polygonB.descriptionIndex ||
                    !SameButMapping(polygonA.surface, polygonB.surface))
                    return false;
            }
            return true;
        }

        // every field, so one added later counts too
        static unsafe bool SameButMapping(InternalChiselSurface a, InternalChiselSurface b)
        {
            if (a.hotspotLayout == 0 && b.hotspotLayout == 0)
            {
                b.details.UV0  = a.details.UV0;
                b.textureScale = a.textureScale;
            }
            return UnsafeUtility.MemCmp(&a, &b, UnsafeUtility.SizeOf<InternalChiselSurface>()) == 0;
        }

        static unsafe bool SameBits<T>(ref BlobArray<T> a, ref BlobArray<T> b) where T : unmanaged
        {
            if (a.Length != b.Length)
                return false;
            if (a.Length == 0)
                return true;
            return UnsafeUtility.MemCmp(a.GetUnsafePtr(), b.GetUnsafePtr(), (long)a.Length * UnsafeUtility.SizeOf<T>()) == 0;
        }
    }
}
