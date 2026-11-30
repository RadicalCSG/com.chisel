using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Drawing a shape in the create tool: the corner following the mouse snaps onto the corners placed before it, or
    // lines up with them along the grid, and Enter closes the shape at the corners placed so far
    public sealed class ChiselShapeDrawingTests
    {
        const float kReach = 0.3f;

        [Test]
        public void NearAnEarlierCorner_TheCornerIsOnIt()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(4, 0, 4), new(0.1f, 0, 0.05f) };

            var snapped = PointDrawing.SnapToOwnCorners(points, kReach, out var onCorner, out _, out _);

            Assert.That(snapped, Is.EqualTo(Vector3.zero));
            Assert.That(onCorner, Is.EqualTo(0));
        }

        [Test]
        public void InLineWithAnEarlierCorner_TheCornerLinesUpWithIt()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(3.9f, 0, 2.6f) };

            var snapped = PointDrawing.SnapToOwnCorners(points, kReach, out var onCorner, out var xFrom, out var zFrom);

            Assert.That(Vector3.Distance(snapped, new Vector3(4, 0, 2.6f)), Is.LessThan(1e-5f));
            Assert.That(onCorner, Is.EqualTo(-1));
            Assert.That(xFrom, Is.EqualTo(1), "its x from the corner it lines up with");
            Assert.That(zFrom, Is.EqualTo(-1));
        }

        // the corner just placed would be placed twice
        [Test]
        public void NearTheCornerJustPlaced_TheCornerStaysWhereItIs()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(4.1f, 0, 0.1f) };

            var snapped = PointDrawing.SnapToOwnCorners(points, kReach, out var onCorner, out var xFrom, out var zFrom);

            Assert.That(snapped, Is.EqualTo(points[2]));
            Assert.That(onCorner, Is.EqualTo(-1));
            Assert.That(xFrom, Is.EqualTo(-1));
            Assert.That(zFrom, Is.EqualTo(-1));
        }

        [Test]
        public void AwayFromTheCorners_TheCornerStaysWhereItIs()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(2, 0, 2) };

            var snapped = PointDrawing.SnapToOwnCorners(points, kReach, out var onCorner, out var xFrom, out var zFrom);

            Assert.That(snapped, Is.EqualTo(points[2]));
            Assert.That(onCorner, Is.EqualTo(-1));
            Assert.That(xFrom, Is.EqualTo(-1));
            Assert.That(zFrom, Is.EqualTo(-1));
        }

        // Enter: the corners placed so far, closed, and the point the height is dragged from
        [Test]
        public void Closed_TheShapeIsTheCornersPlacedSoFar()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(4, 0, 4), new(9, 0, 9) };

            Assert.That(ShapeExtrusionHandle.Close(points), Is.True);

            Assert.That(points, Is.EqualTo(new[] { Vector3.zero, new Vector3(4, 0, 0), new Vector3(4, 0, 4), Vector3.zero, Vector3.zero }));
        }

        [Test]
        public void WithFewerThanThreeCorners_TheShapeIsNotClosed()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(9, 0, 9) };

            Assert.That(ShapeExtrusionHandle.Close(points), Is.False);

            Assert.That(points.Count, Is.EqualTo(3));
        }
    }
}
