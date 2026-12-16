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

        SnapToggles toggles;

        [SetUp]
        public void SetUp() => toggles = new SnapToggles(all: true);

        [TearDown]
        public void TearDown() => toggles.Dispose();

        // in line with the second corner, then on it, then on the first, which closes the shape whether or not it snaps
        [TestCase(3.9f, 2.6f, 4, 2.6f)]
        [TestCase(3.9f, 0.1f, 4, 0)]
        [TestCase(0.1f, 0.1f, 0, 0)]
        public void OnlyTheFirstCorner_PullsWhenNothingSnaps(float x, float z, float snappedX, float snappedZ)
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(8, 0, 8), new(x, 0, z) };
            Vector3 Snapped(bool held) => ChiselSnappingToggleTests.WithActionKey(held, () => PointDrawing.SnapToOwnCorners(points, kReach, out _, out _, out _));

            Assert.That(Vector3.Distance(Snapped(held: false), new Vector3(snappedX, 0, snappedZ)), Is.LessThan(1e-5f), "snapping");
            var closes = snappedX == 0;
            Assert.That(Vector3.Distance(Snapped(held: true), closes ? Vector3.zero : points[3]), Is.LessThan(1e-5f), "the action key held");
        }

        // two corners don't make a shape to close
        [Test]
        public void WithTwoCorners_TheFirstDoesNotPull_WhenNothingSnaps()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(0.1f, 0, 0.1f) };
            var snapped = ChiselSnappingToggleTests.WithActionKey(true, () => PointDrawing.SnapToOwnCorners(points, kReach, out _, out _, out _));
            Assert.That(snapped, Is.EqualTo(points[2]));
        }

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

        // a shape with no area, its corners on one line or thinner than a generator can be, stops the generator: it has
        // no height to be drawn
        [Test]
        public void CornersOnOneLine_AreFlat()
        {
            var points = new List<Vector3> { Vector3.zero, new(2, 0, 2), new(5, 0, 5), new(1, 0, 1) };

            Assert.That(ShapeExtrusionHandle.IsFlat(points, points.Count, Chisel.Core.ChiselGeneratorLimits.kMinSize), Is.True);
        }

        [Test]
        public void AThinnerShapeThanAGeneratorCanBe_IsFlat()
        {
            var points = new List<Vector3> { Vector3.zero, new(6, 0, 0), new(6, 0, 0.005f), new(0, 0, 0.005f) };

            Assert.That(ShapeExtrusionHandle.IsFlat(points, points.Count, Chisel.Core.ChiselGeneratorLimits.kMinSize), Is.True);
        }

        [Test]
        public void AShapeWithArea_IsNotFlat()
        {
            var points = new List<Vector3> { Vector3.zero, new(6, 0, 0), new(6, 0, 0.5f), new(3, 0, 0.1f) };

            Assert.That(ShapeExtrusionHandle.IsFlat(points, points.Count, Chisel.Core.ChiselGeneratorLimits.kMinSize), Is.False);
        }

        // only the corners counted: the point following the mouse is left out
        [Test]
        public void OnlyTheCornersCounted_AreLookedAt()
        {
            var points = new List<Vector3> { Vector3.zero, new(4, 0, 0), new(8, 0, 0), new(4, 0, 4) };

            Assert.That(ShapeExtrusionHandle.IsFlat(points, 3, Chisel.Core.ChiselGeneratorLimits.kMinSize), Is.True);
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
