using UnityEditor;
using UnityEngine;
using Chisel.Core;
using System.Buffers;

namespace Chisel.Editors
{
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed partial class SceneHandleUtility
    {
        public static int FocusControl
        {
            get
            {
                if (!GUI.enabled || (Tools.viewTool != ViewTool.None && Tools.viewTool != ViewTool.Pan))
                    return 0;

                if (GUIUtility.hotControl == 0)
                    return UnityEditor.HandleUtility.nearestControl;

				return GUIUtility.keyboardControl;
            }
        }
        
        public static float DistanceToRectangle  (Vector3 position, Quaternion rotation, float size)
        {
            return DistanceToRectangle(position, rotation, new Vector2(size, size));
        }

        public static float DistanceToRectangle  (Vector3 position, Quaternion rotation, Vector2 size)
        {
            var sideways = rotation * new Vector3 (size.x, 0, 0);
            var up		 = rotation * new Vector3 (0, size.y, 0);

            var points = ArrayPool<Vector3>.Shared.Rent(5);

            points[0] = UnityEditor.HandleUtility.WorldToGUIPoint (position + sideways + up);
            points[1] = UnityEditor.HandleUtility.WorldToGUIPoint (position + sideways - up);
            points[2] = UnityEditor.HandleUtility.WorldToGUIPoint (position - sideways - up);
            points[3] = UnityEditor.HandleUtility.WorldToGUIPoint (position - sideways + up);
            points[4] = points[0];

            var pos = Event.current.mousePosition;
            var oddNodes = false;
            for (int i = 0, j = 4; i < 5; i++)
            {
                if ((points[i].y > pos.y) != (points[j].y>pos.y))
                {
                    if (pos.x < (points[j].x-points[i].x) * (pos.y-points[i].y) / (points[j].y-points[i].y) + points[i].x)
                    {
                        oddNodes = !oddNodes;
                    }
                }
                j = i;
            }

            if (oddNodes)
                return 0;
            
            // Distance to closest edge (not so fast)
            var closestDist = -1f;
            for (int i = 0, j = 1; i < 4; i++)
            {
                var dist = UnityEditor.HandleUtility.DistancePointToLineSegment(pos, points[i], points[j++]);
                if (dist < closestDist || 
                    closestDist < 0)
                    closestDist = dist;
			}
			ArrayPool<Vector3>.Shared.Return(points);


			return closestDist;
        }

        
        private readonly static MouseCursor[] SegmentCursors = new MouseCursor[]
        {
            MouseCursor.ResizeVertical,			// |
            MouseCursor.ResizeUpLeft,			// \
            MouseCursor.ResizeHorizontal,		// -
            MouseCursor.ResizeUpRight,			// /
            MouseCursor.ResizeVertical,			// |
            MouseCursor.ResizeUpLeft,			// \
            MouseCursor.ResizeHorizontal,		// -
            MouseCursor.ResizeUpRight			// /
        };



        internal static float SignedAngle(Vector2 from, Vector2 to)
        {
            Vector2 from_norm = from.normalized, to_norm = to.normalized;
            float unsigned_angle = Mathf.Acos(Mathf.Clamp(Vector2.Dot(from_norm, to_norm), -1F, 1F)) * Mathf.Rad2Deg;
            float sign = Mathf.Sign(from_norm.x * to_norm.y - from_norm.y * to_norm.x);
            return unsigned_angle * sign;
        }
                
        public static MouseCursor GetCursorForDirection(Vector2 direction, float angleOffset = 0)
        {
            const float segmentAngle = 360 / 8.0f;
            var angle = (360 + (SignedAngle(Vector2.up, direction) + 180 + angleOffset)) % 360;
            var segment = Mathf.FloorToInt(((angle / segmentAngle) + 0.5f) % 8.0f);

            return SegmentCursors[segment];
        }

        public static MouseCursor GetCursorForEdge(Vector3 from, Vector3 to)
        {
            var camera = SceneView.currentDrawingSceneView.camera;
            if (!camera)
                return MouseCursor.Arrow;

            if ((from - to).sqrMagnitude < 0.001f)
                return MouseCursor.MoveArrow;
                    
            var worldCenterPoint1 = SceneHandles.Matrix.MultiplyPoint(from);
            var worldCenterPoint2 = SceneHandles.Matrix.MultiplyPoint(to);
            var guiPoint1   = camera.WorldToScreenPoint(worldCenterPoint1);
            var guiPoint2   = camera.WorldToScreenPoint(worldCenterPoint2);
            var delta       = (guiPoint2 - guiPoint1).normalized;

            return GetCursorForDirection(delta, 90);
        }

        public static MouseCursor GetCursorForCircleTangent(Vector3 center, Vector3 up)
        {
            var camera = SceneView.currentDrawingSceneView.camera;
            if (!camera)
                return MouseCursor.Arrow;

            var matrix = SceneHandles.Matrix;
            SceneHandles.Matrix = Matrix4x4.identity;
            var mouseRay = UnityEditor.HandleUtility.GUIPointToWorldRay(Event.current.mousePosition);
            SceneHandles.Matrix = matrix;
            mouseRay.origin = matrix.MultiplyPoint(mouseRay.origin);
            mouseRay.direction = matrix.MultiplyVector(mouseRay.direction);
            var plane = new Plane(center, up);
            if (!plane.Raycast(mouseRay, out var intersectionDist))
                return MouseCursor.Arrow;

            var intersectionPoint   = mouseRay.GetPoint(intersectionDist);
            var deltaCenter         = (intersectionPoint - center).normalized;
            if (deltaCenter.sqrMagnitude > float.Epsilon) // Note: do not invert logic, this is still false when NaN
            {
                var tangent = Vector3.Cross(deltaCenter, up);
                var worldCenterPoint1 = SceneHandles.Matrix.MultiplyPoint(center);
                var worldCenterPoint2 = SceneHandles.Matrix.MultiplyPoint(center + (tangent * 10));
                var guiPoint1 = (Vector2)camera.WorldToScreenPoint(worldCenterPoint1);
                var guiPoint2 = (Vector2)camera.WorldToScreenPoint(worldCenterPoint2);
                var delta = (guiPoint2 - guiPoint1).normalized;

                return GetCursorForDirection(delta);
            }
            return MouseCursor.Arrow;
        }

        public static MouseCursor GetCursorForDirection(Vector3 position, Vector3 direction)
        {
            var camera = SceneView.currentDrawingSceneView.camera;
            if (!camera)
                return MouseCursor.Arrow;
                    
            var worldCenterPoint1 = SceneHandles.Matrix.MultiplyPoint(position);
            var worldCenterPoint2 = SceneHandles.Matrix.MultiplyPoint(position + (direction * 10));
            var guiPoint1   = camera.WorldToScreenPoint(worldCenterPoint1);
            var guiPoint2   = camera.WorldToScreenPoint(worldCenterPoint2);
            var delta       = (guiPoint2 - guiPoint1).normalized;

            return GetCursorForDirection(delta);
        }

        static GUIStyle s_SelectionRect;
        static GUIStyle SelectionRect => s_SelectionRect ??= "SelectionRect";

        public static void DrawSelectionRectangle(Rect rect)
        {
            var origMatrix = SceneHandles.Matrix;
            SceneHandles.Matrix = Matrix4x4.identity;
            if (rect.width >= 0 || rect.height >= 0)
            {
                SceneHandles.BeginGUI();
                SelectionRect.Draw(rect, GUIContent.none, false, false, false, false);
                SceneHandles.EndGUI();
            }
            SceneHandles.Matrix = origMatrix;
        }

        // the sine of the angle to a plane below which the view is too flat to point at a place on it
        const float kFlatView = 0.1f;

        /// <summary>How far along a line the mouse moved, so that what is dragged along it stays under the mouse</summary>
        /// <param name="start">where the mouse was when the drag began, in GUI space</param>
        /// <param name="end">where the mouse is now, in GUI space</param>
        /// <param name="origin">a point on the line, in world space</param>
        /// <param name="direction">the direction of the line, of length 1, in world space</param>
        /// <param name="across">the direction of a straight edge that is dragged along the line, which then stays under the
        /// mouse wherever along the edge the mouse is. Without it the mouse counts as where it is on the line when moved
        /// square to it on the screen.</param>
        /// <returns>false when the line has no such place, as past the horizon, or when it is seen from its end</returns>
        internal static bool TryCalcLineTranslation(Vector2 start, Vector2 end, Vector3 origin, Vector3 direction, out float distance, Vector3 across = default)
        {
            distance = 0;
            var camera   = Camera.current;
            var startRay = HandleUtility.GUIPointToWorldRay(start);
            var normal   = Vector3.Cross(direction, across).normalized;
            if (Mathf.Abs(Vector3.Dot(normal, startRay.direction)) < kFlatView)
            {
                // the direction that is square to the line on the screen
                var forward = camera.transform.forward;
                var view    = camera.orthographic ? forward : (origin - camera.transform.position).normalized;
                across = Vector3.ProjectOnPlane(Vector3.Cross(direction, view), forward);
                if (across.sqrMagnitude < 1e-8f)
                    return false;
                normal = Vector3.Cross(direction, across).normalized;
            }

            var plane = new Plane(normal, origin);
            if (!TryHit(plane, startRay, camera, out var from))
            {
                // dragged by a point beside the line's end: as far as from the line's origin
                var originOnScreen = HandleUtility.WorldToGUIPoint(Handles.inverseMatrix.MultiplyPoint(origin));
                end += originOnScreen - start;
                from = origin;
            }
            if (!TryHit(plane, HandleUtility.GUIPointToWorldRay(end), camera, out var to))
                return false;
            var alongOnly = Vector3.Cross(across, normal);
            distance = Vector3.Dot(alongOnly, to - from) / Vector3.Dot(alongOnly, direction);
            return true;
        }

        // Where a ray hits a plane, no further away than the camera sees
        static bool TryHit(Plane plane, Ray ray, Camera camera, out Vector3 point)
        {
            var hit = plane.Raycast(ray, out var distance) && distance <= camera.farClipPlane;
            point = hit ? ray.GetPoint(distance) : default;
            return hit;
        }

        //*
        public static Vector3 ProjectPointLine(Vector3 point, Vector3 lineStart, Vector3 lineEnd)
        {
            Vector3 relativePoint = point - lineStart;
            Vector3 lineDirection = lineEnd - lineStart;
            float length = lineDirection.magnitude;
            Vector3 normalizedLineDirection = lineDirection;
            if (length > .000001f)
                normalizedLineDirection /= length;

            float dot = Vector3.Dot(normalizedLineDirection, relativePoint);
            dot = Mathf.Clamp(dot, 0.0F, length);

            return lineStart + normalizedLineDirection * dot;
        }
        //*/
        
        public static Vector3 ProjectPointInfiniteLine(Vector3 point, Vector3 lineStart, Vector3 lineEnd)
        {
            Vector3 relativePoint = point - lineStart;
            Vector3 lineDirection = lineEnd - lineStart;
            float length = lineDirection.magnitude;
            Vector3 normalizedLineDirection = lineDirection;
            if (length > .000001f)
                normalizedLineDirection /= length;

            float dot = Vector3.Dot(normalizedLineDirection, relativePoint);
            //dot = Mathf.Clamp(dot, 0.0F, length);

            return lineStart + normalizedLineDirection * dot;
        }
        
        public static Vector3 ProjectPointRay(Vector3 point, Vector3 lineStart, Vector3 lineDirection)
        {
            Vector3 relativePoint = point - lineStart;
            return lineStart + lineDirection * Vector3.Dot(lineDirection, relativePoint);
        }
        //*/
    }
}
