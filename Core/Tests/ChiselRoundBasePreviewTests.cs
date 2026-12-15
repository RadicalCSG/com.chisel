using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While its base is drawn, before it has a height, a round generator's preview is its base's outline, as the
    // torus's is: its own outline, lying flat, would be rings and spokes
    [TestFixture]
    public class ChiselRoundBasePreviewTests
    {
        [TestCase(typeof(ChiselRevolvedShapePlacementTool))]
        [TestCase(typeof(ChiselCapsulePlacementTool))]
        [TestCase(typeof(ChiselSpherePlacementTool))]
        [TestCase(typeof(ChiselHemispherePlacementTool))]
        public void WhileItsBaseIsDrawn_ThePreviewIsItsBasesOutline(System.Type type)
        {
            var tool = ScriptableObject.CreateInstance(type);
            try
            {
                var bounds   = new Bounds(new Vector3(2, 0, -1), new Vector3(2, 0, 4));
                var renderer = new FakeChiselHandles();
                type.GetMethod("OnPaint").Invoke(tool, new object[] { renderer, bounds });

                Assert.That(renderer.lines, Is.Empty, "nothing but its base");
                Assert.That(renderer.cylinders.Count, Is.EqualTo(1), "its base's outline");
                Assert.That(renderer.cylinders[0].bounds, Is.EqualTo(bounds), "as drawn");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
