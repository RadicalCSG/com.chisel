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
    /// where it was in the hierarchy. A polygon decal takes the surface it is on as its own, its shape as it was. A trim decal
    /// goes along its edge, and onto the edge nearest to the mouse; one on several edges keeps to its first. With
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
        // from the point grabbed on a trim decal's edge to the decal's place on it, in world space
        static Vector3              s_GrabOnEdge;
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
        internal static Grid To(in ChiselIntersection hit, Grid snapGrid = null)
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

            var point = SnapOnSurface(hit, snapGrid, out var surfaceGrid);

            // the parent first: its undo record holds the decal's transform as it is now, which the move below would
            // otherwise leave out
            ParentUnder(transform, hit.treeNode.transform, backHome: hit.treeNode == s_StartNode);

            if (!ChiselLockGUI.TryRecord(new Object[] { decal, transform }, s_UndoName))
                return null;
            // a polygon decal's shape where its surface has it now, in its own space, to keep as it moves
            var polygon = decal as ChiselPolygonDecalComponent;
            if (polygon != null)
                ShapeOf(polygon, s_Shape);
            // a decal projects along its Z, into its surface
            var rotation = Quaternion.FromToRotation(transform.forward, -normal.normalized) * transform.rotation;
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
            ChiselDecalManager.SetDirty(decal);
            return surfaceGrid;
        }

        /// <summary>A grid turned onto a surface (<see cref="Grid.SurfaceGridToWorld"/>); null without a grid</summary>
        internal static Grid SurfaceGrid(Grid grid, Plane surface) => grid != null ? new Grid(grid.SurfaceGridToWorld(surface), grid.Spacing) : null;

        /// <summary>Where a decal goes on a surface: at the point that was hit, or with a grid at the nearest point of that
        /// grid turned onto the surface, which surfaceGrid then is</summary>
        internal static Vector3 SnapOnSurface(in ChiselIntersection hit, Grid snapGrid, out Grid surfaceGrid)
        {
            surfaceGrid = SurfaceGrid(snapGrid, hit.worldPlane);
            // the grid's up is the surface's normal: snapped along the other two, the point stays on the surface
            return surfaceGrid != null ? Snapping.SnapPoint(hit.worldPlaneIntersection, surfaceGrid, Axes.XZ) : hit.worldPlaneIntersection;
        }

        // The sliding decal under a brush, or back where it was in the hierarchy
        static void ParentUnder(Transform transform, Transform brush, bool backHome)
        {
            var parent = backHome ? s_StartParent : brush;
            if (transform.parent == parent || !ChiselEditability.TrySetParent(transform, parent, s_UndoName))
                return;
            if (backHome && parent != null && s_StartSibling < parent.childCount)
                Undo.SetSiblingIndex(transform, s_StartSibling, s_UndoName);
            ChiselDecalManager.HierarchyChanged();
        }

        /// <summary>Whether a decal can be slid: not a trim decal without an edge, or one whose image covers several</summary>
        internal static bool CanSlide(ChiselDecalBaseComponent decal)
        {
            return decal is not ChiselDecalComponent { Shape: ChiselDecalShape.Trim } trim ||
                   trim.Targets.Count == 2 || (trim.Targets.Count > 2 && trim.TrimFill == ChiselTrimFill.Single);
        }

        /// <summary>Remembers where on its edge a trim decal is held, so one image doesn't jump to the mouse</summary>
        internal static void GrabOnEdge(ChiselDecalComponent trim, in ChiselDecalEditor.EdgeCandidate candidate)
        {
            s_GrabOnEdge = Vector3.zero;
            // the place of an image that fills its edge shows nowhere
            if (trim.TrimFill == ChiselTrimFill.Single && candidate.valid && IsOnEdge(trim, candidate) &&
                ChiselSurfaceBrowserDecals.HoveredEdge(trim, out var from, out var to))
                s_GrabOnEdge = (from + to) * 0.5f - candidate.at;
        }

        /// <summary>Puts the sliding trim decal on an edge, at the point found on it; on the edge it lies on already only
        /// its place along it changes. With a grid it goes where the edge crosses that grid turned onto the surface.
        /// Returns the grid it snapped to, null when it didn't.</summary>
        internal static Grid ToEdge(in ChiselDecalEditor.EdgeCandidate candidate, Grid snapGrid = null)
        {
            if (s_Decal is not ChiselDecalComponent trim || !candidate.valid || ChiselEditability.IsLocked(trim))
                return null;
            var transform = trim.transform;
            var same      = IsOnEdge(trim, candidate);
            if (!same && trim.Targets.Count > 2)
                return null;
            // what it was held by is a place on the edge it was on
            if (!same)
            {
                s_GrabOnEdge = Vector3.zero;
                ParentUnder(transform, candidate.a.brush.transform, backHome: StaysOnStartNode(candidate));
            }
            if (!ChiselLockGUI.TryRecord(new Object[] { trim, transform }, s_UndoName))
                return null;
            if (!same)
                ChiselDecalEditor.SetEdge(trim, candidate);

            var grid = PutOnEdge(trim, candidate, candidate.at + s_GrabOnEdge, snapGrid);
            Undo.FlushUndoRecordObjects();
            EditorUtility.SetDirty(trim);
            ChiselDecalManager.SetDirty(trim);
            return grid;
        }

        /// <summary>Puts a trim decal at a point along the edge it lies on; one image goes where the edge crosses the lines
        /// of a grid turned onto the surface, and stays whole on the edge. Returns the grid it snapped to, null when it
        /// didn't.</summary>
        internal static Grid PutOnEdge(ChiselDecalComponent trim, in ChiselDecalEditor.EdgeCandidate candidate, Vector3 at, Grid snapGrid)
        {
            // the place of an image that fills its edge shows nowhere
            var grid = trim.TrimFill == ChiselTrimFill.Single ? SurfaceGrid(snapGrid, candidate.plane) : null;
            trim.transform.position = PlaceOnEdge(trim, at, grid);
            return grid;
        }

        static bool StaysOnStartNode(in ChiselDecalEditor.EdgeCandidate candidate) => ChiselDecalEditor.StaysUnder(s_StartNode, candidate);

        // Whether an edge is the one a trim decal lies on: along the same line, at a place the trim's edge reaches
        static bool IsOnEdge(ChiselDecalComponent trim, in ChiselDecalEditor.EdgeCandidate candidate)
        {
            if (!ChiselTrimDecals.TryFindEdge(trim, out var model, out var from, out var to) ||
                candidate.a.brush == null || candidate.a.brush.GetComponentInParent<ChiselModelComponent>(true) != model)
                return false;
            var toModel = model.transform.worldToLocalMatrix;
            if (!ChiselTrimDecals.OnLine(toModel.MultiplyPoint3x4(candidate.from), toModel.MultiplyPoint3x4(candidate.to), from, to))
                return false;
            var along = (Vector3)(to - from);
            var at    = Vector3.Dot(toModel.MultiplyPoint3x4(candidate.at) - (Vector3)from, along) / along.sqrMagnitude;
            return at >= -1e-4f && at <= 1 + 1e-4f;
        }

        // A point (in world space) put on a trim decal's edge: where the edge crosses the lines of a grid on its surface,
        // and with one image, where the whole image is on the edge
        static Vector3 PlaceOnEdge(ChiselDecalComponent trim, Vector3 point, Grid surfaceGrid)
        {
            if (!ChiselTrimDecals.TryFindEdge(trim, out var model, out var edgeFrom, out var edgeTo))
                return point;
            var toWorld   = model.transform.localToWorldMatrix;
            var from      = toWorld.MultiplyPoint3x4(edgeFrom);
            var edge      = toWorld.MultiplyPoint3x4(edgeTo) - from;
            var length    = edge.magnitude;
            if (length < 1e-6f)
                return point;
            var direction = edge / length;
            var at        = Vector3.Dot(point - from, direction);
            if (surfaceGrid != null)
            {
                // along the grid axis the edge runs along the most: it crosses those lines, evenly spaced
                var alongX  = Mathf.Abs(Vector3.Dot(direction, surfaceGrid.Right));
                var alongZ  = Mathf.Abs(Vector3.Dot(direction, surfaceGrid.Forward));
                var axis    = alongX >= alongZ ? surfaceGrid.Right : surfaceGrid.Forward;
                var onEdge  = from + direction * at;
                var snapped = Snapping.SnapPoint(onEdge, surfaceGrid, alongX >= alongZ ? Axes.X : Axes.Z);
                var slope   = Vector3.Dot(direction, axis);
                if (Mathf.Abs(slope) > 1e-3f)
                    at += Vector3.Dot(snapped - onEdge, axis) / slope;
            }
            // the image's length is in the model's space
            var image = trim.TrimFill == ChiselTrimFill.Single ? Mathf.Abs(trim.Size.x) * length / Unity.Mathematics.math.distance(edgeFrom, edgeTo) : 0;
            var half  = Mathf.Min(image, length) * 0.5f;
            return from + direction * Mathf.Clamp(at, half, length - half);
        }

        static readonly List<Vector2> s_Shape = new();
        static readonly List<Vector2> s_Corners = new();

        // A polygon decal's corners in its own space, where its surface has them (its corners on the surface's edges
        // follow them)
        internal static void ShapeOf(ChiselPolygonDecalComponent decal, List<Vector2> shape)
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

        /// <summary>Cancels the slide once the event in progress is done: undoing inside OnSceneGUI makes Unity read the
        /// selected editors in a way it logs errors about there. A slide started before then goes on.</summary>
        internal static void CancelAfterEvent()
        {
            var group = s_UndoGroup;
            EditorApplication.delayCall += () =>
            {
                if (s_Decal != null && s_UndoGroup == group)
                    Cancel();
            };
        }

        static void Clear()
        {
            s_Decal       = null;
            s_Source      = null;
            s_Copied      = false;
            s_StartNode   = null;
            s_StartParent = null;
            s_GrabOnEdge  = Vector3.zero;
        }

        /// <summary>Whether a ray (in world space) goes through a decal's box, a polygon decal's shape, or a trim decal's
        /// halves</summary>
        internal static bool IsUnder(ChiselDecalBaseComponent decal, Ray ray)
        {
            if (decal is ChiselPolygonDecalComponent polygon)
                return IsUnder(polygon, ray);
            if (decal is ChiselDecalComponent { Shape: ChiselDecalShape.Trim } trim)
                return IsUnderTrim(trim, ray);
            var settings = decal.Settings;
            var skew     = settings.projection == ChiselDecalProjection.Omni ? Unity.Mathematics.float2.zero : settings.skew;
            return IsUnderBox(decal.transform.localToWorldMatrix * (Matrix4x4)ChiselDecalSettings.SkewMatrix(skew), settings, ray);
        }

        static readonly List<ChiselTrimDecals.Half> s_Halves = new();

        static bool IsUnderTrim(ChiselDecalComponent trim, Ray ray)
        {
            if (!ChiselTrimDecals.TryDescribe(trim, 0, 0, SurfaceDestinationFlags.None, out var model, s_Halves, out _, out _) || model == null)
                return false;
            var modelToWorld = model.transform.localToWorldMatrix;
            foreach (var half in s_Halves)
            {
                if (IsUnderBox(modelToWorld * (Matrix4x4)half.decal.decalToTree, half.decal.settings, ray))
                    return true;
            }
            return false;
        }

        static bool IsUnderBox(Matrix4x4 toWorld, in ChiselDecalSettings settings, Ray ray)
        {
            var toLocal   = toWorld.inverse;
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
                    if (Tools.current != Tool.View && CanSlide(decal) && IsUnder(decal, HandleUtility.GUIPointToWorldRay(evt.mousePosition)))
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
                    if (s_Source == decal && s_Decal is ChiselDecalComponent { Shape: ChiselDecalShape.Trim })
                        Grid.HoverGrid = ToEdge(ChiselDecalEditor.FindEdge(HandleUtility.GUIPointToWorldRay(evt.mousePosition)),
                                                Snapping.GridSnappingActive ? Grid.ActiveGrid : null);
                    else if (s_Source == decal && SurfaceUnder(evt.mousePosition + s_GrabOffset, out var hit))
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
                    CancelAfterEvent();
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
            if (s_Decal is ChiselDecalComponent { Shape: ChiselDecalShape.Trim } trim)
                GrabOnEdge(trim, ChiselDecalEditor.FindEdge(HandleUtility.GUIPointToWorldRay(grabbedAt)));
            return true;
        }
    }
}
