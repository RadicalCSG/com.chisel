using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While its base is drawn, before it has a height, the stadium's preview is the outline of the stadium that will be
    // made, straight sides and half round ends in the drawn box, drawn as the box and the cylinder are
    [TestFixture]
    public class ChiselStadiumBasePreviewTests
    {
        const float kEpsilon = 1e-4f;

        static FakeChiselHandles Paint(ChiselStadiumPlacementTool tool, Bounds bounds)
        {
            var renderer = new FakeChiselHandles();
            tool.OnPaint(renderer, bounds);
            return renderer;
        }

        [Test]
        public void WhileItsBaseIsDrawn_ThePreviewIsTheStadiumsOutline()
        {
            var tool = ScriptableObject.CreateInstance<ChiselStadiumPlacementTool>();
            try
            {
                var bounds   = new Bounds(new Vector3(2, 0, -1), new Vector3(2, 0, 6));
                var renderer = Paint(tool, bounds);

                Assert.That(renderer.lines, Is.Empty, "drawn as the other previews are");
                var outline = renderer.ShapeOutlines(bounds);
                Assert.That(renderer.outlines.Count - outline.Count, Is.EqualTo(4), "in its base's outline");
                var definition = new ChiselStadiumDefinition();
                definition.settings = ChiselStadium.DefaultSettings;
                tool.OnCreate(ref definition);
                tool.OnUpdate(ref definition, bounds);
                Assert.That(outline.Count, Is.EqualTo(definition.settings.Sides), "one line for each of its sides");

                var min = new Vector3(float.MaxValue, float.MaxValue, float.MaxValue);
                var max = new Vector3(float.MinValue, float.MinValue, float.MinValue);
                for (int i = 0; i < outline.Count; i++)
                {
                    var (from, _) = outline[i];
                    Assert.That(Vector3.Distance(from, outline[(i + outline.Count - 1) % outline.Count].to), Is.LessThan(kEpsilon), "a closed loop");
                    min = Vector3.Min(min, from);
                    max = Vector3.Max(max, from);
                }
                Assert.That(Vector3.Distance(min, bounds.min), Is.LessThan(kEpsilon), "in the drawn box");
                Assert.That(Vector3.Distance(max, bounds.max), Is.LessThan(kEpsilon), "filling the drawn box");

                // its ends are half circles: the middle of each end is on the box, its corners are not
                var hasEnd = new bool[2];
                foreach (var (from, _) in outline)
                {
                    Assert.That(Mathf.Abs(from.x - bounds.min.x) < kEpsilon && Mathf.Abs(from.z - bounds.min.z) < kEpsilon, Is.False, "no corner");
                    Assert.That(Mathf.Abs(from.x - bounds.max.x) < kEpsilon && Mathf.Abs(from.z - bounds.max.z) < kEpsilon, Is.False, "no corner");
                    if (Mathf.Abs(from.x - bounds.center.x) < kEpsilon && Mathf.Abs(from.z - bounds.min.z) < kEpsilon) hasEnd[0] = true;
                    if (Mathf.Abs(from.x - bounds.center.x) < kEpsilon && Mathf.Abs(from.z - bounds.max.z) < kEpsilon) hasEnd[1] = true;
                }
                Assert.That(hasEnd, Is.All.True, "round ends");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }

        // drawn as a line, or not drawn yet, it is the line or the point, not what was drawn before it
        [TestCase(0, 6)]
        [TestCase(2, 0)]
        [TestCase(0, 0)]
        public void DrawnWithoutAnArea_ThePreviewStaysInItsBox(float width, float length)
        {
            var tool = ScriptableObject.CreateInstance<ChiselStadiumPlacementTool>();
            try
            {
                Paint(tool, new Bounds(new Vector3(2, 0, -1), new Vector3(4, 0, 8)));
                var bounds   = new Bounds(new Vector3(2, 0, -1), new Vector3(width, 0, length));
                var renderer = Paint(tool, bounds);
                foreach (var (from, to) in renderer.outlines)
                {
                    foreach (var point in new[] { from, to })
                        Assert.That(point.x >= bounds.min.x - kEpsilon && point.x <= bounds.max.x + kEpsilon &&
                                    point.z >= bounds.min.z - kEpsilon && point.z <= bounds.max.z + kEpsilon, Is.True, $"{point} is outside {bounds}");
                }
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
