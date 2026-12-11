using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // Few steps over a large turn are wide ones, up to a whole turn each: they fill all of the turn out to the round
    // outside, and their texture runs on over all of a step
    [TestFixture]
    public class ChiselSpiralStairsWideStepTests
    {
        const float kStepHeight = 0.2f;

        static ChiselSpiralStairs Stairs(float turn, int steps, StairsRiserType riserType, SpiralStairsWinding winding)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.outerDiameter = 4;
            settings.outerSegments = 8;
            settings.startAngle    = 30;
            settings.rotation      = turn;
            settings.stepHeight    = kStepHeight;
            settings.height        = kStepHeight * steps;
            settings.riserType     = riserType;
            settings.winding       = winding;
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.StepCount, Is.EqualTo(steps));
            return settings;
        }

        static bool Inside(List<GeneratedBrushes.Face> brush, float3 point)
        {
            foreach (var face in brush)
            {
                if (math.dot(face.plane, new float4(point, 1)) > 1e-4f)
                    return false;
            }
            return true;
        }

        // the brushes of a part
        static List<List<GeneratedBrushes.Face>> Pieces(ChiselSpiralStairs settings, ChiselSpiralStairs.Part part)
        {
            var brushes = GeneratedBrushes.Of(settings);
            var pieces  = new List<List<GeneratedBrushes.Face>>();
            for (int b = 0; b < brushes.Count; b++)
            {
                if (settings.GetPartRole(b) == (int)part)
                    pieces.Add(brushes[b]);
            }
            return pieces;
        }

        static void AssertFilled(ChiselSpiralStairs settings, ChiselSpiralStairs.Part part, float belowTop)
        {
            var pieces   = Pieces(settings, part);
            var perStep  = math.radians(settings.AnglePerStep);
            var corner   = settings.outerDiameter * 0.5f;
            var segment  = 2 * math.PI / settings.outerSegments;
            for (int step = 0; step < settings.StepCount; step++)
            {
                for (var part01 = 0.025f; part01 < 0.97f; part01 += 0.025f)
                {
                    var angle   = math.radians(settings.startAngle) + (step + part01) * perStep;
                    // out to the straight sides of the cylinder that trims the steps, its corners half a side off the axes
                    var fromMiddle = math.abs(math.frac(angle / segment) - 0.5f) * segment;
                    var outside    = corner * math.cos(segment * 0.5f) / math.cos(segment * 0.5f - fromMiddle);
                    foreach (var radius in new[] { 0.3f, 1.0f, outside * 0.8f, outside * 0.999f })
                    {
                        var point = new float3(math.sin(angle) * radius, settings.origin.y + (step + 1) * kStepHeight - belowTop, math.cos(angle) * radius);
                        Assert.That(pieces.Exists(piece => Inside(piece, point)), Is.True,
                                    $"a hole in step {step}, {math.degrees(part01 * perStep)} degrees into it, {radius} from the middle");
                    }
                }
            }
        }

        static readonly object[] kTurns =
        {
            new object[] { 270f, 1 }, new object[] { 270f, 2 }, new object[] { 90f, 1 }, new object[] { 180f, 1 },
            new object[] { 360f, 1 }, new object[] { 720f, 1 }, new object[] { 720f, 4 }, new object[] { 270f, 19 }
        };

        [TestCaseSource(nameof(kTurns))]
        public void TheTreads_HaveNoHoles(float turn, int steps)
        {
            foreach (var winding in new[] { SpiralStairsWinding.Clockwise, SpiralStairsWinding.Counterclockwise })
                AssertFilled(Stairs(turn, steps, StairsRiserType.ThickRiser, winding), ChiselSpiralStairs.Part.Tread, 0.01f);
        }

        [TestCaseSource(nameof(kTurns))]
        public void WhatIsUnderTheTreads_HasNoHoles(float turn, int steps)
        {
            foreach (var winding in new[] { SpiralStairsWinding.Clockwise, SpiralStairsWinding.Counterclockwise })
            {
                foreach (var riserType in new[] { StairsRiserType.ThickRiser, StairsRiserType.FillDown, StairsRiserType.Smooth })
                {
                    // the sloped underside is thinnest at the step's back
                    AssertFilled(Stairs(turn, steps, riserType, winding), ChiselSpiralStairs.Part.Step, 0.021f);
                    // standing on a base
                    var raised = Stairs(turn, steps, riserType, winding);
                    raised.origin.y = 1;
                    AssertFilled(raised, ChiselSpiralStairs.Part.Step, 0.021f);
                }
            }
        }

        // every brush is convex, whatever is built
        [TestCaseSource(nameof(kTurns))]
        public void EveryBrush_IsConvex(float turn, int steps)
        {
            foreach (var riserType in new[] { StairsRiserType.None, StairsRiserType.ThinRiser, StairsRiserType.ThickRiser, StairsRiserType.FillDown, StairsRiserType.Smooth })
            {
                foreach (var height in new[] { 0f, 1f })
                {
                    foreach (var rails in new[] { StairsSideType.None, StairsSideType.DownAndUp })
                    {
                        var settings = Stairs(turn, steps, riserType, SpiralStairsWinding.Clockwise);
                        settings.origin.y  = height;
                        settings.outerSide = rails;
                        settings.innerSide = rails;
                        var brushes = GeneratedBrushes.Of(settings);
                        for (int b = 0; b < brushes.Count; b++)
                        {
                            foreach (var face in brushes[b])
                            {
                                foreach (var other in brushes[b])
                                {
                                    foreach (var point in other.corners)
                                        Assert.That(math.dot(face.plane, new float4(point, 1)), Is.LessThan(1e-3f), $"brush {b} of {riserType} stairs, raised {height}, rails {rails}");
                                }
                            }
                        }
                    }
                }
            }
        }

        static float2 TextureAt(GeneratedBrushes.Face face, float3 point)
        {
            var inPlane = math.mul(MathExtensions.GenerateLocalToPlaneSpaceMatrix(face.plane), new float4(point, 1));
            inPlane.w = 1;
            return new float2(math.dot(face.uv.U, inPlane), math.dot(face.uv.V, inPlane));
        }

        // without a seam where the pieces of a step meet
        [TestCase(270f, 1, ChiselSpiralStairs.Part.Tread)]
        [TestCase(270f, 2, ChiselSpiralStairs.Part.Tread)]
        [TestCase(270f, 2, ChiselSpiralStairs.Part.Step)]
        public void TheTopOfAStep_HasOneTexture(float turn, int steps, ChiselSpiralStairs.Part part)
        {
            foreach (var winding in new[] { SpiralStairsWinding.Clockwise, SpiralStairsWinding.Counterclockwise })
            {
                var settings = Stairs(turn, steps, StairsRiserType.ThickRiser, winding);
                if (part == ChiselSpiralStairs.Part.Step)
                    settings.nosingDepth = 0;   // no treads: the steps' own tops
                var pieces = Pieces(settings, part);
                var at     = new float3(0.4f, 0, 0.7f);
                for (int step = 0; step < steps; step++)
                {
                    float2? texture = null;
                    var count = 0;
                    for (int p = step * (pieces.Count / steps); p < (step + 1) * (pieces.Count / steps); p++)
                    {
                        foreach (var face in pieces[p])
                        {
                            if (face.plane.y < 0.9f)
                                continue;
                            var found = TextureAt(face, new float3(at.x, -face.plane.w / face.plane.y, at.z));
                            texture ??= found;
                            count++;
                            Assert.That(math.distance(texture.Value, found), Is.LessThan(1e-3f), $"step {step}, piece {p}");
                        }
                    }
                    Assert.That(count, Is.GreaterThan(1), "the step is in one piece");
                }
            }
        }
    }
}
