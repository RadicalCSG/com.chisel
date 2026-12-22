using Chisel.Core;
using NUnit.Framework;
using UnityEngine;
using Utility = Chisel.Editors.SceneHandles.Curve2DHandleUtility;

namespace Chisel.Editors.Tests
{
    // Clicking a point of a 2D shape goes round its modes, Rounded among them; the outline is drawn with the arcs as they
    // are built, and a rounded point's radius handle sits on its arc, in its middle until it is dragged elsewhere
    [TestFixture]
    public sealed class ChiselRoundedPointHandleTests
    {
        const float kTolerance = 1e-4f;

        static Curve2D Square(float size)
        {
            return new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(size, 0), new CurveControlPoint2D(size, size), new CurveControlPoint2D(0, size));
        }

        static Curve2D WithRoundedCorner(Curve2D curve, int index, float radius)
        {
            var result = new Curve2D(curve);
            result.controlPoints[index].constraint1 = ControlPointConstraint.Rounded;
            result.controlPoints[index].constraint2 = ControlPointConstraint.Rounded;
            result.controlPoints[index].radius      = radius;
            return result;
        }

        [Test]
        public void ClickingAPoint_GoesStraightMirroredBrokenRoundedAndBack()
        {
            var curve = Square(4);
            var modes = new[] { ControlPointConstraint.Mirrored, ControlPointConstraint.Broken, ControlPointConstraint.Rounded, ControlPointConstraint.Straight };
            foreach (var mode in modes)
            {
                curve = Utility.ToggleConstraint(curve, 1);
                Assert.That(curve.controlPoints[1].constraint1, Is.EqualTo(mode));
                Assert.That(curve.controlPoints[1].constraint2, Is.EqualTo(mode));
            }
        }

        // a point made rounded gets a quarter of its shorter side for its radius, and keeps one it had
        [Test]
        public void APointMadeRounded_GetsARadius_OrKeepsItsOwn()
        {
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(8, 0), new CurveControlPoint2D(8, 4), new CurveControlPoint2D(0, 4));
            for (int i = 0; i < 3; i++)
                curve = Utility.ToggleConstraint(curve, 1);
            Assert.That(curve.controlPoints[1].constraint1, Is.EqualTo(ControlPointConstraint.Rounded));
            Assert.That(curve.controlPoints[1].radius, Is.EqualTo(1));

