using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // a point clicked, a 2D shape's or a path's, goes on to its next type
    public sealed class ChiselPointTypeCycleTests
    {
        static readonly ControlPointConstraint[] kShapeOrder = { ControlPointConstraint.Straight, ControlPointConstraint.Mirrored, ControlPointConstraint.Broken, ControlPointConstraint.Rounded };

        [Test]
        public void APoint_GoesOnInOrder_AndAfterTheLastToTheFirst()
        {
            var type = ControlPointConstraint.Straight;
            var seen = new ControlPointConstraint[4];
            for (int i = 0; i < seen.Length; i++)
                seen[i] = type = ChiselPointTypeCycle.Next(type, false, ControlPointConstraint.Broken, kShapeOrder);
            Assert.That(seen, Is.EqualTo(new[] { ControlPointConstraint.Mirrored, ControlPointConstraint.Broken, ControlPointConstraint.Rounded, ControlPointConstraint.Straight }));
        }

        [Test]
        public void AnEnd_GoesBetweenStraightAndBroken()
        {
            Assert.That(ChiselPointTypeCycle.Next(ControlPointConstraint.Straight, true, ControlPointConstraint.Broken, kShapeOrder), Is.EqualTo(ControlPointConstraint.Broken));
            Assert.That(ChiselPointTypeCycle.Next(ControlPointConstraint.Broken,   true, ControlPointConstraint.Broken, kShapeOrder), Is.EqualTo(ControlPointConstraint.Straight));
            Assert.That(ChiselPointTypeCycle.Next(ControlPointConstraint.Mirrored, true, ControlPointConstraint.Broken, kShapeOrder), Is.EqualTo(ControlPointConstraint.Straight));
        }

        [Test]
        public void ATypeNotInOrder_GoesOnToBroken()
        {
            var order = new[] { ChiselPathTangentMode.Linear, ChiselPathTangentMode.Mirrored, ChiselPathTangentMode.Broken };
            Assert.That(ChiselPointTypeCycle.Next(ChiselPathTangentMode.AutoSmooth, false, ChiselPathTangentMode.Broken, order), Is.EqualTo(ChiselPathTangentMode.Broken));
        }
    }
}
