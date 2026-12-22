using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.ShortcutManagement;
using UnityEngine;
using Snapping = Chisel.Editors.Snapping;

namespace Chisel.Editors
{
    /// <summary>
    /// Pulls a face of a brush or generator out of it, or pushes it in, into a new brush: press on a face and drag along
    /// its normal, snapped to the grid's step. Out of the face it adds, into it it cuts (see
    /// <see cref="ChiselFaceExtrusion"/>), unless an operation is chosen; the face's own brush is left as it is. With faces selected on their own, dragging
    /// one of them extrudes them all, one brush each. Escape lets go of the drag.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    [EditorTool("Chisel Extrude Tool", null, typeof(ChiselToolsContext), ChiselToolsContext.kExtrudeToolPriority, null)]
    sealed class ChiselExtrudeTool : EditorTool
    {
        const string kToolName = "Extrude";

        static GUIContent s_ToolbarIcon;
        public override GUIContent toolbarIcon => s_ToolbarIcon ??= new GUIContent(ChiselEditorResources.LoadIconImages(ChiselIcon.ExtrudeTool)?[0],
                                                                                   "Chisel Extrude Tool: pull a face out of its brush, or push it in, into a new brush");

        public static bool IsActive() { return ToolManager.activeToolType == typeof(ChiselExtrudeTool); }

        const string kEditModeShortcutName = kToolName + " Mode";
        [Shortcut(ChiselKeyboardDefaults.ShortCutEditModeBase + kEditModeShortcutName, ChiselKeyboardDefaults.SwitchToExtrudeEditMode, displayName = kEditModeShortcutName)]
        public static void ActivateTool() { ToolManager.SetActiveTool<ChiselExtrudeTool>(); }

        #region Faces
        /// <summary>A face of a brush: one polygon of it, and the side of it it is seen from</summary>
        internal struct Face
        {
            public ChiselGeneratorComponent node;
            public CSGTreeBrush             brush;
            public int                      polygon;
            public int                      surfaceIndex;
            public Vector3                  normal;
            // where it was picked, in the world
            public Vector3                  point;

            public readonly bool            Valid     => node != null && brush.Valid && polygon >= 0;
            public readonly SurfaceReference Reference => new(node, surfaceIndex, brush, polygon);
            public readonly ChiselSurface    Surface   => node != null ? node.GetSurface(surfaceIndex) : null;
        }

        /// <summary>A surface as a face, seen from outside its brush, or from inside a brush that cuts</summary>
        internal static Face FaceOf(SurfaceReference surface)
        {
            if (surface?.node == null || !ChiselSurfaceShapes.PolygonOutline(surface.node, surface.brush, surface.surfaceIndex, s_Outline, out var plane))
                return default;
            var normal = surface.node.Operation == CSGOperationType.Subtractive ? -plane.normal : plane.normal;
            return new Face { node = surface.node, brush = surface.brush, polygon = surface.surfaceIndex, surfaceIndex = surface.descriptionIndex, normal = normal };
        }

        static readonly List<Vector3>             s_Outline       = new();
        static readonly List<ChiselIntersection>  s_Intersections = new();

        // the face under the mouse, of a brush or generator, seen from the side the view sees it from
        static Face Pick(Vector2 mousePosition)
        {
            ChiselSelectionManager.GetOverlappingObjects(mousePosition, s_Intersections);
            foreach (var intersection in s_Intersections)
            {
                if (intersection.treeNode is not ChiselGeneratorComponent generator || intersection.model == null ||
                    !intersection.brushIntersection.brush.Valid)
                    continue;
                var brush   = intersection.brushIntersection.brush;
                var polygon = intersection.brushIntersection.surfaceIndex;
                return new Face
                {
                    node         = generator,
                    brush        = brush,
                    polygon      = polygon,
                    surfaceIndex = ChiselTrimDecals.SurfaceOf(brush, polygon),
                    normal       = intersection.worldPlane.normal,
                    point        = intersection.worldPlaneIntersection
                };
            }
            return default;
        }

        /// <summary>The faces a drag on one of them extrudes: the faces selected on their own when it is one of them, else
        /// the face itself. Brushes selected as a whole (all their faces) are not faces selected on their own.</summary>
        internal static List<Face> FacesToExtrude(Face dragged, HashSet<SurfaceReference> selection)
        {
            var faces = new List<Face> { dragged };
            if (selection == null || selection.Count < 2 || !selection.Contains(dragged.Reference))
                return faces;
            var generators = new List<ChiselGeneratorComponent>();
            foreach (var surface in selection)
            {
                if (surface.node != null && !generators.Contains(surface.node))
                    generators.Add(surface.node);
            }
            if (ChiselSurfaceBrowserWindow.SelectsAll(generators, selection))
                return faces;
            foreach (var surface in selection)
            {
                if (surface == dragged.Reference)
                    continue;
                var face = FaceOf(surface);
                if (face.Valid)
                    faces.Add(face);
            }
            return faces;
        }
        #endregion

