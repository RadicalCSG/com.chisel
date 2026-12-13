using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // A step's tread is part of the step: steps lower than a tread is thick stay on the floor, whatever their riser
    [TestFixture]
    public class ChiselSpiralStairsTreadTests
    {
        [Test]
        public void ThinSteps_StayAboveTheFloor([Values(0.01f, 0.02f, 0.05f)] float stepHeight,
                                                [Values] StairsRiserType riserType)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.stepHeight  = stepHeight;
            settings.treadHeight = 0.05f;
            settings.height      = stepHeight * 4;
            settings.riserType   = riserType;
            var brushes = GeneratedBrushes.Of(settings);
            GeneratedBrushes.AssertConvexAndPlanar(brushes);
            var (min, max) = GeneratedBrushes.Extents(brushes);
            Assert.That(min.y, Is.GreaterThanOrEqualTo(-1e-5f), "lowest corner");
            Assert.That(max.y, Is.EqualTo(stepHeight * 4).Within(1e-4f), "highest corner");
        }

        [TestCase(0.05f, 0.2f,  0.05f)]
        [TestCase(0.2f,  0.05f, 0.05f)]
        [TestCase(-1f,   0.2f,  0f)]
        public void ATread_IsNoThickerThanItsStep(float treadHeight, float stepHeight, float expected)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.stepHeight  = stepHeight;
            settings.treadHeight = treadHeight;
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.treadHeight, Is.EqualTo(expected));
        }
    }
}
