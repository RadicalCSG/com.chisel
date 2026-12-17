using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// The lines round a selected box decal's image, where it lies on its surface. A line is dragged to move that side of
    /// the decal, a corner to move the two sides that meet there, and the dots on the front and back of its box to change
    /// how deep it reaches; the other sides stay where they are. Sides snap to Chisel's grid turned onto the surface, as
    /// the decal itself does when it slides. While dragging, shift keeps the image's proportions and alt moves the opposite
    /// side as well.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalResizeHandle
    {
        const string kUndoName    = "Resize Decal";
        const float  kLineWidth   = 4.0f;
        const float  kHotWidth    = 6.0f;
        // in handle sizes
        const float  kDotSize     = 0.04f;
        const float  kDotLine     = 0.6f;
        const float  kMinimumSize = 0.01f;
        static readonly int kResizeHash = "ChiselDecalResize".GetHashCode();

        // What can be dragged, as the sides of the box it moves along each axis. Those that lie on others first: at the
        // same distance from the mouse the first is taken
        static readonly Vector3Int[] kParts =
        {
            new(0, 0, -1), new(0, 0, 1),
            new(-1, -1, 0), new(1, -1, 0), new(1, 1, 0), new(-1, 1, 0),
            new(-1, 0, 0), new(1, 0, 0), new(0, -1, 0), new(0, 1, 0)
        };

        // The held decal and its box as it was when it was taken hold of: sized from there each time, so nothing adds up
        static ChiselDecalComponent s_Decal;
        static Vector3Int           s_Sides;
        static Vector3              s_StartCenter, s_StartSize;
        static Vector2              s_StartMouse, s_Mouse;
        // the control they are dragged with
        static int                  s_ControlID;

        /// <summary>From the space of a decal's box to the world: for a skewed decal its box is a parallelogram there</summary>
        internal static Matrix4x4 BoxToWorld(ChiselDecalComponent decal)
        {
            var settings = decal.Settings;
            var toWorld  = decal.transform.localToWorldMatrix;
            return settings.projection == ChiselDecalProjection.Omni ? toWorld : toWorld * (Matrix4x4)ChiselDecalSettings.SkewMatrix(settings.skew);
        }

        static Vector3 SizeOf(in ChiselDecalSettings settings) => new(Mathf.Abs(settings.size.x), Mathf.Abs(settings.size.y), Mathf.Abs(settings.size.z));

        // How deep in its box the image is outlined: on the surface, which the decal's position is on. A perspective
        // decal's size is that at the middle of its box
        static float DepthOf(in ChiselDecalSettings settings)
        {
            if (settings.projection != ChiselDecalProjection.Orthographic)
                return settings.center.z;
            var half = Mathf.Abs(settings.size.z) * 0.5f;
            return Mathf.Clamp(0, settings.center.z - half, settings.center.z + half);
        }

        /// <summary>The middle of a part of a box: a corner, or the middle of a side</summary>
        static Vector3 PointOf(Vector3Int sides, Vector3 center, Vector3 size, float depth)
        {
            var point = center + Vector3.Scale(sides, size) * 0.5f;
            if (sides.z == 0)
                point.z = depth;
            return point;
        }

        /// <summary>Takes hold of the sides of a decal's box (-1 or 1 along each axis, 0 for neither), which
        /// <see cref="To"/> then moves; false when the decal is locked</summary>
        internal static bool Begin(ChiselDecalComponent decal, Vector3Int sides)
        {
            End();
            if (decal == null || ChiselEditability.IsLocked(decal))
                return false;
            var settings  = decal.Settings;
            s_Decal       = decal;
            s_Sides       = sides;
            s_StartCenter = settings.center;
            s_StartSize   = SizeOf(settings);
            return true;
        }

        /// <summary>The grid a decal's sides snap to: turned onto the surface it lies on</summary>
        static Grid SurfaceGridOf(ChiselDecalComponent decal, Grid grid)
        {
            return ChiselDecalSlide.SurfaceGrid(grid, new Plane(-decal.transform.forward, decal.transform.position));
        }

        // Where a side ends up that is dragged to a place along an axis of the box: on a line of the grid, or where the
        // drag began when that is nearer
        static float Snap(Matrix4x4 toWorld, int axis, float start, float at, Grid grid)
        {
            if (grid == null)
                return at;
            // the side's own lines don't move it: it is measured square to them
            var along  = (Vector3)toWorld.GetColumn(axis);
            var normal = Vector3.Cross(toWorld.GetColumn((axis + 1) % 3), toWorld.GetColumn((axis + 2) % 3)).normalized;
            var scale  = Vector3.Dot(along, normal);
            if (Mathf.Abs(scale) < 1e-6f)
                return at;
            var offset  = Vector3.Dot(toWorld.MultiplyPoint3x4(Vector3.zero) - grid.Center, normal);
            var world   = offset + at * scale;
            var snapped = SnappingUtility.SnapValue(world, grid.GetAxisSnapping(grid.GetClosestAxis(normal)));
            var before  = offset + start * scale;
            if (Mathf.Abs(before - world) < Mathf.Abs(snapped - world))
                return start;
            return (snapped - offset) / scale;
        }

        /// <summary>Moves the held sides of the decal from where they were when it was taken hold of</summary>
        /// <param name="moved">how far, in the space of its box</param>
        /// <param name="grid">what the sides snap to, null for nothing</param>
        /// <param name="proportional">whether its width and height keep their proportions</param>
        /// <param name="bothSides">whether the opposite sides move the other way</param>
        /// <returns>the grid on the surface the sides snapped to, null when they didn't snap</returns>
        internal static Grid To(Vector3 moved, Grid grid = null, bool proportional = false, bool bothSides = false)
        {
            if (s_Decal == null)
                return null;
            var toWorld     = BoxToWorld(s_Decal);
            var surfaceGrid = grid != null ? SurfaceGridOf(s_Decal, grid) : null;
            var size        = s_StartSize;
            for (int axis = 0; axis < 3; axis++)
            {
                if (s_Sides[axis] == 0)
                    continue;
                var start = s_StartCenter[axis] + s_Sides[axis] * s_StartSize[axis] * 0.5f;
                var at    = Snap(toWorld, axis, start, start + moved[axis], surfaceGrid);
                var other = bothSides ? s_StartCenter[axis] : s_StartCenter[axis] - s_Sides[axis] * s_StartSize[axis] * 0.5f;
                size[axis] = Mathf.Max(kMinimumSize, (at - other) * s_Sides[axis] * (bothSides ? 2 : 1));
            }
            if (proportional && s_Sides.z == 0 && s_StartSize.x > 0 && s_StartSize.y > 0)
            {
                // of a corner the side that was dragged the furthest says how much
                var byWidth = s_Sides.y == 0 || (s_Sides.x != 0 && Mathf.Abs(moved.x) * s_StartSize.y >= Mathf.Abs(moved.y) * s_StartSize.x);
                var scale   = byWidth ? size.x / s_StartSize.x : size.y / s_StartSize.y;
                scale  = Mathf.Max(scale, kMinimumSize / Mathf.Min(s_StartSize.x, s_StartSize.y));
                size.x = s_StartSize.x * scale;
                size.y = s_StartSize.y * scale;
            }
            var center = s_StartCenter;
            if (!bothSides)
                center += Vector3.Scale(s_Sides, size - s_StartSize) * 0.5f;
            Set(center, size);
            return surfaceGrid;
        }

        static void Set(Vector3 center, Vector3 size)
        {
            var settings = s_Decal.Settings;
            if ((Vector3)settings.center == center && (Vector3)settings.size == size)
                return;
            if (!ChiselLockGUI.TryRecord(s_Decal, kUndoName))
                return;
            settings.center  = center;
            settings.size    = size;
            s_Decal.Settings = settings;
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(s_Decal);
            ChiselDecalManager.SetDirty(s_Decal);
        }

        internal static void End()
        {
            if (s_Decal == null)
                return;
            s_Decal        = null;
            Grid.HoverGrid = null;
        }

        /// <summary>Gives the held decal the size it had when it was taken hold of</summary>
        internal static void Cancel()
        {
            if (s_Decal != null)
                Set(s_StartCenter, s_StartSize);
            End();
        }

        // How far the mouse is from a part, in pixels
        static float DistanceTo(Vector3Int sides, Vector3 center, Vector3 size, float depth, Matrix4x4 toWorld)
        {
            var at = toWorld.MultiplyPoint3x4(PointOf(sides, center, size, depth));
            if (IsDot(sides))
                return HandleUtility.DistanceToCircle(at, HandleUtility.GetHandleSize(at) * kDotSize);
            GetLine(sides, center, size, depth, out var from, out var to);
            return HandleUtility.DistanceToLine(toWorld.MultiplyPoint3x4(from), toWorld.MultiplyPoint3x4(to));
        }

        static bool IsDot(Vector3Int sides) => sides.z != 0 || (sides.x != 0 && sides.y != 0);

        static void GetLine(Vector3Int side, Vector3 center, Vector3 size, float depth, out Vector3 from, out Vector3 to)
        {
            var middle = PointOf(side, center, size, depth);
            var half   = side.x != 0 ? new Vector3(0, size.y * 0.5f, 0) : new Vector3(size.x * 0.5f, 0, 0);
            from = middle - half;
            to   = middle + half;
        }

        static int NearestPart(Vector3 center, Vector3 size, float depth, Matrix4x4 toWorld, out float nearest)
        {
            nearest = float.PositiveInfinity;
            var found = -1;
            for (int i = 0; i < kParts.Length; i++)
            {
                var distance = DistanceTo(kParts[i], center, size, depth, toWorld);
                if (distance >= nearest)
                    continue;
                nearest = distance;
                found   = i;
            }
            return found;
        }

        // How far the mouse was dragged since the sides were taken hold of, in the space of the box: what was taken hold of
        // stays under it. False when the mouse is where that can't be, as above the horizon
        static bool TryGetDragged(Matrix4x4 toWorld, float depth, out Vector3 moved)
        {
            moved = Vector3.zero;
            var start = toWorld.MultiplyPoint3x4(PointOf(s_Sides, s_StartCenter, s_StartSize, depth));
            if (s_Sides.x != 0 && s_Sides.y != 0)
            {
                // in the plane the image is outlined in
                var plane = new Plane(Vector3.Cross(toWorld.GetColumn(0), toWorld.GetColumn(1)).normalized, start);
                var from  = HandleUtility.GUIPointToWorldRay(s_StartMouse);
                var to    = HandleUtility.GUIPointToWorldRay(s_Mouse);
                if (!plane.Raycast(from, out var fromDistance) || !plane.Raycast(to, out var toDistance))
                    return false;
                moved   = toWorld.inverse.MultiplyVector(to.GetPoint(toDistance) - from.GetPoint(fromDistance));
                moved.z = 0;
                return true;
            }
            // along the one axis; a side's line runs along the other
            var axis   = s_Sides.x != 0 ? 0 : s_Sides.y != 0 ? 1 : 2;
            var across = axis == 2 ? Vector3.zero : (Vector3)toWorld.GetColumn(1 - axis);
            var along  = (Vector3)toWorld.GetColumn(axis);
            var length = along.magnitude;
            if (length < 1e-6f || !SceneHandleUtility.TryCalcLineTranslation(s_StartMouse, s_Mouse, start, along / length, out var distance, across))
                return false;
            moved[axis] = distance / length;
            return true;
        }

        /// <summary>Draws the lines round a selected box decal, and sizes it when one is dragged</summary>
        internal static void Handle(ChiselDecalComponent decal)
        {
            var id  = GUIUtility.GetControlID(kResizeHash, FocusType.Passive);
            var evt = Event.current;
            var hot = GUIUtility.hotControl == id;
            // let go of without a mouse up. Not whenever this control isn't hot: a used event has no control IDs
            if (s_Decal == decal && GUIUtility.hotControl != s_ControlID)
                End();
            // with shift held a drag that begins copies the decal
            if (!hot && !ChiselDecalSlide.ShowsControlPoints(evt))
                return;

            var settings = decal.Settings;
            var center   = (Vector3)settings.center;
            var size     = SizeOf(settings);
            var depth    = DepthOf(settings);
            var toWorld  = BoxToWorld(decal);
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                    if (!hot && !SceneHandles.InCameraOrbitMode && NearestPart(center, size, depth, toWorld, out var distance) >= 0)
                        HandleUtility.AddControl(id, distance);
                    break;
                case EventType.MouseMove:
                    // from one part to another the control stays the same
                    if (HandleUtility.nearestControl == id)
                        HandleUtility.Repaint();
                    break;
                case EventType.MouseDown:
                {
                    if (GUIUtility.hotControl != 0 || HandleUtility.nearestControl != id || evt.button != 0 || evt.alt)
                        break;
                    var part = NearestPart(center, size, depth, toWorld, out _);
                    if (part < 0 || !Begin(decal, kParts[part]))
                        break;
                    s_StartMouse = s_Mouse = evt.mousePosition;
                    GUIUtility.hotControl  = s_ControlID = id;
                    EditorGUIUtility.SetWantsMouseJumping(1);
                    evt.Use();
                    break;
                }
                case EventType.MouseDrag:
                    if (!hot || s_Decal != decal)
                        break;
                    s_Mouse += evt.delta;
                    if (TryGetDragged(toWorld, depth, out var moved))
                        Grid.HoverGrid = To(moved, Snapping.GridSnappingActive ? Grid.ActiveGrid : null, evt.shift, evt.alt);
                    evt.Use();
                    break;
                case EventType.MouseUp:
                    if (!hot || evt.button != 0)
                        break;
                    End();
                    Release();
                    evt.Use();
                    break;
                case EventType.KeyDown:
                    if (!hot || evt.keyCode != KeyCode.Escape)
                        break;
                    Cancel();
                    Release();
                    evt.Use();
                    break;
                case EventType.Repaint:
                {
                    var part = hot && s_Decal == decal ? System.Array.IndexOf(kParts, s_Sides) :
                               GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id ? NearestPart(center, size, depth, toWorld, out _) : -1;
                    Draw(id, part, center, size, depth, toWorld);
                    if (hot)
                        DrawSizes(center, size, depth, toWorld);
                    break;
                }
            }
        }

        static void Release()
        {
            GUIUtility.hotControl = 0;
            EditorGUIUtility.SetWantsMouseJumping(0);
        }

        static void Draw(int id, int hotPart, Vector3 center, Vector3 size, float depth, Matrix4x4 toWorld)
        {
            var hotSides = hotPart >= 0 ? kParts[hotPart] : Vector3Int.zero;
            // the lines that move over the others, the dots over the lines
            for (int pass = 0; pass < 2; pass++)
            {
                foreach (var part in kParts)
                {
                    if (IsDot(part))
                        continue;
                    var moves = hotSides.z == 0 && Vector3.Dot(part, hotSides) > 0;
                    if (moves != (pass == 1))
                        continue;
                    GetLine(part, center, size, depth, out var from, out var to);
                    using (new Handles.DrawingScope(moves ? SceneHandles.PreSelectionColor : ChiselColors.DecalHandles.Value, toWorld))
                        Handles.DrawAAPolyLine(moves ? kHotWidth : kLineWidth, from, to);
                }
            }
            for (int i = 0; i < kParts.Length; i++)
            {
                var part = kParts[i];
                if (!IsDot(part))
                    continue;
                var at   = toWorld.MultiplyPoint3x4(PointOf(part, center, size, depth));
                var unit = HandleUtility.GetHandleSize(at);
                using (new Handles.DrawingScope(i == hotPart ? SceneHandles.PreSelectionColor : ChiselColors.DecalHandles.Value, Matrix4x4.identity))
                {
                    SceneHandles.DotHandleCap(0, at, Quaternion.identity, unit * kDotSize, EventType.Repaint);
                    // a line out of the side it moves, so a dot in front of the surface isn't mistaken for the surface
                    if (i == hotPart && part.z != 0)
                        Handles.DrawAAPolyLine(kHotWidth, at, at + toWorld.MultiplyVector(part).normalized * (unit * kDotLine));
                }
            }
            if (hotPart < 0)
                return;
            var middle = toWorld.MultiplyPoint3x4(PointOf(hotSides, center, size, depth));
            SceneHandles.SetCursor(id, SceneHandleUtility.GetCursorForDirection(middle, toWorld.MultiplyVector(Vector3.Scale(hotSides, size)).normalized));
        }

        // The width and height (or how deep it reaches) while they are changed, beside the sides they are the length of
        static void DrawSizes(Vector3 center, Vector3 size, float depth, Matrix4x4 toWorld)
        {
            if (s_Sides.z != 0)
            {
                DrawSize(s_Sides, 2, center, size, depth, toWorld);
                return;
            }
            DrawSize(new Vector3Int(0, s_Sides.y != 0 ? s_Sides.y : -1, 0), 0, center, size, depth, toWorld);
            DrawSize(new Vector3Int(s_Sides.x != 0 ? s_Sides.x : 1, 0, 0), 1, center, size, depth, toWorld);
        }

        static void DrawSize(Vector3Int side, int axis, Vector3 center, Vector3 size, float depth, Matrix4x4 toWorld)
        {
            using (new Handles.DrawingScope(SceneHandles.MeasureColor, Matrix4x4.identity))
                Measurements.DrawUnitLabel(toWorld.MultiplyPoint3x4(PointOf(side, center, size, depth)), toWorld.MultiplyVector(side).normalized, 2,
                                           size[axis] * toWorld.GetColumn(axis).magnitude);
        }
    }
}
