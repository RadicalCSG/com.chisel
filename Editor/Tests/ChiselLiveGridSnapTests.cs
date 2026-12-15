using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public class ChiselLiveGridSnapTests
    {
        Vector3                 m_Steps;
        SnapSettings            m_SnapSettings;
        SnapSettings            m_SnapMask;
        ActiveTransformSnapping m_TransformSettings;
        Matrix4x4               m_GridToWorld;

        // snapping on, to a grid at the origin, whatever is set in the editor
        [SetUp]
        public void SetUp()
        {
            m_Steps             = Snapping.MoveSnappingSteps;
            m_SnapSettings      = Snapping.SnapSettings;
            m_SnapMask          = Snapping.SnapMask;
            m_TransformSettings = Snapping.TransformSettings;
            m_GridToWorld       = Grid.DefaultGrid.GridToWorldSpace;
            Snapping.SnapSettings             = SnapSettings.All;
            Snapping.SnapMask                 = SnapSettings.All;
            Snapping.TransformSettings        = ActiveTransformSnapping.All;
            Grid.DefaultGrid.GridToWorldSpace = Matrix4x4.identity;
        }

        [TearDown]
        public void TearDown()
        {
            Snapping.MoveSnappingSteps        = m_Steps;
            Snapping.SnapSettings             = m_SnapSettings;
            Snapping.SnapMask                 = m_SnapMask;
            Snapping.TransformSettings        = m_TransformSettings;
            Grid.DefaultGrid.GridToWorldSpace = m_GridToWorld;
        }

        // A point of a 2D shape snaps along each world axis at that axis' size, in every plane of the grid, also
        // after the size changed during the drag
        [TestCase(0, 0)]
        [TestCase(0, 90)]
        [TestCase(90, 0)]
        public void AShapeInAPlaneOfAnUnevenGrid_SnapsAtTheSizeOfEachAxis(float pitch, float yaw)
        {
            var localToWorld = Matrix4x4.Rotate(Quaternion.Euler(pitch, yaw, 0));
            Snapping.MoveSnappingSteps = new Vector3(1, 1, 1);
            var grid = SceneHandles.Curve2DHandleLogic.SlideGrid(Grid.DefaultGrid, localToWorld);

            var size = new Vector3(1, 0.5f, 2);
            Snapping.MoveSnappingSteps = size;
            SceneHandles.Curve2DHandleLogic.FollowGridSize(grid, Grid.DefaultGrid, localToWorld);

            for (int i = 0; i < 3; i++)
            {
                var axis = grid.GetAxisVector((Axis)i);
                Assert.That(grid.Spacing[i], Is.EqualTo(Mathf.Abs(Vector3.Dot(axis, size))).Within(1e-5f), $"along {axis}");
            }
        }

        // a drag that gets to a grid point exactly, or to within what a float makes of it, stays there
        [TestCase(2, 0)]
        [TestCase(1.999995f, -0.000002f)]
        [TestCase(2.00002f, 3)]
        public void DraggedOntoAGridPoint_ItIsOnThatPoint(float x, float z)
        {
            Snapping.MoveSnappingSteps = new Vector3(1, 1, 1);
            var start   = new Vector3(0, 0, 4);
            var extents = new Extents3D(start);
            var snapped = Grid.DefaultGrid.SnapExtents3D(extents, start + new Vector3(x, 0, z), start, Grid.DefaultGrid, out _);
            Assert.That(Vector3.Distance(snapped, start + new Vector3(Mathf.Round(x), 0, Mathf.Round(z))), Is.LessThan(1e-4f), $"{snapped}");
        }

        // The point a drag is at snaps at the step the handle sets at that moment, not at the step it had
        // when the drag started. A handle that snaps at the size of Unity's grid sets it again on every
        // drag, so the grid size hotkeys take effect while the handle is held.
        [Test]
        public void SnappingWhileDragging_UsesTheStepOfTheMoment()
        {
            var snapping = new Snapping1D();
            snapping.Initialize(Vector2.zero, Vector3.zero, Vector3.right, Snapping.MoveSnappingSteps.x);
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
            snapping.Initialize(Vector2.zero, Vector3.zero, Vector3.right, 3);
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
