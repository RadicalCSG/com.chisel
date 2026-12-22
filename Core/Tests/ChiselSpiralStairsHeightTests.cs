using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // Spiral stairs always go up from where they start: at least a step
    [TestFixture]
    public class ChiselSpiralStairsHeightTests
    {
        [TestCase(-4f,   0.2f)]
        [TestCase(0f,    0.2f)]
        [TestCase(0.1f,  0.2f)]
        [TestCase(4f,    4f)]
        public void TheirHeight_IsAtLeastAStep(float height, float expected)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.stepHeight = 0.2f;
            settings.height     = height;
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.AsBuilt.height, Is.EqualTo(expected));
        }

        // a step has a height, however little
        [TestCase(-1f,    0.01f)]
        [TestCase(0f,     0.01f)]
        [TestCase(0.005f, 0.01f)]
        [TestCase(0.2f,   0.2f)]
        public void AStepsHeight_IsAtLeastACentimeter(float stepHeight, float expected)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.stepHeight = stepHeight;
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.stepHeight, Is.EqualTo(expected));
        }
    }
}
