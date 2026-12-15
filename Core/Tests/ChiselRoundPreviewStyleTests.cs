using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While its height is drawn, a rounded generator's preview is its own shape, drawn as its outline is when it's
    // edited
    [TestFixture]
    public class ChiselRoundPreviewStyleTests
    {
        const float kEpsilon = 1e-4f;

        [TestCase(typeof(ChiselCapsulePlacementTool))]
        [TestCase(typeof(ChiselSpherePlacementTool))]
        [TestCase(typeof(ChiselHemispherePlacementTool))]
        [TestCase(typeof(ChiselTorusPlacementTool))]
        [TestCase(typeof(ChiselStadiumPlacementTool))]
        public void WhileItsHeightIsDrawn_ItsShapeIsOutlined(System.Type type)
        {
            var tool = ScriptableObject.CreateInstance(type);
            try
            {
                var bounds   = new Bounds(new Vector3(2, 1.5f, -1), new Vector3(2, 3, 4));
                var renderer = new FakeChiselHandles();
                type.GetMethod("OnPaint").Invoke(tool, new object[] { renderer, bounds });

                Assert.That(renderer.StrokesNotOfAnOutline(), Is.Empty, "not drawn as an outline");
                Assert.That(renderer.cylinders, Is.Empty, "its own shape, not a cylinder");

                var min = bounds.min;
                var max = bounds.max;
                var shapeLines = 0;
                foreach (var (from, to) in renderer.outlines)
                {
                    foreach (var point in new[] { from, to })
                        Assert.That(point.x >= min.x - kEpsilon && point.x <= max.x + kEpsilon &&
                                    point.y >= min.y - kEpsilon && point.y <= max.y + kEpsilon &&
                                    point.z >= min.z - kEpsilon && point.z <= max.z + kEpsilon, Is.True, $"{point} is outside {bounds}");
                    if (from.y > min.y + kEpsilon || to.y > min.y + kEpsilon)
                        shapeLines++;
                }
                Assert.That(shapeLines, Is.GreaterThan(0), "its shape, above its base");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
