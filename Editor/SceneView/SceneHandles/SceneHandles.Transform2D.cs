using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Handles that turn and size what lies in the xy plane of SceneHandles.Matrix, seen from in front of it: Unity's rotate,
    // scale and rect handles as a 2D view has them. Each one gives what it did since it was pressed, so whoever uses it keeps
    // what it was then and applies that to it. They snap as Unity's snap toggles say, the action key reversing them.
    public sealed partial class SceneHandles
    {
        internal readonly static int kRotation2DHash     = "Rotation2DHash".GetHashCode();
        internal readonly static int kScale2DXHash       = "Scale2DXHash".GetHashCode();
        internal readonly static int kScale2DYHash       = "Scale2DYHash".GetHashCode();
        internal readonly static int kPivot2DHash        = "Pivot2DHash".GetHashCode();
        internal readonly static int kRect2DSideHash     = "Rect2DSideHash".GetHashCode();
        internal readonly static int kRect2DCornerHash   = "Rect2DCornerHash".GetHashCode();

        /// <summary>A ring round center, dragged round to turn what it is of: the degrees it turned since it was pressed,
        /// counterclockwise, snapped to Unity's rotation snap. 0 while it isn't held</summary>
        public static float Rotation2DHandle(Vector2 center, float radius)
        {
            var id = GUIUtility.GetControlID(kRotation2DHash, FocusType.Passive);
            return Transform2D.Rotation(id, center, radius);
        }

        // the pivot's circle, in handle sizes
        internal const float kPivot2DSize = 0.08f;
        const float kPivotLineWidth = 2;

        /// <summary>How big a pivot's circle is drawn where a handle has this size</summary>
        internal static float PivotRadius(float handleSize) => handleSize * kPivot2DSize;

        /// <summary>The color of a pivot's circle: the one pivots have, as any handle shows that it is hovered or held</summary>
        internal static Color PivotColor(bool disabled = false, bool highlighted = false) => StateColor(ChiselColors.Pivot.Value, disabled, highlighted);

        /// <summary>Draws the circle a pivot is shown as, the same in the 2D Shape window and the Scene view: across
        /// normal, in the matrix handles are drawn with</summary>
        internal static void DrawPivot(Vector3 position, Vector3 normal, float radius, bool disabled = false, bool highlighted = false)
        {
            using (new Handles.DrawingScope(PivotColor(disabled, highlighted)))
                Handles.DrawWireDisc(position, normal, radius, kPivotLineWidth);
        }

        /// <summary>A small circle at the place things are turned and sized round, in the color pivots have, dragged
        /// to put that elsewhere: where it is now. When snapping it goes to the nearest point close by, else onto the nearest
        /// line close by (lines: the ends of each, one after the other), else onto the origin's lines and the grid. A handle
        /// drawn after it takes the press where both are</summary>
        public static Vector2 Pivot2DHandle(Vector2 pivot, float size, System.Collections.Generic.IReadOnlyList<Vector2> points,
                                            System.Collections.Generic.IReadOnlyList<Vector2> lines)
        {
            var id = GUIUtility.GetControlID(kPivot2DHash, FocusType.Passive);
            return Transform2D.Pivot(id, pivot, PivotRadius(size), points, lines);
        }

        /// <summary>A scale handle in a plane, without a middle: its x and y ends dragged size along their axis, and with
        /// Shift held as much along the other. Its axes start at the edge of the pivot's circle, which is drawn where they
        /// would meet. How much it sized since it was pressed, snapped to Unity's scale snap; one while it isn't held</summary>
        public static Vector2 Scale2DHandle(Vector2 center, float size)
        {
            var xId = GUIUtility.GetControlID(kScale2DXHash, FocusType.Passive);
            var yId = GUIUtility.GetControlID(kScale2DYHash, FocusType.Passive);
            return Transform2D.Scale(xId, yId, center, size, PivotRadius(size));
        }

        /// <summary>A rectangle to size by: a side or a corner of bounds dragged moves it, the other side staying where it
        /// is, its sides snapping to the grid. What it did since it was pressed, in the plane; identity while it isn't
        /// held. A rectangle without width can't be sized across</summary>
        public static Matrix4x4 Rect2DHandle(Rect bounds)
        {
            var sides   = new int[4];
            var corners = new int[4];
            for (int i = 0; i < 4; i++) sides[i]   = GUIUtility.GetControlID(kRect2DSideHash,   FocusType.Passive);
            for (int i = 0; i < 4; i++) corners[i] = GUIUtility.GetControlID(kRect2DCornerHash, FocusType.Passive);
            return Transform2D.Rect(sides, corners, bounds);
        }

        internal static Matrix4x4 Turned2D(Vector2 pivot, float degrees) =>
            Matrix4x4.Translate(pivot) * Matrix4x4.Rotate(Quaternion.Euler(0, 0, degrees)) * Matrix4x4.Translate(-pivot);

        // sized round pivot, in the plane
        internal static Matrix4x4 Sized2D(Vector2 pivot, Vector2 scale) =>
            Matrix4x4.Translate(pivot) * Matrix4x4.Scale(new Vector3(scale.x, scale.y, 1)) * Matrix4x4.Translate(-pivot);

#if UNITY_6000_7_OR_NEWER
        [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
        internal static class Transform2D
        {
            // what the mouse was on when the handle was pressed, in the plane
            static Vector2 s_From, s_Last;
            static float   s_Turned;            // unsnapped, past half a turn too
            static Vector2 s_Scale = Vector2.one;
            static int     s_Part;              // of the rect: 0-3 its sides, 4-7 its corners
            static Rect    s_StartBounds;
            static Matrix4x4 s_Done = Matrix4x4.identity;

            // where the mouse is in the plane; null when the view looks along it
            internal static Vector2? MouseInPlane(Vector2 mousePosition)
            {
                if (!Camera.current)
                    return null;
                var ray       = SceneHandleUtility.GUIPointToWorldRay(mousePosition);
                var toPlane   = InverseMatrix;
                var origin    = toPlane.MultiplyPoint(ray.origin);
                var direction = toPlane.MultiplyVector(ray.direction);
                if (Mathf.Abs(direction.z) < 1e-6f)
                    return null;
                return origin - direction * (origin.z / direction.z);
            }

            static float Snapped(float value, bool active, float step) => active ? SnappingUtility.SnapValue(value, step) : value;

            internal static float SnappedAngle(float degrees) => Snapped(degrees, Snapping.RotateSnappingActive, Snapping.RotateSnappingStep);
            internal static float SnappedScale(float scale)   => Snapped(scale,   Snapping.ScaleSnappingActive,  Snapping.ScaleSnappingStep);

            // a press on the control with the left button, nothing else held; false when it isn't for it
            static bool Press(int id, Event evt)
            {
                if (InCameraOrbitMode || Disabled || GUIUtility.hotControl != 0 || HandleUtility.nearestControl != id || evt.button != 0)
                    return false;
                var at = MouseInPlane(evt.mousePosition);
                if (!at.HasValue)
                    return false;
                s_From = s_Last = at.Value;
                GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                evt.Use();
                return true;
            }

            static void Release(Event evt)
            {
                GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
                evt.Use();
            }

            static bool IsHot(int id)     => GUIUtility.hotControl == id;
            static bool IsHovered(int id) => GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id;

            const int kRingPieces = 64;

            // How far the mouse is from a ring in the plane, in pixels, measured on the screen as HandleUtility.WorldToGUIPoint
            // shows it. HandleUtility.DistanceToDisc is many pixels off for a mouse right on the ring away from its x axis
            static float DistanceToRing(Vector2 center, float radius)
            {
                var mouse    = (Vector3)Event.current.mousePosition;
                var nearest  = float.MaxValue;
                var previous = (Vector3)HandleUtility.WorldToGUIPoint(center + new Vector2(radius, 0));
                for (int i = 1; i <= kRingPieces; i++)
                {
                    var angle = i * (2 * Mathf.PI / kRingPieces);
                    var next  = (Vector3)HandleUtility.WorldToGUIPoint(center + new Vector2(Mathf.Cos(angle), Mathf.Sin(angle)) * radius);
                    nearest   = Mathf.Min(nearest, HandleUtility.DistancePointLine(mouse, previous, next));
                    previous  = next;
                }
                return nearest;
            }

            internal static float Rotation(int id, Vector2 center, float radius)
            {
                var evt = Event.current;
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                        if (!Disabled)
                            HandleUtility.AddControl(id, DistanceToRing(center, radius));
                        break;
                    case EventType.MouseDown:
                        if (Press(id, evt))
                            s_Turned = 0;
                        break;
                    case EventType.MouseDrag when IsHot(id):
                    {
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            // round by round, so it can turn past half a turn
                            var from = s_Last - center;
                            var to   = at - center;
                            if (from.sqrMagnitude > 0 && to.sqrMagnitude > 0)
                            {
                                s_Turned += Vector2.SignedAngle(from, to);
                                s_Last    = at;
                            }
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    }
                    case EventType.MouseUp when IsHot(id) && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                    {
                        SetCursor(id, MouseCursor.RotateArrow);
                        var held = IsHot(id);
                        using (new Handles.DrawingScope(StateColor(ZAxisColor, Disabled, held || IsHovered(id))))
                        {
                            Handles.DrawWireDisc(center, Vector3.forward, radius, 2);
                            if (held && (s_From - center).sqrMagnitude > 0)
                            {
                                var start  = (s_From - center).normalized;
                                var turned = SnappedAngle(s_Turned);
                                var color  = Handles.color;
                                Handles.color = new UnityEngine.Color(color.r, color.g, color.b, color.a * 0.2f);
                                Handles.DrawSolidArc(center, Vector3.forward, start, turned, radius);
                                Handles.color = color;
                                Handles.DrawLine(center, center + start * radius);
                                Handles.DrawLine(center, center + (Vector2)(Quaternion.Euler(0, 0, turned) * start) * radius);
                            }
                        }
                        break;
                    }
                }
                return IsHot(id) ? SnappedAngle(s_Turned) : 0;
            }

            // the pivot when its circle was pressed
            static Vector2 s_FromPivot;

            // how near a point or line takes the pivot, in pixels
            const float kPivotSnapPixels = 8;

            // How far the mouse is from a circle in the plane and what is inside it, in pixels
            static float DistanceToCircle(Vector2 center, float radius)
            {
                var middle = HandleUtility.WorldToGUIPoint(center);
                var edge   = HandleUtility.WorldToGUIPoint(center + new Vector2(radius, 0));
                return Mathf.Max(0, (Event.current.mousePosition - middle).magnitude - (edge - middle).magnitude);
            }

            internal static Vector2 Pivot(int id, Vector2 pivot, float radius, System.Collections.Generic.IReadOnlyList<Vector2> points,
                                          System.Collections.Generic.IReadOnlyList<Vector2> lines)
            {
                var evt = Event.current;
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                        if (!Disabled)
                            HandleUtility.AddControl(id, DistanceToCircle(pivot, radius));
                        break;
                    case EventType.MouseDown:
                        if (Press(id, evt))
                            s_FromPivot = pivot;
                        break;
                    case EventType.MouseDrag when IsHot(id):
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            pivot       = SnappedPivot(s_FromPivot + (at - s_From), points, lines);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    case EventType.MouseUp when IsHot(id) && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                        SetCursor(id, MouseCursor.MoveArrow);
                        DrawPivot(pivot, Vector3.forward, radius, Disabled, IsHot(id) || IsHovered(id));
                        break;
                }
                return pivot;
            }

            // How far apart two places in the plane are on the screen, in pixels
            static float OnScreen(Vector2 from, Vector2 to) => (HandleUtility.WorldToGUIPoint(from) - HandleUtility.WorldToGUIPoint(to)).magnitude;

            internal static Vector2 SnappedPivot(Vector2 pivot, System.Collections.Generic.IReadOnlyList<Vector2> points,
                                                 System.Collections.Generic.IReadOnlyList<Vector2> lines)
            {
                if (!Snapping.TranslateSnappingActive)
                    return pivot;
                // the nearest point
                var nearest = kPivotSnapPixels;
                var found   = pivot;
                var any     = false;
                for (int i = 0; i < points.Count; i++)
                {
                    var distance = OnScreen(points[i], pivot);
                    if (distance > nearest)
                        continue;
                    nearest = distance;
                    found   = points[i];
                    any     = true;
                }
                if (any)
                    return found;
                // the nearest place on a line
                for (int i = 0; i + 1 < lines.Count; i += 2)
                {
                    var along  = lines[i + 1] - lines[i];
                    var length = along.sqrMagnitude;
                    if (!(length > 0))
                        continue;
                    var on       = lines[i] + along * Mathf.Clamp01(Vector2.Dot(pivot - lines[i], along) / length);
                    var distance = OnScreen(on, pivot);
                    if (distance > nearest)
                        continue;
                    nearest = distance;
                    found   = on;
                    any     = true;
                }
                if (any)
                    return found;
                // each way by itself: onto the line through the origin, else onto the grid
                var grid = Snapping.MoveSnappingSteps;
                for (int axis = 0; axis < 2; axis++)
                {
                    var onLine = pivot;
                    onLine[axis] = 0;
                    if (OnScreen(onLine, pivot) <= kPivotSnapPixels)
                        pivot[axis] = 0;
                    else if (Snapping.GridSnappingActive)
                        pivot[axis] = SnappingUtility.SnapValue(pivot[axis], grid[axis]);
                }
                return pivot;
            }

            /// <summary>Whether an axis of the scale handle shows that a drag would size along it: the one held or under the
            /// mouse, and with Shift held the other one too, as both are sized then</summary>
            internal static bool ScaleAxisLit(bool thisAxis, bool eitherAxis, bool shift) => thisAxis || (shift && eitherAxis);

            // start: how far from the center the axes start, which leaves the middle to what is drawn there
            internal static Vector2 Scale(int xId, int yId, Vector2 center, float size, float start)
            {
                var evt     = Event.current;
                var capSize = size * 0.1f;
                var starts  = new[] { center + Vector2.right * start, center + Vector2.up * start };
                var ends    = new[] { center + Vector2.right * size,  center + Vector2.up * size };
                var ids     = new[] { xId, yId };
                switch (evt.type)
                {
                    case EventType.Layout:
                        if (Disabled)
                            break;
                        for (int axis = 0; axis < 2; axis++)
                        {
                            HandleUtility.AddControl(ids[axis], HandleUtility.DistanceToLine(starts[axis], ends[axis]));
                            HandleUtility.AddControl(ids[axis], HandleUtility.DistanceToRectangle(ends[axis], Quaternion.identity, capSize));
                        }
                        break;
                    case EventType.MouseDown:
                        if (Press(xId, evt) || Press(yId, evt))
                            s_Scale = Vector2.one;
                        break;
                    case EventType.MouseDrag when IsHot(xId) || IsHot(yId):
                    {
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            // as far as the handle is long doubles it; with Shift the other way is sized as much
                            var moved  = (at - s_From) / size;
                            var amount = SnappedScale(1 + (IsHot(xId) ? moved.x : moved.y));
                            if (evt.shift)       s_Scale = new Vector2(amount, amount);
                            else if (IsHot(xId)) s_Scale = new Vector2(amount, 1);
                            else                 s_Scale = new Vector2(1, amount);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    }
                    case EventType.MouseUp when (IsHot(xId) || IsHot(yId)) && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                    {
                        SetCursor(xId, MouseCursor.ScaleArrow);
                        SetCursor(yId, MouseCursor.ScaleArrow);
                        var held   = IsHot(xId) || IsHot(yId);
                        var scale  = held ? s_Scale : Vector2.one;
                        var colors = new[] { XAxisColor, YAxisColor };
                        // with Shift held both are sized, so both show it
                        var either = IsHot(xId) || IsHot(yId) || IsHovered(xId) || IsHovered(yId);
                        for (int axis = 0; axis < 2; axis++)
                        {
                            var end = center + (ends[axis] - center) * scale[axis];
                            using (new Handles.DrawingScope(StateColor(colors[axis], Disabled, ScaleAxisLit(IsHot(ids[axis]) || IsHovered(ids[axis]), either, evt.shift))))
                            {
                                Handles.DrawLine(starts[axis], end, 2);
                                Handles.CubeHandleCap(ids[axis], end, Quaternion.identity, capSize, EventType.Repaint);
                            }
                        }
                        break;
                    }
                }
                return IsHot(xId) || IsHot(yId) ? s_Scale : Vector2.one;
            }

            // a rectangle's corners, counterclockwise from its bottom left
            static Vector2 Corner(Rect bounds, int corner) => corner switch
            {
                0 => new Vector2(bounds.xMin, bounds.yMin),
                1 => new Vector2(bounds.xMax, bounds.yMin),
                2 => new Vector2(bounds.xMax, bounds.yMax),
                _ => new Vector2(bounds.xMin, bounds.yMax),
            };

            // its sides: bottom, right, top, left; side i goes from corner i to the next
            static readonly Vector2[] kSideDirections = { Vector2.down, Vector2.right, Vector2.up, Vector2.left };

            internal static Matrix4x4 Rect(int[] sides, int[] corners, Rect bounds)
            {
                var evt     = Event.current;
                var hasX    = bounds.width  > 0;
                var hasY    = bounds.height > 0;
                var anyHot  = HotPart(sides, corners) >= 0;
                switch (evt.type)
                {
                    case EventType.Layout:
                    {
                        if (Disabled || (!hasX && !hasY))
                            break;
                        for (int i = 0; i < 4; i++)
                        {
                            // a side can be dragged across what it has no width in
                            var across = i % 2 == 0 ? hasY : hasX;
                            if (across)
                                HandleUtility.AddControl(sides[i], HandleUtility.DistanceToLine(Corner(bounds, i), Corner(bounds, (i + 1) % 4)));
                            var corner = Corner(bounds, i);
                            if (hasX && hasY)
                                HandleUtility.AddControl(corners[i], HandleUtility.DistanceToCircle(corner, HandleUtility.GetHandleSize(corner) * 0.06f));
                        }
                        break;
                    }
                    case EventType.MouseDown:
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            if (Press(sides[i], evt))   { s_Part = i;     break; }
                            if (Press(corners[i], evt)) { s_Part = 4 + i; break; }
                        }
                        if (evt.type == EventType.Used)
                        {
                            s_StartBounds = bounds;
                            s_Done        = Matrix4x4.identity;
                        }
                        break;
                    }
                    case EventType.MouseDrag when anyHot:
                    {
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            s_Done = Sizing(at);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    }
                    case EventType.MouseUp when anyHot && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                        DrawRect(sides, corners, bounds, hasX, hasY);
                        break;
                }
                return HotPart(sides, corners) >= 0 ? s_Done : Matrix4x4.identity;
            }

            static int HotPart(int[] sides, int[] corners)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (IsHot(sides[i]))   return i;
                    if (IsHot(corners[i])) return 4 + i;
                }
                return -1;
            }

            static Matrix4x4 Sizing(Vector2 at)
            {
                var moved = at - s_From;
                var start = s_StartBounds;
                float xMin = start.xMin, xMax = start.xMax, yMin = start.yMin, yMax = start.yMax;
                bool left, right, bottom, top;
                if (s_Part < 4)
                {
                    bottom = s_Part == 0; right = s_Part == 1; top = s_Part == 2; left = s_Part == 3;
                } else
                {
                    var corner = s_Part - 4;
                    left   = corner == 0 || corner == 3;
                    right  = !left;
                    bottom = corner == 0 || corner == 1;
                    top    = !bottom;
                }
                var grid = Snapping.MoveSnappingSteps;
                float Side(float place, float step) => Snapping.GridSnappingActive ? SnappingUtility.SnapValue(place, step) : place;
                if (start.width > 0)
                {
                    if (left)  xMin = Side(xMin + moved.x, grid.x);
                    if (right) xMax = Side(xMax + moved.x, grid.x);
                }
                if (start.height > 0)
                {
                    if (bottom) yMin = Side(yMin + moved.y, grid.y);
                    if (top)    yMax = Side(yMax + moved.y, grid.y);
                }
                // from the side that stays: a side dragged past it turns what is in it over
                var scale  = new Vector2(start.width  > 0 ? (xMax - xMin) / start.width  : 1,
                                         start.height > 0 ? (yMax - yMin) / start.height : 1);
                var anchor = new Vector2(left ? start.xMax : start.xMin, bottom ? start.yMax : start.yMin);
                var placed = new Vector2(left ? xMax : xMin, bottom ? yMax : yMin);
                return Matrix4x4.Translate(placed - anchor) * Sized2D(anchor, scale);
            }

            static void DrawRect(int[] sides, int[] corners, Rect bounds, bool hasX, bool hasY)
            {
                if (!hasX && !hasY)
                    return;
                // while it is held, as it was then with what it did
                var held    = HotPart(sides, corners) >= 0;
                var shown   = held ? s_Done : Matrix4x4.identity;
                var outline = new Vector3[5];
                for (int i = 0; i < 5; i++)
                    outline[i] = shown.MultiplyPoint(Corner(held ? s_StartBounds : bounds, i % 4));
                for (int i = 0; i < 4; i++)
                {
                    var active = IsHot(sides[i]) || IsHovered(sides[i]);
                    SetCursor(sides[i], outline[i], outline[i + 1]);
                    using (new Handles.DrawingScope(StateColor(SceneHandles.Color, Disabled, active)))
                        Handles.DrawLine(outline[i], outline[i + 1], active ? 2 : 1);
                }
                if (!hasX || !hasY)
                    return;
                for (int i = 0; i < 4; i++)
                {
                    using (new Handles.DrawingScope(StateColor(SceneHandles.Color, Disabled, IsHot(corners[i]) || IsHovered(corners[i]))))
                        RenderBorderedDot(outline[i], HandleUtility.GetHandleSize(outline[i]) * 0.06f);
                    // a corner moves its two sides: the resize cursor toward it from the middle
                    SetCursor(corners[i], SceneHandleUtility.GetCursorForDirection(outline[i], outline[i] - shown.MultiplyPoint(bounds.center)));
                }
            }
        }
    }
}
