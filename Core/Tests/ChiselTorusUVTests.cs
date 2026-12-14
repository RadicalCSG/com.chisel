using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus's uvs are one map of its tube: u along the ring, v round the tube, so the texture goes on from one face to
    // the next and stays where it is when the torus starts or ends somewhere else
    [TestFixture]
    public class ChiselTorusUVTests
    {
        const int kCaps = 2; // the surfaces where the torus starts and ends come first

        static ChiselTorus Torus(float startAngle = 0, float totalAngle = 360, int segments = 8)
        {
            var settings = ChiselTorus.DefaultSettings;
            settings.outerDiameter      = 4;
            settings.tubeWidth          = 1;
            settings.tubeHeight         = 0.8f;
            settings.offsetY            = 3;
            settings.horizontalSegments = segments;
            TorusEnds.Set(ref settings, startAngle, totalAngle);
            return settings;
        }

        static ChiselTorus Elliptical(ChiselTorus settings, float depth)
        {
            settings.isElliptical   = true;
            settings.outerDiameterZ = depth;
            return settings;
        }

        public enum Shape { Round, Elliptical, EllipticalEvenTube, TurnedTube, ThreeSidedTube, NoHole }

        static ChiselTorus Make(Shape shape)
        {
            var settings = Torus(20, 270);
            switch (shape)
            {
                case Shape.Elliptical:     return Elliptical(settings, 2);
                case Shape.EllipticalEvenTube: settings.tubeWidth = settings.tubeWidthZ = 0.6f; return Elliptical(settings, 2);
                case Shape.TurnedTube:     settings.tubeRotation     = 10; break;
                case Shape.ThreeSidedTube: settings.verticalSegments = 3;  break;
                case Shape.NoHole:         settings.tubeWidth        = 2;  break;
            }
            return settings;
        }

        static List<Face> Faces(ChiselTorus settings) => Faces(settings, SurfaceDetails.Default);

        static List<Face> Faces(ChiselTorus settings, SurfaceDetails details)
        {
            var faces = new List<Face>();
            foreach (var brush in Of(settings, details))
                faces.AddRange(brush);
            foreach (var face in faces)
                Assert.That(face.cornerUVs, Is.Not.Null, "its corners have uvs");
            return faces;
        }

        // The texture is cut along one line inside the ring, where the map's ends meet; a torus without a hole also has
        // every segment's own piece of it at its middle
        [Test]
        public void TheTubesFaces_MeetInItsUVs_ExceptAlongOneLineInside([Values] Shape shape)
        {
            var settings = Make(shape);
            var faces  = Faces(settings);
            var middle = (settings.outerDiameter - settings.tubeWidth) * 0.5f;
            var stretch = new float2(1, settings.isElliptical ? settings.outerDiameterZ / settings.outerDiameter : 1);
            var cuts   = new List<float>();
            var met    = 0;
            for (int a = 0; a < faces.Count; a++)
            for (int b = a + 1; b < faces.Count; b++)
            {
                if (faces[a].surface < kCaps || faces[b].surface < kCaps)
                    continue;
                for (int i = 0; i < faces[a].corners.Length; i++)
                for (int j = 0; j < faces[b].corners.Length; j++)
                {
                    var corner = faces[a].corners[i];
                    if (math.distance(corner, faces[b].corners[j]) > kEpsilon)
                        continue;
                    var radius = math.length(corner.xz / stretch);
                    if (radius < 0.01f)
                        continue;
                    met++;
                    if (math.distance(faces[a].cornerUVs[i], faces[b].cornerUVs[j]) < 1e-3f)
                        continue;
                    Assert.That(radius, Is.LessThan(middle), $"the texture jumps outside, at {corner}");
                    if (!cuts.Exists(y => math.abs(y - corner.y) < kEpsilon))
                        cuts.Add(corner.y);
                }
            }
            Assert.That(met, Is.GreaterThan(0));
            Assert.That(cuts.Count, Is.LessThanOrEqualTo(1), "one line the texture is cut along");
        }

        // however much shorter the ring is inside, a piece takes as much of the texture there: round the tube, nothing shifts
        [Test]
        public void APiece_TakesAsMuchOfTheTextureInsideAsOutside([Values] Shape shape)
        {
            var found = 0;
            foreach (var face in Faces(Make(shape)))
            {
                if (face.surface < kCaps)
                    continue;
                for (int i = 0; i < face.corners.Length; i++)
                {
                    var next = (i + 1) % face.corners.Length;
                    // one of its edges round the tube: at one end of the piece, a corner above, below or across the other
                    if (math.length(face.corners[i].xz) < 0.01f || math.length(face.corners[next].xz) < 0.01f)
                        continue;
                    var alongV = math.abs(face.cornerUVs[i].y - face.cornerUVs[next].y) > 1e-3f;
                    if (!alongV)
                        continue;
                    found++;
                    Assert.That(face.cornerUVs[i].x, Is.EqualTo(face.cornerUVs[next].x).Within(1e-3f),
                                $"from {face.corners[i]} to {face.corners[next]}");
                }
            }
            Assert.That(found, Is.GreaterThan(0));
        }

        // Twice a polygon's area, positive when its corners go round clockwise (as a face's do, seen from its front)
        static float Turning(float2[] uvs)
        {
            var sum = 0.0f;
            for (int i = 0; i < uvs.Length; i++)
            {
                var next = uvs[(i + 1) % uvs.Length];
                sum += (uvs[i].y * next.x) - (uvs[i].x * next.y);
            }
            return sum;
        }

        static float Size(float3[] corners)
        {
            var sum = float3.zero;
            for (int i = 0; i < corners.Length; i++)
                sum += math.cross(corners[i] - corners[0], corners[(i + 1) % corners.Length] - corners[0]);
            return math.length(sum);
        }

        [Test]
        public void NoFace_IsMirrored([Values] Shape shape)
        {
            var settings = Make(shape);
            foreach (var face in Faces(settings))
            {
                var scale = Turning(face.cornerUVs) / Size(face.corners);
                if (face.surface < kCaps)
                    Assert.That(scale, Is.EqualTo(1).Within(1e-3f), "its start and end keep the texture's size");
                else
                    Assert.That(scale, Is.GreaterThan(0.1f), $"surface {face.surface}, {string.Join(" ", face.corners)}");
            }
        }

        [Test]
        public void OnItsOutside_TheTexturesUpIsUp([Values] Shape shape)
        {
            var settings = Make(shape);
            var middle = (settings.outerDiameter - settings.tubeWidth) * 0.5f;
            var ring   = settings.isElliptical ? settings.outerDiameterZ / settings.outerDiameter : 1;
            foreach (var face in Faces(settings))
            {
                for (int i = 0; i < face.corners.Length; i++)
                for (int j = 0; j < face.corners.Length; j++)
                {
                    if (face.corners[i].y <= face.corners[j].y + 0.01f ||
                        (face.surface >= kCaps && (math.length(face.corners[i].xz / new float2(1, ring)) < middle || math.length(face.corners[j].xz / new float2(1, ring)) < middle)))
                        continue;
                    Assert.That(face.cornerUVs[i].y, Is.GreaterThan(face.cornerUVs[j].y), $"{face.corners[i]} is above {face.corners[j]}");
                }
            }
        }

        [TestCase(4)]
        [TestCase(2)]
        public void StartingAndEndingElsewhere_LeavesTheTextureWhereItIs(float depth)
        {
            // as many segments to a full ring: the part's 6 are the whole's; with a surface for each side round the tube, a
            // face of the part has the surface of the whole's it is
            var wholeSettings = Elliptical(Torus(0, 360, 8), depth);
            var partSettings  = Elliptical(Torus(45, 270, 8), depth);
            wholeSettings.materialLayout = partSettings.materialLayout = TorusMaterialLayout.PerTubeSide;
            var whole = Faces(wholeSettings);
            var part  = Faces(partSettings);
            var found = 0;
            foreach (var face in part)
            {
                if (face.surface < kCaps)
                    continue;
                foreach (var other in whole)
                {
                    if (other.surface != face.surface || math.distance(other.corners[0], face.corners[0]) > kEpsilon || math.distance(other.corners[2], face.corners[2]) > kEpsilon)
                        continue;
                    found++;
                    for (int i = 0; i < face.corners.Length; i++)
                        Assert.That(math.distance(other.cornerUVs[i], face.cornerUVs[i]), Is.LessThan(1e-3f), $"at {face.corners[i]}");
                }
            }
            Assert.That(found, Is.EqualTo(6 * 8), "every face of the part is one of the whole");
        }

        // The flat mapping tangents, decals and the lightmap use: the same as the corners' where the map is flat, as on
        // the start and end
        [Test]
        public void ASurfacesOwnUVSettings_AreAppliedToTheMap()
        {
            var details = SurfaceDetails.Default;
            details.UV0 = new UVMatrix(new float4(0, 2, 0, 0.25f), new float4(-3, 0, 0, 0.5f));
            var none  = SurfaceDetails.Default;
            none.UV0  = UVMatrix.Identity;
            var plain = Faces(Torus(20, 270), none);
            var own   = Faces(Torus(20, 270), details);
            for (int f = 0; f < plain.Count; f++)
            {
                var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(own[f].plane);
                for (int i = 0; i < plain[f].cornerUVs.Length; i++)
                {
                    var uv       = plain[f].cornerUVs[i];
                    var expected = new float2(2 * uv.y + 0.25f, -3 * uv.x + 0.5f);
                    Assert.That(math.distance(own[f].cornerUVs[i], expected), Is.LessThan(1e-3f));
                    if (own[f].surface >= kCaps)
                        continue;
                    var inPlane = math.transform(toPlane, own[f].corners[i]);
                    var flat    = new float2(math.dot(own[f].uv.U, new float4(inPlane, 1)), math.dot(own[f].uv.V, new float4(inPlane, 1)));
                    Assert.That(math.distance(flat, expected), Is.LessThan(1e-3f), "its flat mapping");
                }
            }
        }

        [Test]
        public void ASurfaceMappedInWorldSpace_KeepsItsMapping()
        {
            var details = SurfaceDetails.Default;
            details.detailFlags |= SurfaceDetailFlags.TextureIsInWorldSpace;
            details.UV0 = new UVMatrix(new float4(2, 0, 0, 0.25f), new float4(0, 3, 0, 0.5f));
            foreach (var face in Faces(Torus(20, 270), details))
            {
                Assert.That(face.uv.U, Is.EqualTo(details.UV0.U));
                Assert.That(face.uv.V, Is.EqualTo(details.UV0.V));
            }
        }
    }
}
