using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // An elliptical torus is a round one stretched along z to its depth: each of its segments stays a convex brush with
    // flat faces. One that isn't elliptical is round, also when it was saved before it could be elliptical (no depth)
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
