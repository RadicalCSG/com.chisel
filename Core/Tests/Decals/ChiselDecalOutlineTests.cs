using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The edges round what a polygon decal covers (ChiselDecalOutline.GetEdges)
    [TestFixture]
    public class ChiselDecalOutlineTests
    {
        const int kSegments = DecalShapes.kCurveSegments;

        static readonly Vector2[] kLShape = { new(-0.8f, -0.4f), new(0.8f, -0.4f), new(0.8f, 0), new(0, 0), new(0, 0.4f), new(-0.8f, 0.4f) };
        const double kLShapeArea = 0.96;

        static readonly Vector2[] kSquare = { new(0, 0), new(1, 0), new(1, 1), new(0, 1) };

        static Vector2[] Square(float min, float max) => new Vector2[] { new(min, min), new(max, min), new(max, max), new(min, max) };

        static Vector2[] Rectangle(float minX, float minY, float maxX, float maxY) => new Vector2[] { new(minX, minY), new(maxX, minY), new(maxX, maxY), new(minX, maxY) };

        static CurveControlPoint2D[] PointsOf(Vector2[] corners) => System.Array.ConvertAll(corners, corner => new CurveControlPoint2D(corner));

        static Curve2D ShapeOf(Vector2[] corners) => new(PointsOf(corners));

        // The edges of a shape, checked to be an outline: closed at every corner, and only meeting at their ends
        static List<float2x2> EdgesOf(Curve2D shape)
        {
            var edges = new List<float2x2>();
            Assert.That(ChiselDecalOutline.GetEdges(shape, kSegments, edges), Is.True);
            Assert.That(edges, Is.Not.Empty);

            var leaving = new Dictionary<float2, int>();
            var pairs   = new HashSet<(float2, float2)>();
            foreach (var edge in edges)
            {
                Assert.That(math.any(edge.c0 != edge.c1), Is.True, "an edge has a length");
                Assert.That(pairs.Add((edge.c0, edge.c1)), Is.True, $"the edge from {edge.c0} to {edge.c1} is there once");
                Assert.That(pairs.Contains((edge.c1, edge.c0)), Is.False, $"the edge from {edge.c0} to {edge.c1} doesn't run back too");
                leaving[edge.c0] = leaving.TryGetValue(edge.c0, out var from) ? from + 1 : 1;
                leaving[edge.c1] = leaving.TryGetValue(edge.c1, out var to) ? to - 1 : -1;
            }
            foreach (var corner in leaving)
                Assert.That(corner.Value, Is.Zero, $"as many edges leave {corner.Key} as arrive");

            for (int i = 0; i < edges.Count; i++)
            {
                for (int j = 0; j < i; j++)
                {
                    float2 a = edges[i].c0, b = edges[i].c1, c = edges[j].c0, d = edges[j].c1;
                    Assert.That(ChiselCurve2DBlob.Crossing(a, b, c, d, out _), Is.False, $"{a} - {b} crosses {c} - {d}");
                    Assert.That(ConvexDecomposition.InsideSegment(c, a, b) || ConvexDecomposition.InsideSegment(d, a, b) ||
                                ConvexDecomposition.InsideSegment(a, c, d) || ConvexDecomposition.InsideSegment(b, c, d), Is.False,
                                $"{a} - {b} and {c} - {d} meet between their ends");
                }
            }
            return edges;
        }

        // What the edges go round, counter-clockwise: what lies on their left
        static double AreaOf(List<float2x2> edges)
        {
            var area = 0.0;
            foreach (var edge in edges)
                area += ((double)edge.c0.x * edge.c1.y - (double)edge.c1.x * edge.c0.y) * 0.5;
            return area;
        }

        static bool Covers(List<float2x2> edges, float2 place) => ChiselDecalOutline.Covers(edges, place);

        [Test]
        public void AnOutline_KeepsItsSides_WithWhatItCoversOnTheirLeft_EitherWayRound([Values(false, true)] bool clockwise)
        {
            var corners = (Vector2[])kLShape.Clone();
            if (clockwise)
                System.Array.Reverse(corners);
            var edges = EdgesOf(ShapeOf(corners));
            Assert.That(edges.Count, Is.EqualTo(corners.Length));
            Assert.That(AreaOf(edges), Is.EqualTo(kLShapeArea).Within(1e-5));
            Assert.That(Covers(edges, new float2(-0.4f, 0.2f)), Is.True, "in the L");
            Assert.That(Covers(edges, new float2(0.4f, 0.2f)), Is.False, "in its notch");
        }

        [Test]
        public void AHole_IsLeftOpen_ItsEdgesTheOtherWayRound()
        {
            var edges = EdgesOf(ShapeOf(Square(0, 4)).WithOutline(PointsOf(Square(1, 3)), ShapeOperation.Subtractive));
            Assert.That(edges.Count, Is.EqualTo(8));
            Assert.That(AreaOf(edges), Is.EqualTo(12).Within(1e-4));
            Assert.That(Covers(edges, new float2(2.1f, 1.9f)), Is.False, "in the hole");
            Assert.That(Covers(edges, new float2(0.4f, 1.9f)), Is.True, "beside it");
        }

        // a side bulging out adds what lies between its curve and its line
        [Test]
        public void ACurvedSide_IsCutIntoSegments()
        {
            var shape = ShapeOf(kSquare);
            shape.controlPoints[1].constraint2 = ControlPointConstraint.Mirrored;
            shape.controlPoints[2].constraint1 = ControlPointConstraint.Mirrored;
            shape.controlPoints[1].tangent2 = new Vector2(-0.5f, 0);
            shape.controlPoints[2].tangent1 = new Vector2(-0.5f, 0);
            var edges = EdgesOf(shape);
            Assert.That(edges.Count, Is.GreaterThanOrEqualTo(3 + kSegments));
            Assert.That(AreaOf(edges), Is.GreaterThan(1.2));
            Assert.That(Covers(edges, new float2(1.2f, 0.51f)), Is.True, "in the bulge");
        }

        // what two outlines both cover is covered once: no edge of the one runs through the other
        [Test]
        public void OverlappingOutlines_AreOneOutline()
        {
            var edges = EdgesOf(ShapeOf(Square(0, 2)).WithOutline(PointsOf(Square(1, 3)), ShapeOperation.Additive));
            Assert.That(edges.Count, Is.EqualTo(8));
            Assert.That(AreaOf(edges), Is.EqualTo(7).Within(1e-5));
            Assert.That(Covers(edges, new float2(1.5f, 1.5f)), Is.True, "where they overlap");
            Assert.That(Covers(edges, new float2(2.5f, 0.5f)), Is.False, "beside both");
        }

        [Test]
        public void OutlinesSideBySide_HaveNoEdgeBetweenThem()
        {
            var edges = EdgesOf(ShapeOf(Rectangle(0, 0, 1, 1)).WithOutline(PointsOf(Rectangle(1, 0, 2, 1)), ShapeOperation.Additive));
            Assert.That(edges.Count, Is.EqualTo(6));
            Assert.That(AreaOf(edges), Is.EqualTo(2).Within(1e-5));
        }

        [Test]
        public void AnIntersectingOutline_LeavesWhatBothCover()
        {
            var edges = EdgesOf(ShapeOf(Square(0, 2)).WithOutline(PointsOf(Square(1, 3)), ShapeOperation.Intersecting));
            Assert.That(edges.Count, Is.EqualTo(4));
            Assert.That(AreaOf(edges), Is.EqualTo(1).Within(1e-5));
        }

        // a hole that reaches past the outline cuts a notch out of it
        [Test]
        public void AHoleAcrossTheOutlinesSide_CutsANotch()
        {
            var edges = EdgesOf(ShapeOf(Square(0, 2)).WithOutline(PointsOf(Rectangle(1, 0.5f, 3, 1.5f)), ShapeOperation.Subtractive));
            Assert.That(edges.Count, Is.EqualTo(8));
            Assert.That(AreaOf(edges), Is.EqualTo(3).Within(1e-5));
        }

        [Test]
        public void AMirrorImage_IsCoveredToo()
        {
            var shape = ShapeOf(Rectangle(1, 0, 2, 1)).WithSymmetry(0, ShapeSymmetry.Horizontal);
            var edges = EdgesOf(shape);
            Assert.That(AreaOf(edges), Is.EqualTo(2).Within(1e-5));
            Assert.That(Covers(edges, new float2(1.5f, 0.5f)), Is.True, "the outline");
            Assert.That(Covers(edges, new float2(0, 0.5f)), Is.False, "between it and its mirror image");
        }

        [Test]
        public void ARoundOutline_KeepsEveryCorner([Values(5, 6, 7, 32)] int count)
        {
            var corners = new Vector2[count];
            for (int i = 0; i < count; i++)
                corners[i] = new Vector2(Mathf.Cos(i * 2 * Mathf.PI / count), Mathf.Sin(i * 2 * Mathf.PI / count));
            var edges = EdgesOf(ShapeOf(corners));
            Assert.That(edges.Count, Is.EqualTo(count));
            Assert.That(AreaOf(edges), Is.EqualTo(count * 0.5 * math.sin(2 * math.PI_DBL / count)).Within(1e-5));
        }

        [Test]
        public void AnOutlineCrossingItself_IsCoveredLoopByLoop()
        {
            var edges = EdgesOf(ShapeOf(new Vector2[] { new(0, 0), new(1, 1), new(1, 0), new(0, 1) }));
            Assert.That(AreaOf(edges), Is.EqualTo(0.5).Within(1e-5));
            Assert.That(Covers(edges, new float2(0.2f, 0.5f)), Is.True);
            Assert.That(Covers(edges, new float2(0.5f, 0.2f)), Is.False);
        }

        [Test]
        public void AnOpenShape_IsTakenAsClosed_AndLeftAsItIs()
        {
            var shape = ShapeOf(kSquare);
            shape.closed = false;
            Assert.That(AreaOf(EdgesOf(shape)), Is.EqualTo(1).Within(1e-5));
            Assert.That(shape.closed, Is.False);
        }

        static IEnumerable<TestCaseData> ShapesFillingNothing()
        {
            yield return new TestCaseData(null).SetName("AShapeFillingNothing_HasNoEdges(none)");
            yield return new TestCaseData(ShapeOf(new Vector2[] { new(0, 0), new(1, 0) })).SetName("AShapeFillingNothing_HasNoEdges(two points)");
            yield return new TestCaseData(ShapeOf(new Vector2[] { new(0, 0), new(1, 0), new(2, 0) })).SetName("AShapeFillingNothing_HasNoEdges(on a line)");
            yield return new TestCaseData(ShapeOf(new Vector2[] { new(0, 0), new(1, 0), new(float.NaN, 1) })).SetName("AShapeFillingNothing_HasNoEdges(not a number)");
            yield return new TestCaseData(ShapeOf(Square(0, 1)).WithOutline(PointsOf(Square(-1, 2)), ShapeOperation.Subtractive)).SetName("AShapeFillingNothing_HasNoEdges(all of it a hole)");
        }

        [TestCaseSource(nameof(ShapesFillingNothing))]
        public void AShapeFillingNothing_HasNoEdges(Curve2D shape)
        {
            var edges = new List<float2x2> { default };
            Assert.That(ChiselDecalOutline.GetEdges(shape, kSegments, edges), Is.False);
            Assert.That(edges, Is.Empty);
        }
    }
}