        #region Dragging
        // the faces being extruded, and the brushes made of them so far, from the undo group the drag began in
        static readonly List<Face>                         s_Faces    = new();
        static readonly List<ChiselExtrudedShapeComponent> s_Extruded = new();
        static int   s_UndoGroup = -1;
        static float s_Height;

        /// <summary>The operation of the brushes it makes; null adds out of a face and cuts into it. Chosen for as long as
        /// the tool is in use, as it is for drawn shapes</summary>
        internal static CSGOperationType? ForceOperation;

        internal static bool IsDragging => s_UndoGroup >= 0;

        internal static void BeginDrag(List<Face> faces)
        {
            CancelDrag();
            s_Faces.Clear();
            foreach (var face in faces)
            {
                if (face.Valid)
                    s_Faces.Add(face);
            }
            if (s_Faces.Count == 0)
                return;
            Undo.IncrementCurrentGroup();
            s_UndoGroup = Undo.GetCurrentGroup();
            s_Height    = 0;
        }

        static string UndoName => s_Height < 0 ? (s_Faces.Count == 1 ? "Push In Face" : "Push In Faces")
                                               : (s_Faces.Count == 1 ? "Extrude Face" : "Extrude Faces");

        /// <summary>The brushes reach height out of their faces (into them below zero). They are made as soon as they leave
        /// the faces; back on them they are kept, as thin as can be, until let go</summary>
        internal static void DragTo(float height)
        {
            if (!IsDragging)
                return;
            s_Height = height;
            var flat = !(Mathf.Abs(height) > kMinHeight);
            if (s_Extruded.Count == 0)
            {
                if (flat)
                    return;
                foreach (var face in s_Faces)
                {
                    var extruded = ChiselFaceExtrusion.Extrude(face.node, face.brush, face.polygon, face.normal, height, ForceOperation);
                    if (extruded == null)
                        continue;
                    ChiselMatchSurface.ApplyTo(extruded, face.Surface);
                    s_Extruded.Add(extruded);
                }
                return;
            }
            var newHeight = flat ? (height < 0 ? -kMinHeight : kMinHeight) : height;
            foreach (var extruded in s_Extruded)
            {
                if (extruded == null)
                    continue;
                if (ChiselEditability.TryRecord(extruded, UndoName))
                    ChiselFaceExtrusion.SetHeight(extruded, newHeight, ForceOperation);
            }
        }

        /// <summary>Let go: the brushes as they are, one undo step, selected; let go on the faces, nothing</summary>
        internal static void FinishDrag()
        {
            if (!IsDragging)
                return;
            var group = s_UndoGroup;
            if (!(Mathf.Abs(s_Height) > kMinHeight) || s_Extruded.Count == 0)
            {
                CancelDrag();
                return;
            }
            var selection = new List<Object>(s_Extruded.Count);
            foreach (var extruded in s_Extruded)
            {
                if (extruded != null)
                    selection.Add(extruded.gameObject);
            }
            Undo.CollapseUndoOperations(group);
            Undo.SetCurrentGroupName(UndoName);
            Clear();
            Selection.objects = selection.ToArray();
        }

        /// <summary>The drag let go of: whatever it made is taken away</summary>
        internal static void CancelDrag()
        {
            if (!IsDragging)
                return;
            var group = s_UndoGroup;
            var made  = s_Extruded.Count > 0;
            Clear();
            if (made)
                Undo.RevertAllDownToGroup(group);
        }

        static void Clear()
        {
            s_Faces.Clear();
            s_Extruded.Clear();
            s_UndoGroup = -1;
            s_Height    = 0;
        }

        // thinner than this a brush made by dragging isn't kept
        const float kMinHeight = 1e-3f;
        #endregion

        #region Scene view
        static readonly int kExtrudeHash = "ChiselExtrudeFace".GetHashCode();
        static readonly Snapping1D s_Snapping = new();
        static Face    s_Hovered;
        static Vector3 s_Start;
        static Vector2 s_MousePosition;

        public override void OnActivated()         { s_Hovered = default; ForceOperation = null; CancelDrag(); }
        public override void OnWillBeDeactivated() { s_Hovered = default; CancelDrag(); }

