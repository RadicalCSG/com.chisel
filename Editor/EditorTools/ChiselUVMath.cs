using Chisel.Core;
using UnityEngine;

namespace Chisel.Editors
{
    // What the UV tools calculate
    static class ChiselUVMath
    {
        // A surface seen at less than this (the sine of the angle, about 7 degrees) is too close to its horizon to drag over
        internal const float kMinGrazing = 0.12f;

        /// <summary>
        /// Where a drag over a plane is. Close to the plane's horizon a small mouse movement is a huge one over the plane:
        /// from there on (or for all of it, when the drag starts there) it moves as over a plane facing the camera
        /// </summary>
        public static Vector3 DragPoint(Plane plane, Vector3 start, Ray startRay, Ray mouseRay, Vector3 viewForward)
        {
            var normal = plane.normal;
            var side   = Vector3.Dot(startRay.direction, normal) < 0 ? -1.0f : 1.0f;
            float Grazing(Ray ray) => side * Vector3.Dot(ray.direction, normal);

            var lastRay = startRay;
            var last    = start;
            if (Grazing(startRay) >= kMinGrazing)
            {
                if (Grazing(mouseRay) >= kMinGrazing)
                    return plane.SignedRaycast(mouseRay, out var enter) ? mouseRay.GetPoint(enter) : start;

                // the last of the rays between the start and the mouse that isn't too close to the horizon
                float from = 0, to = 1;
                for (int i = 0; i < 24; i++)
                {
                    var middle = (from + to) * 0.5f;
                    if (Grazing(RayBetween(startRay, mouseRay, middle)) >= kMinGrazing)
                        from = middle;
                    else
                        to = middle;
                }
                lastRay = RayBetween(startRay, mouseRay, from);
                if (!plane.SignedRaycast(lastRay, out var lastEnter))
                    return start;
                last = lastRay.GetPoint(lastEnter);
            }

            var facing = new Plane(viewForward, last);
            if (!facing.SignedRaycast(mouseRay, out var distance) || distance < 0)
                return last;
            var movement = mouseRay.GetPoint(distance) - last;

            // along the horizon, and toward it: over the surface, and on screen
            var away          = Vector3.ProjectOnPlane(lastRay.direction, normal).normalized;
            var along         = Vector3.Cross(normal, away);
            var alongOnScreen = Vector3.ProjectOnPlane(along, viewForward).normalized;
            var awayOnScreen  = Vector3.Cross(alongOnScreen, viewForward).normalized;
            if (Vector3.Dot(awayOnScreen, normal) * side > 0)
                awayOnScreen = -awayOnScreen;
            return last + along * Vector3.Dot(movement, alongOnScreen) + away * Vector3.Dot(movement, awayOnScreen);
        }

        /// <summary>
        /// A movement over a surface as one along the texture's u and one along its v, that make the same movement
        /// together; false when the texture has no size along one of them. u and v: how much each changes per unit in
        /// the world
        /// </summary>
        public static bool SplitMovement(Vector3 movement, Vector3 normal, Vector3 u, Vector3 v, out Vector3 alongU, out Vector3 alongV)
        {
            u = Vector3.ProjectOnPlane(u, normal);
            v = Vector3.ProjectOnPlane(v, normal);
            return MovementOf(normal, u, v, Vector3.Dot(movement, u), Vector3.Dot(movement, v), out alongU, out alongV);
        }

        /// <summary>
        /// The movements over a surface, one along the texture's u and one along its v, that change its coordinates by
        /// changeU and changeV; false when the texture has no size along one of them. u and v: how much each changes per
        /// unit in the world
        /// </summary>
        public static bool MovementOf(Vector3 normal, Vector3 u, Vector3 v, float changeU, float changeV, out Vector3 alongU, out Vector3 alongV)
        {
            alongU = alongV = default;
            u = Vector3.ProjectOnPlane(u, normal);
            v = Vector3.ProjectOnPlane(v, normal);
            var uLength = u.magnitude;
            var vLength = v.magnitude;
            if (uLength < 1e-6f || vLength < 1e-6f)
                return false;
            u /= uLength;
            v /= vLength;
            // along u is where v doesn't change, and the other way round: not at 90 degrees to each other when skewed
            var uDirection = Vector3.Cross(v, normal);
            var vDirection = Vector3.Cross(normal, u);
            var size       = Vector3.Dot(uDirection, u);
            if (Mathf.Abs(size) < 1e-4f)
                return false;
            alongU = uDirection * (changeU / (uLength * size));
            alongV = vDirection * (changeV / (vLength * size));
            return true;
        }