            curve.controlPoints[1].radius = 2.5f;
            for (int i = 0; i < 4; i++)
                curve = Utility.ToggleConstraint(curve, 1);
            Assert.That(curve.controlPoints[1].radius, Is.EqualTo(2.5f));
        }

        // a rounded point has no tangents: making it rounded leaves the sides next to it straight
        [Test]
        public void ARoundedPoint_HasNoTangents()
        {
            var curve = Square(4);
            for (int i = 0; i < 3; i++)
                curve = Utility.ToggleConstraint(curve, 1);
            Assert.That(CurveControlPoint2D.HasTangent(curve.controlPoints[1].constraint1), Is.False);
            Assert.That(CurveControlPoint2D.HasTangent(curve.controlPoints[1].constraint2), Is.False);
            var outline = Utility.GetOutline(curve, 16);
            Assert.That(outline.sideStarts[1] - outline.sideStarts[0], Is.EqualTo(2 + 16 / 2), "side 0: from its start, straight, then the arc's first half");
        }

        // an end of an open curve has one side: nothing to round
        [Test]
        public void ClickingTheEndOfAnOpenCurve_NeverRoundsIt()
        {
            var curve = Square(4);
            curve.closed = false;
            curve.controlPoints[0].constraint1 = ControlPointConstraint.Rounded;
            curve.controlPoints[0].constraint2 = ControlPointConstraint.Rounded;
            curve = Utility.ToggleConstraint(curve, 0);
            Assert.That(curve.controlPoints[0].constraint1, Is.EqualTo(ControlPointConstraint.Straight));
            curve = Utility.ToggleConstraint(curve, 0);
            Assert.That(curve.controlPoints[0].constraint1, Is.EqualTo(ControlPointConstraint.Broken));
            curve = Utility.ToggleConstraint(curve, 0);
            Assert.That(curve.controlPoints[0].constraint1, Is.EqualTo(ControlPointConstraint.Straight));
        }

        // each side is drawn up to the middle of the arcs at its ends, so the sides join up into the outline
        [Test]
        public void TheOutline_IsDrawnWithItsArcs_SideBySide()
        {
            var outline = Utility.GetOutline(WithRoundedCorner(Square(4), 0, 1), 8);
            var middle  = new Vector3(1 - Mathf.Sqrt(0.5f), 1 - Mathf.Sqrt(0.5f), 0);
            Assert.That(outline.rounded, Is.EqualTo(new[] { true, false, false, false }));
            Assert.That(Vector3.Distance(outline.radiusHandles[0], middle), Is.LessThan(kTolerance), "the radius handle in the middle of its arc, where it starts");

            for (int side = 0; side < 4; side++)
            {
                var start = outline.sideStarts[side];
                var end   = outline.sideStarts[side + 1];
                Assert.That(end - start, Is.GreaterThanOrEqualTo(2), $"side {side} has a line");
                var next  = outline.sideStarts[(side + 1) % 4];
                Assert.That(Vector3.Distance(outline.points[end - 1], outline.points[next]), Is.LessThan(kTolerance), $"side {side} goes on into the next");
            }
            Assert.That(Vector3.Distance(outline.points[outline.sideStarts[0]], middle), Is.LessThan(kTolerance), "side 0 starts in the middle of point 0's arc");
            Assert.That(Vector3.Distance(outline.points[outline.sideStarts[4] - 1], middle), Is.LessThan(kTolerance), "the last side ends there");
        }

        // while an arc is sized, what it rounds off is drawn: from where it meets its sides to its point
        [Test]
        public void TheOutline_KnowsWhereAnArcMeetsItsSides()
        {
            var outline = Utility.GetOutline(WithRoundedCorner(Square(4), 1, 1), 8);
            Assert.That(Vector3.Distance(outline.arcStarts[1], new Vector3(3, 0, 0)), Is.LessThan(kTolerance));
            Assert.That(Vector3.Distance(outline.arcEnds[1],   new Vector3(4, 1, 0)), Is.LessThan(kTolerance));
        }

        // a radius handle highlights its arc alone: the arc as the outline draws it, from side to side
        [Test]
        public void AnArcHighlighted_IsTheArcOfTheOutline()
        {
            var outline = Utility.GetOutline(WithRoundedCorner(Square(4), 1, 1), 8);
            Assert.That(outline.arcs[0], Is.Null, "not rounded");
            var arc = outline.arcs[1];
            Assert.That(arc.Length, Is.EqualTo(8 + 1));
            var first = System.Array.FindIndex(outline.points, p => Vector3.Distance(p, arc[0]) < kTolerance);
            Assert.That(first, Is.GreaterThanOrEqualTo(0), "the arc starts on the outline");
            for (int n = 0; n < arc.Length; n++)
            {
                // the arc's halves are on two sides: the middle point is in the outline twice, once each
                var index = first + n + (n > arc.Length / 2 ? 1 : 0);
                Assert.That(Vector3.Distance(outline.points[index], arc[n]), Is.LessThan(kTolerance), $"arc point {n}");
            }
        }

        // dragging the radius handle to where an arc's middle would be gives that arc's radius
        [Test]
        public void DraggingTheRadiusHandle_SetsTheRadiusOfTheArcThrough_It([Values(0.5f, 1f, 1.5f)] float radius)
        {
            var curve  = WithRoundedCorner(Square(4), 1, 1);
            var middle = new Vector2(4 - radius, radius) + new Vector2(Mathf.Sqrt(0.5f), -Mathf.Sqrt(0.5f)) * radius;
            var result = Utility.SetRadiusAt(curve, curve.controlPoints, 1, middle);
            Assert.That(result.controlPoints[1].radius, Is.EqualTo(radius).Within(kTolerance));
            Assert.That(curve.controlPoints[1].radius, Is.EqualTo(1), "a new curve, for undo");
        }

        // the handle stays where it was let go: on its arc, where the arc goes through where it was dragged
        [Test]
        public void TheRadiusHandle_StaysWhereItWasDragged([Values(10f, 30f, 75f)] float degrees)
        {
            var curve = WithRoundedCorner(Square(4), 1, 1);
            // a point of the arc of radius 1.5 round (2.5, 1.5), from (2.5, 0) to (4, 1.5)
            var onArc  = new Vector2(2.5f, 1.5f) + new Vector2(Mathf.Sin(degrees * Mathf.Deg2Rad), -Mathf.Cos(degrees * Mathf.Deg2Rad)) * 1.5f;
            var result = Utility.SetRadiusAt(curve, curve.controlPoints, 1, onArc);
            Assert.That(result.controlPoints[1].radius, Is.EqualTo(1.5f).Within(kTolerance));
            var outline = Utility.GetOutline(result, 8);
            Assert.That(Vector3.Distance(outline.radiusHandles[1], onArc), Is.LessThan(kTolerance));
            Assert.That(curve.controlPoints[1].radiusHandle, Is.EqualTo(0), "a new curve, for undo");
        }

        // where it sits is a place along its arc: the arc made bigger, the handle is as far along it
        [Test]
        public void TheRadiusHandle_StaysAsFarAlongItsArc()
        {
            var curve = WithRoundedCorner(Square(4), 1, 1);
            curve.controlPoints[1].radiusHandle = 0.25f;
            var outline = Utility.GetOutline(curve, 8);
            // three quarters of the way round the arc of radius 1 round (3, 1)
            var expected = new Vector3(3 + Mathf.Sin(67.5f * Mathf.Deg2Rad), 1 - Mathf.Cos(67.5f * Mathf.Deg2Rad), 0);
            Assert.That(Vector3.Distance(outline.radiusHandles[1], expected), Is.LessThan(kTolerance));
        }

        // the radius handle snaps onto the sides of its corner: the closest point of either
        [TestCase(2.5f, 0.01f,  true, 2.5f, 0f)]
        [TestCase(3.99f, 2f,   false, 4f,   2f)]
        [TestCase(1f,  -0.5f,   true, 1f,   0f)]
        public void TheClosestPointOfACornersSides(float x, float y, bool incoming, float expectedX, float expectedY)
        {
            var curve = WithRoundedCorner(Square(4), 1, 1);
            var point = Utility.ClosestPointOnCornerSides(curve, 1, new Vector2(x, y), out var onIncoming, out _);
            Assert.That(onIncoming, Is.EqualTo(incoming));
            Assert.That(Vector2.Distance(point, new Vector2(expectedX, expectedY)), Is.LessThan(kTolerance));
        }

        // snapped onto a side, the arc meets the side exactly there, and the handle stays at that end of the arc
        [Test]
        public void TheRadiusHandleOnASide_StartsTheArcThere([Values(0.25f, 0.5f, 0.75f)] float t, [Values(true, false)] bool incoming)
        {
            var curve = WithRoundedCorner(Square(4), 1, 1);
            var result = Utility.SetRadiusOnSide(curve, curve.controlPoints, 1, incoming, t);
            var expected = incoming ? new Vector3(4 * t, 0, 0) : new Vector3(4, 4 * t, 0);
            var outline = Utility.GetOutline(result, 8);
            Assert.That(Vector3.Distance(incoming ? outline.arcStarts[1] : outline.arcEnds[1], expected), Is.LessThan(1e-6f));
            Assert.That(Vector3.Distance(outline.radiusHandles[1], expected), Is.LessThan(1e-6f));
            Assert.That(curve.controlPoints[1].radius, Is.EqualTo(1), "a new curve, for undo");
        }

        [Test]
        public void DraggingTheRadiusHandle_OutOfTheCorner_SetsNoRadius()
        {
            var curve  = WithRoundedCorner(Square(4), 1, 1);
            var result = Utility.SetRadiusAt(curve, curve.controlPoints, 1, new Vector2(5, -1));
            Assert.That(result.controlPoints[1].radius, Is.EqualTo(0));
        }
    }
}
