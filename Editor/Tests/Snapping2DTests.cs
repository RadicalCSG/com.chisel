using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Where the mouse drags something over a plane
    [TestFixture]
    public class Snapping2DTests
    {
        const float kFarthest = 50;

        static readonly Plane   kGround = new(Vector3.up, Vector3.zero);
        static readonly Vector3 kCamera = new(0, 5, 0);

        // from the camera, along z and so many degrees up
        static Ray Looking(float up) => new(kCamera, Quaternion.Euler(-up, 0, 0) * Vector3.forward);

        static Vector3 DraggedTo(Ray ray, bool orthographic = false)
        {
            Assert.That(Snapping2D.TryGetDragPoint(kGround, ray, orthographic, kFarthest, out var point), Is.True);
            return point;
        }

        [Test]
        public void UnderTheMouse_IsWhereItIsDraggedTo()
        {
            Assert.That(Vector3.Distance(DraggedTo(Looking(-45)), new Vector3(0, 0, 5)), Is.LessThan(1e-4f));
        }

        [Test]
        public void PastTheHorizon_ItStopsInsteadOfJumping()
        {
            var last = DraggedTo(Looking(-60));
            for (float up = -59.75f; up < 60; up += 0.25f)
            {
                var point = DraggedTo(Looking(up));
                Assert.That(point.y, Is.EqualTo(0).Within(1e-3f), $"in the plane, {up} degrees up");
                Assert.That(Vector3.Distance(kCamera, point), Is.LessThan(kFarthest + 0.01f), $"{up} degrees up");
                Assert.That(point.z - last.z, Is.InRange(-0.01f, 2.5f), $"further away, without a jump, {up} degrees up");
                last = point;
            }
        }

        [Test]
        public void PastTheHorizon_ItStillFollowsTheMouseSideways()
        {
            var left  = DraggedTo(new Ray(kCamera, Quaternion.Euler(-10, -20, 0) * Vector3.forward));
            var right = DraggedTo(new Ray(kCamera, Quaternion.Euler(-10,  20, 0) * Vector3.forward));
            Assert.That(left.x,  Is.LessThan(-10));
            Assert.That(right.x, Is.GreaterThan(10));
        }

        // straight away from it there's no telling where
        [Test]
        public void LookingStraightAway_ItStaysWhereItIs()
        {
            Assert.That(Snapping2D.TryGetDragPoint(kGround, new Ray(kCamera, Vector3.up), false, kFarthest, out _), Is.False);
        }

        // its rays all run the same way, and can start past what's dragged
        [Test]
        public void InAnOrthographicView_ItIsWhereTheRayMeetsThePlane_BehindWhereItStartsToo()
        {
            var direction = new Vector3(0, -1, 1).normalized;
            Assert.That(Vector3.Distance(DraggedTo(new Ray(new Vector3(0, 5, 0),  direction), true), new Vector3(0, 0, 5)), Is.LessThan(1e-4f));
            Assert.That(Vector3.Distance(DraggedTo(new Ray(new Vector3(0, -5, 0), direction), true), new Vector3(0, 0, -5)), Is.LessThan(1e-4f));
            Assert.That(Snapping2D.TryGetDragPoint(kGround, new Ray(kCamera, Vector3.forward), true, kFarthest, out _), Is.False, "along the plane");
        }
    }
}