        public override void OnToolGUI(EditorWindow window)
        {
            if (window is not SceneView)
                return;
            var evt = Event.current;
            var id  = GUIUtility.GetControlID(kExtrudeHash, FocusType.Keyboard);
            switch (evt.GetTypeForControl(id))
            {
                case EventType.Layout:
                {
                    if (!SceneHandles.InCameraOrbitMode)
                        HandleUtility.AddDefaultControl(id);
                    break;
                }
                case EventType.MouseMove:
                {
                    if (GUIUtility.hotControl != 0)
                        break;
                    var hovered = Pick(evt.mousePosition);
                    if (hovered.Reference != s_Hovered.Reference || hovered.Valid != s_Hovered.Valid)
                    {
                        s_Hovered = hovered;
                        SceneView.RepaintAll();
                    }
                    break;
                }
                case EventType.MouseDown:
                {
                    if (evt.button != 0 || evt.alt || HandleUtility.nearestControl != id || GUIUtility.hotControl != 0)
                        break;
                    var face = Pick(evt.mousePosition);
                    if (!face.Valid)
                        break;
                    s_Start = face.point;
                    BeginDrag(FacesToExtrude(face, ChiselSurfaceSelectionManager.Selection));
                    if (!IsDragging)
                        break;
                    s_Hovered = face;
                    s_MousePosition = evt.mousePosition;
                    s_Snapping.Initialize(evt.mousePosition, s_Start, face.normal, Snapping.MoveSnappingSteps[(int)Axis.Y]);
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    evt.Use();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (GUIUtility.hotControl != id)
                        break;
                    s_MousePosition += evt.delta;

                    // the grid size can change while the handle is held, so snap at the step of the moment
                    s_Snapping.SnappingStep = Snapping.MoveSnappingSteps[(int)Axis.Y];

                    if (s_Snapping.Move(s_MousePosition))
                        DragTo(Vector3.Dot(s_Snapping.WorldSnappedPosition - s_Start, s_Hovered.normal));
                    SceneView.RepaintAll();
                    evt.Use();
                    break;
                }
                case EventType.MouseUp:
                {
                    if (GUIUtility.hotControl != id || evt.button != 0)
                        break;
                    GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
                    FinishDrag();
                    evt.Use();
                    break;
                }
                case EventType.KeyDown:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey && GUIUtility.hotControl == id)
                        evt.Use();
                    break;
                }
                case EventType.KeyUp:
                {
                    if (evt.keyCode != ChiselKeyboardDefaults.kCancelKey || GUIUtility.hotControl != id)
                        break;
                    GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
                    CancelDrag();
                    evt.Use();
                    break;
                }
                case EventType.Repaint:
                {
                    Draw();
                    break;
                }
            }
        }

        /// <summary>The face's outline: Chisel's hovered outline color, its selected one while dragging, never see-through</summary>
        internal static Color HighlightColor(bool dragging)
        {
            var color = (dragging ? ChiselColors.SelectedOutline : ChiselColors.PreSelectedOutline).Value;
            color.a = 1;
            return color;
        }

        // the face is filled faintly, under its outline
        internal const float kFillAlpha = 0.3f;
        const float kLineWidth = 4;

        // the face under the mouse, or being extruded, and how far
        static void Draw()
        {
            if (SceneHandles.InCameraOrbitMode && !IsDragging)
                return;
            if (!s_Hovered.Valid || !ChiselSurfaceShapes.PolygonOutline(s_Hovered.node, s_Hovered.brush, s_Hovered.polygon, s_Outline, out _))
                return;
            var line = new Vector3[s_Outline.Count + 1];
            for (int i = 0; i < s_Outline.Count; i++)
                line[i] = s_Outline[i];
            line[s_Outline.Count] = s_Outline[0];
            var color = HighlightColor(IsDragging);
            using (new Handles.DrawingScope(new Color(color.r, color.g, color.b, kFillAlpha)))
                Handles.DrawAAConvexPolygon(s_Outline.ToArray());
            using (new Handles.DrawingScope(color))
                Handles.DrawAAPolyLine(kLineWidth, line);
            if (IsDragging && Mathf.Abs(s_Height) > kMinHeight)
                Measurements.DrawLength(s_Start, s_Start + s_Hovered.normal * s_Height);
        }
        #endregion
    }

    /// <summary>What an extruded brush gets, while the Extrude tool is the active tool: the active material, or with Match
    /// Surface on the material and UV scale of the face it comes from, and its operation</summary>
    [UnityEditor.Overlays.Overlay(typeof(SceneView), kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "drag_to_height" + ChiselNodeComponent.kIconExtension)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    sealed class ChiselExtrudeOverlay : UnityEditor.Overlays.IMGUIOverlay, UnityEditor.Overlays.ITransientOverlay
    {
        const string kOverlayTitle = "Chisel Extrude";

        public bool visible => ChiselExtrudeTool.IsActive();

        static readonly GUIContent kMatchSurface = new("Match Surface", "An extruded brush takes the material and UV scale " +
                                                       "of the face it comes from; off, it gets the active material and the default UV scale");

        // beside the material's thumbnail, under its field
        static readonly System.Action<Rect>[] kRows =
        {
            rect => ChiselMatchSurface.ToggleGUI(rect, kMatchSurface),
            rect => ChiselCompositeGUI.ChooseGeneratorOperation(rect, ref ChiselExtrudeTool.ForceOperation)
        };

        /// <summary>The material shown: the one an extruded brush gets with Match Surface off</summary>
        internal static Material ShownMaterial => ChiselActiveMaterial.ForNewBrushes;

        /// <summary>A material picked in the overlay is the active one</summary>
        internal static void Pick(Material material) => ChiselSurfaceBrowserPrefs.ActiveMaterial = material;

        public override void OnGUI()
        {
            ChiselActiveMaterial.RowGUI(ShownMaterial, GUIContent.none, Pick, kRows, ChiselActiveMaterial.OperationColumnWidth);
        }
    }
}
