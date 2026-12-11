using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // how the texture lies on a hemisphere's rounded top
    public enum DomeLayout : byte
    {
        [InspectorName("Around"), Tooltip("Round the dome and up it, coming together at its top")]
        Around,
        [InspectorName("From Above"), Tooltip("Laid over it from above, with the texture's middle at its top")]
        FromAbove
    }

    // Where a sphere's faces are on its texture
    internal struct SphereMap
    {
        public float3     centre;
        public float3     radius;     // along y negative for a dome built downwards
        public float      rotation;   // round y, in radians
        public bool       dome;       // only the half from its centre along y
        public DomeLayout layout;     // of a dome
        public bool       fit;        // the texture repeats a whole number of times, else it is in units
        public int2       repeats;

        // Fitted, the texture's first repeat starts at -0.5: a surface starts with half of a repeat added to its uvs
        // (UVMatrix.Centered)
        public const float kFitStart = -0.5f;

        const float kQuarter = math.PI * 0.5f;

        readonly float Equator => (math.abs(radius.x) + math.abs(radius.z)) * 0.5f;
        // the radius of the average of its meridians
        readonly float Meridian => (Equator + math.abs(radius.y)) * 0.5f;
        readonly bool  Down => dome && radius.y < 0;

        // the direction of a position on the sphere, from its centre, as if it were round and not turned
        public readonly float3 Direction(float3 position)
        {
            var offset = position - centre;
            math.sincos(rotation, out var sin, out var cos);
            offset = new float3(offset.x * cos - offset.z * sin, offset.y, offset.x * sin + offset.z * cos);
            return offset / math.abs(radius);
        }

        public static float Longitude(float3 direction) { return math.atan2(direction.z, direction.x); }

        // faceLongitude is the longitude of the middle of the face it is a corner of
        public readonly float2 At(float3 direction, float faceLongitude)
        {
            return layout == DomeLayout.FromAbove && dome ? FromAbove(direction) : Around(direction, faceLongitude);
        }

        // u round it, by its longitude, and v up it, by its latitude, in units at its equator's scale: stretched towards the
        // poles and cut where the longitude goes round
        readonly float2 Around(float3 direction, float faceLongitude)
        {
            var ring      = math.length(direction.xz);
            // a pole is on every longitude: the face's own
            var longitude = ring > 1e-4f ? Longitude(direction) : faceLongitude;
            // on the same side of where the map is cut as the face
            longitude = faceLongitude + math.atan2(math.sin(longitude - faceLongitude), math.cos(longitude - faceLongitude));
            // from its lowest latitude
            var latitude = math.atan2(direction.y, ring) + (dome ? (Down ? kQuarter : 0) : kQuarter);
            if (!fit)
                return new float2(longitude * Equator, latitude * Meridian);
            return new float2(longitude / (math.PI * 2), latitude / (dome ? kQuarter : math.PI)) * repeats + kFitStart;
        }

        // its top in the middle, and as far from it as it is over the dome: even along it, stretched across it towards its
        // rim, where fitted it touches the texture's edges
        readonly float2 FromAbove(float3 direction)
        {
            var away   = math.normalizesafe(direction.xz) * math.atan2(math.length(direction.xz), math.abs(direction.y));
            // seen from below instead, one way is mirrored
            if (Down)
                away.y = -away.y;
            if (!fit)
                return away * Meridian;
            return (away / kQuarter * 0.5f + 0.5f) * repeats + kFitStart;
        }
    }

    public sealed partial class BrushMeshFactory
    {
        // A face's uvs as a part of one map of the sphere, so the texture goes on from one face to the next
        static void MapSphereFace(ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                  in BlobBuilderArray<float3> localVertices, float4 localPlane, BlobBuilderArray<float2> halfEdgeUVs, in SphereMap map)
        {
            var faceLongitude = SphereMap.Longitude(map.Direction(PolygonCenter(in polygon, in halfEdges, in localVertices)));
            for (int e = polygon.firstEdge; e < polygon.firstEdge + polygon.edgeCount; e++)
                halfEdgeUVs[e] = map.At(map.Direction(localVertices[halfEdges[e].vertexIndex]), faceLongitude);
            if (map.fit)
                IgnoreTextureScale(ref polygon);
            ApplyCornerMap(ref polygon, in halfEdges, in localVertices, localPlane, halfEdgeUVs);
        }

        // For a face its texture is fitted to: its material's own scale would undo that
        static void IgnoreTextureScale(ref BrushMeshBlob.Polygon polygon)
        {
            if ((polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) == 0)
                polygon.surface.textureScale = 1;
        }

        // A face that keeps its surface's own mapping, on a brush that gives its corners uvs
        static void MapFlatFace(ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                in BlobBuilderArray<float3> localVertices, float4 localPlane, BlobBuilderArray<float2> halfEdgeUVs)
        {
            var toUV = math.mul(polygon.surface.details.UV0.ToFloat4x4(), MathExtensions.GenerateLocalToPlaneSpaceMatrix(localPlane));
            for (int e = polygon.firstEdge; e < polygon.firstEdge + polygon.edgeCount; e++)
                halfEdgeUVs[e] = math.transform(toUV, localVertices[halfEdges[e].vertexIndex]).xy;
        }
    }
}
