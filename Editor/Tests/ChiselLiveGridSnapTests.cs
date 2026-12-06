using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class ChiselLiveGridSnapTests
    {
        static Vector3 s_PrevSteps;

        [SetUp]
        public void SetUp()
        {
            s_PrevSteps = Snapping.MoveSnappingSteps;
        }

        [TearDown]
        public void TearDown()
        {
            Snapping.MoveSnappingSteps = s_PrevSteps;
        }

        // The point a drag is at snaps at the step the handle sets at that moment, not at the step it had
        // when the drag started. A handle that snaps at the size of Unity's grid sets it again on every
        // drag, so the grid size hotkeys take effect while the handle is held.
        [Test]
        public void SnappingWhileDragging_UsesTheStepOfTheMoment()
        {
            var snapping = new Snapping1D();
            snapping.Initialize(Vector2.zero, Vector3.zero, Vector3.right, Snapping.MoveSnappingSteps.x, Axis.X);
            snapping.CalculateExtents(Matrix4x4.identity, new[] { Vector3.zero });

            Snapping.MoveSnappingSteps = new Vector3(1, 1, 1);
            snapping.SnappingStep = Snapping.MoveSnappingSteps.x;
            var snapped = snapping.SnapExtents1D(new Vector3(0.7f, 0, 0));
            Assert.That(snapped.x, Is.EqualTo(1).Within(1e-4f));

            Snapping.MoveSnappingSteps = new Vector3(2, 2, 2);
            snapping.SnappingStep = Snapping.MoveSnappingSteps.x;
            snapped = snapping.SnapExtents1D(new Vector3(0.7f, 0, 0));
            Assert.That(snapped.x, Is.EqualTo(0).Within(1e-4f));
        }

        // A handle that was given its own step keeps snapping at it, hotkeys or not
        [Test]
        public void AStepGivenToTheHandle_DoesNotFollowTheGridSize()
        {
            var snapping = new Snapping1D();
            snapping.Initialize(Vector2.zero, Vector3.zero, Vector3.right, 3, Axis.X);
            snapping.CalculateExtents(Matrix4x4.identity, new[] { Vector3.zero });

            Snapping.MoveSnappingSteps = new Vector3(2, 2, 2);
            snapping.SnappingStep = 3;
            Assert.That(snapping.SnappingStep, Is.EqualTo(3));

            var snapped = snapping.SnapExtents1D(new Vector3(3.4f, 0, 0));
            Assert.That(snapped.x, Is.EqualTo(3).Within(1e-4f));
        }

        // A grid that snaps at the size of Unity's grid reads it again on every snap, a grid with its own
        // spacing keeps it
        [Test]
        public void TheDefaultGrid_KeepsFollowingTheGridSize()
        {
            Snapping.MoveSnappingSteps = new Vector3(1, 2, 4);
            Assert.That(Grid.DefaultGrid.Spacing, Is.EqualTo(new Vector3(1, 2, 4)));

            Snapping.MoveSnappingSteps = new Vector3(2, 1, 4);
            Assert.That(Grid.DefaultGrid.Spacing, Is.EqualTo(new Vector3(2, 1, 4)));
            Assert.That(Grid.DefaultGrid.GridYZ.Spacing, Is.EqualTo(new Vector3(1, 2, 4)));
            Assert.That(Grid.DefaultGrid.GridXY.Spacing, Is.EqualTo(new Vector3(2, 4, 1)));

            var grid = new Grid(Matrix4x4.identity, new Vector3(3, 3, 3));
            Assert.That(grid.Spacing, Is.EqualTo(new Vector3(3, 3, 3)));
            Assert.That(grid.GridYZ.Spacing, Is.EqualTo(new Vector3(3, 3, 3)));
            Assert.That(grid.GridXY.Spacing, Is.EqualTo(new Vector3(3, 3, 3)));
        }
    }
}
