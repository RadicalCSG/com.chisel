using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// A selected decal dragged in the scene view slides over the surfaces under the mouse: it goes to the point there,
    /// on Chisel's grid turned onto the surface when grid snapping is on, turned the least to face the surface, so it keeps
    /// its turn about it. Off the brush it began on it becomes the child
    /// of the brush it is on, on the part it is on, as a decal dropped there; back on the brush it began on it goes back
    /// where it was in the hierarchy. A polygon decal takes the surface it is on as its own, its shape as it was. With
    /// shift a copy slides, stacked on the decal, and the decal stays. A slide is one undo step, and Escape puts the
    /// decal back (or takes the copy away).
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalSlide
    {
        const string kUndoName     = "Slide Decal";
        const string kCopyUndoName = "Slide Decal Copy";
        // how far (in pixels) the mouse moves with shift held before a copy is made, so a shift click stays one
        const float  kCopyDragStart = 4.0f;

        // Unity's handles report how far the mouse is from them, and the nearest one within 5 pixels takes a click: the
        // decal is a little further, so a handle drawn over it still wins
        const float kHandleDistance = 4.5f;
        static readonly int kSlideHash = "ChiselDecalSlide".GetHashCode();

        static ChiselDecalBaseComponent s_Decal;
        static ChiselNodeComponent  s_StartNode;
        static Transform            s_StartParent;
        static int                  s_StartSibling;
        static int                  s_UndoGroup;
        // from the mouse to the decal's position, in the scene view, so the decal doesn't jump to the mouse
        static Vector2              s_GrabOffset;
        static bool                 s_Copied;
        static string               s_UndoName = kUndoName;
        // the decal a slide was started on in the scene view, the original when a copy slides
        static ChiselDecalBaseComponent s_Source;
        // a shift press on a decal, which becomes a copy once the mouse moves
        static ChiselDecalBaseComponent s_CopyPressedOn;
        static Vector2              s_CopyPressedAt;

        /// <summary>Whether a selected decal shows its control points (its box handle's dots, its move gizmo): not with
        /// shift held, when a drag on it copies it</summary>
        internal static bool ShowsControlPoints(Event evt) => !evt.shift;

        /// <summary>The decal being slid, the copy when a copy is</summary>
        internal static ChiselDecalBaseComponent Sliding => s_Decal;

        /// <summary>Starts sliding a decal that is on a brush (under: null when it is on none), or with copy a copy of it
        /// stacked right on it, which <see cref="Sliding"/> then is; false when the decal is locked, or nothing may be
        /// added beside it for a copy</summary>
        internal static bool Begin(ChiselDecalBaseComponent decal, ChiselNodeComponent under, bool copy = false)
        {
            Cancel();
            if (decal == null || (!copy && ChiselEditability.IsLocked(decal)))
                return false;
            Undo.IncrementCurrentGroup();
            s_UndoName = copy ? kCopyUndoName : kUndoName;
            Undo.SetCurrentGroupName(s_UndoName);
            var group = Undo.GetCurrentGroup();
            if (copy)
            {
                decal = Duplicate(decal);
                if (decal == null)
                    return false;
            }
            s_UndoGroup     = group;
            s_Copied        = copy;
            s_Decal         = decal;
            s_StartNode     = under;
            s_StartParent   = decal.transform.parent;
            s_StartSibling  = decal.transform.GetSiblingIndex();
            return true;
        }

        /// <summary>Puts the sliding decal at a point on a surface, facing it; with a grid, at the nearest point of that
        /// grid turned onto the surface (<see cref="Grid.SurfaceGridToWorld"/>). Returns the grid it snapped to on the
        /// surface, null when it didn't snap.</summary>
        internal static Grid To(ChiselIntersection hit, Grid snapGrid = null)
        {
            var decal = s_Decal;
            if (decal == null || hit.treeNode == null)
                return null;
            var normal = hit.worldPlane.normal;
            if (normal.sqrMagnitude < 1e-12f)
                return null;
            var transform = decal.transform;
            if (ChiselEditability.IsLocked(decal))
                return null;

            var point       = hit.worldPlaneIntersection;
            var surfaceGrid = snapGrid != null ? new Grid(snapGrid.SurfaceGridToWorld(hit.worldPlane), snapGrid.Spacing) : null;
            // the grid's up is the surface's normal: snapped along the other two, the point stays on the surface
            if (surfaceGrid != null)
                point = Snapping.SnapPoint(point, surfaceGrid, Axes.XZ);

            // the parent first: its undo record holds the decal's transform as it is now, which the move below would
            // otherwise leave out
            var backHome = hit.treeNode == s_StartNode;
            var parent   = backHome ? s_StartParent : hit.treeNode.transform;
            if (transform.parent != parent && ChiselEditability.TrySetParent(transform, parent, s_UndoName))
            {
                if (backHome && parent != null && s_StartSibling < parent.childCount)
                    Undo.SetSiblingIndex(transform, s_StartSibling, s_UndoName);
                ChiselDecalManager.HierarchyChanged();
            }

            if (!ChiselLockGUI.TryRecord(new Object[] { decal, transform }, s_UndoName))
                return null;
            // a polygon decal's shape where its surface has it now, in its own space, to keep as it moves
            var polygon = decal as ChiselPolygonDecalComponent;
            if (polygon != null)
                ShapeOf(polygon, s_Shape);
            // a box decal faces out of its surface, a polygon decal into it
            var facing   = polygon != null ? -normal.normalized : normal.normalized;
            var rotation = Quaternion.FromToRotation(transform.forward, facing) * transform.rotation;
            transform.SetPositionAndRotation(point, rotation);
            if (decal is ChiselDecalComponent box)
                ChiselSurfaceBrowserDecals.OnPartOf(box, hit, box.OnEveryPart);
            else if (polygon != null)
            {
                polygon.SetTargets(new[] { ChiselGeneratorParts.TargetOfPolygon(hit.treeNode, hit.brushIntersection.brush, hit.brushIntersection.surfaceIndex) });
                polygon.SetPolygon(s_Shape);
            }
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(decal);
            ChiselDecalManager.SetDirty();
            return surfaceGrid;
        }

        static readonly List<Vector2> s_Shape = new();
        static readonly List<Vector2> s_Corners = new();

        // A polygon decal's corners in its own space, where its surface has them (its corners on the surface's edges
        // follow them)
        static void ShapeOf(ChiselPolygonDecalComponent decal, List<Vector2> shape)
        {
            shape.Clear();
            if (!ChiselSurfaceShapes.Resolve(decal, out var frame, s_Corners) || s_Corners.Count < 3)
            {
                shape.AddRange(decal.Polygon);
                return;
            }
            var toDecal = decal.transform.worldToLocalMatrix * frame;
            foreach (var corner in s_Corners)
                shape.Add(toDecal.MultiplyPoint3x4(corner));
        }

        // A copy of a decal, right after it among its siblings so it stacks on it, undoably; null when nothing may be
        // added there
        static ChiselDecalBaseComponent Duplicate(ChiselDecalBaseComponent decal)
        {
            var source = decal.gameObject;
            var copy   = ChiselEditability.TryInstantiate(source, source.transform.parent, kCopyUndoName);
            if (!copy)
            {
                ChiselLockGUI.ShowRefused(ChiselEditability.AddLockReason(source.transform.parent));
                return null;
            }
            copy.name = source.name;
            copy.transform.SetSiblingIndex(source.transform.GetSiblingIndex() + 1);
            ChiselDecalManager.HierarchyChanged();
            return (ChiselDecalBaseComponent)copy.GetComponent(decal.GetType());
        }

        /// <summary>Ends the slide: all it did is one undo step</summary>
        internal static void End()
        {
            Grid.HoverGrid = null;
            if (s_Decal == null)
                return;
            Undo.CollapseUndoOperations(s_UndoGroup);
            Undo.IncrementCurrentGroup();
            Clear();
        }

        /// <summary>Puts the sliding decal back where it was</summary>
        internal static void Cancel()
        {
            Grid.HoverGrid = null;
            if (s_Decal == null)
                return;
            Undo.RevertAllDownToGroup(s_UndoGroup);
            ChiselDecalManager.HierarchyChanged();
            ChiselDecalManager.SetDirty();
            Clear();
        }

        static void Clear()
        {
            s_Decal       = null;
            s_Source      = null;
            s_Copied      = false;
            s_StartNode   = null;
            s_StartParent = null;
        }

        /// <summary>Whether a ray (in world space) goes through a decal's box, or a polygon decal's shape</summary>
        internal static bool IsUnder(ChiselDecalBaseComponent decal, Ray ray)
        {
            if (decal is ChiselPolygonDecalComponent polygon)
                return IsUnder(polygon, ray);
            var settings = decal.Settings;
            var skew     = settings.projection == ChiselDecalProjection.Omni ? Unity.Mathematics.float2.zero : settings.skew;
            var toLocal  = (decal.transform.localToWorldMatrix * (Matrix4x4)ChiselDecalSettings.SkewMatrix(skew)).inverse;
            var direction = toLocal.MultiplyVector(ray.direction);
            if (direction.sqrMagnitude < 1e-20f)
                return false;
            var box = new Bounds(settings.center, settings.size);
            return box.IntersectRay(new Ray(toLocal.MultiplyPoint3x4(ray.origin), direction));
        }

        // Whether a ray goes through a polygon decal's shape, where its surface has it
        static bool IsUnder(ChiselPolygonDecalComponent decal, Ray ray)
        {
            ShapeOf(decal, s_Shape);
            var toLocal   = decal.transform.worldToLocalMatrix;
            var origin    = toLocal.MultiplyPoint3x4(ray.origin);
            var direction = toLocal.MultiplyVector(ray.direction);
            if (Mathf.Abs(direction.z) < 1e-12f)
                return false;
            var distance = -origin.z / direction.z;
            if (distance < 0)
                return false;
            var at = (Vector2)(origin + direction * distance);
            // even-odd: inside when a line from the point crosses the outline an odd number of times
            var inside = false;
            for (int i = 0, j = s_Shape.Count - 1; i < s_Shape.Count; j = i++)
            {
                var a = s_Shape[i];
                var b = s_Shape[j];
                if ((a.y > at.y) != (b.y > at.y) &&
                    at.x < a.x + (at.y - a.y) * (b.x - a.x) / (b.y - a.y))
                    inside = !inside;
            }
            return inside;
        }

        /// <summary>The scene view side of a slide, for a selected decal: a left drag on it slides it, with shift a copy
        /// of it, which is selected when the drag ends; control is left free to turn grid snapping on and off while dragging</summary>
        internal static void Handle(ChiselDecalBaseComponent decal)
        {
            var id  = GUIUtility.GetControlID(kSlideHash, FocusType.Passive);
            var evt = Event.current;
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                case EventType.MouseMove:
                    if (Tools.current != Tool.View && IsUnder(decal, HandleUtility.GUIPointToWorldRay(evt.mousePosition)))
                        HandleUtility.AddControl(id, kHandleDistance);
                    break;
                case EventType.MouseDown:
                    s_CopyPressedOn = null;
                    // alt turns the view
                    if (HandleUtility.nearestControl != id || GUIUtility.hotControl != 0 || evt.button != 0 || evt.alt)
                        break;
                    // with shift nothing is taken yet: without a drag it stays a click, adding to the selection
                    if (evt.shift)
                    {
                        s_CopyPressedOn = decal;
                        s_CopyPressedAt = evt.mousePosition;
                        break;
                    }
                    // a control click is left to selecting
                    if (EditorGUI.actionKey)
                        break;
                    if (!Start(decal, evt.mousePosition, copy: false))
                        break;
                    GUIUtility.hotControl = id;
                    evt.Use();
                    break;
                case EventType.MouseDrag:
                    if (GUIUtility.hotControl == 0 && s_CopyPressedOn == decal && evt.button == 0)
                    {
                        if ((evt.mousePosition - s_CopyPressedAt).magnitude < kCopyDragStart)
                            break;
                        s_CopyPressedOn = null;
                        if (!Start(decal, s_CopyPressedAt, copy: true))
                            break;
                        GUIUtility.hotControl = id;
                    }
                    if (GUIUtility.hotControl != id)
                        break;
                    // snapped as Chisel's grid snapping says, with the grid shown on the surface
                    if (s_Source == decal && SurfaceUnder(evt.mousePosition + s_GrabOffset, out var hit))
                        Grid.HoverGrid = To(hit, Snapping.GridSnappingActive ? Grid.ActiveGrid : null);
                    evt.Use();
                    break;
                case EventType.MouseUp:
                    s_CopyPressedOn = null;
                    if (GUIUtility.hotControl != id || evt.button != 0)
                        break;
                    var copy = s_Copied ? s_Decal : null;
                    End();
                    GUIUtility.hotControl = 0;
                    if (copy != null)
                        Selection.activeGameObject = copy.gameObject;
                    evt.Use();
                    break;
                case EventType.KeyDown:
                    if (GUIUtility.hotControl != id || evt.keyCode != KeyCode.Escape)
                        break;
                    Cancel();
                    GUIUtility.hotControl = 0;
                    evt.Use();
                    break;
                case EventType.Repaint:
                    if (GUIUtility.hotControl == id || (GUIUtility.hotControl == 0 && HandleUtility.nearestControl == id))
                        EditorGUIUtility.AddCursorRect(new Rect(0, 0, Screen.width, Screen.height), MouseCursor.MoveArrow);
                    break;
            }
        }

        static readonly List<ChiselIntersection> s_Intersections = new();

        // The surface under a point of the scene view: cast against the brushes, as the mouse moves, without waiting for
        // the GPU as picking what is drawn does
        static bool SurfaceUnder(Vector2 mousePosition, out ChiselIntersection hit)
        {
            return SurfaceAlong(HandleUtility.GUIPointToWorldRay(mousePosition), out hit);
        }

        /// <summary>The nearest brush surface facing a ray (in world space) that it goes through</summary>
        internal static bool SurfaceAlong(Ray ray, out ChiselIntersection hit)
        {
            hit = default;
            var camera = Camera.current;
            var reach  = camera != null ? camera.farClipPlane : 10000.0f;
            s_Intersections.Clear();
            if (!ChiselSceneQuery.FindFirstWorldIntersection(s_Intersections, ray.origin, ray.origin + ray.direction * reach, ignoreBackfaced: true))
                return false;
            var nearest = float.PositiveInfinity;
            foreach (var intersection in s_Intersections)
            {
                if (intersection.treeNode == null || intersection.model == null || !intersection.brushIntersection.brush.Valid)
                    continue;
                var distance = Vector3.Dot(intersection.worldPlaneIntersection - ray.origin, ray.direction);
                if (distance < 0 || distance >= nearest)
                    continue;
                nearest = distance;
                hit = intersection;
            }
            s_Intersections.Clear();
            return nearest < float.PositiveInfinity;
        }

        // A slide of a decal (or a copy of it) grabbed at a point of the scene view
        static bool Start(ChiselDecalBaseComponent decal, Vector2 grabbedAt, bool copy)
        {
            var under = decal.transform.parent != null ? decal.transform.parent.GetComponentInParent<ChiselNodeComponent>() : null;
            if (under == null && SurfaceUnder(grabbedAt, out var start))
                under = start.treeNode;
            if (!Begin(decal, under, copy))
                return false;
            s_Source     = decal;
            s_GrabOffset = HandleUtility.WorldToGUIPoint(decal.transform.position) - grabbedAt;
            return true;
        }
    }
}
