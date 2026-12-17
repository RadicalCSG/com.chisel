using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// Draws a shape on the surface under the mouse, snapped to its grid: click its corners, and click the first one again
    /// to close it. The shape becomes a polygon decal (<see cref="ChiselPolygonDecalComponent"/>) of the surface's brush,
    /// limited to that surface, with the surface's texture coordinates, and its material as Match Surface says
    /// (<see cref="ChiselMatchSurface.DecalMaterial"/>). Escape drops the shape being drawn.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    [EditorTool("Chisel Polygon Decal Tool", null, typeof(ChiselToolsContext), ChiselToolsContext.kPolygonDecalToolPriority, null)]
    sealed class ChiselPolygonDecalTool : EditorTool
    {
        static GUIContent s_ToolbarIcon;
        public override GUIContent toolbarIcon => s_ToolbarIcon ??= new GUIContent(ChiselEditorResources.LoadIconImages(ChiselIcon.PolygonDecalTool)?[0],
                                                                                   "Chisel Polygon Decal Tool: draw a polygon on a surface, a region of it with its own material");

        struct Hit
        {
            public bool                valid;
            public ChiselNodeComponent brush;
            public int                 surfaceIndex;
            public Vector3             normal;
            public Material            material;
        }

        // in the drawing grid's space (PointDrawing), the last one following the mouse
        static List<Vector3> s_Points = new();
        // the surface the first corner is on
        static Hit s_Surface;
        static readonly List<ChiselIntersection> s_Intersections = new();

        public override void OnActivated()          { ClearDrawing(); }
        public override void OnWillBeDeactivated()  { ClearDrawing(); }

        static void ClearDrawing()
        {
            s_Points.Clear();
            s_Surface = default;
            PointDrawing.Reset();
        }

        static Hit Pick(Vector2 mousePosition)
        {
            ChiselSelectionManager.GetOverlappingObjects(mousePosition, s_Intersections);
            foreach (var intersection in s_Intersections)
            {
                if (intersection.treeNode is not ChiselGeneratorComponent generator || intersection.model == null ||
                    !intersection.brushIntersection.brush.Valid)
                    continue;
                var surfaceIndex = ChiselTrimDecals.SurfaceOf(intersection.brushIntersection.brush, intersection.brushIntersection.surfaceIndex);
                var surfaces     = generator.SurfaceDefinition?.surfaces;
                if (surfaceIndex < 0 || surfaces == null || surfaceIndex >= surfaces.Length)
                    continue;
                // nothing is drawn on a surface whose shape couldn't be added
                if (ChiselEditability.AddLockReason(generator.transform) != null)
                    return default;
                return new Hit
                {
                    valid        = true,
                    brush        = generator,
                    surfaceIndex = surfaceIndex,
                    normal       = intersection.worldPlane.normal,
                    material     = surfaces[surfaceIndex].RenderMaterial
                };
            }
            return default;
        }

        public override void OnToolGUI(EditorWindow window)
        {
            if (window is not SceneView sceneView)
                return;
            var dragArea = sceneView.position;
            dragArea.position = Vector2.zero;

            var evt = Event.current;
            if (s_Points.Count <= 1 && (evt.type == EventType.MouseMove || evt.type == EventType.MouseDown))
            {
                var surface = Pick(evt.mousePosition);
                // the overlay shows its material
                if (surface.valid != s_Surface.valid || surface.material != s_Surface.material)
                    SceneView.RepaintAll();
                s_Surface = surface;
            }

            // Enter closes the shape at the corners placed so far, Backspace takes back the last corner
            var finish = false;
            if (evt.type == EventType.KeyDown)
            {
                if (PointDrawing.IsCommitKey(evt) && PlacedCorners(s_Points) >= 3)
                {
                    finish = true;
                    evt.Use();
                } else if (evt.keyCode == KeyCode.Backspace && PointDrawing.RemoveLastCorner(s_Points))
                {
                    if (s_Points.Count <= 1)
                        ClearDrawing();
                    evt.Use();
                    SceneView.RepaintAll();
                }
            }

            // a shape starts only on a surface: off one, before its first corner, nothing is drawn and a click is left to
            // the rest of the Scene view
            if (!PointDrawing.IsDrawing && !s_Surface.valid)
            {
                if (s_Points.Count > 0)
                    ClearDrawing();
                return;
            }

            PointDrawing.PointDrawHandle(dragArea, ref s_Points, out var transformation, out _, releaseOnMouseUp: true, SceneHandles.OutlinedDotHandleCap);

            if (finish)
            {
                var corners = new List<Vector3>();
                for (int i = 0; i < PlacedCorners(s_Points); i++)
                    corners.Add(transformation.MultiplyPoint3x4(s_Points[i]));
                var surface = s_Surface;
                ClearDrawing();
                if (surface.valid)
                    CreateShape(surface, corners, transformation.GetColumn(0));
                GUIUtility.ExitGUI();
            }
            if (!SnapToFirstCorner(transformation))
                SnapToSurfaceOutline(transformation);

            if (evt.type == EventType.Repaint && s_Points.Count > 1)
            {
                var line = new Vector3[s_Points.Count];
                for (int i = 0; i < s_Points.Count; i++)
                    line[i] = transformation.MultiplyPoint3x4(s_Points[i]);
                Handles.color = Handles.selectedColor;
                Handles.DrawAAPolyLine(3, line);
            }

            // closed: the corner before the one following the mouse is on the first
            var count = s_Points.Count;
            if (count > 4 && (s_Points[count - 2] - s_Points[0]).sqrMagnitude < PointDrawing.kDistanceEpsilon)
            {
                var outline = new List<Vector3>(count - 2);
                for (int i = 0; i < count - 2; i++)
                    outline.Add(transformation.MultiplyPoint3x4(s_Points[i]));
                var surface = s_Surface;
                ClearDrawing();
                if (surface.valid)
                    CreateShape(surface, outline, transformation.GetColumn(0));
                GUIUtility.ExitGUI();
            }
        }

        static void CreateShape(Hit surface, List<Vector3> outline, Vector3 right)
        {
            Draw(surface.brush, surface.surfaceIndex, ChiselMatchSurface.DecalMaterial(surface.material), surface.normal, outline, right);
        }

        /// <summary>A drawn shape: created, then selected to be edited, as a placed generator is</summary>
        internal static ChiselPolygonDecalComponent Draw(ChiselNodeComponent brush, int surfaceIndex, Material material, Vector3 normal,
                                                         List<Vector3> outline, Vector3 right = default)
        {
            var decal = Create(brush, surfaceIndex, material, normal, outline, right);
            if (decal != null)
                ChiselSelectToEdit.Select(decal.gameObject);
            return decal;
        }

        /// <summary>The material of the surface a shape is drawn on, or would start on under the mouse; false when there
        /// is none</summary>
        internal static bool TryGetSurfaceMaterial(out Material material)
        {
            material = s_Surface.valid ? s_Surface.material : null;
            return s_Surface.valid;
        }

        static int PlacedCorners(List<Vector3> points) => PointDrawing.PlacedCorners(points);

        static readonly List<Vector3> s_SurfaceOutline = new();
        // How near (in pixels) a surface's corners and edges pull a decal's corner onto them
        const float kSnapPixels = 10;

        /// <summary>When snapping, the corner or else the edge of a surface's outline that a decal's corner (in the world) is
        /// near; false when it isn't near one</summary>
        internal static bool TrySnapToOutline(List<Vector3> outline, Vector3 corner, out Vector3 snapped)
        {
            snapped = corner;
            if (!Snapping.TranslateSnappingActive)
                return false;
            var reach = HandleUtility.GetHandleSize(corner) * kSnapPixels / 80.0f;
            return ChiselSurfaceShapes.NearestOnOutline(outline, corner, reach, reach * 1.5f, out snapped);
        }

        // The corner following the mouse onto the first one it is near, which closes the shape, whether or not it snaps
        static bool SnapToFirstCorner(Matrix4x4 transformation)
        {
            if (PlacedCorners(s_Points) < 3)
                return false;
            var first = transformation.MultiplyPoint3x4(s_Points[0]);
            var mouse = transformation.MultiplyPoint3x4(s_Points[^1]);
            if (Vector3.Distance(first, mouse) >= HandleUtility.GetHandleSize(first) * kSnapPixels / 80.0f)
                return false;
            s_Points[^1] = s_Points[0];
            return true;
        }

        // The corner following the mouse onto the surface's corner or edge it is near: a corner on an edge stays on it
        static void SnapToSurfaceOutline(Matrix4x4 transformation)
        {
            if (s_Points.Count == 0 || !s_Surface.valid ||
                !ChiselSurfaceShapes.SurfaceOutline(s_Surface.brush, s_Surface.surfaceIndex, s_SurfaceOutline, out _))
                return;
            var last = s_Points.Count - 1;
            if (!TrySnapToOutline(s_SurfaceOutline, transformation.MultiplyPoint3x4(s_Points[last]), out var snapped))
                return;
            s_Points[last] = transformation.inverse.MultiplyPoint3x4(snapped);
        }

        // right: the direction on the surface the decal's X takes, its drawing grid's
        internal static ChiselPolygonDecalComponent Create(ChiselNodeComponent brush, int surfaceIndex, Material material, Vector3 normal, List<Vector3> outline,
                                                    Vector3 right = default)
        {
            var decal = ChiselPolygonDecalComponent.CreateOnSurface(brush, surfaceIndex, material, normal, outline, right, "Draw Polygon Decal");
            if (decal == null && brush != null)
            {
                var reason = ChiselEditability.AddLockReason(brush.transform);
                if (reason != null)
                    ChiselLockGUI.ShowRefused(reason);
            }
            return decal;
        }
    }
}
