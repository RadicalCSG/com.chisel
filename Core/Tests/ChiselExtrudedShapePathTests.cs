using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // An extruded shape goes along every step of its path, a brush for each piece of the shape along each, and its path
    // points keep the rotations they're given
    [TestFixture]
    public class ChiselExtrudedShapePathTests
    {
        static Curve2D Square() => new(new[] { new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1) });

        // two pieces
        static Curve2D L() => new(new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(2, 1),
                                          new CurveControlPoint2D(1, 1), new CurveControlPoint2D(1, 2), new CurveControlPoint2D(0, 2) });

        static ChiselExtrudedShapeDefinition Extruded(Curve2D shape, params ChiselPathPoint[] path)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = shape;
            if (path.Length > 0)
                definition.path = new ChiselPath(path);
            return definition;
        }

        // points one apart, straight up, none turned
        static ChiselPathPoint[] Straight(int count)
        {
            var points = new ChiselPathPoint[count];
            for (int i = 0; i < count; i++)
                points[i] = new ChiselPathPoint(new Vector3(0, i, 0));
            return points;
        }

        static void AssertAlongTheSteps(List<(float3[] vertices, float4[] planes)> brushes, int pieces, int steps)
        {
            Assert.That(brushes.Count, Is.EqualTo(pieces * steps), "brushes");
            // a piece's brushes one after another, each from one step to the next
            for (int b = 0; b < brushes.Count; b++)
            {
                var step = b % steps;
                foreach (var vertex in brushes[b].vertices)
                    Assert.That(vertex.y, Is.InRange(step - 1e-4f, step + 1 + 1e-4f), $"brush {b}");
            }
        }

        [Test]
        public void APath_IsABrushAlongEachOfItsSteps([Values(2, 3, 5)] int points)
        {
            AssertAlongTheSteps(ChiselRevolvedShapeBrushTests.Brushes(Extruded(Square(), Straight(points))), 1, points - 1);
        }

        [Test]
        public void APath_IsABrushForEachPieceAlongEachOfItsSteps()
        {
            AssertAlongTheSteps(ChiselRevolvedShapeBrushTests.Brushes(Extruded(L(), Straight(3))), 2, 2);
        }

        // The point after the end, off the way the path goes, turns the shape's plane there: the shape's corners where the
        // path ends are where that plane has them
        [Test]
        public void APathsPointAfterItsEnd_TurnsTheShape()
        {
            var definition = Extruded(Square(), new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)));
            definition.path.afterEnd = Quaternion.AngleAxis(60, Vector3.right) * Vector3.up;
            var brushes  = ChiselRevolvedShapeBrushTests.Brushes(definition);
            var matrices = ChiselPathCurveTests.Matrices(definition.path, definition.path.curveSegments);
            var matrix   = (Matrix4x4)matrices[matrices.Count - 1];
            Assert.That(Vector3.Angle(matrix.GetColumn(2), Vector3.up), Is.EqualTo(30).Within(1e-2f), "halfway between the path and the point after it");
            foreach (var corner in Square().controlPoints)
            {
                var expected = (float3)matrix.MultiplyPoint(new Vector3(corner.position.x, corner.position.y, 0));
                var found = false;
                foreach (var brush in brushes)
                    foreach (var vertex in brush.vertices)
                        found |= math.distance(vertex, expected) < 1e-4f;
                Assert.That(found, Is.True, $"the corner {corner.position} at the end, at {expected}");
            }
        }

        // The end twisted round the way the path goes (the shape turned in its own plane): the sides of each step don't
        // lie in planes, yet every brush is convex
        [Test]
        public void ATwistedPath_IsMadeOfConvexBrushes([Values(20, 60, 120)] float degrees)
        {
            var twisted = new ChiselPathPoint(new Vector3(0, 2, 0)) { roll = degrees };
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(Extruded(Square(), new ChiselPathPoint(Vector3.zero), twisted));
            Assert.That(brushes.Count, Is.GreaterThan(1), "twisted in steps");
            for (int b = 0; b < brushes.Count; b++)
            {
                var (vertices, planes) = brushes[b];
                foreach (var plane in planes)
                {
                    foreach (var vertex in vertices)
                        Assert.That(math.dot(plane.xyz, vertex) + plane.w, Is.LessThan(1e-4f), $"brush {b} isn't convex");
                }
            }
        }

        [Test]
        public void APathPointScaledInTheSceneView_KeepsItsScale()
        {
            var definition = Extruded(Square(), new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)));
            var scaled = new ChiselPathPoint(new Vector3(0, 2, 0), 2);
            definition.OnEdit(new FakeChiselHandles { pathPointToMove = 1, pathPointMovedTo = scaled });
            // and the next time it's drawn
            definition.OnEdit(new FakeChiselHandles());

            Assert.That(definition.path.segments[1].scale, Is.EqualTo(2));
        }

        static void AssertRightSideOut(List<(float3[] vertices, float4[] planes)> brushes)
        {
            for (int b = 0; b < brushes.Count; b++)
            {
                var (vertices, planes) = brushes[b];
                var center = float3.zero;
                foreach (var vertex in vertices)
                    center += vertex;
                center /= vertices.Length;
                foreach (var plane in planes)
                    Assert.That(math.dot(plane.xyz, center) + plane.w, Is.LessThan(0), $"brush {b} is inside out");
            }
        }

        // A point scaled to nothing: the shape narrows to it and widens again, its brushes right side out, and its sides
        // textured (an invalid uv is logged as an error)
        [Test]
        public void APathPointScaledToNothing_NarrowsTheShapeToIt()
        {
            var definition = Extruded(Square(), new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0), 0), new ChiselPathPoint(new Vector3(0, 4, 0)));
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(definition);
            Assert.That(brushes.Count, Is.EqualTo(2));
            AssertRightSideOut(brushes);
        }

        // Two points next to each other scaled to nothing: there is nothing between them, and the rest is built
        [Test]
        public void TwoPathPointsScaledToNothing_LeaveNothingBetweenThem()
        {
            var definition = Extruded(Square(), new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0), 0),
                                                new ChiselPathPoint(new Vector3(0, 4, 0), 0), new ChiselPathPoint(new Vector3(0, 6, 0)));
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(definition);
            Assert.That(brushes.Count, Is.EqualTo(2));
            AssertRightSideOut(brushes);
            foreach (var (vertices, _) in brushes)
            {
                var low = float.MaxValue;
                foreach (var vertex in vertices)
                    low = math.min(low, vertex.y);
                Assert.That(low < 2 - 1e-4f || low > 4 - 1e-4f, Is.True, "a brush between the points");
            }
        }

        // below nothing the shape would be turned inside out
        [Test]
        public void APathPointsScale_IsNeverBelowNothing()
        {
            var definition = Extruded(Square(), new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0), -1));
            Assert.That(definition.Validate(), Is.True);
            Assert.That(definition.path.segments[1].scale, Is.EqualTo(0));
        }

        // its sides go all the way round, from its last point back to its first, as its handles show it
        [Test]
        public void ItsShape_IsAlwaysClosed()
        {
            var definition = Extruded(Square(), Straight(2));
            definition.shape.closed = false;
            Assert.That(definition.Validate(), Is.True);
            Assert.That(definition.shape.closed, Is.True);
        }

        [Test]
        public void APointInsertedInTheSceneView_IsAddedToThePath()
        {
            var definition = Extruded(Square(), Straight(2));
            definition.OnEdit(new FakeChiselHandles { pathSegmentToSplit = 0 });
            Assert.That(definition.path.segments.Length, Is.EqualTo(3));
            Assert.That(Vector3.Distance(definition.path.segments[1].position, new Vector3(0, 0.5f, 0)), Is.LessThan(1e-4f));
        }

        [Test]
        public void APathExtendedInTheSceneView_GetsAPointPastItsEnd()
        {
            var definition = Extruded(Square(), Straight(2));
            definition.OnEdit(new FakeChiselHandles { pathEndToExtend = 1 });
            Assert.That(definition.path.segments.Length, Is.EqualTo(3));
            Assert.That(Vector3.Distance(definition.path.segments[2].position, new Vector3(0, 2, 0)), Is.LessThan(1e-4f));
        }

        [Test]
        public void APathExtendedButNotDraggedOut_GetsNoPoint()
        {
            var definition = Extruded(Square(), Straight(2));
            definition.OnEdit(new FakeChiselHandles { pathEndToExtend = 1, pathExtendDistance = 0 });
            Assert.That(definition.path.segments.Length, Is.EqualTo(2));
        }

        [Test]
        public void APathExtendedBackwards_GetsNoPoint()
        {
            var definition = Extruded(Square(), Straight(2));
            definition.OnEdit(new FakeChiselHandles { pathEndToExtend = 1, pathExtendDistance = -1 });
            Assert.That(definition.path.segments.Length, Is.EqualTo(2));
            Assert.That(definition.path.segments[1].position, Is.EqualTo(new Vector3(0, 1, 0)));
        }

        // A scene view control is known from one event to the next by the order it is made in: a point added to the path
        // by a press adds a shape handle, so a path handle made after them would lose the drag that press started
        [Test]
        public void ThePathHandle_IsMadeBeforeTheShapeHandles()
        {
            var definition = Extruded(Square(), Straight(3));
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);
            Assert.That(handles.shapeHandleCount, Is.EqualTo(3), "a shape handle at each point");
            Assert.That(handles.shapeHandlesBeforePathHandle, Is.EqualTo(0));
        }

        [Test]
        public void APointDeletedInTheSceneView_IsRemovedFromThePath()
        {
            var definition = Extruded(Square(), Straight(3));
            definition.OnEdit(new FakeChiselHandles { pathPointToRemove = 1 });
            Assert.That(definition.path.segments.Length, Is.EqualTo(2));
            Assert.That(definition.path.segments[1].position, Is.EqualTo(new Vector3(0, 2, 0)));
        }

        // the lines along the shape's corners go through every step of the path, so they follow its curve
        [Test]
        public void TheShapesCornerLines_FollowTheCurve()
        {
            var definition = Extruded(Square());
            definition.path = ChiselPathCurveTests.QuarterCircle();
            definition.path.curveSegments = 4;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var matrices = ChiselPathCurveTests.Matrices(definition.path, 4);
            foreach (var corner in Square().controlPoints)
            {
                var local = new float3(corner.position.x, corner.position.y, 0);
                for (int n = 0; n + 1 < matrices.Count; n++)
                {
                    var from = (Vector3)math.transform(matrices[n], local);
                    var to   = (Vector3)math.transform(matrices[n + 1], local);
                    Assert.That(handles.lines.Exists(line => Vector3.Distance(line.from, from) < 1e-4f && Vector3.Distance(line.to, to) < 1e-4f),
                                Is.True, $"a line from {from} to {to}");
                }
            }
            // and the shape is shown where the path ends, as the curve has it there
            var end = (Matrix4x4)matrices[matrices.Count - 1];
            for (int c = 0; c < 4; c++)
                Assert.That(Vector4.Distance(handles.shapeHandleTransformation.Value.GetColumn(c), end.GetColumn(c)), Is.LessThan(1e-4f));
        }

        // the shape's outline is shown at every step of the path, where one step ends and the next starts
        [Test]
        public void TheShapesOutline_IsShownAtEveryStep()
        {
            var definition = Extruded(Square());
            definition.path = ChiselPathCurveTests.QuarterCircle();
            definition.path.curveSegments = 4;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var corners = Square().controlPoints;
            foreach (var matrix in ChiselPathCurveTests.Matrices(definition.path, 4))
            {
                for (int c = 0; c < corners.Length; c++)
                {
                    var from = (Vector3)math.transform(matrix, new float3(corners[c].position.x, corners[c].position.y, 0));
                    var next = corners[(c + 1) % corners.Length].position;
                    var to   = (Vector3)math.transform(matrix, new float3(next.x, next.y, 0));
                    Assert.That(handles.lines.Exists(line => Vector3.Distance(line.from, from) < 1e-4f && Vector3.Distance(line.to, to) < 1e-4f),
                                Is.True, $"a line from {from} to {to}");
                }
            }
        }

        // a scale saved across and up the shape can't be read as one: it is the shape's own size
        [Test]
        public void APathSavedBeforePointsHadOneScale_IsSizedAsItsShape_AndSoIsACopy()
        {
            var json  = "{\"version\":1,\"segments\":[{\"position\":{\"x\":0,\"y\":0,\"z\":0},\"scale\":{\"x\":2,\"y\":3}}]}";
            var saved = JsonUtility.FromJson<ChiselPath>(json);
            var copy  = new ChiselPath(saved);

            saved.UpgradeIfNecessary();
            copy.UpgradeIfNecessary();

            Assert.That(saved.segments[0].scale, Is.EqualTo(1), "saved");
            Assert.That(copy.segments[0].scale,  Is.EqualTo(1), "its copy");
        }
    }
}
