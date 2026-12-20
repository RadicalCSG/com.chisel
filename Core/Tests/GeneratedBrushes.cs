using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // The brushes a branch generator makes, as faces, and checks on them
    static class GeneratedBrushes
    {
        public const float kEpsilon = 1e-4f;

        public struct Face
        {
            public float3[] corners;   // in order, going round it facing out
            public int      surface;
            public bool     shown;
            public float4   plane;
            public UVMatrix uv;        // in the plane's space
            public float2[] cornerUVs; // where its mapping puts its corners
            public float2   textureScale;
        }

        // Every surface drawn and collided with, so a face that isn't output can be told apart
        public static BlobAssetReference<InternalChiselSurfaceArray> Surfaces(int count) => Surfaces(count, SurfaceDetails.Default);

        public static BlobAssetReference<InternalChiselSurfaceArray> Surfaces(int count, SurfaceDetails details)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<InternalChiselSurfaceArray>();
            var surfaces = builder.Allocate(ref root.surfaces, count);
            for (int i = 0; i < count; i++)
            {
                var surface = InternalChiselSurface.Default;
                surface.destinationFlags = SurfaceDestinationFlags.Default;
                surface.details          = details;
                surfaces[i] = surface;
            }
            return builder.CreateBlobAssetReference<InternalChiselSurfaceArray>(Allocator.Persistent);
        }

        // The faces of each brush the generator makes, validated first
        public static List<List<Face>> Of<T>(T settings) where T : struct, IBranchGenerator => Of(settings, SurfaceDetails.Default);

        public static List<List<Face>> Of<T>(T settings, SurfaceDetails details) where T : struct, IBranchGenerator
        {
            Assert.That(settings.Validate(), Is.True);
            var surfaces = Surfaces(settings.RequiredSurfaceCount, details);
            var count    = settings.PrepareAndCountRequiredBrushMeshes();
            var nodes    = new NativeList<GeneratedNode>(count, Allocator.Temp);
            try
            {
                nodes.Resize(count, NativeArrayOptions.ClearMemory);
                Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True, "generated");
                var brushes = new List<List<Face>>();
                foreach (var node in nodes)
                {
                    Assert.That(node.brushMesh.IsCreated, Is.True, "every brush is made");
                    brushes.Add(FacesOf(node.brushMesh));
                    node.brushMesh.Dispose();
                }
                return brushes;
            }
            finally
            {
                nodes.Dispose();
                surfaces.Dispose();
                settings.Dispose();
            }
        }

        // The faces of the brush a brush generator makes, validated first
        public static List<Face> OfBrush<T>(T settings, SurfaceDetails? details = null, float textureScale = 1) where T : unmanaged, IBrushGenerator
        {
            Assert.That(settings.Validate(), Is.True);
            var surfaces = Surfaces(settings.RequiredSurfaceCount, details ?? SurfaceDetails.Default);
            try
            {
                for (int i = 0; i < surfaces.Value.surfaces.Length; i++)
                    surfaces.Value.surfaces[i].textureScale = textureScale;
                using var brushMesh = settings.GenerateMesh(surfaces, Allocator.Temp);
                Assert.That(brushMesh.IsCreated, Is.True, "the brush is made");
                return FacesOf(brushMesh);
            }
            finally
            {
                surfaces.Dispose();
            }
        }

        static List<Face> FacesOf(BlobAssetReference<BrushMeshBlob> brushMesh)
        {
            ref var mesh = ref brushMesh.Value;
            var faces = new List<Face>();
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                ref var polygon = ref mesh.polygons[p];
                var corners = new float3[polygon.edgeCount];
                for (int e = 0; e < polygon.edgeCount; e++)
                    corners[e] = mesh.localVertices[mesh.halfEdges[polygon.firstEdge + e].vertexIndex];
                float4 mapU = polygon.surface.details.UV0.U, mapV = polygon.surface.details.UV0.V;
                var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(mesh.localPlanes[p]);
                var straightening = mesh.straightenings.Length > 0 ? mesh.straightenings[p] : default;
                var cornerUVs = new float2[polygon.edgeCount];
                for (int e = 0; e < polygon.edgeCount; e++)
                {
                    var onPlane = math.transform(toPlane, straightening.Straighten(corners[e])).xy;
                    cornerUVs[e] = new float2(math.dot(mapU.xy, onPlane) + mapU.w, math.dot(mapV.xy, onPlane) + mapV.w);
                }
                faces.Add(new Face
                {
                    corners = corners,
                    surface = polygon.descriptionIndex,
                    shown   = polygon.surface.destinationFlags != SurfaceDestinationFlags.None,
                    plane   = mesh.localPlanes[p],
                    uv      = polygon.surface.details.UV0,
                    cornerUVs = cornerUVs,
                    textureScale = polygon.surface.textureScale
                });
            }
            return faces;
        }

        public static void AssertConvexAndPlanar(List<List<Face>> brushes)
        {
            for (int b = 0; b < brushes.Count; b++)
            {
                // asserted only where a corner is off: an Assert per corner pair costs more than the check itself
                foreach (var face in brushes[b])
                {
                    foreach (var corner in face.corners)
                    {
                        var distance = math.abs(math.dot(face.plane.xyz, corner) + face.plane.w);
                        if (!(distance < kEpsilon))
                            Assert.That(distance, Is.LessThan(kEpsilon), $"brush {b}: a face out of its plane");
                    }
                    foreach (var other in brushes[b])
                    {
                        foreach (var corner in other.corners)
                        {
                            var distance = math.dot(face.plane.xyz, corner) + face.plane.w;
                            if (!(distance < kEpsilon))
                                Assert.That(distance, Is.LessThan(kEpsilon), $"brush {b} isn't convex");
                        }
                    }
                }
            }
        }

        // The smallest and largest corner of all the brushes
        public static (float3 min, float3 max) Extents(List<List<Face>> brushes)
        {
            var min = new float3(float.MaxValue);
            var max = new float3(float.MinValue);
            foreach (var brush in brushes)
                foreach (var face in brush)
                    foreach (var corner in face.corners)
                    {
                        min = math.min(min, corner);
                        max = math.max(max, corner);
                    }
            return (min, max);
        }
    }
}