        static Ray RayBetween(Ray from, Ray to, float t)
        {
            return new Ray(Vector3.Lerp(from.origin, to.origin, t), Vector3.Lerp(from.direction, to.direction, t));
        }

        /// <summary>
        /// A rotation in the world as it moves things within a surface, in the surface's plane space: all of it for a
        /// surface facing along the axis, a translation for one at 90 degrees to it, and in between some of both.
        /// </summary>
        public static Matrix4x4 RotationInPlane(Matrix4x4 worldToPlane, Vector3 center, Vector3 axis, float degrees)
        {
            var toPlane  = (Vector3)worldToPlane.GetRow(2);
            var scale    = 1.0f / toPlane.magnitude;
            var normal   = toPlane * -scale;
            var distance = -(Vector3.Dot(toPlane, center) + worldToPlane.m23) * scale;
            var foot     = center - normal * distance;

            axis = axis.normalized;
            // the turn around the normal, and what the axis moves the foot by
            var angle  = degrees * Vector3.Dot(axis, normal);
            var moved  = Vector3.Cross(axis, normal) * (-distance * degrees * Mathf.Deg2Rad);
            var radian = angle * Mathf.Deg2Rad;
            // moved while turning
            var ahead  = Mathf.Abs(radian) < 1e-4f ? 1 - radian * radian / 6 : Mathf.Sin(radian) / radian;
            var aside  = Mathf.Abs(radian) < 1e-4f ? radian * 0.5f           : (1 - Mathf.Cos(radian)) / radian;
            var translation = moved * ahead + Vector3.Cross(normal, moved) * aside;

            var inWorld = Matrix4x4.Translate(translation) * MathExtensions.RotateAroundPoint(foot, Quaternion.AngleAxis(angle, normal));
            var inPlane = worldToPlane * inWorld * worldToPlane.inverse;
            // only within the plane
            inPlane.SetColumn(2, new Vector4(0, 0, 1, 0));
            inPlane.SetRow(2, new Vector4(0, 0, 1, 0));
            return inPlane;
        }

        /// <summary>
        /// Where a key moves a texture to: along the grid axis (as it lies on the surface) that is the closest to the
        /// key's direction on screen, by the grid's step along it. A surface seen from behind moves as it would from in front
        /// </summary>
        /// <param name="key">The direction on screen: x to the right, y up</param>
        public static Vector3 KeyTranslation(Vector3 normal, Vector3 viewDirection, Vector3 viewRight, Vector3 viewUp, Grid grid, Vector3 steps, Vector2Int key)
        {
            if (Vector3.Dot(normal, viewDirection) > 0)
                viewRight = -viewRight;
            var right = ClosestAxis(normal, viewRight, grid, steps, default);
            if (key.x != 0)
                return right * key.x;
            return ClosestAxis(normal, viewUp, grid, steps, right) * key.y;
        }

        // not the ones along except
        static Vector3 ClosestAxis(Vector3 normal, Vector3 direction, Grid grid, Vector3 steps, Vector3 except)
        {
            var best     = Vector3.zero;
            var bestDot  = -1.0f;
            var bestStep = 0.0f;
            except = except.normalized;
            for (int i = 0; i < 3; i++)
            {
                var axis   = i == 0 ? grid.Right : i == 1 ? grid.Up : grid.Forward;
                var lies   = Vector3.ProjectOnPlane(axis, normal);
                var length = lies.magnitude;
                if (length < 0.1f)
                    continue;
                lies /= length;
                var dot = Vector3.Dot(lies, direction);
                if (Mathf.Abs(Vector3.Dot(lies, except)) > 0.9f || Mathf.Abs(dot) <= bestDot)
                    continue;
                bestDot  = Mathf.Abs(dot);
                best     = dot < 0 ? -lies : lies;
                bestStep = steps[i];
            }
            return best * bestStep;
        }
    }
}
