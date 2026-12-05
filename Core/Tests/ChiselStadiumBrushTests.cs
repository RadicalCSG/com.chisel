using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // The stadium's brush: built downwards when its height is negative, and with flat ends when they have no length,
    // the right way out and in its box either way
    [TestFixture]
    public class ChiselStadiumBrushTests
    {
        const float kEpsilon = 1e-4f;

        static BlobAssetReference<BrushMeshBlob> Generate(ChiselStadium settings)
        {
            settings.Validate();
            var surfaces = GeneratedBrushes.Surfaces(settings.RequiredSurfaceCount);
            try
            {
                return settings.GenerateMesh(surfaces, Allocator.Temp);
            }
            finally
            {
                surfaces.Dispose();
            }
        }

        // every face faces out: no corner of the brush is in front of any of its planes, and it fills its box
        static void AssertRightWayOutIn(BlobAssetReference<BrushMeshBlob> brushMesh, float3 min, float3 max)
        {
            Assert.That(brushMesh.IsCreated, Is.True, "built");
            try
            {
                ref var mesh = ref brushMesh.Value;
                for (int p = 0; p < mesh.localPlanes.Length; p++)
                    for (int v = 0; v < mesh.localVertices.Length; v++)
                        Assert.That(math.dot(mesh.localPlanes[p].xyz, mesh.localVertices[v]) + mesh.localPlanes[p].w, Is.LessThan(kEpsilon), "faces out");

                var lo = new float3(float.MaxValue);
                var hi = new float3(float.MinValue);
                for (int v = 0; v < mesh.localVertices.Length; v++)
                {
                    lo = math.min(lo, mesh.localVertices[v]);
                    hi = math.max(hi, mesh.localVertices[v]);
                }
                Assert.That(math.distance(lo, min), Is.LessThan(kEpsilon), "its lowest corner");
                Assert.That(math.distance(hi, max), Is.LessThan(kEpsilon), "its highest corner");
            }
            finally
            {
                brushMesh.Dispose();
            }
        }

        [Test]
        public void WithANegativeHeight_ItIsBuiltDownwards()
        {
            var settings = ChiselStadium.DefaultSettings;
            settings.width  = 2;
            settings.length = 6;
            settings.height = -3;
            settings.topLength = settings.bottomLength = 1;
            AssertRightWayOutIn(Generate(settings), new float3(-1, -3, -3), new float3(1, 0, 3));
        }

        [Test]
        public void WithEndsWithoutLength_ItIsABox()
        {
            var settings = ChiselStadium.DefaultSettings;
            settings.width  = 2;
            settings.length = 6;
            settings.height = 1;
            settings.topLength = settings.bottomLength = 0;
            Assert.That(settings.Sides, Is.EqualTo(4), "its four sides");
            var brushMesh = Generate(settings);
            Assert.That(brushMesh.IsCreated && brushMesh.Value.localVertices.Length == 8, Is.True, "its eight corners");
            AssertRightWayOutIn(brushMesh, new float3(-1, 0, -3), new float3(1, 1, 3));
        }
    }
}
