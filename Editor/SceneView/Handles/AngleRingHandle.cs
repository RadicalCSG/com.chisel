using UnityEditor;
using UnityEngine;
using Chisel.Core;
using Snapping = Chisel.Editors.Snapping;

namespace Chisel.Editors
{
    // A place around an axis: a knob on a dashed ring just outside an outline, with curved arrows on either side of it.
    // The knob is dragged around the ring; while it is, the ring from zero to the knob is drawn solid, with its angle next
    // to the knob. With lineFrom, a line goes to the knob from that point.
    // The ring is the outline (RingOutline) moved out, its x along zeroDirection: an ellipse when its radius along zero and
    // its radius square to that differ, its quarters moved apart by its straight sides. A place on it is a position on
    // the outline, the same on every ring around it
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class AngleRingHandle
    {
        // in screen size, as parts of the handle size
        const float kRingOffset     = 0.25f;
        // between rings further out
        const float kRingSpacing    = 0.2f;
        const float kKnobSize       = 0.075f;
        const float kArrowGap       = 0.12f;
        const float kArrowLength    = 0.3f;
        const float kArrowHeadSize  = 0.06f;
        const float kZeroTickSize   = 0.12f;
        const float kLabelGap       = 0.03f;
        const float kKnobOutline    = 1.3f;
        const int   kArcPoints      = 16;
        // the points the arrows are measured along, as many times as an arrow has as it is long with its gap
        const int   kPathPoints     = kArcPoints * 4;
        const int   kRingPoints     = 96;
        // of a position: the most one step round a quarter goes
        const float kMaxQuarterStep = 1 / 8.0f;

        // in pixels; every line has a dark edge around it so it reads on any surface
        const float kRingWidth      = 3.0f;
        const float kArrowWidth     = 4.5f;
        const float kHotArrowWidth  = 5.5f;
        const float kSweepWidth     = 4.5f;
        const float kOutlineWidth   = 2.5f;
        internal readonly static Color kOutlineColor = new(0, 0, 0, 0.7f);
        // the edge of the ring's dashes, lighter than the other lines'
        internal readonly static Color kDashOutlineColor = new(0, 0, 0, 0.5f);

        // the drag is kept turning past a full turn: each mouse move adds the shortest way from where it was
        static float s_StartPosition;
        static float s_Turned;
        static float s_PrevMousePosition;
        // where the drag's last step put it: what is given can be where it was when the drag began
        static float s_LastPosition;

        readonly static Vector3[] s_ArcPoints   = new Vector3[kArcPoints];
        readonly static Vector3[] s_PathPoints  = new Vector3[kPathPoints];
        // a turn, its quarters in as many steps as the ring has dashes, and both ends of each straight side
        readonly static Vector3[] s_RingPoints  = new Vector3[kRingPoints * 2 + 16];
        readonly static Vector3[] s_LinePoints  = new Vector3[2];
        readonly static Vector3[] s_HeadPoints  = new Vector3[3];

        // the point at an angle around the axis, at zero along zeroDirection, turning as Quaternion.AngleAxis does
        public static Vector3 PointAt(Vector3 center, Vector3 axis, Vector3 zeroDirection, float radius, float angle)
        {
            return center + (Quaternion.AngleAxis(angle, axis) * zeroDirection.normalized) * radius;
        }

        // the point at an angle on an ellipse, its radius along zeroDirection first, then the one square to it: where that
        // angle is on a circle, stretched
        public static Vector3 PointAt(Vector3 center, Vector3 axis, Vector3 zeroDirection, Vector2 radius, float angle)
        {
            zeroDirection = zeroDirection.normalized;
            var radians = angle * Mathf.Deg2Rad;
            return center + zeroDirection * (Mathf.Cos(radians) * radius.x) + Vector3.Cross(axis.normalized, zeroDirection) * (Mathf.Sin(radians) * radius.y);
        }

        // the point at a position on an outline, its x along zeroDirection
        public static Vector3 PointAt(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline outline, float position)
        {
            zeroDirection = zeroDirection.normalized;
            var point = outline.Point(position);
            return center + zeroDirection * point.x + Vector3.Cross(axis.normalized, zeroDirection) * point.y;
        }

        // the position on an outline a point on its plane is nearest to
        public static float PositionOf(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline outline, Vector3 point)
        {
            zeroDirection = zeroDirection.normalized;
            var x = Vector3.Dot(point - center, zeroDirection);
            var y = Vector3.Dot(point - center, Vector3.Cross(axis.normalized, zeroDirection));
            return outline.PositionOf(new Unity.Mathematics.float2(x, y));
        }

        // the angle of a point around an ellipse, from -180 to 180: the reverse of PointAt, the same all along a line from its middle
        public static float AngleOf(Vector3 center, Vector3 axis, Vector3 zeroDirection, Vector2 radius, Vector3 point)
        {
            zeroDirection = zeroDirection.normalized;
            var along  = Vector3.Dot(point - center, zeroDirection) * radius.y;
            var square = Vector3.Dot(point - center, Vector3.Cross(axis.normalized, zeroDirection)) * radius.x;
            return Mathf.Atan2(square, along) * Mathf.Rad2Deg;
        }

        // the angle of a point around the axis, from -180 to 180
        public static float AngleOf(Vector3 center, Vector3 axis, Vector3 zeroDirection, Vector3 point)
        {
            var flat = Vector3.ProjectOnPlane(point - center, axis);
            if (flat.sqrMagnitude < 1e-12f)
                return 0;
            return MathExtensions.SignedAngle(zeroDirection.normalized, flat.normalized, axis.normalized);
        }

        // how far a drag has turned after the mouse moved from one angle to another, going the short way
        public static float AddTurn(float turned, float previousMouseAngle, float mouseAngle)
        {
            return turned + Mathf.DeltaAngle(previousMouseAngle, mouseAngle);
        }

        // the same of positions on an outline, in pieces of it
        public static float AddTurn(in RingOutline outline, float turned, float previousMousePosition, float mousePosition)
        {
            var moved = outline.Pieces(mousePosition) - outline.Pieces(previousMousePosition);
            return turned + moved - outline.PieceCount * Mathf.Round(moved / outline.PieceCount);
        }

        // the position a drag that started at a position is at, having turned this far
        public static float Dragged(in RingOutline outline, float startPosition, float turned)
        {
            return outline.AtPieces(outline.Pieces(startPosition) + turned);
        }

        // the angle a drag ends on, snapped when rotation snapping is on
        public static float Snap(float angle, bool snapping, float snapStep)
        {
            if (!snapping || snapStep <= 0)
                return angle;
            return Mathf.Round(angle / snapStep) * snapStep;
        }

        // A position a drag ends on: round a quarter, at its angle snapped when rotation snapping is on; along a straight
        // side, where it is
        public static float Snap(in RingOutline outline, float position, bool snapping, float snapStep)
        {
            var k = Mathf.Floor(position * 0.5f);
            if (!snapping || snapStep <= 0 || (position - 2 * k <= 1 && outline.SideLength((int)k) > 0))
                return position;
            // snapped to where the quarter starts it is at the end of the straight side before it, otherwise at the start
            // of the one after it
            var angle = Snap(RingOutline.Angle(position), snapping, snapStep);
            return outline.Position(angle, angle <= 90 * k ? 1 : 0);
        }

        // away from the axis through the knob, flat on the ring's plane
        public static Vector3 LabelDirection(Vector3 center, Vector3 axis, Vector3 knob)
        {
            var outward = Vector3.ProjectOnPlane(knob - center, axis);
            return outward.sqrMagnitude < 1e-12f ? Vector3.zero : outward.normalized;
        }

        // what the label shows
        public static string AngleText(float angle, string name = null)
        {
            var text = Units.ToAngleString(Mathf.Round(angle * 10) / 10).Trim();
            return string.IsNullOrEmpty(name) ? text : text + " (" + name + ")";
        }

        // the outline the ring is, for a handle this big, ring rings further out than the first
        static RingOutline Ring(in RingOutline outline, float handleSize, int ring)
        {
            return new RingOutline(outline.radius + handleSize * (kRingOffset + ring * kRingSpacing), outline.straight);
        }

        public static float DoHandle(int id, float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, RingOutline outline, string name = null, Vector3? lineFrom = null, int ring = 0)
        {
            axis = axis.normalized;
            zeroDirection = Vector3.ProjectOnPlane(zeroDirection, axis).normalized;

            var handleSize  = UnityEditor.HandleUtility.GetHandleSize(center);
            var ringOutline = Ring(in outline, handleSize, ring);
            var knob        = PointAt(center, axis, zeroDirection, in ringOutline, position);
            var knobSize    = UnityEditor.HandleUtility.GetHandleSize(knob) * kKnobSize;
            var evt         = Event.current;
            var hot         = GUIUtility.hotControl == id;

            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                {
                    if (SceneHandles.InCameraOrbitMode)
                        break;
                    var distance = Mathf.Max(0, UnityEditor.HandleUtility.DistanceToCircle(knob, knobSize * 1.5f));
                    distance = Mathf.Min(distance, DistanceToArrow(center, axis, zeroDirection, in ringOutline, position, handleSize, +1));
                    distance = Mathf.Min(distance, DistanceToArrow(center, axis, zeroDirection, in ringOutline, position, handleSize, -1));
                    UnityEditor.HandleUtility.AddControl(id, distance);
                    break;
                }
                case EventType.MouseDown:
                {
                    if (GUIUtility.hotControl != 0 || evt.button != 0 || UnityEditor.HandleUtility.nearestControl != id ||
                        SceneHandles.InCameraOrbitMode)
                        break;
                    if (!TryGetMousePosition(center, axis, zeroDirection, in ringOutline, evt.mousePosition, out var mousePosition))
                        break;
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    s_StartPosition     = position;
                    s_LastPosition      = position;
                    s_Turned            = 0;
                    s_PrevMousePosition = mousePosition;
                    evt.Use();
                    EditorGUIUtility.SetWantsMouseJumping(1);
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!hot)
                        break;
                    if (TryGetMousePosition(center, axis, zeroDirection, in ringOutline, evt.mousePosition, out var mousePosition))
                    {
                        s_Turned            = AddTurn(in outline, s_Turned, s_PrevMousePosition, mousePosition);
                        s_PrevMousePosition = mousePosition;
                        var newPosition = Snap(in outline, Dragged(in outline, s_StartPosition, s_Turned), Snapping.RotateSnappingActive, Snapping.RotateSnappingStep);
                        position = newPosition;
                        if (newPosition != s_LastPosition)
                        {
                            s_LastPosition = newPosition;
                            GUI.changed = true;
                        }
                    }
                    evt.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (!hot || (evt.button != 0 && evt.button != 2))
                        break;
                    GUIUtility.hotControl = 0;
                    evt.Use();
                    EditorGUIUtility.SetWantsMouseJumping(0);
                    break;
                }
                case EventType.Repaint:
                {
                    SceneHandles.SetCursor(id, SceneHandleUtility.GetCursorForCircleTangent(knob, axis));
                    Draw(id, position, center, axis, zeroDirection, in ringOutline, handleSize, knob, knobSize, hot, name, lineFrom);
                    break;
                }
            }
            return position;
        }

        static bool TryGetMousePosition(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline outline, Vector2 mousePosition, out float position)
        {
            var worldRay = UnityEditor.HandleUtility.GUIPointToWorldRay(mousePosition);
            return TryGetRayPosition(Handles.inverseMatrix, worldRay, center, axis, zeroDirection, in outline, out position);
        }

        // the angle around the axis where a ray in world space meets the ring's plane; the ring is in the space the
        // handles are drawn in, which inverseMatrix takes world space to
        public static bool TryGetRayAngle(Matrix4x4 inverseMatrix, Ray worldRay, Vector3 center, Vector3 axis, Vector3 zeroDirection, out float angle)
        {
            return TryGetRayAngle(inverseMatrix, worldRay, center, axis, zeroDirection, Vector2.one, out angle);
        }

        public static bool TryGetRayAngle(Matrix4x4 inverseMatrix, Ray worldRay, Vector3 center, Vector3 axis, Vector3 zeroDirection, Vector2 radius, out float angle)
        {
            angle = 0;
            if (!TryGetRayPoint(inverseMatrix, worldRay, center, axis, out var point))
                return false;
            angle = AngleOf(center, axis, zeroDirection, radius, point);
            return true;
        }

        // the position on an outline where a ray in world space meets its plane
        public static bool TryGetRayPosition(Matrix4x4 inverseMatrix, Ray worldRay, Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline outline, out float position)
        {
            position = 0;
            if (!TryGetRayPoint(inverseMatrix, worldRay, center, axis, out var point))
                return false;
            position = PositionOf(center, axis, zeroDirection, in outline, point);
            return true;
        }

        static bool TryGetRayPoint(Matrix4x4 inverseMatrix, Ray worldRay, Vector3 center, Vector3 axis, out Vector3 point)
        {
            point = center;
            var ray   = new Ray(inverseMatrix.MultiplyPoint(worldRay.origin), inverseMatrix.MultiplyVector(worldRay.direction));
            var plane = new Plane(axis, center);
            if (!plane.Raycast(ray, out var enter))
                return false;
            point = ray.GetPoint(enter);
            return true;
        }

        // Points along an outline from one position towards another, with every end of a straight side in between, and
        // round its quarters at most step apart. With length, it stops once it has gone that far. Returns how many
        static int Walk(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline outline, float from, float to, float step, float length, Vector3[] points)
        {
            var direction = to >= from ? 1 : -1;
            var at        = from;
            var walked    = 0.0f;
            var count     = 0;
            points[count++] = PointAt(center, axis, zeroDirection, in outline, at);
            while (direction * (to - at) > 0 && count < points.Length && (length <= 0 || walked < length))
            {
                // the straight side or quarter it goes along next, and where it ends
                var piece = direction > 0 ? Mathf.Floor(at) : Mathf.Ceil(at) - 1;
                var next  = direction > 0 ? Mathf.Min(piece + 1, to) : Mathf.Max(piece, to);
                if (((int)piece & 1) == 1)
                {
                    // as far round the quarter as step is long there
                    var radians  = RingOutline.Angle(at) * Mathf.Deg2Rad;
                    var perAngle = new Vector2(Mathf.Sin(radians) * outline.radius.x, Mathf.Cos(radians) * outline.radius.y).magnitude;
                    var quarter  = Mathf.Min(kMaxQuarterStep, step / Mathf.Max(1e-5f, perAngle * Mathf.PI * 0.5f));
                    next = direction > 0 ? Mathf.Min(next, at + quarter) : Mathf.Max(next, at - quarter);
                }
                at = next;
                points[count] = PointAt(center, axis, zeroDirection, in outline, at);
                walked += Vector3.Distance(points[count - 1], points[count]);
                count++;
            }
            return count;
        }

        // An arc on the ring beside the knob, going away from it on one side: a gap and a length along the ring from the
        // knob, past the end of a straight side or round a quarter. Its points are spread evenly over all of points
        public static void GetArrowArc(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline ring, float position, float handleSize, int side, Vector3[] points)
        {
            var gap    = handleSize * kArrowGap;
            var length = handleSize * kArrowLength;
            var count  = Walk(center, axis, zeroDirection, in ring, position, position + side * RingOutline.kTurn * 0.5f, length / points.Length, gap + length, s_PathPoints);

            // each point of the arrow at its distance along the path
            var walked = 0.0f;
            var p      = 1;
            for (int i = 0; i < points.Length; i++)
            {
                var at = gap + length * i / (points.Length - 1);
                while (p < count - 1 && walked + Vector3.Distance(s_PathPoints[p - 1], s_PathPoints[p]) < at)
                {
                    walked += Vector3.Distance(s_PathPoints[p - 1], s_PathPoints[p]);
                    p++;
                }
                var piece = Vector3.Distance(s_PathPoints[p - 1], s_PathPoints[p]);
                points[i] = Vector3.Lerp(s_PathPoints[p - 1], s_PathPoints[p], piece > 0 ? Mathf.Clamp01((at - walked) / piece) : 1);
            }
        }

        static float DistanceToArrow(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline ring, float position, float handleSize, int side)
        {
            GetArrowArc(center, axis, zeroDirection, in ring, position, handleSize, side, s_ArcPoints);
            return UnityEditor.HandleUtility.DistanceToPolyLine(s_ArcPoints);
        }

        static void DrawArrow(Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline ring, float position, float handleSize, int side, float width)
        {
            GetArrowArc(center, axis, zeroDirection, in ring, position, handleSize, side, s_ArcPoints);
            var tip      = s_ArcPoints[kArcPoints - 1];
            var back     = (s_ArcPoints[kArcPoints - 2] - tip).normalized;
            var across   = Vector3.Cross(axis, back).normalized;
            var headSize = handleSize * kArrowHeadSize;
            s_HeadPoints[0] = tip + (back + across) * headSize;
            s_HeadPoints[1] = tip;
            s_HeadPoints[2] = tip + (back - across) * headSize;

            DrawOutlined(width, kArcPoints, s_ArcPoints);
            DrawOutlined(width, 3, s_HeadPoints);
        }

        // a line with a dark edge around it
        static void DrawOutlined(float width, int count, Vector3[] points) { DrawOutlined(width, count, points, kOutlineColor); }

        static void DrawOutlined(float width, int count, Vector3[] points, Color outline)
        {
            var color = Handles.color;
            Handles.color = outline;
            SceneHandles.DrawAAPolyLine(width + kOutlineWidth, count, points);
            Handles.color = color;
            SceneHandles.DrawAAPolyLine(width, count, points);
        }

        // every other dash along a line through points, each dash long
        static void DrawDashed(float width, int count, Vector3[] points, float dash)
        {
            var on   = true;
            var left = dash;
            for (int i = 1; i < count; i++)
            {
                var from   = points[i - 1];
                var length = Vector3.Distance(from, points[i]);
                var done   = 0.0f;
                while (length - done > 0)
                {
                    var part = Mathf.Min(left, length - done);
                    if (on)
                    {
                        s_LinePoints[0] = Vector3.Lerp(from, points[i], done / length);
                        s_LinePoints[1] = Vector3.Lerp(from, points[i], (done + part) / length);
                        DrawOutlined(kRingWidth, 2, s_LinePoints, kDashOutlineColor);
                    }
                    done += part;
                    left -= part;
                    if (left <= 0)
                    {
                        on   = !on;
                        left = dash;
                    }
                }
            }
        }

        static void Draw(int id, float position, Vector3 center, Vector3 axis, Vector3 zeroDirection, in RingOutline ring, float handleSize, Vector3 knob, float knobSize, bool hot, string name, Vector3? lineFrom)
        {
            var hovered    = GUIUtility.hotControl == 0 && UnityEditor.HandleUtility.nearestControl == id;
            var knobRadius = knobSize * (hot ? 1.25f : 1.0f);
            // the ring, dashed, as many dashes round its curve as the ring has points
            var dash  = 2 * Mathf.PI * Mathf.Max(ring.radius.x, ring.radius.y) / kRingPoints;
            var count = Walk(center, axis, zeroDirection, in ring, 0, RingOutline.kTurn, dash, 0, s_RingPoints);
            DrawDashed(kRingWidth, count, s_RingPoints, dash);

            // while dragged: the ring from zero to the knob, and a tick at zero, in the middle of a straight side there
            if (hot)
            {
                var zero = ring.Position(0, 0.5f);
                var tick = handleSize * kZeroTickSize * 0.5f;
                var inside  = new RingOutline(ring.radius - tick, ring.straight);
                var outside = new RingOutline(ring.radius + tick, ring.straight);
                s_LinePoints[0] = PointAt(center, axis, zeroDirection, in inside, zero);
                s_LinePoints[1] = PointAt(center, axis, zeroDirection, in outside, zero);
                DrawOutlined(kRingWidth, 2, s_LinePoints);

                var to = zero + Mathf.Clamp(position - zero, -RingOutline.kTurn, RingOutline.kTurn);
                count = Walk(center, axis, zeroDirection, in ring, zero, to, dash, 0, s_RingPoints);
                DrawOutlined(kSweepWidth, count, s_RingPoints);
            }

            if (lineFrom.HasValue)
            {
                s_LinePoints[0] = lineFrom.Value;
                s_LinePoints[1] = knob;
                DrawOutlined(kRingWidth, 2, s_LinePoints);
            }

            // the knob, facing the camera, with a dark edge
            var camera = Camera.current;
            var facing = camera ? Handles.inverseMatrix.MultiplyVector(camera.transform.forward) : axis;
            var color  = Handles.color;
            Handles.color = kOutlineColor;
            Handles.DrawSolidDisc(knob, facing, knobRadius * kKnobOutline);
            Handles.color = color;
            Handles.DrawSolidDisc(knob, facing, knobRadius);

            // hovered or dragged, the angle beside the knob: further out from the middle than the ring, clear of the knob
            if (hot || hovered)
            {
                var outward = LabelDirection(center, axis, knob);
                var labelAt = knob + outward * (knobRadius * kKnobOutline + handleSize * kLabelGap);
                Measurements.DrawLabel(labelAt, outward, 2, AngleText(RingOutline.Angle(position), name));
            }

            var width = (hot || GUIUtility.keyboardControl == id) ? kHotArrowWidth : kArrowWidth;
            DrawArrow(center, axis, zeroDirection, in ring, position, handleSize, +1, width);
            DrawArrow(center, axis, zeroDirection, in ring, position, handleSize, -1, width);
        }
    }
}
