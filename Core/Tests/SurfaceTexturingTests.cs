using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A surface's texture coordinates, tangents and lightmap coordinates follow from where its vertices are, whatever
    // the vertices carried in
    [TestFixture]
    public class SurfaceTexturingTests
    {
        static readonly float3 kUp = new float3(0, 0, 1);

        // u = x / 2, v = y + 2
        static float4x4 Mapping => math.transpose(new float4x4(new float4(0.5f, 0, 0, 0), new float4(0, 1, 0, 2), float4.zero, float4.zero));

        static readonly float3[] kTriangle = { new(0, 0, 0), new(2, 0, 0), new(0, 3, 0) };

        static void Stored(SurfaceTexturing texturing, float3 normal, out RenderVertex[] vertices) => Stored(texturing, normal, kTriangle, out vertices);

        static void Stored(SurfaceTexturing texturing, float3 normal, float3[] positions, out RenderVertex[] vertices)
        {
            using var indices  = new NativeList<int>(Allocator.Temp) { 0, 1, 2 };
            using var collider = new NativeList<float3>(Allocator.Temp);
            using var select   = new NativeList<SelectVertex>(Allocator.Temp);
            using var render   = new NativeList<RenderVertex>(Allocator.Temp);
            foreach (var p in positions)
            {
                collider.Add(p);
                select.Add(new SelectVertex { position = p, entityID = new Vector4(1, 0, 0, 0) });
                // what the vertices carry in has nothing to do with where they are
                render.Add(new RenderVertex { position = p, normal = normal, tangent = new float4(0, 1, 0, -1), uv0 = new float2(7, 7), uv1 = new float2(9, 9) });
            }
            var builder = new BlobBuilder(Allocator.Temp);
            try
            {
                ref var surface = ref builder.ConstructRoot<ChiselSurfaceRenderBuffer>();
                surface.Construct(builder, indices, collider, select, render, 0, 0, SurfaceDestinationFlags.Renderable, default, default, texturing);
                var blob = builder.CreateBlobAssetReference<ChiselSurfaceRenderBuffer>(Allocator.Persistent);
                vertices = blob.Value.renderVertices.ToArray();
                blob.Dispose();
            }
            finally
            {
                builder.Dispose();
            }
        }

        [Test]
        public void AStoredSurface_TakesItsUVsTangentsAndLightmapCoordinates_FromWhereItsVerticesAre()
        {
            Stored(SurfaceTexturing.Of(Mapping, true, kUp, kUp), kUp, out var vertices);
            MeshAlgorithms.LightmapAxes(kUp, out var lightmapU, out var lightmapV);
            foreach (var vertex in vertices)
            {
                var p = vertex.position;
                Assert.That(vertex.uv0, Is.EqualTo(new float2(p.x * 0.5f, p.y + 2)), $"uv0 at {p}");
                Assert.That(vertex.uv1, Is.EqualTo(new float2(math.dot(p, lightmapU), math.dot(p, lightmapV))), $"uv1 at {p}");
                Assert.That(vertex.tangent, Is.EqualTo(new float4(1, 0, 0, 1)), $"tangent at {p}");
            }
        }

        // a face 4 wide at its bottom and 2 at its top, leaning over to one side, straightened to 3 wide everywhere
        static FaceStraightening Narrowing => FaceStraightening.Between(new float3(0, 0, 0), new float3(4, 0, 0), new float3(3, 2, 0), new float3(5, 2, 0));

        // a third of the way across it at any height is a third of the way through the texture
        static float3 OnNarrowing(float across, float up) => math.lerp(math.lerp(new float3(0, 0, 0), new float3(3, 2, 0), up),
                                                                       math.lerp(new float3(4, 0, 0), new float3(5, 2, 0), up), across);

        [Test]
        public void AFaceThatNarrows_IsTexturedEvenlyAcross([Values(0, 0.25f, 1)] float across)
        {
            // at the height it is 3 wide at, it starts at x = 1.5, and as it leans, it goes 2 to the right
            var straightening = Narrowing;
            foreach (var up in new[] { 0, 0.3f, 0.5f, 1 })
            {
                var straight = straightening.Straighten(OnNarrowing(across, up));
                Assert.That(math.distance(straight, new float3(0.5f + (2 * up) + (3 * across), 2 * up, 0)), Is.LessThan(1e-5f), $"at {up}");
            }
        }

        [Test]
        public void AFaceThatNarrows_MovedByATransformation_IsTexturedTheSame()
        {
            var move    = float4x4.TRS(new float3(5, -3, 8), quaternion.Euler(0.3f, 1.1f, -0.7f), new float3(2, 0.5f, 1.5f));
            var inverse = math.inverse(move);
            var moved   = Narrowing.Transformed(move, inverse);
            var p       = OnNarrowing(0.2f, 0.7f);
            Assert.That(math.distance(math.transform(inverse, moved.Straighten(math.transform(move, p))), Narrowing.Straighten(p)), Is.LessThan(1e-5f));
        }

        [Test]
        public void AFaceAsWideEverywhere_IsNotStraightened()
        {
            Assert.That(FaceStraightening.Between(new float3(0, 0, 0), new float3(4, 0, 0), new float3(1, 2, 0), new float3(5, 2, 0)).IsNone);
            Assert.That(Narrowing.IsNone, Is.False);
            Assert.That(default(FaceStraightening).Straighten(new float3(1, 2, 3)), Is.EqualTo(new float3(1, 2, 3)));
        }

        // wherever a vertex ends up on it, as the weld or the cleanup may add one halfway
        [Test]
        public void AStoredFaceThatNarrows_HasTheUVsOfItStraightened()
        {
            Stored(SurfaceTexturing.Of(Mapping, true, kUp, kUp, Narrowing), kUp,
                   new[] { OnNarrowing(0, 0), OnNarrowing(1, 0), OnNarrowing(0.5f, 0.6f) }, out var vertices);
            foreach (var vertex in vertices)
            {
                var straight = Narrowing.Straighten(vertex.position);
                Assert.That(math.distance(vertex.uv0, new float2(straight.x * 0.5f, straight.y + 2)), Is.LessThan(1e-5f), $"uv0 at {vertex.position}");
            }
        }

        // drawn turned round (a subtractive brush's wall), the texture reads as from the front: its u mirrored
        [Test]
        public void AVertexDrawnTurnedRound_HasItsUMirrored()
        {
            Stored(SurfaceTexturing.Of(Mapping, true, kUp, kUp), -kUp, out var vertices);
            foreach (var vertex in vertices)
                Assert.That(vertex.uv0, Is.EqualTo(new float2(-vertex.position.x * 0.5f, vertex.position.y + 2)), $"uv0 at {vertex.position}");
        }

        // a hotspot tile's cells or a decal's own projection: the uvs and tangents given stay, the lightmap follows the plane
        [Test]
        public void ASurfaceWithUVsOfItsOwn_KeepsThem()
        {
            Stored(SurfaceTexturing.OwnUVs(kUp), kUp, out var vertices);
            MeshAlgorithms.LightmapAxes(kUp, out var lightmapU, out var lightmapV);
            foreach (var vertex in vertices)
            {
                Assert.That(vertex.uv0, Is.EqualTo(new float2(7, 7)));
                Assert.That(vertex.tangent, Is.EqualTo(new float4(0, 1, 0, -1)));
                Assert.That(vertex.uv1, Is.EqualTo(new float2(math.dot(vertex.position, lightmapU), math.dot(vertex.position, lightmapV))));
            }
        }
    }
}
