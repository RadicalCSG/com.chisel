using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    // how the texture lies on a hemisphere's rounded top
    public enum DomeLayout : byte
    {
        [InspectorName("Around"), Tooltip("Round the dome and up it, coming together at its top")]
        [EnumToggleIcon("dome_around", "Around: round the dome and up it, coming together at its top")]
        Around,
        [InspectorName("From Above"), Tooltip("Laid over it from above, with the texture's middle at its top")]
        [EnumToggleIcon("dome_from_above", "From Above: laid over it from above, with the texture's middle at its top")]
        FromAbove
    }

    // Where a sphere's faces are on its texture
    internal struct SphereMap
    {
        public float3     centre;
        public float3     radius;     // along y negative for a dome built downwards
        public bool       dome;       // only the half from its centre along y
        public DomeLayout layout;     // of a dome
        public bool       fit;        // the texture fits on it once, else it is in units

        // Fitted, the texture starts at -0.5: a surface starts with half of the texture added to its uvs
        // (UVMatrix.Centered)
        public const float kFitStart = -0.5f;

        const float kQuarter = math.PI * 0.5f;

        readonly float Equator => (math.abs(radius.x) + math.abs(radius.z)) * 0.5f;
        // the radius of the average of its meridians
        readonly float Meridian => (Equator + math.abs(radius.y)) * 0.5f;
        readonly bool  Down => dome && radius.y < 0;

        // the direction of a position on the sphere, from its centre, as if it were round
        public readonly float3 Direction(float3 position)
        {
            return (position - centre) / math.abs(radius);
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
            var latitude = math.atan2(direction.y, ring);
            // from its lowest latitude
            if (!fit)
                return new float2(longitude * Equator, (latitude + (dome && !Down ? 0 : kQuarter)) * Meridian);
            // a dome has the half of the texture the whole sphere has there
            return new float2(longitude / (math.PI * 2), (latitude + kQuarter) / math.PI) + kFitStart;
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
            return away / kQuarter * 0.5f + 0.5f + kFitStart;
        }
    }

    public sealed partial class BrushMeshFactory
    {
        // Maps a face as a part of one map of the sphere, so the texture goes on from one face to the next
        static FaceStraightening MapSphereFace(ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                               in BlobBuilderArray<float3> localVertices, float4 localPlane, in SphereMap map)
        {
            var faceLongitude = SphereMap.Longitude(map.Direction(PolygonCenter(in polygon, in halfEdges, in localVertices)));
            System.Span<float2> uvs = stackalloc float2[polygon.edgeCount];
            for (int e = 0; e < uvs.Length; e++)
                uvs[e] = map.At(map.Direction(localVertices[halfEdges[polygon.firstEdge + e].vertexIndex]), faceLongitude);
            if (map.fit)
                IgnoreTextureScale(ref polygon);
            return MapStraightened(ref polygon, in halfEdges, in localVertices, localPlane, uvs);
        }

        // Maps a triangle, or a face with two parallel edges, through the uvs of its corners (MapFaceThrough)
        static FaceStraightening MapStraightened(ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                                 in BlobBuilderArray<float3> localVertices, float4 localPlane, System.ReadOnlySpan<float2> uvs)
        {
            var straightening = default(FaceStraightening);
            if (polygon.edgeCount == 4 && (polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) == 0)
            {
                var a = localVertices[halfEdges[polygon.firstEdge + 0].vertexIndex];
                var b = localVertices[halfEdges[polygon.firstEdge + 1].vertexIndex];
                var c = localVertices[halfEdges[polygon.firstEdge + 2].vertexIndex];
                var d = localVertices[halfEdges[polygon.firstEdge + 3].vertexIndex];
                float3 ab = math.normalizesafe(b - a), dc = math.normalizesafe(c - d);
                float3 bc = math.normalizesafe(c - b), ad = math.normalizesafe(d - a);
                straightening = math.lengthsq(math.cross(ab, dc)) < math.lengthsq(math.cross(bc, ad))
                              ? FaceStraightening.Between(a, b, d, c, math.distance(uvs[0], uvs[1]), math.distance(uvs[3], uvs[2]))
                              : FaceStraightening.Between(b, c, a, d, math.distance(uvs[1], uvs[2]), math.distance(uvs[0], uvs[3]));
            }
            MapFaceThrough(ref polygon, in halfEdges, in localVertices, localPlane, uvs, straightening);
            return straightening;
        }

        // For a face its texture is fitted to: its material's own scale would undo that
        static void IgnoreTextureScale(ref BrushMeshBlob.Polygon polygon)
        {
            if ((polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) == 0)
                polygon.surface.textureScale = 1;
        }
    }
}
