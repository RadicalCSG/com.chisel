using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While stairs are placed, their base shows which way they go: an arrow up linear stairs, and for spiral stairs where
    // the lowest step is and an arrow round the way they wind, as the stairs that are made go
    [TestFixture]
    public class ChiselStairsDirectionPreviewTests
    {
        const float kEpsilon = 1e-4f;

        // the point most lines end at (an arrow's tip: its shaft and its head) and the points only one line ends at
        static (Vector3 tip, List<Vector3> ends) Tip(List<(Vector3 from, Vector3 to)> lines)
        {
            var points = new List<(Vector3 point, int count)>();
            void Count(Vector3 point)
            {
                for (int i = 0; i < points.Count; i++)
                {
                    if (Vector3.Distance(points[i].point, point) < kEpsilon)
                    {
                        points[i] = (points[i].point, points[i].count + 1);
                        return;
                    }
                }
                points.Add((point, 1));
            }
            foreach (var (from, to) in lines) { Count(from); Count(to); }
            Assert.That(points, Is.Not.Empty, "an arrow is drawn");

            var tip  = points[0];
            var ends = new List<Vector3>();
            foreach (var entry in points)
            {
                if (entry.count > tip.count) tip = entry;
                if (entry.count == 1) ends.Add(entry.point);
            }
            Assert.That(tip.count, Is.GreaterThanOrEqualTo(3), "an arrow's tip");
            return (tip.point, ends);
        }

        [TestCase(0)]
        [TestCase(2)]
        public void LinearStairs_TheArrowOnTheirBaseGoesUpThem(float height)
        {
            var tool = ScriptableObject.CreateInstance<ChiselLinearStairsPlacementTool>();
            try
            {
                var bounds   = new Bounds(new Vector3(2, height * 0.5f, -1), new Vector3(2, height, 4));
                var renderer = new FakeChiselHandles();
                tool.OnPaint(renderer, bounds);

                foreach (var (from, to) in renderer.outlines)
                    foreach (var point in new[] { from, to })
                        Assert.That(point.y, Is.EqualTo(bounds.min.y).Within(kEpsilon), "on its base");
                var (tip, ends) = Tip(renderer.outlines);
                Assert.That(ends.Count, Is.GreaterThanOrEqualTo(1), "its tail");

                // the stairs made in a box as high as it is deep: their top is at the side the arrow points to
                var built = new Bounds(bounds.center, new Vector3(2, 4, 4));
                var definition = new ChiselLinearStairsDefinition();
                tool.OnUpdate(ref definition, built);
                var brushes = GeneratedBrushes.Of(definition.settings);
                float topZ = 0; int topCount = 0;
                var (_, max) = GeneratedBrushes.Extents(brushes);
                foreach (var brush in brushes)
                    foreach (var face in brush)
                        foreach (var corner in face.corners)
                            if (math.abs(corner.y - max.y) < kEpsilon) { topZ += corner.z; topCount++; }
                topZ /= topCount;

                var climb = math.sign(topZ - bounds.center.z);
                Assert.That(climb, Is.Not.Zero, "the stairs climb along their depth");
                foreach (var tail in ends)
                    Assert.That(math.sign(tip.z - tail.z), Is.EqualTo(climb), $"the arrow from {tail} to {tip} goes up the stairs");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }

        [Test]
        public void SpiralStairs_TheirBaseShowsTheLowestStepAndTheWayTheyWind([Values(0f, 2f)] float height,
                                                                             [Values(SpiralStairsWinding.Clockwise, SpiralStairsWinding.Counterclockwise)] SpiralStairsWinding winding)
        {
            var tool = ScriptableObject.CreateInstance<ChiselSpiralStairsPlacementTool>();
            try
            {
                tool.winding = winding;
                var bounds   = new Bounds(new Vector3(2, height * 0.5f, -1), new Vector3(4, height, 4));
                var center   = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                var renderer = new FakeChiselHandles();
                tool.OnPaint(renderer, bounds);

                foreach (var (from, to) in renderer.outlines)
                    foreach (var point in new[] { from, to })
                        Assert.That(point.y, Is.EqualTo(bounds.min.y).Within(kEpsilon), "on its base");
                var start = renderer.outlines.Find(line => Vector3.Distance(line.from, center) < kEpsilon || Vector3.Distance(line.to, center) < kEpsilon);
                Assert.That(start.from != start.to, Is.True, "a line from its middle to its lowest step");
                var startPoint = Vector3.Distance(start.from, center) < kEpsilon ? start.to : start.from;
                var (tip, _) = Tip(renderer.outlines);

                // the stairs made in a box as high as their steps go round: the lowest step, and the one above it
                var built = new Bounds(new Vector3(0, 1, 0), new Vector3(4, 2, 4));
                var definition = new ChiselSpiralStairsDefinition();
                definition.Reset();
                tool.OnCreate(ref definition);
                tool.OnUpdate(ref definition, built);
                var brushes = GeneratedBrushes.Of(definition.settings);
                var steps   = new List<(float top, float2 middle)>();
                foreach (var brush in brushes)
                {
                    float top = float.MinValue; var middle = float2.zero; int count = 0;
                    foreach (var face in brush)
                        foreach (var corner in face.corners) { top = math.max(top, corner.y); middle += corner.xz; count++; }
                    steps.Add((top, middle / count));
                }
                steps.Sort((a, b) => a.top.CompareTo(b.top));
                var lowest = steps[0].middle;
                // a step is more than one brush (its riser and its tread): the next step is a step higher
                var next   = steps.Find(step => step.top > steps[0].top + definition.settings.stepHeight * 0.5f).middle;

                var startDirection = math.normalize(new float2(startPoint.x - center.x, startPoint.z - center.z));
                Assert.That(definition.settings.winding, Is.EqualTo(winding), "the stairs made wind as chosen");
                var anglePerStep   = math.abs(math.radians(definition.settings.AnglePerStep));
                var toLowest       = math.acos(math.clamp(math.dot(startDirection, math.normalize(lowest)), -1, 1));
                Assert.That(toLowest, Is.LessThanOrEqualTo(anglePerStep + kEpsilon), "it starts at the lowest step");

                static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;
                var turning   = math.sign(Cross(lowest, next));
                var tipOffset = new float2(tip.x - center.x, tip.z - center.z);
                Assert.That(turning, Is.Not.Zero, "the stairs wind");
                Assert.That(math.sign(Cross(startDirection, tipOffset)), Is.EqualTo(turning), $"the arrow winds as the stairs do: from {startDirection} to {tipOffset}, steps at {lowest} then {next}");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
