using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While its height is drawn, a rounded generator's preview is drawn as the cylinder's is: its own shape in dotted
    // lines above the dotted outline of its base
    [TestFixture]
    public class ChiselRoundPreviewStyleTests
    {
        const float kEpsilon = 1e-4f;

        [TestCase(typeof(ChiselCapsulePlacementTool))]
        [TestCase(typeof(ChiselSpherePlacementTool))]
        [TestCase(typeof(ChiselHemispherePlacementTool))]
        [TestCase(typeof(ChiselTorusPlacementTool))]
        [TestCase(typeof(ChiselStadiumPlacementTool))]
        public void WhileItsHeightIsDrawn_ItsShapeIsDottedAboveItsBase(System.Type type)
        {
            var tool = ScriptableObject.CreateInstance(type);
            try
            {
                var bounds   = new Bounds(new Vector3(2, 1.5f, -1), new Vector3(2, 3, 4));
                var renderer = new FakeChiselHandles();
                type.GetMethod("OnPaint", new[] { typeof(IChiselHandleRenderer), typeof(Bounds) }).Invoke(tool, new object[] { renderer, bounds });

                Assert.That(renderer.lines, Is.Empty, "no solid lines");
                Assert.That(renderer.cylinders, Is.Empty, "its own shape, not a cylinder");

                var min = bounds.min;
                var max = bounds.max;
                var corners = new[] { new Vector3(min.x, min.y, min.z), new Vector3(max.x, min.y, min.z),
                                      new Vector3(max.x, min.y, max.z), new Vector3(min.x, min.y, max.z) };
                for (int i = 0; i < 4; i++)
                {
                    var from = corners[i];
                    var to   = corners[(i + 1) % 4];
                    Assert.That(renderer.outlines.Exists(line => (Vector3.Distance(line.from, from) < kEpsilon && Vector3.Distance(line.to, to) < kEpsilon) ||
                                                                 (Vector3.Distance(line.from, to) < kEpsilon && Vector3.Distance(line.to, from) < kEpsilon)),
                                Is.True, $"its base's side {from} - {to}");
                }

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
