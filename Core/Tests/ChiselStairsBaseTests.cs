using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // The base under the lowest step is as deep as that step's riser: thin under a thin riser, a whole step under a
    // thick one. A wall below the steps is as deep as it beside it
    [TestFixture]
    public class ChiselStairsBaseTests
    {
        const float kStepDepth = 0.3f;

        static ChiselLinearStairs Stairs(StairsRiserType riserType, float riserDepth, StairsSideType sides = StairsSideType.None)
        {
            var stairs = ChiselLinearStairs.DefaultSettings;
            stairs.bounds        = new MinMaxAABB { Min = new float3(-1.5f, 0, 0), Max = new float3(1.5f, 1, 3) };
            stairs.stepHeight    = 0.2f;
            stairs.stepDepth     = kStepDepth;
            stairs.plateauHeight = 0.4f;
            stairs.riserType     = riserType;
            stairs.riserDepth    = riserDepth;
            stairs.leftSide      = sides;
            stairs.rightSide     = sides;
            Assert.That(stairs.Validate(), Is.True);
            return stairs;
        }

        // how deep a part is on the floor: from its front to the back of its corners on the floor
        static float DepthOnTheFloor(ChiselLinearStairs stairs, ChiselLinearStairs.Part part)
        {
            var brushes = GeneratedBrushes.Of(stairs);
            float minZ = float.PositiveInfinity, maxZ = float.NegativeInfinity;
            for (int b = 0; b < brushes.Count; b++)
            {
                if (stairs.GetPartRole(b) != (int)part)
                    continue;
                foreach (var face in brushes[b])
                    foreach (var corner in face.corners)
                    {
                        if (math.abs(corner.y - stairs.bounds.Min.y) > 1e-4f)
                            continue;
                        minZ = math.min(minZ, corner.z);
                        maxZ = math.max(maxZ, corner.z);
                    }
            }
            Assert.That(maxZ, Is.GreaterThan(minZ), $"a {part} on the floor");
            return maxZ - minZ;
        }

        static float BaseDepth(ChiselLinearStairs stairs) => DepthOnTheFloor(stairs, ChiselLinearStairs.Part.Base);

        [TestCase(0.05f)]
        [TestCase(0.1f)]
        public void UnderAThinRiser_TheBase_IsAsThinAsIt(float riserDepth)
        {
            Assert.That(BaseDepth(Stairs(StairsRiserType.ThinRiser, riserDepth)), Is.EqualTo(riserDepth).Within(1e-4f));
        }

        [Test]
        public void UnderAThickRiser_TheBase_IsAWholeStepDeep()
        {
            Assert.That(BaseDepth(Stairs(StairsRiserType.ThickRiser, 0.05f)), Is.EqualTo(kStepDepth).Within(1e-4f));
        }

        [TestCase(StairsRiserType.ThinRiser,  StairsSideType.Down)]
        [TestCase(StairsRiserType.ThickRiser, StairsSideType.Down)]
        [TestCase(StairsRiserType.ThinRiser,  StairsSideType.DownAndUp)]
        [TestCase(StairsRiserType.ThickRiser, StairsSideType.DownAndUp)]
        public void TheWallBesideTheBase_IsAsDeepAsTheBase(StairsRiserType riserType, StairsSideType sides)
        {
            var stairs = Stairs(riserType, 0.05f, sides);
            var baseDepth = BaseDepth(stairs);
            Assert.That(DepthOnTheFloor(stairs, ChiselLinearStairs.Part.LeftSide),  Is.EqualTo(baseDepth).Within(1e-4f), "left");
            Assert.That(DepthOnTheFloor(stairs, ChiselLinearStairs.Part.RightSide), Is.EqualTo(baseDepth).Within(1e-4f), "right");
        }
    }
}
