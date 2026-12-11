using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // How textures lie on a sphere and a hemisphere
    [TestFixture]
    public class ChiselSphereTextureTests
    {
        const int kBase = 0; // the hemisphere's flat base

        static ChiselHemisphere Hemisphere(float height = 1)
        {
            var settings = ChiselHemisphere.DefaultSettings;
            settings.diameterXYZ = new float3(2, height, 2);
            return settings;
        }

        // Every corner two faces share, and its uvs on both
        static List<(float3 corner, float2 a, float2 b)> Shared(List<Face> faces)
        {
            var shared = new List<(float3, float2, float2)>();
            for (int a = 0; a < faces.Count; a++)
            for (int b = a + 1; b < faces.Count; b++)
            {
                for (int i = 0; i < faces[a].corners.Length; i++)
                for (int j = 0; j < faces[b].corners.Length; j++)
                {
                    if (math.distance(faces[a].corners[i], faces[b].corners[j]) < kEpsilon)
                        shared.Add((faces[a].corners[i], faces[a].cornerUVs[i], faces[b].cornerUVs[j]));
                }
            }
            return shared;
        }

        static List<Face> Dome(ChiselHemisphere settings)
        {
            var faces = OfBrush(settings);
            foreach (var face in faces)
                Assert.That(face.cornerUVs, Is.Not.Null, "its corners have uvs");
            faces.RemoveAll(face => face.surface == kBase);
            return faces;
        }

        // not at the pole, where each face has its own piece of the texture, nor behind, where the map is cut
        [Test]
        public void AHemispheresFaces_MeetInItsUVs([Values(1, 0.5f, -1)] float height, [Values(0, 30)] float rotation)
        {
            var settings = Hemisphere(height);
            settings.rotation = rotation;
            var met    = 0;
            var turned = quaternion.AxisAngle(math.up(), math.radians(-rotation));
            foreach (var (corner, a, b) in Shared(Dome(settings)))
            {
                var local = math.mul(turned, corner);
                if (math.length(corner.xz) < 0.01f || math.abs(math.atan2(local.z, local.x)) > math.radians(150))
                    continue;
                met++;
                Assert.That(math.distance(a, b), Is.LessThan(1e-4f), $"the texture jumps at {corner}");
            }
            Assert.That(met, Is.GreaterThan(0));
        }

        // any jump of a fitted texture is a whole number of repeats, so it isn't seen
        static void AssertNoSeam(List<Face> faces, bool cutsPole)
        {
            var met = 0;
            foreach (var (corner, a, b) in Shared(faces))
            {
                if (cutsPole && math.length(corner.xz) < 0.01f)
                    continue;
                met++;
                var jump = a - b;
                Assert.That(math.distance(jump, math.round(jump)), Is.LessThan(1e-3f), $"a seam at {corner}: {a} and {b}");
            }
            Assert.That(met, Is.GreaterThan(0));
        }

        static (float2 min, float2 max) Range(List<Face> faces)
        {
            var min = new float2(float.MaxValue);
            var max = new float2(float.MinValue);
            foreach (var face in faces)
                foreach (var uv in face.cornerUVs)
                {
                    min = math.min(min, uv);
                    max = math.max(max, uv);
                }
            return (min, max);
        }

        // Above 0 everywhere: seen from outside, u to the right and v up go round as they do on the texture
        static void AssertNotMirrored(List<Face> faces)
        {
            foreach (var face in faces)
            {
                float area = 0;
                for (int i = 1; i + 1 < face.corners.Length; i++)
                {
                    var a = face.cornerUVs[i] - face.cornerUVs[0];
                    var b = face.cornerUVs[i + 1] - face.cornerUVs[0];
                    area += a.x * b.y - a.y * b.x;
                }
                // a face's corners go round clockwise seen from outside
                Assert.That(area, Is.LessThan(0), $"mirrored at {face.corners[0]}");
            }
        }

        static ChiselSphere Sphere(float3 diameter)
        {
            var settings = ChiselSphere.DefaultSettings;
            settings.diameterXYZ = diameter;
            return settings;
        }

        static readonly float3[] kDiameters = { new(1), new(3, 1, 2), new(2, -1, 2) };

        [Test]
        public void AFittedSphere_HasNoSeam([ValueSource(nameof(kDiameters))] float3 diameter, [Values(11, 12)] int segments, [Values(1, 3)] int repeats)
        {
            var settings = Sphere(diameter);
            settings.horizontalSegments = segments;
            settings.repeatsAcross      = repeats;
            var faces = OfBrush(settings);
            AssertNoSeam(faces, cutsPole: true);
            AssertNotMirrored(faces);
        }

        // a texture of the whole sphere has its bottom at one pole and its top at the other
        [Test]
        public void AFittedSphere_HasTheWholeTextureFromPoleToPole()
        {
            var settings = Sphere(new float3(3, 1, 2));
            settings.repeatsUp = 2;
            foreach (var face in OfBrush(settings))
            {
                for (int i = 0; i < face.corners.Length; i++)
                {
                    if (math.length(face.corners[i].xz) < 1e-4f)
                        Assert.That(face.cornerUVs[i].y, Is.EqualTo(face.corners[i].y < 0.5f ? 0 : 2).Within(1e-4f));
                }
            }
        }

        [Test]
        public void AFittedTexture_IgnoresItsMaterialsScale_AndAnotherDoesnt([Values] bool fit)
        {
            var settings = Sphere(new float3(1));
            settings.fitTexture = fit;
            foreach (var face in OfBrush(settings, textureScale: 4))
                Assert.That(face.textureScale.x, Is.EqualTo(fit ? 1 : 4));
        }

        [Test]
        public void AFittedSphere_InWorldSpace_KeepsItsMaterialsScale()
        {
            var details = SurfaceDetails.Default;
            details.detailFlags |= SurfaceDetailFlags.TextureIsInWorldSpace;
            foreach (var face in OfBrush(Sphere(new float3(1)), details, textureScale: 4))
                Assert.That(face.textureScale.x, Is.EqualTo(4));
        }

        [Test]
        public void AFittedHemisphere_HasNoSeam_AndTheWholeTextureFromBaseToTop([Values(1, 0.5f, -1)] float height, [Values(0, 30)] float rotation)
        {
            var settings = Hemisphere(height);
            settings.rotation = rotation;
            var dome = Dome(settings);
            AssertNoSeam(dome, cutsPole: true);
            AssertNotMirrored(dome);
            var (min, max) = Range(dome);
            Assert.That(min.y, Is.EqualTo(0).Within(1e-4f));
            Assert.That(max.y, Is.EqualTo(1).Within(1e-4f));
        }

        // without a cut anywhere, the top included
        [Test]
        public void AHemisphereFromAbove_IsOnePieceOfTheTexture([Values(1, -1)] float height, [Values] bool fit)
        {
            var settings = Hemisphere(height);
            settings.textureLayout = DomeLayout.FromAbove;
            settings.fitTexture    = fit;
            settings.horizontalSegments = 16;
            var dome = Dome(settings);
            foreach (var (corner, a, b) in Shared(dome))
                Assert.That(math.distance(a, b), Is.LessThan(1e-4f), $"the texture jumps at {corner}");
            AssertNotMirrored(dome);
            foreach (var face in dome)
                for (int i = 0; i < face.corners.Length; i++)
                {
                    if (!fit || math.abs(face.corners[i].y) > kEpsilon)
                        continue;
                    Assert.That(math.distance(face.cornerUVs[i], 0.5f), Is.EqualTo(0.5f).Within(1e-4f), "its rim touches the texture's edges");
                }
        }

        // the base's corners have the uvs its surface's own mapping gives them
        [Test]
        public void AHemispheresBase_KeepsItsOwnMapping()
        {
            var details = SurfaceDetails.Default;
            details.UV0 = new UVMatrix(new float4(2, 1, 0, 0.25f), new float4(-1, 3, 0, 0.5f));
            foreach (var face in OfBrush(Hemisphere(), details))
            {
                if (face.surface != kBase)
                    continue;
                var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(face.plane);
                for (int i = 0; i < face.corners.Length; i++)
                {
                    var uv = math.transform(math.mul(details.UV0.ToFloat4x4(), toPlane), face.corners[i]).xy;
                    Assert.That(math.distance(face.cornerUVs[i], uv), Is.LessThan(1e-4f));
                    Assert.That(math.all((float4)face.uv.U == (float4)details.UV0.U), Is.True);
                }
            }
        }
    }
}
