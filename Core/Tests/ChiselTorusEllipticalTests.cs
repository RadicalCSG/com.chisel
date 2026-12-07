using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // An elliptical torus has a width and a depth, and a tube with its own width along each: its segments stay convex brushes
    // with flat faces. One that isn't elliptical is round, also when it was saved before it could be elliptical (no depth)
    [TestFixture]
    public class ChiselTorusEllipticalTests
    {
        static ChiselTorus Torus(bool elliptical, float width, float depth)
        {
            var settings = ChiselTorus.DefaultSettings;
            settings.isElliptical       = elliptical;
            settings.outerDiameter      = width;
            settings.outerDiameterZ     = depth;
            settings.tubeWidth          = 0.5f;
            settings.tubeHeight         = 0.5f;
            settings.horizontalSegments = 8;
            return settings;
        }

        [Test]
        public void Elliptical_IsAsWideAndDeepAsItsDiameters()
        {
            var (min, max) = Extents(Of(Torus(true, 4, 2)));
            Assert.That(max.x - min.x, Is.EqualTo(4).Within(kEpsilon), "width");
            Assert.That(max.z - min.z, Is.EqualTo(2).Within(kEpsilon), "depth");
            Assert.That(max.y - min.y, Is.EqualTo(0.5f).Within(kEpsilon), "height");
        }

        [Test]
        public void Elliptical_IsMadeOfConvexBrushesWithFlatFaces([Values(3, 8, 13)] int segments)
        {
            var settings = Torus(true, 4, 1.5f);
            settings.horizontalSegments = segments;
            var brushes = Of(settings);
            Assert.That(brushes.Count, Is.EqualTo(segments), "a brush for each segment");
            AssertConvexAndPlanar(brushes);
        }

        static float Widest(System.Collections.Generic.List<System.Collections.Generic.List<Face>> brushes, int along, bool hole)
        {
            var result = hole ? float.MaxValue : 0;
            foreach (var brush in brushes)
                foreach (var face in brush)
                    foreach (var corner in face.corners)
                    {
                        if (math.abs(corner[2 - along]) < kEpsilon)
                            result = hole ? math.min(result, math.abs(corner[along]) * 2) : math.max(result, math.abs(corner[along]) * 2);
                    }
            return result;
        }

        // with corners on its axes it is exactly as wide there as it is set to
        [Test]
        public void Elliptical_ItsHoleHasItsOwnWidthAndDepth([Values(8, 12, 32)] int segments)
        {
            var settings = Torus(true, 4, 3);
            settings.horizontalSegments = segments;
            settings.tubeWidth          = 0.25f;
            settings.tubeWidthZ         = 0.75f;
            var brushes = Of(settings);
            Assert.That(Widest(brushes, 0, hole: false), Is.EqualTo(4).Within(kEpsilon),    "width");
            Assert.That(Widest(brushes, 2, hole: false), Is.EqualTo(3).Within(kEpsilon),    "depth");
            Assert.That(Widest(brushes, 0, hole: true),  Is.EqualTo(3.5f).Within(kEpsilon), "width of its hole");
            Assert.That(Widest(brushes, 2, hole: true),  Is.EqualTo(1.5f).Within(kEpsilon), "depth of its hole");
        }

        // also where its hole is too narrow for its inner edges to go round it, or closed one way
        [Test]
        public void Elliptical_WithAnyTube_IsMadeOfConvexBrushesWithFlatFaces([Values(3, 4, 5, 8, 13, 64)] int segments, [Values(0, 10)] float startAngle,
                                                                              [Values(360, 200)] float totalAngle, [Values(0.2f, 1.2f, 1.5f)] float tubeZ)
        {
            var settings = Torus(true, 6, 3);
            settings.horizontalSegments = segments;
            settings.startAngle         = startAngle;
            settings.totalAngle         = totalAngle;
            settings.tubeWidthZ         = tubeZ;
            AssertConvexAndPlanar(Of(settings));
        }

        // saved before its tube had a width along z, it keeps its shape: its tube stretched with it
        [Test]
        public void Elliptical_WithoutATubeWidthAlongZ_IsStretched()
        {
            var settings = Torus(true, 4, 2);
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.tubeWidthZ, Is.EqualTo(0.25f).Within(kEpsilon));
        }

        [TestCase(0)]
        [TestCase(1)]
        public void NotElliptical_IsRound(float depth)
        {
            var settings = Torus(false, 4, depth);
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.outerDiameterZ, Is.EqualTo(4), "its depth is its width");
            var (min, max) = Extents(Of(settings));
            Assert.That(max.z - min.z, Is.EqualTo(4).Within(kEpsilon), "depth");
        }
    }
}
