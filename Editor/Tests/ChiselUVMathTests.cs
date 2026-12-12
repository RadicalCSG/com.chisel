using System;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // What the UV tools calculate (ChiselUVMath)
    public sealed class ChiselUVMathTests
    {
        // a camera at (0, 1, 0) looking level along z, over a floor at 0
        static readonly Plane   kFloor = new(Vector3.up, Vector3.zero);
        static readonly Vector3 kEye   = Vector3.up;
        static Ray Looking(float pitch, float yaw = 0) => new(kEye, Quaternion.Euler(pitch, yaw, 0) * Vector3.forward);

        static Vector3 Drag(Ray from, Ray to)
        {
            kFloor.Raycast(from, out var enter);
            return ChiselUVMath.DragPoint(kFloor, from.GetPoint(enter), from, to, Vector3.forward);
        }

        // u along x and v along z, turned about y
        [TestCase(  0, 3, 2)]
        [TestCase( 90, -2, 3)]
        [TestCase(180, -3, -2)]
        [TestCase( 45, 0.70711f, 3.53553f)]
        public void AMovement_IsSplitAlongTheTextureAxes(float degrees, float expectU, float expectV)
        {
            var turn = Quaternion.Euler(0, degrees, 0);
            var u    = turn * Vector3.right;
            var v    = turn * Vector3.forward;

            // the texture's size doesn't matter
            Assert.That(ChiselUVMath.SplitMovement(new Vector3(3, 0, 2), Vector3.up, u * 5, v * 0.01f, out var alongU, out var alongV), Is.True);

            Assert.That(Vector3.Distance(alongU, u * expectU), Is.LessThan(1e-3f), $"u {alongU}");
            Assert.That(Vector3.Distance(alongV, v * expectV), Is.LessThan(1e-3f), $"v {alongV}");
        }

        // on a skewed or mirrored texture, also one whose axes lean away from the surface
        [TestCase(1, 0, 0,  0.5f, 0, 1)]
        [TestCase(-1, 0, 0, 0, 0, 1)]
        [TestCase(1, 4, 0,  0, -3, 1)]
        public void AMovementsParts_EachChangeOneTextureCoordinate_AndMakeItTogether(float ux, float uy, float uz, float vx, float vy, float vz)
        {
            var u = new Vector3(ux, uy, uz);
            var v = new Vector3(vx, vy, vz);
            var movement = new Vector3(3, 0, 2);

            Assert.That(ChiselUVMath.SplitMovement(movement, Vector3.up, u, v, out var alongU, out var alongV), Is.True);

            Assert.That(Vector3.Distance(alongU + alongV, movement), Is.LessThan(1e-4f));
            Assert.That(Vector3.Dot(alongU, v), Is.EqualTo(0).Within(1e-4f), "along u, v stays the same");
            Assert.That(Vector3.Dot(alongV, u), Is.EqualTo(0).Within(1e-4f), "along v, u stays the same");
        }

        // skewed, stretched and leaning away from the surface
        [TestCase(0.5f, 0, 0,  0.2f, 0, 3,  1.5f, -2)]
        [TestCase(-2, 1, 0,    0, -3, 0.25f, 0,  0.75f)]
        public void TheMovementForAChange_ChangesTheTexturesCoordinatesByIt(float ux, float uy, float uz, float vx, float vy, float vz, float changeU, float changeV)
        {
            var u = new Vector3(ux, uy, uz);
            var v = new Vector3(vx, vy, vz);

            Assert.That(ChiselUVMath.MovementOf(Vector3.up, u, v, changeU, changeV, out var alongU, out var alongV), Is.True);

            Assert.That(Vector3.Dot(alongU, Vector3.up), Is.EqualTo(0).Within(1e-5f), "over the surface");
            Assert.That(Vector3.Dot(alongU, u), Is.EqualTo(changeU).Within(1e-4f));
            Assert.That(Vector3.Dot(alongU, v), Is.EqualTo(0).Within(1e-4f), "along u, v stays the same");
            Assert.That(Vector3.Dot(alongV, v), Is.EqualTo(changeV).Within(1e-4f));
            Assert.That(Vector3.Dot(alongV, u), Is.EqualTo(0).Within(1e-4f), "along v, u stays the same");
        }

        [Test]
        public void AMovement_IsntSplit_WhenTheTextureHasNoSizeOneWay()
        {
            Assert.That(ChiselUVMath.SplitMovement(Vector3.one, Vector3.up, Vector3.right, Vector3.right, out _, out _), Is.False);
            Assert.That(ChiselUVMath.SplitMovement(Vector3.one, Vector3.up, Vector3.right, Vector3.up, out _, out _), Is.False);
            Assert.That(ChiselUVMath.SplitMovement(Vector3.one, Vector3.up, Vector3.zero, Vector3.right, out _, out _), Is.False);
        }

        [Test]
        public void ADragOverASurface_FollowsTheMouse()
        {
            var to = Looking(20, 10);
            kFloor.Raycast(to, out var enter);
            Assert.That(Vector3.Distance(Drag(Looking(45), to), to.GetPoint(enter)), Is.LessThan(1e-4f));
        }

        [TestCase(3)]
        [TestCase(0.001f)]
        [TestCase(0)]
        [TestCase(-20)]
        public void ADragTowardTheHorizon_DoesntBecomeHuge(float pitch)
        {
            var point = Drag(Looking(45), Looking(pitch));
            Assert.That(point.y, Is.EqualTo(0).Within(1e-3f), "it stays on the surface");
            Assert.That(point.z, Is.InRange(1, 20), "further away than it started, and not huge");
        }

        // Every bit of mouse movement away, past the horizon too, is a bit further away, without jumps
        [Test]
        public void ADragTowardAndPastTheHorizon_KeepsMovingAway([Values(45, 12, 5)] float start)
        {
            var previous = 0.0f;
            for (var pitch = start; pitch > -30; pitch -= 0.1f)
            {
                var z = Drag(Looking(start), Looking(pitch)).z;
                if (pitch < start)
                {
                    Assert.That(z, Is.GreaterThan(previous), $"at {pitch}");
                    Assert.That(z - previous, Is.LessThan(0.2f), $"a jump at {pitch}");
                }
                previous = z;
            }
        }

        // started too close to the horizon: no jump when the mouse gets away from it either
        [Test]
        public void ADragStartedAtTheHorizon_MovesSmoothlyTowardTheCamera()
        {
            var previous = Drag(Looking(4), Looking(4)).z;
            for (var pitch = 4.1f; pitch < 40; pitch += 0.1f)
            {
                var z = Drag(Looking(4), Looking(pitch)).z;
                Assert.That(z, Is.LessThan(previous), $"at {pitch}");
                Assert.That(previous - z, Is.LessThan(0.6f), $"a jump at {pitch}");
                previous = z;
            }
        }

        [Test]
        public void ADragAlongTheHorizon_MovesTheWayTheMouseDoes()
        {
            Assert.That(Drag(Looking(45), Looking(1, 10)).x, Is.GreaterThan(0.1f));
            Assert.That(Drag(Looking(45), Looking(1, -10)).x, Is.LessThan(-0.1f));
        }

        // seen from below, as a ceiling is
        [Test]
        public void ADragOverACeiling_MovesAwayTowardTheHorizon()
        {
            var ceiling = new Plane(Vector3.down, new Vector3(0, 2, 0));
            var from    = Looking(-45);
            ceiling.Raycast(from, out var enter);
            var point = ChiselUVMath.DragPoint(ceiling, from.GetPoint(enter), from, Looking(5), Vector3.forward);
            Assert.That(point.y, Is.EqualTo(2).Within(1e-3f));
            Assert.That(point.z, Is.InRange(1, 20));
        }

        static Matrix4x4 PlaneSpace(Vector3 normal, float distance)
        {
            return (Matrix4x4)MathExtensions.GenerateLocalToPlaneSpaceMatrix(new float4(normal, distance));
        }

        // where a rotation moves a point of a surface to, in the world
        static Vector3 Rotated(Vector3 normal, float distance, Vector3 center, Vector3 axis, float degrees, Vector3 point)
        {
            var toPlane = PlaneSpace(normal, distance);
            return toPlane.inverse.MultiplyPoint3x4(ChiselUVMath.RotationInPlane(toPlane, center, axis, degrees).MultiplyPoint3x4(toPlane.MultiplyPoint3x4(point)));
        }

        static void AreClose(Vector3 actual, Vector3 expected) => Assert.That(Vector3.Distance(actual, expected), Is.LessThan(1e-4f), $"{actual} instead of {expected}");

        [Test]
        public void ASurfaceFacingAlongTheAxis_IsRotated([Values(1, -1)] int facing, [Values(30, -90, 170)] float degrees)
        {
            var center = new Vector3(1, 2, 3);
            var point  = new Vector3(4, 2, -1);
            var normal = Vector3.up * facing;
            AreClose(Rotated(normal, -2 * facing, center, Vector3.up, degrees, point),
                     center + Quaternion.AngleAxis(degrees, Vector3.up) * (point - center));
        }

        // the sides of a cylinder of radius 2 turned around its own axis: as far along as its outside moves
        [Test]
        public void ASurfaceAt90Degrees_IsMovedAsFarAsItTurns()
        {
            var point = new Vector3(2, 5, 0.5f);
            AreClose(Rotated(Vector3.right, -2, Vector3.zero, Vector3.up, 90, point), point + Vector3.back * Mathf.PI);
        }

        [Test]
        public void ARotation_KeepsEverySurfacesTextureRigid([Values(0, 15, 45, 80, 90, 130)] float turned)
        {
            var normal = Quaternion.Euler(0, turned, 0) * Vector3.forward;
            var map    = ChiselUVMath.RotationInPlane(PlaneSpace(normal, -2), new Vector3(0.5f, 1, 2), Vector3.forward, 75);
            Assert.That(new Vector2(map.m00, map.m10).magnitude, Is.EqualTo(1).Within(1e-4f));
            Assert.That(new Vector2(map.m01, map.m11).magnitude, Is.EqualTo(1).Within(1e-4f));
            Assert.That(map.m00 * map.m11 - map.m01 * map.m10, Is.EqualTo(1).Within(1e-4f));
            Assert.That(map.m22, Is.EqualTo(1));
        }

        // the surfaces on both sides of an edge move the texture along it as far
        [Test]
        public void ASmallRotation_MovesNeighboursTheSameAlongTheirEdge()
        {
            var edge   = new Vector3(2, 1, -2);     // of two sides, facing right and back
            var center = new Vector3(0, 0, -2);
            var a = Rotated(Vector3.back,  -2, center, Vector3.back, 0.1f, edge) - edge;
            var b = Rotated(Vector3.right, -2, center, Vector3.back, 0.1f, edge) - edge;
            Assert.That(Mathf.Abs(a.y), Is.GreaterThan(1e-3f));
            Assert.That(a.y, Is.EqualTo(b.y).Within(1e-4f));
        }

        static Vector3 Key(Vector3 normal, Quaternion view, int x, int y, Vector3? steps = null)
        {
            return ChiselUVMath.KeyTranslation(normal, view * Vector3.forward, view * Vector3.right, view * Vector3.up,
                                               new Grid(Matrix4x4.identity), steps ?? Vector3.one, new Vector2Int(x, y));
        }

        [Test]
        public void TheKeys_MoveATextureOnAWallAsOnScreen()
        {
            AreClose(Key(Vector3.back, Quaternion.identity,  1, 0), Vector3.right);
            AreClose(Key(Vector3.back, Quaternion.identity, -1, 0), Vector3.left);
            AreClose(Key(Vector3.back, Quaternion.identity,  0, 1), Vector3.up);
            AreClose(Key(Vector3.back, Quaternion.Euler(15, 30, 0), 0, -1), Vector3.down);
        }

        [Test]
        public void TheKeys_MoveATextureOnAFloorAsOnScreen()
        {
            AreClose(Key(Vector3.up, Quaternion.Euler(40, 10, 0), 0, 1), Vector3.forward);
            AreClose(Key(Vector3.up, Quaternion.Euler(40, 80, 0), 0, 1), Vector3.right);
            AreClose(Key(Vector3.up, Quaternion.Euler(40, 80, 0), 1, 0), Vector3.back);
        }

        [Test]
        public void TheKeys_MoveByTheGridsStep()
        {
            var steps = new Vector3(0.5f, 2, 1);
            AreClose(Key(Vector3.back, Quaternion.identity, 1, 0, steps), Vector3.right * 0.5f);
            AreClose(Key(Vector3.back, Quaternion.identity, 0, 1, steps), Vector3.up * 2);
        }

        // all the way round a cylinder the same way, the sides at the back too
        [Test]
        public void TheKeys_MoveEverySideOfACylinderTheSameWayRound()
        {
            for (float angle = 5; angle < 360; angle += 20)
            {
                var normal = Quaternion.Euler(0, angle, 0) * Vector3.back;
                AreClose(Key(normal, Quaternion.identity, 1, 0), Vector3.Cross(normal, Vector3.up));
            }
        }
    }
}
