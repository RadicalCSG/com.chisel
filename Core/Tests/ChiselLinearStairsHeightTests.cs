using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Stairs always go up from their bottom: a height below it is the smallest height there is, their top just above
    // the bottom, which stays where it is
    [TestFixture]
    public class ChiselLinearStairsHeightTests
    {
        [TestCase(-5.4f)]
        [TestCase(-0.001f)]
        [TestCase(0f)]
        public void LinearStairs_HeightBelowTheBottom_IsTheSmallestHeight(float top)
        {
            var stairs = ChiselLinearStairs.DefaultSettings;
            stairs.bounds = new MinMaxAABB { Min = new float3(-1.5f, 0, -2), Max = new float3(1.5f, top, 4) };
            Assert.That(stairs.Validate(), Is.True);
            Assert.That(stairs.bounds.Min.y, Is.EqualTo(0), "the bottom");
            Assert.That(stairs.bounds.Max.y, Is.EqualTo(ChiselGeneratorLimits.kMinSize), "the top");
        }

        [Test]
        public void PathedStairs_HeightBelowTheBottom_IsTheSmallestHeight()
        {
            var stairs = ChiselPathedStairs.DefaultSettings;
            stairs.stairs.bounds = new MinMaxAABB { Min = new float3(-1.5f, 0, -2), Max = new float3(1.5f, -5.4f, 4) };
            Assert.That(stairs.Validate(), Is.True);
            Assert.That(stairs.stairs.bounds.Min.y, Is.EqualTo(0), "the bottom");
            Assert.That(stairs.stairs.bounds.Max.y, Is.EqualTo(ChiselGeneratorLimits.kMinSize), "the top");
        }

        // a negative width or depth stays as set
        [Test]
        public void LinearStairs_NegativeWidthAndDepth_Stay()
        {
            var stairs = ChiselLinearStairs.DefaultSettings;
            stairs.bounds = new MinMaxAABB { Min = new float3(1.5f, 0, 4), Max = new float3(-1.5f, 1, -2) };
            Assert.That(stairs.Validate(), Is.True);
            Assert.That(stairs.bounds.Max.x, Is.EqualTo(-1.5f));
            Assert.That(stairs.bounds.Max.z, Is.EqualTo(-2f));
        }
    }
}
