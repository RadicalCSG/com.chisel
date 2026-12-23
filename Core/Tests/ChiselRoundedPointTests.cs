using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A rounded point is a corner cut by an arc of a circle that meets both sides along them: as big as its radius,
    // smaller where its sides are too short for it and the arcs at their other ends
    public class ChiselRoundedPointTests
    {
        const float kTolerance = 1e-4f;

        static CurveControlPoint2D Rounded(float x, float y, float radius)
        {
            return new CurveControlPoint2D(x, y) { constraint1 = ControlPointConstraint.Rounded, constraint2 = ControlPointConstraint.Rounded, radius = radius };
        }

        static SegmentVertex[] Outline(Curve2D curve, int curveSegments)
        {
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            using var vertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends = new NativeList<int>(Allocator.Temp);
            blob.Value.AddPathVertices(curveSegments, vertices, ends);
            return vertices.AsArray().ToArray();
        }

        static SegmentVertex[] OutlineByTurn(Curve2D curve, float maxTurn)
        {
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            var vertices = blob.Value.GetPathVerticesByTurn(maxTurn, Allocator.Temp);
            try
            {
                var result = new SegmentVertex[vertices.Length];
                for (int i = 0; i < vertices.Length; i++)
                    result[i] = vertices[i];
                return result;
            }
            finally { vertices.Dispose(); }
        }

        static int IndexOf(SegmentVertex[] vertices, float2 position)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                if (math.distance(vertices[i].position, position) < kTolerance)
                    return i;
            }
            return -1;
        }

        // the vertices from one to another, both included, going forward round the outline
        static SegmentVertex[] Between(SegmentVertex[] vertices, float2 from, float2 to)
        {
            var start = IndexOf(vertices, from);
            var end   = IndexOf(vertices, to);
            Assert.That(start, Is.GreaterThanOrEqualTo(0), $"there is a vertex at {from}");
            Assert.That(end,   Is.GreaterThanOrEqualTo(0), $"there is a vertex at {to}");
            var count  = (end - start + vertices.Length) % vertices.Length + 1;
            var result = new SegmentVertex[count];
            for (int i = 0; i < count; i++)
                result[i] = vertices[(start + i) % vertices.Length];
            return result;
        }

        static void AssertOnCircle(SegmentVertex[] arc, float2 center, float radius)
        {
            foreach (var vertex in arc)
                Assert.That(math.distance(vertex.position, center), Is.EqualTo(radius).Within(kTolerance), $"{vertex.position} is on the circle round {center}");
        }

        static void AssertNoZeroLengthEdges(SegmentVertex[] vertices)
        {
            for (int i = 0; i < vertices.Length; i++)
            {
                var next = vertices[(i + 1) % vertices.Length];
                Assert.That(math.distance(vertices[i].position, next.position), Is.GreaterThan(kTolerance), $"the edge from vertex {i} has no length");
            }
        }

        static Curve2D Square(float size, CurveControlPoint2D corner1)
        {
            return new Curve2D(new CurveControlPoint2D(0, 0), corner1, new CurveControlPoint2D(size, size), new CurveControlPoint2D(0, size));
        }

        [Test]
        public void ARoundedCorner_IsAnArcOfItsRadius_MeetingBothSides()
        {
            var outline = Outline(Square(4, Rounded(4, 0, 1)), 8);

            var arc = Between(outline, new float2(3, 0), new float2(4, 1));
            Assert.That(arc.Length, Is.EqualTo(8 + 1), "the arc in curveSegments parts");
            AssertOnCircle(arc, new float2(3, 1), 1);
            Assert.That(IndexOf(outline, new float2(4, 0)), Is.EqualTo(-1), "the corner itself is cut off");
            Assert.That(outline.Length, Is.EqualTo(3 + arc.Length), "the other corners as they were");
        }

        // the shape keeps as many surfaces as it has sides
        [Test]
        public void TheFirstHalfOfAnArc_IsTheIncomingSide_TheSecondHalfTheOutgoingSide()
        {
            var arc = Between(Outline(Square(4, Rounded(4, 0, 1)), 8), new float2(3, 0), new float2(4, 1));
            for (int i = 0; i < arc.Length - 1; i++)
                Assert.That(arc[i].segmentIndex, Is.EqualTo(i < 4 ? 0 : 1), $"the arc's part from vertex {i}");
            Assert.That(arc[4].position.x, Is.EqualTo(3 + math.SQRT2 / 2).Within(kTolerance), "the halves meet in the middle of the arc");
        }

        // a side's surface is split in the middle of the arc, so an arc is cut into an even number of parts
        [Test]
        public void AnArc_IsCutIntoAnEvenNumberOfParts()
        {
            var arc = Between(Outline(Square(4, Rounded(4, 0, 1)), 5), new float2(3, 0), new float2(4, 1));
            Assert.That(arc.Length, Is.EqualTo(6 + 1));
        }

        // curveSegments is how many parts a quarter turn is cut into: an arc that turns less gets fewer
        [Test]
        public void AnArc_IsCutByHowMuchItTurns()
        {
            // the corner at (4, 0) turns 45 degrees
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(4, 0, 1), new CurveControlPoint2D(8, 4), new CurveControlPoint2D(0, 4));
            var setback = math.tan(math.PI / 8);
            var start = new float2(4 - setback, 0);
            var end   = new float2(4, 0) + math.normalize(new float2(1, 1)) * setback;
            var arc = Between(Outline(curve, 8), start, end);
            Assert.That(arc.Length, Is.EqualTo(4 + 1), "half the parts of a quarter turn");
            AssertOnCircle(arc, new float2(4 - setback, 1), 1);
        }

        // An arc is cut by its size too: its parts stay as close to its circle as a quarter turn in curveSegments parts
        // does on a radius of 1, so a small arc gets fewer parts and a big one more
        [TestCase(0.25f, 4)]
        [TestCase(1f,    8)]
        [TestCase(2f,   12)]
        public void AnArc_IsCutByItsSize(float radius, int parts)
        {
            var size = radius * 4;
            var curve = Square(size, Rounded(size, 0, radius));
            var arc = Between(Outline(curve, 8), new float2(size - radius, 0), new float2(size, radius));
            Assert.That(arc.Length, Is.EqualTo(parts + 1));
            AssertOnCircle(arc, new float2(size - radius, radius), radius);
        }

        // how far its parts stray from the circle: the most any part's middle is inside it
        static float MaxDeviation(SegmentVertex[] arc, float2 center, float radius)
        {
            var max = 0f;
            for (int i = 0; i < arc.Length - 1; i++)
                max = math.max(max, radius - math.distance((arc[i].position + arc[i + 1].position) * 0.5f, center));
            return max;
        }

        [Test]
        public void AnArc_StraysFromItsCircleNoMoreThanOneOfRadius1([Values(0.1f, 0.5f, 1.5f, 3f, 7f)] float radius)
        {
            var size = radius * 4;
            var arc = Between(Outline(Square(size, Rounded(size, 0, radius)), 8), new float2(size - radius, 0), new float2(size, radius));
            var allowed = 1 - math.cos(math.PI / 2 / 8 / 2);
            Assert.That(MaxDeviation(arc, new float2(size - radius, radius), radius), Is.LessThanOrEqualTo(allowed * 1.001f));
        }

        // however big, an arc gets at most four times the parts of curveSegments to a quarter turn, and at least two
        [TestCase(100f,  32)]
        [TestCase(0.01f,  2)]
        public void AnArcsParts_AreLimited(float radius, int parts)
        {
            var size = radius * 4;
            var arc = Between(Outline(Square(size, Rounded(size, 0, radius)), 8), new float2(size - radius, 0), new float2(size, radius));
            Assert.That(arc.Length, Is.EqualTo(parts + 1));
        }

        // a bezier close to a quarter of a circle of radius round the origin, from (radius, 0) to (0, radius)
        const float kQuarterCircle = 0.5522847f;
        static Curve2D QuarterCircleSide(float radius)
        {
            var k = kQuarterCircle * radius;
            return new Curve2D(new CurveControlPoint2D(0, 0),
                               new CurveControlPoint2D(radius, 0) { constraint2 = ControlPointConstraint.Broken, tangent2 = new Vector2(0, -k) },
                               new CurveControlPoint2D(0, radius) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-k, 0) });
        }

        static float2 PointOnQuarterCircleSide(float radius, float t)
        {
            var k = kQuarterCircle * radius;
            float2 p0 = new float2(radius, 0), p1 = new float2(radius, k), p2 = new float2(k, radius), p3 = new float2(0, radius);
            var s = 1 - t;
            return s * s * s * p0 + 3 * s * s * t * p1 + 3 * s * t * t * p2 + t * t * t * p3;
        }

        // A curved side is cut like an arc: by how much it bends and how big it is, so that it strays from its curve no
        // more than an arc does, and a curve next to an arc of the same size gets as many parts as it
        [Test]
        public void ACurvedSide_StraysFromItsCurveNoMoreThanAnArc([Values(0.1f, 0.5f, 1f, 3f, 7f)] float radius)
        {
            var side = Between(Outline(QuarterCircleSide(radius), 8), new float2(radius, 0), new float2(0, radius));
            var allowed = 1 - math.cos(math.PI / 2 / 8 / 2);
            var max = 0f;
            for (int i = 0; i < side.Length - 1; i++)
            {
                var middle  = (side[i].position + side[i + 1].position) * 0.5f;
                var closest = float.PositiveInfinity;
                for (int s = 0; s <= 4096; s++)
                    closest = math.min(closest, math.distance(middle, PointOnQuarterCircleSide(radius, s / 4096f)));
                max = math.max(max, closest);
            }
            Assert.That(max, Is.LessThanOrEqualTo(allowed * 1.05f));
        }

        [TestCase(0.25f)]
        [TestCase(1f)]
        [TestCase(2f)]
        public void ACurvedSide_HasAsManyPartsAsAnArcOfItsSize(float radius)
        {
            var side = Between(Outline(QuarterCircleSide(radius), 8), new float2(radius, 0), new float2(0, radius));
            var arc  = Between(Outline(Square(radius * 4, Rounded(radius * 4, 0, radius)), 8), new float2(radius * 3, 0), new float2(radius * 4, radius));
            Assert.That(side.Length, Is.InRange(arc.Length - 1, arc.Length + 1));
        }

        // a bezier whose control points lie on its line doesn't bend: one part
        [Test]
        public void AStraightCurvedSide_IsOnePart()
        {
            var curve = new Curve2D(new CurveControlPoint2D(0, 0),
                                    new CurveControlPoint2D(4, 0) { constraint2 = ControlPointConstraint.Broken, tangent2 = new Vector2(0, -1) },
                                    new CurveControlPoint2D(4, 4) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(0, 1) });
            Assert.That(Between(Outline(curve, 8), new float2(4, 0), new float2(4, 4)).Length, Is.EqualTo(2));
        }

        [Test]
        public void ARoundedPoint_WithoutCurveSegments_IsACorner()
        {
            var outline = Outline(Square(4, Rounded(4, 0, 1)), 0);
            Assert.That(outline.Length, Is.EqualTo(4));
            Assert.That(IndexOf(outline, new float2(4, 0)), Is.EqualTo(1));
        }

        [Test]
        public void ARoundedPoint_WithoutARadius_IsACorner()
        {
            var outline = Outline(Square(4, Rounded(4, 0, 0)), 8);
            Assert.That(outline.Length, Is.EqualTo(4));
            Assert.That(IndexOf(outline, new float2(4, 0)), Is.EqualTo(1));
        }

        // nothing to round where the sides go on in a straight line
        [Test]
        public void ARoundedPoint_OnAStraightLine_IsJustAPoint()
        {
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(2, 0, 1), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));
            var outline = Outline(curve, 8);
            Assert.That(outline.Length, Is.EqualTo(5));
            Assert.That(IndexOf(outline, new float2(2, 0)), Is.EqualTo(1));
        }

        // a corner turning the other way is rounded on its inside too
        [Test]
        public void AnInsideCorner_IsRoundedToo()
        {
            // an L: the corner at (2, 2) turns right going round counter-clockwise
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 2),
                                    Rounded(2, 2, 1), new CurveControlPoint2D(2, 4), new CurveControlPoint2D(0, 4));
            var outline = Outline(curve, 8);
            var arc = Between(outline, new float2(3, 2), new float2(2, 3));
            Assert.That(arc.Length, Is.EqualTo(8 + 1));
            AssertOnCircle(arc, new float2(3, 3), 1);
        }

        // where the arcs at both ends of a side don't fit on it, both shrink by as much as it takes
        [Test]
        public void ArcsThatDoNotFit_ShrinkTogether()
        {
            var curve = new Curve2D(Rounded(0, 0, 2), Rounded(2, 0, 2), Rounded(2, 2, 2), Rounded(0, 2, 2));
            var outline = Outline(curve, 8);
            AssertOnCircle(outline, new float2(1, 1), 1);
            AssertNoZeroLengthEdges(outline);
            Assert.That(outline.Length, Is.EqualTo(4 * 8), "the sides are used up: a circle");
        }

        // shrinking with one ratio keeps the bigger arc bigger
        [Test]
        public void ArcsThatDoNotFit_KeepTheirRatio()
        {
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(10, 0, 1), Rounded(10, 2, 1.5f), new CurveControlPoint2D(0, 2));
            var outline = Outline(curve, 8);
            // 1 + 1.5 on a side of 2: both at 0.8 of their radius
            AssertOnCircle(Between(outline, new float2(9.2f, 0), new float2(10, 0.8f)), new float2(9.2f, 0.8f), 0.8f);
            AssertOnCircle(Between(outline, new float2(10, 0.8f), new float2(8.8f, 2)), new float2(8.8f, 0.8f), 1.2f);
            AssertNoZeroLengthEdges(outline);
        }

        // only corners whose own sides are too short shrink
        [Test]
        public void OnlyArcsWithoutRoom_Shrink()
        {
            var curve = new Curve2D(Rounded(0, 0, 1), Rounded(10, 0, 1), Rounded(10, 2, 1.5f), new CurveControlPoint2D(0, 2));
            var outline = Outline(curve, 8);
            AssertOnCircle(Between(outline, new float2(0, 1), new float2(1, 0)), new float2(1, 1), 1);
            AssertOnCircle(Between(outline, new float2(9.2f, 0), new float2(10, 0.8f)), new float2(9.2f, 0.8f), 0.8f);
        }

        // An arc held back by one of its sides only takes the room it uses from its other side: an arc at that side's
        // other end it doesn't reach keeps its radius
        [Test]
        public void AnArcHeldBackByItsOtherSide_DoesNotShrinkArcsItDoesNotReach()
        {
            // (10, 0) asks for 12, the side up to (10, 1) leaves it 1; 12 and 0.4 wouldn't fit on the bottom side of 10
            var curve = new Curve2D(Rounded(0, 0, 0.4f), Rounded(10, 0, 12), new CurveControlPoint2D(10, 1), new CurveControlPoint2D(0, 1));
            var outline = Outline(curve, 8);
            AssertOnCircle(Between(outline, new float2(9, 0), new float2(10, 1)), new float2(9, 1), 1);
            AssertOnCircle(Between(outline, new float2(0, 0.4f), new float2(0.4f, 0)), new float2(0.4f, 0.4f), 0.4f);
        }

        // An arc next to a curved side can be held back by no bigger circle fitting along the curve: that is the corner's
        // own limit, which leaves the arc at its side's other end its radius where they don't meet
        [Test]
        public void AnArcHeldBackByACurvedSide_DoesNotShrinkArcsItDoesNotReach([Values(3f, 3.2133f, 4f)] float radius)
        {
            var curve = new Curve2D(Rounded(-2, -2, 1.0602f), Rounded(2, -2, radius),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    Rounded(0, 1, 1.0716f), Rounded(-2, 2, 1.0119f));
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            using var corners = new NativeArray<ChiselCurve2DBlob.Corner>(5, Allocator.Temp);
            blob.Value.GetCorners(corners);
            Assert.That(corners[1].rounded, Is.True);
            Assert.That(corners[1].start.x - corners[0].end.x, Is.GreaterThan(0.5f), "the arcs don't meet on the bottom side");
            Assert.That(math.distance(corners[0].start, corners[0].center), Is.EqualTo(1.0602f).Within(kTolerance));
        }

        // the ends of an open curve have one side: nothing to round
        [Test]
        public void TheEndsOfAnOpenCurve_AreNotRounded()
        {
            var curve = new Curve2D(false, Rounded(0, 0, 1), Rounded(4, 0, 1), Rounded(4, 4, 1));
            var outline = OutlineByTurn(curve, math.PI / 12);
            Assert.That(outline[0].position, Is.EqualTo(new float2(0, 0)));
            Assert.That(outline[outline.Length - 1].position, Is.EqualTo(new float2(4, 4)));
            AssertOnCircle(Between(outline, new float2(3, 0), new float2(4, 1)), new float2(3, 1), 1);
        }

        // by turn, an arc is cut into as many parts as it needs not to turn more than allowed, an even number of them
        [Test]
        public void ByTurn_AnArc_IsCutByHowMuchItTurns()
        {
            var outline = OutlineByTurn(Square(4, Rounded(4, 0, 1)), math.PI / 12);
            var arc = Between(outline, new float2(3, 0), new float2(4, 1));
            Assert.That(arc.Length, Is.EqualTo(6 + 1), "90 degrees in parts of at most 15");
            AssertOnCircle(arc, new float2(3, 1), 1);
            for (int i = 0; i < arc.Length - 1; i++)
                Assert.That(arc[i].segmentIndex, Is.EqualTo(i < 3 ? 0 : 1));
        }

        // next to a curved side, the arc meets the curve along it: the outline doesn't kink where they meet
        [Test]
        public void ARoundedCorner_NextToACurvedSide_MeetsTheCurveAlongIt()
        {
            // the side from (4, 0) to (4, 4) bows out to the right
            var curve = Square(4, Rounded(4, 0, 1));
            curve.controlPoints[2].constraint1 = ControlPointConstraint.Broken;
            curve.controlPoints[2].tangent1    = new Vector2(-2, 0);
            var outline = Outline(curve, 32);
            AssertNoZeroLengthEdges(outline);

            // nowhere near the corner does the outline turn by more than one part of the arc or the curve
            var maxTurn = 0f;
            for (int i = 0; i < outline.Length; i++)
            {
                var a = outline[i].position;
                if (a.y > 2 || a.x < 2)
                    continue;
                var before = math.normalize(a - outline[(i + outline.Length - 1) % outline.Length].position);
                var after  = math.normalize(outline[(i + 1) % outline.Length].position - a);
                maxTurn = math.max(maxTurn, math.acos(math.clamp(math.dot(before, after), -1, 1)));
            }
            Assert.That(math.degrees(maxTurn), Is.LessThan(15), "the outline turns smoothly round the corner");
        }

        // the radius handle sits in the middle of the arc: dragged there, it gives the arc's radius back
        [Test]
        public void TheRadiusAtTheMiddleOfAnArc_IsItsRadius([Values(0.5f, 1f, 1.5f)] float radius)
        {
            // two corners of 45 degrees, with room for their arcs
            var curve = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(10, 0, radius), Rounded(0, 10, radius));
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            using var corners = new NativeArray<ChiselCurve2DBlob.Corner>(3, Allocator.Temp);
            blob.Value.GetCorners(corners);
            for (int i = 1; i < 3; i++)
            {
                Assert.That(corners[i].rounded, Is.True, $"corner {i}");
                var middle = corners[i].PointOnArc(0.5f);
                Assert.That(blob.Value.RadiusAt(i, middle), Is.EqualTo(radius).Within(kTolerance), $"corner {i}");
            }
            Assert.That(corners[0].rounded, Is.False);
        }

        // the handle snaps to the grid, off the line that splits the corner: the radius is the one whose arc goes through it
        [Test]
        public void TheRadiusAtAPointOfAnArc_IsItsRadius([Values(5f, 30f, 60f, 85f)] float degrees, [Values(0.5f, 1f, 1.5f)] float radius)
        {
            // the corner at (4, 0) of a square: its arc runs round (4 - radius, radius) from (4 - radius, 0) to (4, radius)
            using var blob = ChiselCurve2DBlob.Convert(Square(4, Rounded(4, 0, radius)), Allocator.Temp);
            math.sincos(math.radians(degrees), out var sin, out var cos);
            var onArc = new float2(4 - radius, radius) + new float2(sin, -cos) * radius;
            Assert.That(blob.Value.RadiusAt(1, onArc), Is.EqualTo(radius).Within(kTolerance));
        }

        // Next to a curved side too, the radius is the one whose arc, as it is built, goes through the handle: dragged
        // onto the straight side, the arc starts where the handle is
        [Test]
        public void TheRadiusAtAPointOfASide_NextToACurvedSide_StartsTheArcThere([Values(1.5f, 1f, 0.5f, 0f)] float x)
        {
            // the corner at (2, -2): the side coming in straight along y = -2, the side going out bowing out to the right
            var curve = new Curve2D(new CurveControlPoint2D(-2, -2), Rounded(2, -2, 1),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    new CurveControlPoint2D(-2, 2));
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            var radius = blob.Value.RadiusAt(1, new float2(x, -2));
            Assert.That(ChiselCurve2DBlob.Fillet(blob.Value.GetSide(0), blob.Value.GetSide(1), radius, out var corner), Is.True);
            Assert.That(math.distance(corner.start, new float2(x, -2)), Is.LessThan(kTolerance), $"for a radius of {radius}");
        }

        [Test]
        public void TheRadiusAtAPointOfASide_StartsTheArcThere([Values(3.5f, 3f, 2f, 0.5f)] float x)
        {
            // the corner at (4, 0) of a square, between the sides along y = 0 and x = 4, and a corner of 45 degrees
            var square = Square(4, Rounded(4, 0, 1));
            var slanted = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(4, 0, 1), new CurveControlPoint2D(8, 4), new CurveControlPoint2D(0, 4));
            foreach (var curve in new[] { square, slanted })
            {
                using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
                var radius = blob.Value.RadiusAt(1, new float2(x, 0));
                Assert.That(ChiselCurve2DBlob.Fillet(blob.Value.GetSide(0), blob.Value.GetSide(1), radius, out var corner), Is.True);
                Assert.That(math.distance(corner.start, new float2(x, 0)), Is.LessThan(kTolerance), $"for a radius of {radius}");
            }
        }

        [Test]
        public void TheRadiusAtAPointOfAnArc_NextToACurvedSide_IsItsRadius([Values(0.2f, 0.5f, 0.8f)] float fraction, [Values(0.5f, 1f, 2f)] float radius)
        {
            var curve = new Curve2D(new CurveControlPoint2D(-2, -2), Rounded(2, -2, radius),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    new CurveControlPoint2D(-2, 2));
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            Assert.That(ChiselCurve2DBlob.Fillet(blob.Value.GetSide(0), blob.Value.GetSide(1), radius, out var corner), Is.True);
            Assert.That(blob.Value.RadiusAt(1, corner.PointOnArc(fraction)), Is.EqualTo(radius).Within(1e-3f));
        }

        // the radius handle snapped onto a side: the radius whose arc meets that side at that point, so the arc starts (or
        // ends) exactly there
        static void AssertArcMeetsSideAt(Curve2D curve, int index, bool incoming, float t, float tolerance)
        {
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            var count  = curve.controlPoints.Length;
            var sideIn = blob.Value.GetSide((index + count - 1) % count);
            var sideOut = blob.Value.GetSide(index);
            var radius = blob.Value.RadiusMeeting(index, incoming, t);
            Assert.That(radius, Is.GreaterThan(0));
            Assert.That(ChiselCurve2DBlob.Fillet(sideIn, sideOut, radius, out var corner), Is.True, $"a radius of {radius}");
            var expected = incoming ? sideIn.PointAt(t) : sideOut.PointAt(t);
            var meets    = incoming ? corner.start : corner.end;
            Assert.That(math.distance(meets, expected), Is.LessThan(tolerance), $"a radius of {radius}");
        }

        // between straight sides it is exact
        [Test]
        public void TheRadiusMeetingAStraightSide_StartsTheArcThere([Values(0.125f, 0.5f, 0.875f)] float along, [Values(true, false)] bool incoming)
        {
            var square  = Square(4, Rounded(4, 0, 1));
            var slanted = new Curve2D(new CurveControlPoint2D(0, 0), Rounded(4, 0, 1), new CurveControlPoint2D(8, 4), new CurveControlPoint2D(0, 4));
            // t along the side from its start: the side coming in ends at the corner
            var t = incoming ? 1 - along : along;
            AssertArcMeetsSideAt(square,  1, incoming, t, 1e-6f);
            AssertArcMeetsSideAt(slanted, 1, incoming, t, 1e-6f);
        }

        // next to a curved side: on the straight side, and on the curve
        [Test]
        public void TheRadiusMeetingASide_NextToACurvedSide_StartsTheArcThere([Values(0.125f, 0.25f, 0.375f)] float along, [Values(true, false)] bool incoming)
        {
            var curve = new Curve2D(new CurveControlPoint2D(-2, -2), Rounded(2, -2, 1),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    new CurveControlPoint2D(-2, 2));
            AssertArcMeetsSideAt(curve, 1, incoming, incoming ? 1 - along : along, 1e-5f);
        }

        [Test]
        public void TheRadiusOutsideTheCorner_IsZero()
        {
            using var blob = ChiselCurve2DBlob.Convert(Square(4, Rounded(4, 0, 1)), Allocator.Temp);
            Assert.That(blob.Value.RadiusAt(1, new float2(5, -1)), Is.EqualTo(0));
            // a square corner's arc middle, for its radius of 1
            Assert.That(blob.Value.RadiusAt(1, new float2(3 + math.SQRT2 / 2, 1 - math.SQRT2 / 2)), Is.EqualTo(1).Within(kTolerance));
        }

        static bool Crosses(float2 a, float2 b, float2 c, float2 d)
        {
            float Side(float2 p, float2 q, float2 r) => (q.x - p.x) * (r.y - p.y) - (q.y - p.y) * (r.x - p.x);
            return Side(a, b, c) * Side(a, b, d) < 0 && Side(c, d, a) * Side(c, d, b) < 0;
        }

        // A circle that touches a curved side can still cross it further on, where the side bends back toward it: an
        // arc that would is too big for the side, and shrinks like one that doesn't fit on it
        [Test]
        public void ARoundedCorner_NextToACurvedSide_NeverCrossesIt([Values(0.5f, 1f, 1.5f, 2f, 2.5f, 3f, 4f)] float radius)
        {
            // the side from (2, -2) to (2, 2) bows out to the right and comes back to (2, 2) from the right
            var curve = new Curve2D(Rounded(-2, -2, 0.5f), Rounded(2, -2, radius),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    Rounded(0, 1, 0.75f), Rounded(-2, 2, 0.5f));
            var outline = Outline(curve, 16);
            AssertNoZeroLengthEdges(outline);
            for (int i = 0; i < outline.Length; i++)
            {
                for (int j = i + 2; j < outline.Length; j++)
                {
                    if (i == 0 && j == outline.Length - 1)
                        continue;
                    var a = outline[i].position;
                    var b = outline[(i + 1) % outline.Length].position;
                    var c = outline[j].position;
                    var d = outline[(j + 1) % outline.Length].position;
                    Assert.That(Crosses(a, b, c, d), Is.False, $"the edge from {a} to {b} crosses the one from {c} to {d}");
                }
            }
        }

        // An arc next to a curved side can shrink because no bigger circle fits along the curve, not because it reaches
        // the side's other end: the rest of the side is still there, curved, after it
        [Test]
        public void AnArcShrunkByACurvedSide_LeavesTheRestOfTheSide()
        {
            var curve = new Curve2D(Rounded(-2, -2, 0.5f), Rounded(2, -2, 4.0698f),
                                    new CurveControlPoint2D(2, 2) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(-2, 0) },
                                    Rounded(0, 1, 1.0716f), Rounded(-2, 2, 0.5918f));
            using var blob = ChiselCurve2DBlob.Convert(curve, Allocator.Temp);
            using var corners = new NativeArray<ChiselCurve2DBlob.Corner>(5, Allocator.Temp);
            blob.Value.GetCorners(corners);
            Assert.That(corners[1].rounded, Is.True);
            Assert.That(corners[1].tOut, Is.LessThan(0.9f), "the arc ends well before the side's other end");

            var outline = Outline(curve, 8);
            var rest = Between(outline, corners[1].end, new float2(2, 2));
            Assert.That(rest.Length, Is.GreaterThan(4), "the arc's end, the curve after it in parts, and the side's other end");
            for (int i = 0; i < rest.Length; i++)
                Assert.That(rest[i].segmentIndex, Is.EqualTo(i < rest.Length - 1 ? 1 : 2), $"vertex {i}");
        }

        // A revolved shape's guide lines follow its outline as it is built: a rounded corner's arc, and the rings going
        // round where it meets its sides, never through the corner it cuts off
        [Test]
        public void ARevolvedShapesGuideLines_FollowItsArcs()
        {
            var shape = new Curve2D(new CurveControlPoint2D(1, 0), Rounded(3, 0, 0.5f), new CurveControlPoint2D(3, 1), new CurveControlPoint2D(1, 1));
            var definition = ChiselRevolvedShapeBrushTests.Revolved(shape);
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            // where a point drawn lies in the shape's plane: how far from the axis, and how high
            static float2 InShape(Vector3 p) => new float2(math.length(new float2(p.x, p.z)), p.y);
            bool Drawn(float2 at)
            {
                foreach (var (from, to) in handles.lines)
                {
                    if (math.distance(InShape(from), at) < kTolerance || math.distance(InShape(to), at) < kTolerance)
                        return true;
                }
                return false;
            }
            Assert.That(Drawn(new float2(3, 0)),    Is.False, "a line through the corner the arc cuts off");
            Assert.That(Drawn(new float2(2.5f, 0)), Is.True,  "where the arc meets the bottom");
            Assert.That(Drawn(new float2(3, 0.5f)), Is.True,  "where the arc meets the side");
            Assert.That(Drawn(new float2(2.5f, 0) + new float2(math.SQRT2 / 4, 0.5f - math.SQRT2 / 4)), Is.True, "the middle of the arc");
        }

        [Test]
        public void TheRadius_IsPartOfTheShapesHash()
        {
            var a = new Hash128();
            var b = new Hash128();
            Square(4, Rounded(4, 0, 1)).AppendTo(ref a);
            Square(4, Rounded(4, 0, 2)).AppendTo(ref b);
            Assert.That(a, Is.Not.EqualTo(b));
        }
    }
}
