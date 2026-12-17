using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Stairs drawn wider than deep are turned to run along the long side, and still get a positive size to build
    public sealed class ChiselPlacementTurnTests
    {
        [Test]
        public void ABoxDrawnWiderThanDeep_IsTurnedWithAPositiveSize()
        {
            var transformation = Matrix4x4.identity;
            var bounds = new Bounds(new Vector3(0, 2.5f, 0), new Vector3(12, 5, 10));
            ChiselPlacementTurn.AlongLongSide(ref transformation, ref bounds);

            Assert.AreEqual(10, bounds.size.x, 1e-4f);
            Assert.AreEqual(5,  bounds.size.y, 1e-4f);
            Assert.AreEqual(12, bounds.size.z, 1e-4f);
            Assert.AreEqual(1.0f, Vector3.Dot(transformation.GetColumn(1), Vector3.up), 1e-5f);
        }

        [Test]
        public void ABoxDrawnDeeperThanWide_IsLeftAsIs()
        {
            var transformation = Matrix4x4.identity;
            var bounds = new Bounds(new Vector3(0, 3, 0), new Vector3(9, 6, 24));
            ChiselPlacementTurn.AlongLongSide(ref transformation, ref bounds);

            Assert.AreEqual(new Vector3(9, 6, 24), bounds.size);
            Assert.AreEqual(Matrix4x4.identity, transformation);
        }

        // Stairs climb to the back of their frame (-z). They start where their long side was drawn to, and climb back to where
        // it was started, whichever way the frame was turned before (to the camera), in the same box
        [Test]
        public void Stairs_StartWhereTheirLongSideIsDrawnTo([Values(2f, -2f, 6f, -6f)] float x, [Values(4f, -4f)] float z,
                                                            [Values(0, 90, 180, 270)] int frameAngle)
        {
            var drawn          = new Vector3(x, 0, z);
            var middle         = new Vector3(5, 2, -3);
            var transformation = Matrix4x4.TRS(middle, Quaternion.AngleAxis(frameAngle, Vector3.up), Vector3.one);
            var size           = frameAngle % 180 == 0 ? new Vector3(Mathf.Abs(x), 3, Mathf.Abs(z)) : new Vector3(Mathf.Abs(z), 3, Mathf.Abs(x));
            var bounds         = new Bounds(new Vector3(0, 1.5f, 0), size);

            ChiselPlacementTurn.AlongLongSide(ref transformation, ref bounds);
            ChiselPlacementTurn.TheWayDrawn(ref transformation, ref bounds, drawn);

            var expected = Mathf.Abs(x) > Mathf.Abs(z) ? new Vector3(Mathf.Sign(x), 0, 0) : new Vector3(0, 0, Mathf.Sign(z));
            Assert.AreEqual(0, Vector3.Distance(expected, transformation.MultiplyVector(Vector3.forward)), 1e-4f, "where they start");
            Assert.AreEqual(0, Vector3.Distance(middle + Vector3.up * 1.5f, transformation.MultiplyPoint(bounds.center)), 1e-4f, "the middle of the box");
            Assert.AreEqual(0, Vector3.Distance(new Vector3(Mathf.Min(Mathf.Abs(x), Mathf.Abs(z)), 3, Mathf.Max(Mathf.Abs(x), Mathf.Abs(z))), bounds.size), 1e-4f, "its size");
        }

        // With nothing drawn along their depth (it is pulled out of a wall, or nothing is drawn yet) their
        // lowest step is at the back of the frame
        [TestCase(0, 0, 0)]
        [TestCase(-2, 1, 0)]
        [TestCase(2, -1, 1e-6f)]
        public void Stairs_WithNothingDrawnAlongTheirDepth_StartAtTheBackOfTheFrame(float x, float y, float z)
        {
            var transformation = Matrix4x4.identity;
            var bounds         = new Bounds(new Vector3(1, 2, 3), new Vector3(2, 1, -4));
            ChiselPlacementTurn.TheWayDrawn(ref transformation, ref bounds, new Vector3(x, y, z));

            Assert.AreEqual(Matrix4x4.Scale(new Vector3(-1, 1, -1)), transformation);
            Assert.AreEqual(new Bounds(new Vector3(-1, 2, -3), new Vector3(2, 1, -4)), bounds, "the same box");
        }

        // Drawn on a floor, the grid on it is the grid itself, not turned round its up: what is drawn there faces the way
        // it does on the grid
        [Test]
        public void TheGridOnAFloor_IsNotTurned()
        {
            var turn = ChiselPlacementTurn.SurfaceTurn(Vector3.up, Vector3.right, Vector3.up);
            Assert.AreEqual(0, Quaternion.Angle(turn, Quaternion.identity), 1e-3f);
        }

        // On any surface the grid's x is x, as seen on the surface: what is drawn there runs the grid's way, a turned grid
        // turning it, on walls, slopes and ceilings alike
        [TestCase(0, 0, 1,    0)]
        [TestCase(0, 0, -1,   0)]
        [TestCase(0, 1, 1,    0)]
        [TestCase(0, -1, 0,   0)]
        [TestCase(0, 0, 1,   30)]
        [TestCase(1, 1, 0,   30)]
        [TestCase(0, -1, 0,  30)]
        public void OnASurface_TheGridsXIsX(float x, float y, float z, float gridAngle)
        {
            var normal    = new Vector3(x, y, z).normalized;
            var gridRight = Quaternion.AngleAxis(gridAngle, Vector3.up) * Vector3.right;

            var turn = ChiselPlacementTurn.SurfaceTurn(Vector3.up, gridRight, normal);

            var expected = Vector3.ProjectOnPlane(gridRight, normal).normalized;
            Assert.AreEqual(0, Vector3.Angle(turn * gridRight, expected), 1e-2f, "x");
            Assert.AreEqual(0, Vector3.Angle(turn * Vector3.up, normal), 1e-2f, "up");
        }

        // a surface facing along the grid's x: x is the grid's z, which lies on it
        [TestCase(1)]
        [TestCase(-1)]
        public void OnASurfaceFacingAlongTheGridsX_TheGridsZIsX(float side)
        {
            var normal = Vector3.right * side;

            var turn = ChiselPlacementTurn.SurfaceTurn(Vector3.up, Vector3.right, normal);

            Assert.AreEqual(0, Vector3.Angle(turn * Vector3.right, Vector3.forward), 1e-2f, "x");
            Assert.AreEqual(0, Vector3.Angle(turn * Vector3.up, normal), 1e-2f, "up");
        }

        // Spiral stairs drawn down from a floor go up from the bottom of what was drawn to where it was started; drawn up
        // they are left as they were. Whichever way up the floor's frame is
        [Test]
        public void SpiralStairs_GoUpFromTheBottomOfWhatIsDrawn([Values(4f, -4f)] float height, [Values(0, 30)] int slope)
        {
            var tool = ScriptableObject.CreateInstance<ChiselSpiralStairsPlacementTool>();
            try
            {
                var at             = new Vector3(5, 2, -3);
                var rotation       = Quaternion.AngleAxis(slope, Vector3.right);
                var points         = new List<Vector3> { Vector3.zero, new(1, 0, 1), new(1, height, 1) };
                var transformation = Matrix4x4.TRS(at, rotation, Vector3.one);
                var bounds         = RectangleExtrusionHandle.GetBounds(points, tool.PlacementFlags | PlacementFlags.GenerateFromCenterXZ, Axis.Y, heightFromBase: false, lastSign: 1);
                var extrusion      = Vector3.up;
                ChiselPlacementTurn.FaceUp(ref transformation, ref bounds, ref extrusion, Vector3.up);
                ChiselPlacementTurn.FromBottomMiddle(ref transformation, ref bounds, extrusion, height);
                if (tool.UpwardsOnly)
                    ChiselPlacementTurn.Upwards(ref transformation, ref bounds);

                var definition = new ChiselSpiralStairsDefinition();
                definition.Reset();
                tool.OnUpdate(ref definition, bounds);

                var bottom = at + rotation * new Vector3(0, Mathf.Min(0, height), 0);
                Assert.That(definition.settings.height, Is.EqualTo(4).Within(1e-4f));
                Assert.That(definition.settings.outerDiameter, Is.EqualTo(2).Within(1e-4f));
                Assert.That(Vector3.Distance(transformation.GetColumn(3), bottom), Is.LessThan(1e-4f), "where they start");
                Assert.That(Vector3.Distance(transformation.MultiplyPoint(bounds.center), bottom + rotation * new Vector3(0, 2, 0)), Is.LessThan(1e-4f), "the middle of the box");
                Assert.That(Vector3.Distance(bounds.size, new Vector3(2, 4, 2)), Is.LessThan(1e-4f), "its size");
            }
            finally { Object.DestroyImmediate(tool); }
        }

        // Stairs drawn out of a wall stand up, turned (not mirrored), and fill the box that was drawn: from the wall out as
        // far as drawn, around where it was drawn along the wall
        [TestCase(1, 0, 0)]
        [TestCase(-1, 0, 0)]
        [TestCase(0, 0, 1)]
        [TestCase(0, 0, -1)]
        public void StairsDrawnOutOfAWall_StandUpInWhatWasDrawn(float x, float y, float z)
        {
            var normal = new Vector3(x, y, z);
            var at     = new Vector3(5, 2, -3);
            var transformation = Matrix4x4.TRS(at, ChiselPlacementTurn.SurfaceTurn(Vector3.up, Vector3.right, normal), Vector3.one);
            // a square of 2 drawn from its middle on the wall, drawn out 3 from it
            var bounds    = new Bounds(new Vector3(0, 1.5f, 0), new Vector3(2, 3, 2));
            var extrusion = Vector3.up;
            ChiselPlacementTurn.FaceUp(ref transformation, ref bounds, ref extrusion, Vector3.up);
            ChiselPlacementTurn.FromBottomMiddle(ref transformation, ref bounds, extrusion, 3);

            Assert.AreEqual(1, Vector3.Dot(transformation.GetColumn(1), Vector3.up), 1e-5f, "it doesn't stand up");
            Assert.That(transformation.determinant, Is.GreaterThan(0), "it is mirrored");
            Assert.AreEqual(2, bounds.size.y, 1e-5f, "as high as drawn along the wall");

            // the box it is in, in the world, is what was drawn
            var min = Vector3.positiveInfinity;
            var max = Vector3.negativeInfinity;
            for (int c = 0; c < 8; c++)
            {
                var corner = bounds.center + Vector3.Scale(bounds.extents, new Vector3((c & 1) == 0 ? -1 : 1, (c & 2) == 0 ? -1 : 1, (c & 4) == 0 ? -1 : 1));
                var world  = transformation.MultiplyPoint(corner);
                min = Vector3.Min(min, world);
                max = Vector3.Max(max, world);
            }
            var drawnMin = at + Vector3.Min(Vector3.zero, normal * 3) - (Vector3.one - Abs(normal) - Vector3.up) - Vector3.up;
            var drawnMax = at + Vector3.Max(Vector3.zero, normal * 3) + (Vector3.one - Abs(normal) - Vector3.up) + Vector3.up;
            Assert.AreEqual(drawnMin.x, min.x, 1e-4f); Assert.AreEqual(drawnMin.y, min.y, 1e-4f); Assert.AreEqual(drawnMin.z, min.z, 1e-4f);
            Assert.AreEqual(drawnMax.x, max.x, 1e-4f); Assert.AreEqual(drawnMax.y, max.y, 1e-4f); Assert.AreEqual(drawnMax.z, max.z, 1e-4f);
        }

        static Vector3 Abs(Vector3 v) => new Vector3(Mathf.Abs(v.x), Mathf.Abs(v.y), Mathf.Abs(v.z));

        // A cylinder without a size (spiral stairs without an inner one) still has its horizon lines, on its axis, with a
        // way across the view to drag them out: they can be dragged from nothing, and a drag passing through it keeps them
        [TestCase(false)]
        [TestCase(true)]
        public void ACircleWithoutASize_HasHorizonLinesOnItsAxis(bool orthographic)
        {
            var center = new Vector3(1, 0, 2);
            Assert.That(Chisel.Core.IChiselHandleRendererExtensions.HorizonPoints(center, 0, new Vector3(0, 3, 5), orthographic, out var left, out var right, out var side), Is.True);
            Assert.AreEqual(center, left);
            Assert.AreEqual(center, right);
            Assert.AreEqual(1, side.magnitude, 1e-5f, "no way to drag them out");
            Assert.AreEqual(0, Vector3.Dot(side, new Vector3(0, 0, 1)), 1e-5f, "not across the view");
        }
    }
}
