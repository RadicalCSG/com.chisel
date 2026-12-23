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
        internal readonly static int kScale2DUniformHash = "Scale2DUniformHash".GetHashCode();
        internal readonly static int kPivot2DHash        = "Pivot2DHash".GetHashCode();
        internal readonly static int kRect2DSideHash     = "Rect2DSideHash".GetHashCode();
        internal readonly static int kRect2DCornerHash   = "Rect2DCornerHash".GetHashCode();
        internal readonly static int kRect2DTurnHash     = "Rect2DTurnHash".GetHashCode();

        /// <summary>A ring round center, dragged round to turn what it is of: the degrees it turned since it was pressed,
        /// counterclockwise, snapped to Unity's rotation snap. 0 while it isn't held</summary>
        public static float Rotation2DHandle(Vector2 center, float radius)
        {
            var id = GUIUtility.GetControlID(kRotation2DHash, FocusType.Passive);
            return Transform2D.Rotation(id, center, radius);
        }

        // the pivot's ring, in handle sizes: round the middle of the scale handle, which is inside it
        internal const float kPivot2DSize = 0.2f;

        /// <summary>A small ring round the place things are turned and sized round, dragged to put that elsewhere: where it
        /// is now. When snapping it goes to the nearest of places close by, or on the grid. What is inside
        /// the ring is left to other handles</summary>
        public static Vector2 Pivot2DHandle(Vector2 pivot, float size, System.Collections.Generic.IReadOnlyList<Vector2> places)
        {
            var id = GUIUtility.GetControlID(kPivot2DHash, FocusType.Passive);
            return Transform2D.Pivot(id, pivot, size * kPivot2DSize, places);
        }

        /// <summary>Unity's scale handle in a plane: its x and y ends dragged size along their axis, its middle sizes both.
        /// How much it sized since it was pressed, snapped to Unity's scale snap; one while it isn't held</summary>
        public static Vector2 Scale2DHandle(Vector2 center, float size)
        {
            var xId       = GUIUtility.GetControlID(kScale2DXHash,       FocusType.Passive);
            var yId       = GUIUtility.GetControlID(kScale2DYHash,       FocusType.Passive);
            var uniformId = GUIUtility.GetControlID(kScale2DUniformHash, FocusType.Passive);
            return Transform2D.Scale(xId, yId, uniformId, center, size);
        }

        /// <summary>Unity's rect handle: a side or a corner of bounds dragged moves it, the other side staying where it
        /// is, its sides snapping to the grid; dragged from just outside a corner it turns round pivot. What it did since
        /// it was pressed, in the plane; identity while it isn't held. A rectangle without width can't be sized across</summary>
        public static Matrix4x4 Rect2DHandle(Rect bounds, Vector2 pivot)
        {
            var sides   = new int[4];
            var corners = new int[4];
            var turns   = new int[4];
            for (int i = 0; i < 4; i++) sides[i]   = GUIUtility.GetControlID(kRect2DSideHash,   FocusType.Passive);
            for (int i = 0; i < 4; i++) corners[i] = GUIUtility.GetControlID(kRect2DCornerHash, FocusType.Passive);
            for (int i = 0; i < 4; i++) turns[i]   = GUIUtility.GetControlID(kRect2DTurnHash,   FocusType.Passive);
            return Transform2D.Rect(sides, corners, turns, bounds, pivot);
        }

        // turned degrees round pivot, in the plane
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
            static int     s_Part;              // of the rect: 0-3 its sides, 4-7 its corners, 8-11 turning by a corner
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

            // the pivot when its ring was pressed
            static Vector2 s_FromPivot;

            // how near a place takes the pivot, in pixels
            const float kPivotSnapPixels = 8;

            internal static Vector2 Pivot(int id, Vector2 pivot, float radius, System.Collections.Generic.IReadOnlyList<Vector2> places)
            {
                var evt = Event.current;
                switch (evt.GetTypeForControl(id))
                {
                    case EventType.Layout:
                        if (!Disabled)
                            HandleUtility.AddControl(id, DistanceToRing(pivot, radius));
                        break;
                    case EventType.MouseDown:
                        if (Press(id, evt))
                            s_FromPivot = pivot;
                        break;
                    case EventType.MouseDrag when IsHot(id):
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            pivot       = SnappedPivot(s_FromPivot + (at - s_From), places);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    case EventType.MouseUp when IsHot(id) && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                        SetCursor(id, MouseCursor.MoveArrow);
                        using (new Handles.DrawingScope(StateColor(CenterColor, Disabled, IsHot(id) || IsHovered(id))))
                            Handles.DrawWireDisc(pivot, Vector3.forward, radius, 2);
                        break;
                }
                return pivot;
            }

            static Vector2 SnappedPivot(Vector2 pivot, System.Collections.Generic.IReadOnlyList<Vector2> places)
            {
                if (!Snapping.TranslateSnappingActive)
                    return pivot;
                var onScreen = HandleUtility.WorldToGUIPoint(pivot);
                var nearest  = kPivotSnapPixels;
                var found    = -1;
                for (int i = 0; i < places.Count; i++)
                {
                    var distance = (HandleUtility.WorldToGUIPoint(places[i]) - onScreen).magnitude;
                    if (distance > nearest)
                        continue;
                    nearest = distance;
                    found   = i;
                }
                if (found >= 0)
                    return places[found];
                if (!Snapping.GridSnappingActive)
                    return pivot;
                var grid = Snapping.MoveSnappingSteps;
                return new Vector2(SnappingUtility.SnapValue(pivot.x, grid.x), SnappingUtility.SnapValue(pivot.y, grid.y));
            }

            internal static Vector2 Scale(int xId, int yId, int uniformId, Vector2 center, float size)
            {
                var evt     = Event.current;
                var capSize = size * 0.1f;
                var ends    = new[] { center + Vector2.right * size, center + Vector2.up * size };
                var ids     = new[] { xId, yId };
                switch (evt.type)
                {
                    case EventType.Layout:
                        if (Disabled)
                            break;
                        for (int axis = 0; axis < 2; axis++)
                        {
                            HandleUtility.AddControl(ids[axis], HandleUtility.DistanceToLine(center, ends[axis]));
                            HandleUtility.AddControl(ids[axis], HandleUtility.DistanceToRectangle(ends[axis], Quaternion.identity, capSize));
                        }
                        HandleUtility.AddControl(uniformId, HandleUtility.DistanceToRectangle(center, Quaternion.identity, capSize * 1.2f));
                        break;
                    case EventType.MouseDown:
                        if (Press(xId, evt) || Press(yId, evt) || Press(uniformId, evt))
                            s_Scale = Vector2.one;
                        break;
                    case EventType.MouseDrag when IsHot(xId) || IsHot(yId) || IsHot(uniformId):
                    {
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            // as far as the handle is long doubles it
                            var moved = (at - s_From) / size;
                            if      (IsHot(xId)) s_Scale = new Vector2(SnappedScale(1 + moved.x), 1);
                            else if (IsHot(yId)) s_Scale = new Vector2(1, SnappedScale(1 + moved.y));
                            else                 s_Scale = Vector2.one * SnappedScale(1 + (moved.x + moved.y) * 0.5f);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    }
                    case EventType.MouseUp when (IsHot(xId) || IsHot(yId) || IsHot(uniformId)) && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                    {
                        SetCursor(xId,       MouseCursor.ScaleArrow);
                        SetCursor(yId,       MouseCursor.ScaleArrow);
                        SetCursor(uniformId, MouseCursor.ScaleArrow);
                        var held   = IsHot(xId) || IsHot(yId) || IsHot(uniformId);
                        var scale  = held ? s_Scale : Vector2.one;
                        var colors = new[] { XAxisColor, YAxisColor };
                        for (int axis = 0; axis < 2; axis++)
                        {
                            var end = center + (ends[axis] - center) * scale[axis];
                            using (new Handles.DrawingScope(StateColor(colors[axis], Disabled, IsHot(ids[axis]) || IsHovered(ids[axis]))))
                            {
                                Handles.DrawLine(center, end, 2);
                                Handles.CubeHandleCap(ids[axis], end, Quaternion.identity, capSize, EventType.Repaint);
                            }
                        }
                        using (new Handles.DrawingScope(StateColor(CenterColor, Disabled, IsHot(uniformId) || IsHovered(uniformId))))
                            Handles.CubeHandleCap(uniformId, center, Quaternion.identity, capSize * 1.2f, EventType.Repaint);
                        break;
                    }
                }
                return IsHot(xId) || IsHot(yId) || IsHot(uniformId) ? s_Scale : Vector2.one;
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

            // where turning by a corner is picked up, just outside it, in pixels
            const float kTurnPixels = 12;

            internal static Matrix4x4 Rect(int[] sides, int[] corners, int[] turns, Rect bounds, Vector2 pivot)
            {
                var evt     = Event.current;
                var hasX    = bounds.width  > 0;
                var hasY    = bounds.height > 0;
                var anyHot  = HotPart(sides, corners, turns) >= 0;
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
                            // outside the corner, away from the middle
                            var outward  = (corner - bounds.center).normalized;
                            var perPixel = 1 / Mathf.Max((HandleUtility.WorldToGUIPoint(corner + outward) - HandleUtility.WorldToGUIPoint(corner)).magnitude, 1e-5f);
                            var beyond   = corner + outward * (kTurnPixels * perPixel);
                            HandleUtility.AddControl(turns[i], HandleUtility.DistanceToCircle(beyond, kTurnPixels * 0.6f * perPixel));
                        }
                        break;
                    }
                    case EventType.MouseDown:
                    {
                        for (int i = 0; i < 4; i++)
                        {
                            if (Press(sides[i], evt))   { s_Part = i;     break; }
                            if (Press(corners[i], evt)) { s_Part = 4 + i; break; }
                            if (Press(turns[i], evt))   { s_Part = 8 + i; break; }
                        }
                        if (evt.type == EventType.Used)
                        {
                            s_StartBounds = bounds;
                            s_Turned      = 0;
                            s_Done        = Matrix4x4.identity;
                        }
                        break;
                    }
                    case EventType.MouseDrag when anyHot:
                    {
                        if (MouseInPlane(evt.mousePosition) is { } at)
                        {
                            s_Done = s_Part >= 8 ? Turning(at, pivot) : Sizing(at);
                            GUI.changed = true;
                        }
                        evt.Use();
                        break;
                    }
                    case EventType.MouseUp when anyHot && evt.button == 0:
                        Release(evt);
                        break;
                    case EventType.Repaint:
                        DrawRect(sides, corners, turns, bounds, hasX, hasY);
                        break;
                }
                return HotPart(sides, corners, turns) >= 0 ? s_Done : Matrix4x4.identity;
            }

            static int HotPart(int[] sides, int[] corners, int[] turns)
            {
                for (int i = 0; i < 4; i++)
                {
                    if (IsHot(sides[i]))   return i;
                    if (IsHot(corners[i])) return 4 + i;
                    if (IsHot(turns[i]))   return 8 + i;
                }
                return -1;
            }

            static Matrix4x4 Turning(Vector2 at, Vector2 pivot)
            {
                var from = s_Last - pivot;
                var to   = at - pivot;
                if (from.sqrMagnitude > 0 && to.sqrMagnitude > 0)
                {
                    s_Turned += Vector2.SignedAngle(from, to);
                    s_Last    = at;
                }
                return Turned2D(pivot, SnappedAngle(s_Turned));
            }

            // the sides the part moves go where the mouse took them, on the grid; the others stay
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

            static void DrawRect(int[] sides, int[] corners, int[] turns, Rect bounds, bool hasX, bool hasY)
            {
                if (!hasX && !hasY)
                    return;
                // while it is held, as it was then with what it did
                var held    = HotPart(sides, corners, turns) >= 0;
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
                    SetCursor(turns[i], MouseCursor.RotateArrow);
                }
            }
        }
    }
}
