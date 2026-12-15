using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // A value changed and set back gives the same stairs back, also when it passed through values the others had to
    // give way to on the way (as dragging a value in the inspector does, each step of it validated)
    [TestFixture]
    public class ChiselStairsSetBackTests
    {
        const int kStepsOfADrag = 40;

        static IEnumerable<float> Drag(float from, float to)
        {
            for (int i = 0; i < kStepsOfADrag; i++)
                yield return math.lerp(from, to, i / (float)kStepsOfADrag);
            // lerp can end a rounding error away from it
            yield return to;
        }

        static void AssertSameBrushes(List<List<GeneratedBrushes.Face>> expected, List<List<GeneratedBrushes.Face>> actual)
        {
            Assert.That(actual.Count, Is.EqualTo(expected.Count), "brushes");
            for (int b = 0; b < expected.Count; b++)
            {
                Assert.That(actual[b].Count, Is.EqualTo(expected[b].Count), $"faces of brush {b}");
                for (int f = 0; f < expected[b].Count; f++)
                {
                    var expectedCorners = expected[b][f].corners;
                    var actualCorners   = actual[b][f].corners;
                    Assert.That(actualCorners.Length, Is.EqualTo(expectedCorners.Length), $"corners of face {f} of brush {b}");
                    for (int c = 0; c < expectedCorners.Length; c++)
                        Assert.That(math.distance(actualCorners[c], expectedCorners[c]), Is.LessThan(GeneratedBrushes.kEpsilon), $"corner {c} of face {f} of brush {b}");
                }
            }
        }

        static ChiselLinearStairs Linear()
        {
            var stairs = ChiselLinearStairs.DefaultSettings;
            stairs.bounds     = new MinMaxAABB { Min = float3.zero, Max = new float3(1, 1, 1) };
            stairs.stepHeight = 0.2f;
            stairs.stepDepth  = 0.2f;
            Assert.That(stairs.Validate(), Is.True);
            return stairs;
        }

        static void Set(ref ChiselLinearStairs stairs, string value, float to)
        {
            switch (value)
            {
                case "stepDepth":  stairs.stepDepth  = to; break;
                case "stepHeight": stairs.stepHeight = to; break;
                case "depth":      stairs.Depth      = to; break;
                case "height":     stairs.Height     = to; break;
                default: Assert.Fail(value); break;
            }
        }

        [TestCase("stepDepth",  0.2f, 0.6f)]
        [TestCase("stepHeight", 0.2f, 0.35f)]
        [TestCase("stepHeight", 0.2f, 0.05f)]
        [TestCase("depth",      1f,   0.3f)]
        [TestCase("height",     1f,   3f)]
        public void LinearStairs_ValueSetBack_GiveTheSameStairs(string value, float start, float through)
        {
            var stairs  = Linear();
            var before  = stairs;
            var brushes = GeneratedBrushes.Of(before);
            foreach (var to in Drag(start, through)) { Set(ref stairs, value, to); stairs.Validate(); }
            foreach (var to in Drag(through, start)) { Set(ref stairs, value, to); stairs.Validate(); }

            Assert.That(stairs.plateauHeight, Is.EqualTo(before.plateauHeight), "the base height set");
            Assert.That(stairs.stepDepth,     Is.EqualTo(before.stepDepth),     "the step depth set");
            Assert.That(stairs.StepCount,     Is.EqualTo(5),                    "the steps");
            AssertSameBrushes(brushes, GeneratedBrushes.Of(stairs));
        }

        [Test]
        public void PathedStairs_ValueSetBack_GiveTheSameStairs()
        {
            var stairs = ChiselPathedStairs.DefaultSettings;
            stairs.stairs = Linear();
            var before = stairs.stairs;
            foreach (var to in Drag(0.2f, 0.6f)) { stairs.stairs.stepDepth = to; stairs.Validate(); }
            foreach (var to in Drag(0.6f, 0.2f)) { stairs.stairs.stepDepth = to; stairs.Validate(); }

            Assert.That(stairs.stairs.plateauHeight, Is.EqualTo(before.plateauHeight), "the base height set");
            Assert.That(stairs.stairs.StepCount,     Is.EqualTo(5),                    "the steps");
        }

        // The values the stairs are built with still fit together, however the values set don't
        [Test]
        public void LinearStairs_TallerThanTheirStepsFit_AreBuiltOnABase()
        {
            var stairs = Linear();
            stairs.stepDepth = 0.6f;
            stairs.Validate();
            var built = stairs.AsBuilt;
            Assert.That(stairs.plateauHeight, Is.Zero, "the base height set");
            Assert.That(built.plateauHeight,  Is.EqualTo(0.8f).Within(1e-4f), "the base built");
            Assert.That(stairs.StepCount,     Is.EqualTo(1));
            Assert.That(built.StepCount,      Is.EqualTo(1), "built twice over, the same");
            Assert.That(built.AsBuilt.plateauHeight, Is.EqualTo(built.plateauHeight), "built twice over, the same base");
        }

        static void Set(ref ChiselSpiralStairs stairs, string value, float to)
        {
            switch (value)
            {
                case "outerDiameter": stairs.outerDiameter = to; break;
                case "innerDiameter": stairs.innerDiameter = to; break;
                case "stepHeight":    stairs.stepHeight    = to; break;
                default: Assert.Fail(value); break;
            }
        }

        [TestCase("outerDiameter", 2f,   0.5f)]
        [TestCase("innerDiameter", 1f,   0.2f)]
        [TestCase("stepHeight",    0.2f, 0.02f)]
        [TestCase("stepHeight",    0.2f, 2f)]
        public void SpiralStairs_ValueSetBack_GiveTheSameStairs(string value, float start, float through)
        {
            var stairs = ChiselSpiralStairs.DefaultSettings;
            stairs.innerDiameter   = 1;
            stairs.treadHeight     = 0.05f;
            stairs.centerType      = SpiralStairsCenterType.Hollow;
            stairs.columnThickness = 0.3f;
            Assert.That(stairs.Validate(), Is.True);
            var before  = stairs;
            var brushes = GeneratedBrushes.Of(before);
            foreach (var to in Drag(start, through)) { Set(ref stairs, value, to); stairs.Validate(); }
            foreach (var to in Drag(through, start)) { Set(ref stairs, value, to); stairs.Validate(); }

            Assert.That(stairs.innerDiameter,   Is.EqualTo(before.innerDiameter),   "the inner diameter set");
            Assert.That(stairs.outerDiameter,   Is.EqualTo(before.outerDiameter),   "the outer diameter set");
            Assert.That(stairs.treadHeight,     Is.EqualTo(before.treadHeight),     "the tread thickness set");
            Assert.That(stairs.columnThickness, Is.EqualTo(before.columnThickness), "the column thickness set");
            Assert.That(stairs.height,          Is.EqualTo(before.height),          "the height set");
            AssertSameBrushes(brushes, GeneratedBrushes.Of(stairs));
        }

        [Test]
        public void SpiralStairs_ValuesThatDontFit_AreBuiltToFit()
        {
            var stairs = ChiselSpiralStairs.DefaultSettings;
            stairs.outerDiameter   = 1;
            stairs.innerDiameter   = 1.5f;
            stairs.stepHeight      = 0.2f;
            stairs.treadHeight     = 0.5f;
            stairs.height          = 0.1f;
            stairs.columnThickness = 2;
            Assert.That(stairs.Validate(), Is.True);
            var built = stairs.AsBuilt;
            Assert.That(stairs.innerDiameter,  Is.EqualTo(1.5f), "the inner diameter set");
            Assert.That(built.innerDiameter,   Is.EqualTo(1 - ChiselSpiralStairs.kMinStairsDepth).Within(1e-5f), "inside the outer one");
            Assert.That(built.treadHeight,     Is.EqualTo(0.2f), "no thicker than a step");
            Assert.That(built.height,          Is.EqualTo(0.2f), "at least a step");
            Assert.That(built.columnThickness, Is.EqualTo(built.innerDiameter * 0.5f).Within(1e-5f), "no thicker than the column is wide");
        }
    }
}
