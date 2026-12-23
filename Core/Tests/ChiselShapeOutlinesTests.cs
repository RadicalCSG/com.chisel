using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A 2D shape with more than one outline: its points are one list, each outline a part of it that goes round on its own
    [TestFixture]
    public class ChiselShapeOutlinesTests
    {
        static CurveControlPoint2D[] Square(float half)
        {
            return new[] { new CurveControlPoint2D(-half, -half), new CurveControlPoint2D(half, -half), new CurveControlPoint2D(half, half), new CurveControlPoint2D(-half, half) };
        }

        static Curve2D SquareWithHole() => new Curve2D(Square(2)).WithOutline(Square(1), ShapeOperation.Subtractive);

        static double Area(Curve2D shape, int curveSegments, HashSet<int> shown = null)
        {
            using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
            if (!blob.Value.ConvexPartition(curveSegments, out var vertices, out var ends, Allocator.Temp))
                return 0;
            var area = 0.0;
            for (int p = 0, start = 0; p < ends.Length; start = ends[p], p++)
            {
                for (int v = start; v < ends[p]; v++)
                {
                    double2 a = vertices[v].position, b = vertices[v + 1 == ends[p] ? start : v + 1].position;
                    area += (a.x * b.y - b.x * a.y) * 0.5;
                    if (!vertices[v].cut)
                        shown?.Add(vertices[v].segmentIndex);
                }
            }
            vertices.Dispose();
            ends.Dispose();
            return area;
        }

        [Test]
        public void AHole_IsCutOut_EachSideWithItsOwnSegment()
        {
            var shown = new HashSet<int>();
            Assert.That(Area(SquareWithHole(), 8, shown), Is.EqualTo(12).Within(1e-5));
            Assert.That(shown, Is.EquivalentTo(new[] { 0, 1, 2, 3, 4, 5, 6, 7 }));
        }

        // the outline round a hole and the hole each round their own corners, whatever the other's sides are
        [Test]
        public void ARoundedCorner_IsRoundedInItsOwnOutline([Values(0, 3, 4, 7)] int point)
        {
            var shape = SquareWithHole();
            shape.controlPoints[point].constraint1 = shape.controlPoints[point].constraint2 = ControlPointConstraint.Rounded;
            shape.controlPoints[point].radius = 0.5f;

            var alone = new Curve2D(Square(point < 4 ? 2 : 1));
            var full  = Area(alone, 8);
            alone.controlPoints[point % 4] = shape.controlPoints[point];
            var rounded = full - Area(alone, 8);

            Assert.That(rounded, Is.GreaterThan(0.01));
            Assert.That(Area(shape, 8), Is.EqualTo(point < 4 ? 12 - rounded : 12 + rounded).Within(1e-5));
        }

        [Test]
        public void ACurvedSide_IsCurvedInItsOwnOutline()
        {
            var shape = SquareWithHole();
            // the hole's last side, back to its first point
            shape.controlPoints[7].constraint2 = ControlPointConstraint.Broken;
            shape.controlPoints[7].tangent2    = new Vector2(0.5f, 0);
            var alone = new Curve2D(Square(1));
            alone.controlPoints[3] = shape.controlPoints[7];

            Assert.That(Area(alone, 8), Is.Not.EqualTo(4).Within(0.01), "the side is curved");
            Assert.That(Area(shape, 8), Is.EqualTo(16 - Area(alone, 8)).Within(1e-5));
        }

        // a figure of eight fills both its halves, alone and next to another outline
        [Test]
        public void AnOutlineThatCrossesItself_FillsTheSameWithAnotherNextToIt()
        {
            var eight = new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 2), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(0, 2) };
            var far   = new[] { new CurveControlPoint2D(10, 0), new CurveControlPoint2D(11, 0), new CurveControlPoint2D(11, 1), new CurveControlPoint2D(10, 1) };
            var alone = Area(new Curve2D(eight), 8);
            Assert.That(alone, Is.EqualTo(2).Within(1e-5));
            Assert.That(Area(new Curve2D(eight).WithOutline(far, ShapeOperation.Additive), 8), Is.EqualTo(alone + 1).Within(1e-5));
        }

        [Test]
        public void PointsNextToEachOther_GoRoundTheirOwnOutline()
        {
            var shape = SquareWithHole();
            Assert.That(shape.OutlineCount, Is.EqualTo(2));
            Assert.That(shape.OutlineOf(3), Is.EqualTo(0));
            Assert.That(shape.OutlineOf(4), Is.EqualTo(1));
            Assert.That(shape.NextPoint(3), Is.EqualTo(0));
            Assert.That(shape.NextPoint(7), Is.EqualTo(4));
            Assert.That(shape.PreviousPoint(0), Is.EqualTo(3));
            Assert.That(shape.PreviousPoint(4), Is.EqualTo(7));
        }

        // a point put on a side is in the outline of that side, between its ends
        [Test]
        public void APointPutOnASide_IsInItsOutline([NUnit.Framework.Range(0, 7)] int side)
        {
            var shape    = SquareWithHole();
            var next     = shape.NextPoint(side);
            var position = (shape.controlPoints[side].position + shape.controlPoints[next].position) * 0.5f;
            var after    = shape.WithPointOnSide(side, position, out var added);

            Assert.That(after.controlPoints.Length, Is.EqualTo(9));
            Assert.That(after.controlPoints[added].position, Is.EqualTo(position));
            Assert.That(after.controlPoints[after.PreviousPoint(added)].position, Is.EqualTo(shape.controlPoints[side].position));
            Assert.That(after.controlPoints[after.NextPoint(added)].position, Is.EqualTo(shape.controlPoints[next].position));
            Assert.That(Area(after, 8), Is.EqualTo(12).Within(1e-5), "the shape is as it was");
            Assert.That(shape.controlPoints.Length, Is.EqualTo(8), "the shape it was put on is kept");
            Assert.That(shape.OutlineStart(1), Is.EqualTo(4), "the shape it was put on is kept");
        }

        [Test]
        public void PointsTakenOut_LeaveTheOtherOutlinesAsTheyAre()
        {
            var shape = new Curve2D(Square(3)).WithOutline(Square(1), ShapeOperation.Subtractive).WithOutline(Square(0.5f), ShapeOperation.Additive);

            // half the big square, without half the hole, and all of the small one
            var corner = shape.WithoutPoints(new[] { 1 });
            Assert.That(corner.OutlineCount, Is.EqualTo(3));
            Assert.That(Area(corner, 8), Is.EqualTo(18 - 2 + 1).Within(1e-5));

            // fewer than three points go round nothing: the rest of the hole goes too
            var filled = shape.WithoutPoints(new[] { 4, 5 });
            Assert.That(filled.OutlineCount, Is.EqualTo(2));
            Assert.That(filled.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));
            Assert.That(Area(filled, 8), Is.EqualTo(36 + 1).Within(1e-5), "the small one is filled by both");

            // the first outline gone, the one after it is the first, which has nothing to be cut from
            var rest = shape.WithoutPoints(new[] { 0, 1, 2, 3 });
            Assert.That(rest.OutlineCount, Is.EqualTo(2));
            Assert.That(rest.GetOperation(0), Is.EqualTo(ShapeOperation.Additive));

            // the last outline can't go
            Assert.That(new Curve2D(Square(1)).WithoutPoints(new[] { 0, 1 }), Is.Null);
        }

        // its points and outlines are lists of their own in the inspector: whatever is left there, nothing breaks
        [Test]
        public void OutlinesThatDontFitThePoints_AreDropped()
        {
            var shape = SquareWithHole();
            shape.moreOutlines = new[] { new ShapeOutline { firstPoint = -3 }, new ShapeOutline { firstPoint = 4, operation = ShapeOperation.Subtractive },
                                         new ShapeOutline { firstPoint = 4 }, new ShapeOutline { firstPoint = 2 }, new ShapeOutline { firstPoint = 8 } };
            Assert.That(Area(shape, 8), Is.EqualTo(12).Within(1e-5), "not validated yet");
            shape.Validate();
            Assert.That(shape.OutlineCount, Is.EqualTo(2));
            Assert.That(shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(Area(shape, 8), Is.EqualTo(12).Within(1e-5));

            shape.moreOutlines = null;
            Assert.DoesNotThrow(() => Area(shape, 8), "not validated yet");
            shape.Validate();
            Assert.That(shape.OutlineCount, Is.EqualTo(1));
        }

        [Test]
        public void ItsOutlines_ArePartOfItsHash_AndOfACopy()
        {
            static UnityEngine.Hash128 HashOf(Curve2D shape)
            {
                var hash = new UnityEngine.Hash128();
                shape.AppendTo(ref hash);
                return hash;
            }
            var shape = SquareWithHole();
            var copy  = new Curve2D(shape);
            Assert.That(HashOf(copy), Is.EqualTo(HashOf(shape)));
            copy.moreOutlines[0].operation = ShapeOperation.Additive;
            Assert.That(shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive), "a copy of its own");
            Assert.That(HashOf(copy), Is.Not.EqualTo(HashOf(shape)));
            copy = new Curve2D(shape);
            copy.moreOutlines[0].firstPoint = 5;
            Assert.That(HashOf(copy), Is.Not.EqualTo(HashOf(shape)));
        }

        [Test]
        public void AnOpenShape_IsItsFirstOutline()
        {
            var shape = SquareWithHole();
            shape.closed = false;
            using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
            Assert.That(blob.Value.controlPoints.Length, Is.EqualTo(4));
            Assert.That(blob.Value.outlineEnds.Length, Is.EqualTo(1));
        }

        static readonly CurveControlPoint2D[] s_Inside = { new(1, 1), new(2, 1), new(2, 2), new(1, 2) };

        [Test]
        public void IsFilledAt_GoesByTheOutlinesInOrder()
        {
            var square = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));
            var holed  = square.WithOutline(s_Inside, ShapeOperation.Subtractive);
            var island = holed.WithOutline(new CurveControlPoint2D[] { new(1.25f, 1.25f), new(1.75f, 1.25f), new(1.75f, 1.75f), new(1.25f, 1.75f) }, ShapeOperation.Additive);
            Assert.That(square.IsFilledAt(new Vector2(1.5f, 1.5f)), Is.True);
            Assert.That(square.IsFilledAt(new Vector2(5, 1)),       Is.False, "outside");
            Assert.That(holed.IsFilledAt(new Vector2(1.5f, 1.5f)),  Is.False, "in the hole");
            Assert.That(holed.IsFilledAt(new Vector2(3, 3)),        Is.True,  "beside the hole");
            Assert.That(island.IsFilledAt(new Vector2(1.5f, 1.5f)), Is.True,  "filled again in the hole");
        }

        // as it is built: the middle of a star its outline goes round twice is filled too
        [Test]
        public void AnOutlineThatCrossesItself_IsFilledWhereverItGoesRound()
        {
            var star = new Curve2D(new CurveControlPoint2D(0, 3), new CurveControlPoint2D(2, -3), new CurveControlPoint2D(-3, 1), new CurveControlPoint2D(3, 1), new CurveControlPoint2D(-2, -3));
            Assert.That(star.IsFilledAt(Vector2.zero), Is.True, "in the middle");
            Assert.That(star.IsFilledAt(new Vector2(0, 2)),  Is.True, "in a point of it");
            Assert.That(star.IsFilledAt(new Vector2(0, -2)), Is.False, "between two points of it");
        }

        // Crossings at rounded places next to corners their sides run past: no piece is left too thin for a brush, and the
        // pieces still fill the same, each corner between two of them a corner of both
        [Test]
        public void CornersAlmostOnALine_LeaveNoSlivers()
        {
            var random = new Unity.Mathematics.Random(0x5EED0002u);
            for (int run = 0; run < 800; run++)
            {
                var shape = new Curve2D(RandomOutline(ref random));
                for (int o = random.NextInt(1, 4); o > 0; o--)
                    shape = shape.WithOutline(RandomOutline(ref random), random.NextInt(3) > 0 ? ShapeOperation.Subtractive : ShapeOperation.Additive);

                using var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp);
                if (!blob.Value.ConvexPartition(1, out var vertices, out var ends, Allocator.Temp))
                    continue;
                for (int p = 0, start = 0; p < ends.Length; start = ends[p], p++)
                {
                    double area = 0, size = 0;
                    for (int v = start; v < ends[p]; v++)
                    {
                        double2 a = vertices[v].position, b = vertices[v + 1 == ends[p] ? start : v + 1].position;
                        area += (a.x * b.y - b.x * a.y) * 0.5;
                        for (int w = start; w < v; w++)
                            size = math.max(size, math.distance(a, vertices[w].position));
                        if (vertices[v].cut && !HasSide(vertices, ends, vertices[v + 1 == ends[p] ? start : v + 1].position, vertices[v].position))
                            Assert.Fail($"run {run}: the cut from {a} to {b} has nothing on its other side");
                    }
                    Assert.That(area / size, Is.GreaterThan(1e-5), $"run {run}: piece {p}");
                }
                vertices.Dispose();
                ends.Dispose();
            }
        }

        static CurveControlPoint2D[] RandomOutline(ref Unity.Mathematics.Random random)
        {
            var points = new CurveControlPoint2D[random.NextInt(3, 7)];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CurveControlPoint2D(random.NextInt(-8, 9), random.NextInt(-8, 9));
            return points;
        }

        static bool HasSide(Unity.Collections.LowLevel.Unsafe.UnsafeList<SegmentVertex> vertices, Unity.Collections.LowLevel.Unsafe.UnsafeList<int> ends, float2 from, float2 to)
        {
            for (int p = 0, start = 0; p < ends.Length; start = ends[p], p++)
            {
                for (int v = start; v < ends[p]; v++)
                {
                    if (math.all(vertices[v].position == from) && math.all(vertices[v + 1 == ends[p] ? start : v + 1].position == to))
                        return true;
                }
            }
            return false;
        }

        [Test]
        public void AnOutline_StartsAsAHoleOnlyInsideTheShape()
        {
            var square = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));
            Assert.That(square.OperationFor(s_Inside), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(square.OperationFor(new CurveControlPoint2D[] { new(3, 3), new(6, 3), new(6, 6) }), Is.EqualTo(ShapeOperation.Additive), "partly outside");
            Assert.That(square.WithOutline(s_Inside, ShapeOperation.Subtractive).OperationFor(s_Inside), Is.EqualTo(ShapeOperation.Additive), "in a hole");
        }

        [Test]
        public void WithoutOutline_TakesOnlyThatOneOut()
        {
            var square = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(4, 0), new CurveControlPoint2D(4, 4), new CurveControlPoint2D(0, 4));
            var holed  = square.WithOutlineInTheMiddle(ShapeLibrary.Square());
            Assert.That(holed.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(holed.WithoutOutline(1).controlPoints, Is.EqualTo(square.controlPoints));
            Assert.That(holed.WithoutOutline(0).OutlineCount, Is.EqualTo(1));
            Assert.That(holed.WithoutOutline(0).GetOperation(0), Is.EqualTo(ShapeOperation.Additive), "the first outline is always added");
            Assert.That(square.WithoutOutline(0), Is.Null);
        }

        // every point of it as far from its middle, its arcs meeting with nothing between them
        [Test]
        public void ACircleInTheMiddle_IsRound_AndAHoleInAFilledShape()
        {
            var shape  = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(6, 0), new CurveControlPoint2D(6, 9), new CurveControlPoint2D(0, 9));
            var circle = shape.WithOutlineInTheMiddle(ShapeLibrary.Circle());
            Assert.That(circle.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            using var vertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends     = new NativeList<int>(Allocator.Temp);
            using (var blob = ChiselCurve2DBlob.Convert(circle, Allocator.Temp))
                blob.Value.AddPathVertices(16, vertices, ends);
            Assert.That(ends[1] - ends[0], Is.GreaterThanOrEqualTo(16));
            for (int v = ends[0]; v < ends[1]; v++)
            {
                var next = v + 1 < ends[1] ? v + 1 : ends[0];
                Assert.That(math.distance(vertices[v].position, new float2(3, 4.5f)), Is.EqualTo(1).Within(1e-4f), $"{vertices[v].position}");
                Assert.That(math.distance(vertices[v].position, vertices[next].position), Is.GreaterThan(0.05f), $"{vertices[v].position}");
            }
        }

        [Test]
        public void PointsOnTheNext_AreThoseWithoutASideBetweenThem()
        {
            static List<int> Found(Curve2D shape)
            {
                var found = new List<int>();
                shape.GetPointsOnTheNext(found);
                return found;
            }
            var points = new CurveControlPoint2D[] { new(0, 0), new(4, 0), new(4, 0), new(4, 4), new(0, 0) };
            var shape  = new Curve2D(points).WithOutline(new CurveControlPoint2D[] { new(0, 0), new(1, 0), new(1, 1) }, ShapeOperation.Additive);
            Assert.That(Found(shape), Is.EqualTo(new[] { 1, 4 }), "not where another outline has a point");
            Assert.That(Found(new Curve2D(false, points)), Is.EqualTo(new[] { 1 }), "an open shape doesn't go back to its start");
            Assert.That(Found(new Curve2D(new CurveControlPoint2D(1, 1))), Is.Empty);

            points[1].constraint2 = ControlPointConstraint.Broken;
            points[1].tangent2    = new Vector2(-1, 1);
            Assert.That(Found(new Curve2D(points)), Is.EqualTo(new[] { 4 }), "a curve goes from the one to the other");
            points[1].constraint2 = ControlPointConstraint.Straight;
            Assert.That(Found(new Curve2D(points)), Is.EqualTo(new[] { 1, 4 }), "a tangent that isn't used");
        }

        // what makes them worth a warning
        [Test]
        public void PointsInOnePlace_ArentRounded([Values] bool inOnePlace)
        {
            static CurveControlPoint2D Rounded(float x, float y) =>
                new(x, y) { constraint1 = ControlPointConstraint.Rounded, constraint2 = ControlPointConstraint.Rounded, radius = 0.5f };
            var shape = new Curve2D(inOnePlace ? new CurveControlPoint2D[] { new(0, 0), new(4, 0), Rounded(4, 4), Rounded(4, 4), new(0, 4) }
                                               : new CurveControlPoint2D[] { new(0, 0), new(4, 0), Rounded(4, 4), new(0, 4) });
            using var vertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends     = new NativeList<int>(Allocator.Temp);
            using (var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp))
                blob.Value.AddPathVertices(16, vertices, ends);
            var corners = 0;
            foreach (var vertex in vertices)
                corners += math.all(vertex.position == new float2(4, 4)) ? 1 : 0;
            Assert.That(corners > 0, Is.EqualTo(inOnePlace), "the sharp corner is there");
        }

        static CurveControlPoint2D[] Triangle(float x) => new[] { new CurveControlPoint2D(x, 0), new CurveControlPoint2D(x + 1, 0), new CurveControlPoint2D(x, 1) };

        // Outlines put in another order keep their points, with their ids, and what they do; the one put first is added
        [Test]
        public void WithOutlinesInOrder_MovesWholeOutlines_TheFirstAdded()
        {
            var shape = SquareWithHole().WithOutline(Triangle(5), ShapeOperation.Additive);
            var ids   = System.Array.ConvertAll(shape.controlPoints, point => point.id);

            var turned = shape.WithOutlinesInOrder(new[] { 2, 0, 1 });
            Assert.That(turned.OutlineCount, Is.EqualTo(3));
            for (int o = 0; o < 3; o++)
            {
                var from = new[] { 2, 0, 1 }[o];
                Assert.That(turned.controlPoints[turned.OutlineStart(o)..turned.OutlineEnd(o)], Is.EqualTo(shape.controlPoints[shape.OutlineStart(from)..shape.OutlineEnd(from)]), $"outline {o}");
            }
            Assert.That(turned.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));
            Assert.That(turned.GetOperation(2), Is.EqualTo(ShapeOperation.Subtractive), "the hole still cuts");
            Assert.That(System.Array.ConvertAll(shape.controlPoints, point => point.id), Is.EqualTo(ids), "the shape it came from is as it was");

            // a hole put first has nothing before it to cut, so it is added
            var holeFirst = shape.WithOutlinesInOrder(new[] { 1, 0, 2 });
            Assert.That(holeFirst.GetOperation(0), Is.EqualTo(ShapeOperation.Additive));
            Assert.That(holeFirst.GetOperation(1), Is.EqualTo(ShapeOperation.Additive), "what was first is still added");

            Assert.That(shape.WithOutlinesInOrder(new[] { 0, 1, 2 }), Is.SameAs(shape), "the same order is the same shape");
        }

        [Test]
        public void WithOutlinesInOrder_RefusesAnOrderThatIsntOfEveryOutlineOnce()
        {
            var shape = SquareWithHole();
            Assert.That(() => shape.WithOutlinesInOrder(new[] { 0 }),       Throws.ArgumentException);
            Assert.That(() => shape.WithOutlinesInOrder(new[] { 1, 1 }),    Throws.ArgumentException);
            Assert.That(() => shape.WithOutlinesInOrder(new[] { 0, 2 }),    Throws.ArgumentException);
            Assert.That(() => shape.WithOutlinesInOrder(null),              Throws.ArgumentNullException);
        }

        [Test]
        public void WithOutlineSplit_CutsAnOutlineInTwoBetweenTwoPoints_AndFillsWhatItDid()
        {
            var shape = SquareWithHole();
            var split = shape.WithOutlineSplit(0, 2);
            Assert.That(split, Is.Not.Null);
            Assert.That(split.OutlineCount, Is.EqualTo(3));
            Assert.That(PositionsOf(split, 0), Is.EqualTo(new[] { new Vector2(-2, -2), new Vector2(2, -2), new Vector2(2, 2) }));
            Assert.That(PositionsOf(split, 1), Is.EqualTo(new[] { new Vector2(2, 2), new Vector2(-2, 2), new Vector2(-2, -2) }));
            Assert.That(split.GetOperation(1), Is.EqualTo(ShapeOperation.Additive));
            Assert.That(split.GetOperation(2), Is.EqualTo(ShapeOperation.Subtractive), "the hole still cuts both halves");
            Assert.That(PositionsOf(split, 2), Is.EqualTo(PositionsOf(shape, 1)));
            Assert.That(Area(split, 4), Is.EqualTo(Area(shape, 4)).Within(1e-4));
        }

        [Test]
        public void WithOutlineSplit_OfAHole_GivesTwoHoles()
        {
            var shape = new Curve2D(Square(4)).WithOutline(Square(1), ShapeOperation.Subtractive);
            var split = shape.WithOutlineSplit(5, 7);
            Assert.That(split.OutlineCount, Is.EqualTo(3));
            Assert.That(split.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(split.GetOperation(2), Is.EqualTo(ShapeOperation.Subtractive));
            Assert.That(Area(split, 4), Is.EqualTo(Area(shape, 4)).Within(1e-4));
        }

        [Test]
        public void WithOutlineSplit_TheNewSideIsStraight_AndTheOtherSidesKeepTheirCurves()
        {
            var points = Square(2);
            points[0].constraint1 = points[0].constraint2 = ControlPointConstraint.Mirrored;
            // the side arriving bulges out to the left, the one leaving runs along the bottom
            points[0].tangent1 = new Vector2(1, 0);
            points[0].tangent2 = new Vector2(-1, 0);
            var split = new Curve2D(points).WithOutlineSplit(0, 2);
            var first = split.controlPoints[0];
            Assert.That(first.constraint1, Is.EqualTo(ControlPointConstraint.Straight), "arrives along the new side");
            Assert.That(first.constraint2, Is.EqualTo(ControlPointConstraint.Broken), "a curve on one side mirrors nothing");
            Assert.That(first.tangent2, Is.EqualTo(new Vector2(-1, 0)));
            var last = split.controlPoints[^1];
            Assert.That(last.constraint2, Is.EqualTo(ControlPointConstraint.Straight), "leaves along the new side");
            Assert.That(last.constraint1, Is.EqualTo(ControlPointConstraint.Broken));
            Assert.That(last.tangent1, Is.EqualTo(new Vector2(1, 0)));
        }

        // an L: its inside corner is the fourth point
        static Curve2D L() => new Curve2D(new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(2, 1),
                                                  new CurveControlPoint2D(1, 1), new CurveControlPoint2D(1, 2), new CurveControlPoint2D(0, 2) });

        [Test]
        public void SplitRefusal_SaysWhyAnOutlineCantBeSplit()
        {
            var shape = SquareWithHole();
            Assert.That(shape.SplitRefusal(0, 2), Is.EqualTo(ShapeSplitRefusal.None));
            Assert.That(shape.SplitRefusal(1, 1), Is.EqualTo(ShapeSplitRefusal.SamePoint));
            Assert.That(shape.SplitRefusal(0, 1), Is.EqualTo(ShapeSplitRefusal.NextToEachOther));
            Assert.That(shape.SplitRefusal(3, 0), Is.EqualTo(ShapeSplitRefusal.NextToEachOther), "round the end");
            Assert.That(shape.SplitRefusal(0, 5), Is.EqualTo(ShapeSplitRefusal.OtherOutline));
            Assert.That(new Curve2D(shape) { closed = false }.SplitRefusal(0, 2), Is.EqualTo(ShapeSplitRefusal.OpenShape));

            Assert.That(L().SplitRefusal(2, 4), Is.EqualTo(ShapeSplitRefusal.LineLeavesOutline), "outside, past the inside corner");
            Assert.That(L().SplitRefusal(0, 3), Is.EqualTo(ShapeSplitRefusal.None));
            Assert.That(L().SplitRefusal(1, 5), Is.EqualTo(ShapeSplitRefusal.LineLeavesOutline), "across the inside corner's sides");

            var rounded = Square(2);
            rounded[2].constraint1 = rounded[2].constraint2 = ControlPointConstraint.Rounded;
            rounded[2].radius = 0.5f;
            Assert.That(new Curve2D(rounded).SplitRefusal(0, 2), Is.EqualTo(ShapeSplitRefusal.RoundedCorner));
            Assert.That(shape.WithOutlineSplit(0, 1), Is.Null);
        }

        [Test]
        public void SplitRefusal_ALineThroughAnotherPoint_IsRefused()
        {
            // the second point is on the line between the first and the third
            var shape = new Curve2D(new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(1, 0), new CurveControlPoint2D(2, 0),
                                            new CurveControlPoint2D(2, 2), new CurveControlPoint2D(0, 2) });
            Assert.That(shape.SplitRefusal(0, 2), Is.EqualTo(ShapeSplitRefusal.LineLeavesOutline));
        }

        [Test]
        public void SplitRefusal_ALineCrossingACurvedSide_IsRefused()
        {
            // the side from the first point starts upwards, over the line to the third, before it bends back down
            var points = Square(2);
            points[0].constraint1 = points[0].constraint2 = ControlPointConstraint.Mirrored;
            points[0].tangent1 = new Vector2(0, 1);
            points[0].tangent2 = new Vector2(0, -1);
            Assert.That(new Curve2D(points).SplitRefusal(0, 2), Is.EqualTo(ShapeSplitRefusal.LineLeavesOutline));
        }

        // a quad beside both axes, none of its sides alike, and its area
        static CurveControlPoint2D[] Beside() => new[] { new CurveControlPoint2D(1, 1), new CurveControlPoint2D(3, 1), new CurveControlPoint2D(2, 2), new CurveControlPoint2D(1, 2) };
        const double kBesideArea = 1.5;

        [TestCase(ShapeSymmetry.None, 1)]
        [TestCase(ShapeSymmetry.Horizontal, 2)]
        [TestCase(ShapeSymmetry.Vertical, 2)]
        [TestCase(ShapeSymmetry.Horizontal | ShapeSymmetry.Vertical, 4)]
        public void ASymmetricOutline_FillsItsMirrorImagesToo_WithItsOwnSides(ShapeSymmetry symmetry, int copies)
        {
            var shape = new Curve2D(Beside()).WithSymmetry(0, symmetry);
            var shown = new HashSet<int>();
            Assert.That(Area(shape, 8, shown), Is.EqualTo(kBesideArea * copies).Within(1e-5));
            Assert.That(shown, Is.EquivalentTo(new[] { 0, 1, 2, 3 }), "a mirrored side is the side it mirrors");
            Assert.That(shape.IsFilledAt(new Vector2( 1.5f,  1.5f)), Is.True);
            Assert.That(shape.IsFilledAt(new Vector2(-1.5f,  1.5f)), Is.EqualTo((symmetry & ShapeSymmetry.Horizontal) != 0));
            Assert.That(shape.IsFilledAt(new Vector2( 1.5f, -1.5f)), Is.EqualTo((symmetry & ShapeSymmetry.Vertical) != 0));
            Assert.That(shape.IsFilledAt(new Vector2(-1.5f, -1.5f)), Is.EqualTo(copies == 4));
        }

        // the mirror images are applied with their outline, before the outlines after it
        [Test]
        public void ASymmetricHole_IsCutOutOnBothSides_AndAnOutlineAfterItFillsItAgain()
        {
            var shape = new Curve2D(Square(4)).WithOutline(Beside(), ShapeOperation.Subtractive).WithSymmetry(1, ShapeSymmetry.Horizontal);
            Assert.That(Area(shape, 8), Is.EqualTo(64 - 2 * kBesideArea).Within(1e-4));

            var place = new Vector2(-1.5f, 1.5f);
            Assert.That(shape.OutlineAt(place, out var copy), Is.EqualTo(1));
            Assert.That((Vector2)ShapeSymmetries.Mirrored(place, ShapeSymmetry.Horizontal, copy), Is.EqualTo(new Vector2(1.5f, 1.5f)), "where that is on the outline itself");
            Assert.That(shape.OutlineAt(new Vector2(1.5f, 1.5f), out copy), Is.EqualTo(1));
            Assert.That(copy, Is.Zero);

            var patch = new[] { new CurveControlPoint2D(-3.5f, 0.5f), new CurveControlPoint2D(-0.5f, 0.5f), new CurveControlPoint2D(-0.5f, 2.5f), new CurveControlPoint2D(-3.5f, 2.5f) };
            var patched = shape.WithOutline(patch, ShapeOperation.Additive);
            Assert.That(patched.OutlineAt(place), Is.EqualTo(2));
            Assert.That(patched.IsFilledAt(place), Is.True);
            Assert.That(patched.IsFilledAt(new Vector2(1.5f, 1.5f)), Is.False);
        }

        // Half a shape up to the axis, the other half its mirror image. They meet in corners on the axis: 0 on both sides,
        // never -0, as corners are the same when their bits are
        [Test]
        public void AMirroredCornerOnTheAxis_IsTheSameCorner()
        {
            var half = new Curve2D(new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(0, 2) }).WithSymmetry(0, ShapeSymmetry.Horizontal);
            using var blob     = ChiselCurve2DBlob.Convert(half, Allocator.Temp);
            using var vertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends     = new NativeList<int>(Allocator.Temp);
            blob.Value.AddPathVertices(8, vertices, ends);
            Assert.That(ends.Length, Is.EqualTo(2));
            foreach (var vertex in vertices)
                Assert.That(math.any(math.asuint(vertex.position) == 0x80000000u), Is.False, $"{vertex.position}");
            Assert.That(math.asuint(vertices[3].position), Is.EqualTo(math.asuint(vertices[0].position)));
            Assert.That(Area(half, 8), Is.EqualTo(4).Within(1e-5));
        }

        [Test]
        public void Symmetry_IsPartOfItsHash_AndNotOfAShapeFollowedAsALine()
        {
            static UnityEngine.Hash128 HashOf(Curve2D shape)
            {
                var hash = new UnityEngine.Hash128();
                shape.AppendTo(ref hash);
                return hash;
            }
            var shape = new Curve2D(Beside());
            Assert.That(HashOf(shape.WithSymmetry(0, ShapeSymmetry.Vertical)), Is.Not.EqualTo(HashOf(shape)));
            Assert.That(HashOf(shape.WithSymmetry(0, ShapeSymmetry.Vertical)), Is.Not.EqualTo(HashOf(shape.WithSymmetry(0, ShapeSymmetry.Horizontal))));

            static int Outlines(Curve2D shape, bool firstOutlineOnly)
            {
                using var blob     = ChiselCurve2DBlob.Convert(shape, Allocator.Temp, firstOutlineOnly);
                using var vertices = new NativeList<SegmentVertex>(Allocator.Temp);
                using var ends     = new NativeList<int>(Allocator.Temp);
                blob.Value.AddPathVertices(8, vertices, ends);
                return ends.Length;
            }
            var mirrored = shape.WithSymmetry(0, ShapeSymmetry.Vertical);
            Assert.That(Outlines(mirrored, false), Is.EqualTo(2));
            Assert.That(Outlines(mirrored, true),  Is.EqualTo(1));
            Assert.That(Outlines(new Curve2D(mirrored) { closed = false }, false), Is.EqualTo(1));
        }

        static ShapeSymmetry[] SymmetriesOf(Curve2D shape)
        {
            var symmetries = new ShapeSymmetry[shape.OutlineCount];
            for (int o = 0; o < symmetries.Length; o++)
                symmetries[o] = shape.GetSymmetry(o);
            return symmetries;
        }

        // every edit that makes the outlines anew takes their symmetry along
        [Test]
        public void EditsOfOutlines_KeepTheirSymmetry()
        {
            const ShapeSymmetry kAcross = ShapeSymmetry.Horizontal, kUpDown = ShapeSymmetry.Vertical, kBoth = kAcross | kUpDown;
            var shape = new Curve2D(Square(4)).WithSymmetry(0, kUpDown).WithOutline(Beside(), ShapeOperation.Subtractive, kAcross).WithOutline(Triangle(6), ShapeOperation.Additive, kBoth);

            Assert.That(SymmetriesOf(shape), Is.EqualTo(new[] { kUpDown, kAcross, kBoth }));
            Assert.That(SymmetriesOf(new Curve2D(shape)), Is.EqualTo(new[] { kUpDown, kAcross, kBoth }));
            Assert.That(SymmetriesOf(shape.WithOutlinesInOrder(new[] { 2, 0, 1 })), Is.EqualTo(new[] { kBoth, kUpDown, kAcross }));
            Assert.That(SymmetriesOf(shape.WithoutOutline(0)), Is.EqualTo(new[] { kAcross, kBoth }));
            Assert.That(SymmetriesOf(shape.WithOutlineSplit(4, 6)), Is.EqualTo(new[] { kUpDown, kAcross, kAcross, kBoth }));
            Assert.That(SymmetriesOf(shape.WithOutlineSplit(0, 2)), Is.EqualTo(new[] { kUpDown, kUpDown, kAcross, kBoth }));
            Assert.That(SymmetriesOf(shape.WithPointOnSide(5, new Vector2(2.5f, 1.5f), out _)), Is.EqualTo(new[] { kUpDown, kAcross, kBoth }));
            Assert.That(SymmetriesOf(shape.WithOperation(1, ShapeOperation.Additive)), Is.EqualTo(new[] { kUpDown, kAcross, kBoth }));
        }

        // curved, rounded and smooth, so every part of a point is mirrored
        [Test]
        public void SymmetryApplied_MakesTheMirrorImagesOutlines_ThatFillTheSame()
        {
            const ShapeSymmetry kBoth = ShapeSymmetry.Horizontal | ShapeSymmetry.Vertical;
            var points = Beside();
            points[0].constraint1 = points[0].constraint2 = ControlPointConstraint.Rounded;
            points[0].radius      = 0.25f;
            points[1].constraint2 = ControlPointConstraint.Broken;
            points[1].tangent2    = new Vector2(-0.5f, -0.25f);
            points[1].smoothSide  = true;
            var shape = new Curve2D(Square(4)).WithOutline(points, ShapeOperation.Subtractive, kBoth).WithOutline(Triangle(6), ShapeOperation.Additive, ShapeSymmetry.Vertical);

            var applied = shape.WithSymmetryApplied(new[] { 1 });
            Assert.That(applied.OutlineCount, Is.EqualTo(6));
            for (int o = 1; o <= 4; o++)
            {
                Assert.That(applied.GetOperation(o), Is.EqualTo(ShapeOperation.Subtractive));
                Assert.That(applied.GetSymmetry(o),  Is.EqualTo(ShapeSymmetry.None));
                Assert.That(applied.controlPoints[applied.OutlineStart(o) + 1].smoothSide, Is.True);
            }
            Assert.That(applied.GetSymmetry(5), Is.EqualTo(ShapeSymmetry.Vertical), "only of those asked for");
            Assert.That(System.Array.ConvertAll(applied.controlPoints, point => point.id), Is.Unique);
            Assert.That(applied.controlPoints[4].id, Is.EqualTo(shape.controlPoints[4].id), "the outline itself is the one it was");
            Assert.That(Area(applied, 8), Is.EqualTo(Area(shape, 8)).Within(1e-5));
            Assert.That(shape.WithSymmetryApplied(new[] { 0 }), Is.Null, "nothing to apply");
        }

        static Vector2[] PositionsOf(Curve2D shape, int outline)
        {
            var positions = new Vector2[shape.OutlineEnd(outline) - shape.OutlineStart(outline)];
            for (int p = 0; p < positions.Length; p++)
                positions[p] = shape.controlPoints[shape.OutlineStart(outline) + p].position;
            return positions;
        }
    }
}
