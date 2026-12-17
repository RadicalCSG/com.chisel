using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Two points of the path of pathed stairs in the same place have no part of the stairs between them
    [TestFixture]
    public class ChiselPathedStairsSamePointTests
    {
        static ChiselPathedStairsDefinition Stairs(bool closed, params CurveControlPoint2D[] points)
        {
            var definition = new ChiselPathedStairsDefinition();
            definition.Reset();
            definition.shape = new Curve2D(closed, points);
            definition.settings.cornerSide       = StairsSideType.DownAndUp;
            definition.settings.stairs.leftSide  = StairsSideType.Up;
            definition.settings.stairs.rightSide = StairsSideType.Down;
            Assert.That(definition.Validate(), Is.True);
            return definition;
        }

        static List<List<GeneratedBrushes.Face>> BrushesOf(ChiselPathedStairsDefinition definition)
        {
            return GeneratedBrushes.Of(definition.GetBranchGenerator());
        }

        static void AssertFinite(List<List<GeneratedBrushes.Face>> brushes)
        {
            foreach (var brush in brushes)
                foreach (var face in brush)
                    foreach (var corner in face.corners)
                        Assert.That(math.all(math.isfinite(corner)), Is.True, "a corner without a place");
        }

        static void AssertSame(List<List<GeneratedBrushes.Face>> brushes, List<List<GeneratedBrushes.Face>> expected, float tolerance)
        {
            Assert.That(expected, Is.Not.Empty);
            AssertFinite(brushes);
            Assert.That(brushes.Count, Is.EqualTo(expected.Count), "brushes");
            for (int b = 0; b < brushes.Count; b++)
            {
                Assert.That(brushes[b].Count, Is.EqualTo(expected[b].Count), $"faces of brush {b}");
                for (int f = 0; f < brushes[b].Count; f++)
                {
                    var corners = brushes[b][f].corners;
                    var others  = expected[b][f].corners;
                    Assert.That(corners.Length, Is.EqualTo(others.Length), $"corners of face {f} of brush {b}");
                    for (int c = 0; c < corners.Length; c++)
                        Assert.That(math.distance(corners[c], others[c]), Is.LessThan(tolerance), $"corner {c} of face {f} of brush {b}");
                }
            }
        }

        static CurveControlPoint2D P(float x, float y) => new(x, y);

        [Test]
        public void APointOnTheOneBeforeIt_ChangesNothing([Values(0, 1, 2, 3)] int doubled, [Values] bool closed, [Values(1, 2)] int times)
        {
            var points = new List<CurveControlPoint2D> { P(-4, 0), P(0, 0), P(0, 5), P(-4, 5) };
            var once   = BrushesOf(Stairs(closed, points.ToArray()));
            for (int i = 0; i < times; i++)
                points.Insert(doubled, points[doubled]);
            AssertSame(BrushesOf(Stairs(closed, points.ToArray())), once, 1e-6f);
        }

        [Test]
        public void APointNextToTheOneBeforeIt_StillMakesStairs([Values(1e-7f, 1e-6f, 1e-5f, 1e-4f, 1e-3f, 1e-2f)] float apart, [Values] bool closed)
        {
            AssertFinite(BrushesOf(Stairs(closed, P(-4, 0), P(0, 0), P(0, apart), P(0, 5), P(-4, 5))));
        }

        [Test]
        public void APointOnTheEndOfACurve_ChangesNothing()
        {
            CurveControlPoint2D Curved(float x, float y) => new(x, y) { tangent2 = new Vector2(2, 0), constraint2 = ControlPointConstraint.Mirrored };
            var end  = new CurveControlPoint2D(2, 2) { tangent1 = new Vector2(0, -2), constraint1 = ControlPointConstraint.Mirrored };
            var once = BrushesOf(Stairs(false, Curved(0, 0), end, P(2, 6)));
            AssertSame(BrushesOf(Stairs(false, Curved(0, 0), end, P(2, 2), P(2, 6))), once, 1e-5f);
        }

        // no stairs, rather than an error
        [Test]
        public void EveryPointInOnePlace_MakesNoStairs([Values(1, 2, 3)] int count, [Values] bool closed)
        {
            var points = new CurveControlPoint2D[count];
            for (int i = 0; i < count; i++)
                points[i] = P(1, 2);
            var settings = Stairs(closed, points).GetBranchGenerator();
            try { Assert.That(settings.PrepareAndCountRequiredBrushMeshes(), Is.Zero); }
            finally { settings.Dispose(); }
        }

        // the outline is that of the stairs that are built
        [Test]
        public void APointOnTheOneBeforeIt_IsNotInTheOutline()
        {
            var lines   = new ChiselOutlineLines();
            var doubled = new ChiselOutlineLines();
            lines.Add(Stairs(false, P(-4, 0), P(0, 0), P(0, 5)));
            doubled.Add(Stairs(false, P(-4, 0), P(0, 0), P(0, 0), P(0, 5)));
            Assert.That(doubled.points, Is.EqualTo(lines.points));
        }
    }
}
