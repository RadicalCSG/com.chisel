using Chisel.Components;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.ShortcutManagement;
using UnityEngine;

using K = Chisel.Editors.ChiselKeyboardDefaults;

namespace Chisel.Editors
{
    // In the UV tool the arrow keys do to the selected surfaces what dragging does: move, rotate or scale their texture,
    // by the snapping steps; and Unity's frame key frames those surfaces, rather than the whole objects they're of.
    // Unity's View, Move, Rotate and Scale keys pick the tool's mode, with or without surfaces selected.
    // Only while it is in use, in the Scene view and not moving through it; everywhere else the keys are Unity's. Unity has the arrow keys to fly with in the Scene view too: of the shortcuts in use, those with
    // a tag that's on go before the ones without
    [InitializeOnLoad]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselUVShortcuts
    {
        const string kBase = "Chisel/UV/";
        const string kTag  = "ChiselUV";
        internal const string kLeftId  = kBase + "Move, Rotate or Scale Left";
        internal const string kRightId = kBase + "Move, Rotate or Scale Right";
        internal const string kUpId    = kBase + "Move, Rotate or Scale Up";
        internal const string kDownId  = kBase + "Move, Rotate or Scale Down";
        internal const string kFrameId = kBase + "Frame Selected Surfaces";

        internal const string kSelectId  = kBase + "Select";
        internal const string kMoveId    = kBase + "Move";
        internal const string kRotateId  = kBase + "Rotate";
        internal const string kScaleId   = kBase + "Scale";
        internal const string kConnectId = kBase + "Connect";

        static bool IsUVTool        => ChiselUVTool.IsActive();
        static bool IsTransformTool => IsUVTool && ChiselUVTool.Mode is (ChiselUVMode.Move or ChiselUVMode.Rotate or ChiselUVMode.Scale);

        // neither looking around nor dragging
        static bool IsEditing => ChiselUVToolCommon.InEditCameraMode && !ChiselUVToolCommon.ToolIsDragging && !ChiselUVSelectTool.Dragging;

        internal sealed class TransformContext : IShortcutContext
        {
            public bool active => IsInUse(EditorWindow.focusedWindow is SceneView, IsTransformTool && IsEditing, ChiselSurfaceSelectionManager.HaveSelection);
        }

        internal sealed class FrameContext : IShortcutContext
        {
            public bool active => IsInUse(EditorWindow.focusedWindow is SceneView, IsUVTool && IsEditing, ChiselSurfaceSelectionManager.HaveSelection);
        }

        internal sealed class ModeContext : IShortcutContext
        {
            public bool active => EditorWindow.focusedWindow is SceneView && IsUVTool && IsEditing;
        }

        static readonly ModeContext      s_ModeContext      = new();
        static readonly TransformContext s_TransformContext = new();
        static readonly FrameContext     s_FrameContext     = new();

        internal static bool IsInUse(bool inSceneView, bool toolActive, bool surfacesSelected) => inSceneView && toolActive && surfacesSelected;

        // the shortcut manager isn't there yet while the editor loads
        static ChiselUVShortcuts()
        {
            EditorApplication.delayCall += () =>
            {
                ShortcutManager.RegisterContext(s_ModeContext);
                ShortcutManager.RegisterContext(s_TransformContext);
                ShortcutManager.RegisterContext(s_FrameContext);
                ShortcutManager.RegisterTag(kTag);
            };
        }

        [Shortcut(kSelectId,  typeof(ModeContext), kTag, K.UVSelectModeKey)] static void SelectMode()  { ChiselUVTool.Mode = ChiselUVMode.Select; }
        [Shortcut(kMoveId,    typeof(ModeContext), kTag, K.UVMoveModeKey)]   static void MoveMode()    { ChiselUVTool.Mode = ChiselUVMode.Move; }
        [Shortcut(kRotateId,  typeof(ModeContext), kTag, K.UVRotateModeKey)] static void RotateMode()  { ChiselUVTool.Mode = ChiselUVMode.Rotate; }
        [Shortcut(kScaleId,   typeof(ModeContext), kTag, K.UVScaleModeKey)]  static void ScaleMode()   { ChiselUVTool.Mode = ChiselUVMode.Scale; }
        [Shortcut(kConnectId, typeof(ModeContext))]                          static void ConnectMode() { ChiselUVTool.Mode = ChiselUVMode.Connect; }

        [Shortcut(kLeftId,  typeof(TransformContext), kTag, K.UVLeftKey)]  static void Left()  { Press(new Vector2Int(-1,  0)); }
        [Shortcut(kRightId, typeof(TransformContext), kTag, K.UVRightKey)] static void Right() { Press(new Vector2Int( 1,  0)); }
        [Shortcut(kUpId,    typeof(TransformContext), kTag, K.UVUpKey)]    static void Up()    { Press(new Vector2Int( 0,  1)); }
        [Shortcut(kDownId,  typeof(TransformContext), kTag, K.UVDownKey)]  static void Down()  { Press(new Vector2Int( 0, -1)); }

        [Shortcut(kFrameId, typeof(FrameContext), kTag, K.FrameSurfacesKey)]
        static void Frame()
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (sceneView && TryGetSelectedBounds(out var bounds))
                sceneView.Frame(bounds, false);
        }

        static void Press(Vector2Int key)
        {
            var sceneView = SceneView.lastActiveSceneView;
            if (!sceneView || !sceneView.camera)
                return;
            switch (ChiselUVTool.Mode)
            {
                case ChiselUVMode.Move:   Move(key, sceneView.camera.transform, sceneView.camera.orthographic); break;
                case ChiselUVMode.Rotate: Rotate(key); break;
                case ChiselUVMode.Scale:  Scale(key); break;
            }
        }

        // The texture of every selected surface, over its surface to the key's direction on screen, a step of the grid
        internal static void Move(Vector2Int key, Transform camera, bool orthographic)
        {
            ChiselUVToolCommon.ChangeSelectedSurfaces(() =>
            {
                if (!ChiselLockGUI.TryRecord(ChiselUVToolCommon.s_SelectedNodes, "Moved UV coordinates"))
                    return;
                for (int i = 0; i < ChiselUVToolCommon.s_SelectedSurfaceReferences.Length; i++)
                {
                    var surface = ChiselUVToolCommon.s_SelectedSurfaceReferences[i];
                    var plane   = surface.WorldPlane;
                    var bounds  = new Bounds();
                    if (!plane.HasValue || !Encapsulate(surface, ref bounds, true))
                        continue;
                    var view = orthographic ? camera.forward : bounds.center - camera.position;
                    ChiselUVMoveTool.TranslateSurfaceInWorldSpace(i, ChiselUVMath.KeyTranslation(plane.Value.normal, view, camera.right, camera.up,
                                                                                                 Grid.DefaultGrid, Snapping.MoveSnappingSteps, key));
                }
            }, FacesCamera(camera, orthographic));
        }

        // How much a face faces the camera, of the faces of one surface
        internal static System.Func<SurfaceReference, float> FacesCamera(Transform camera, bool orthographic)
        {
            return face =>
            {
                var plane = face.WorldPlane;
                if (!plane.HasValue)
                    return float.NegativeInfinity;
                return orthographic ? -Vector3.Dot(plane.Value.normal, camera.forward) : plane.Value.GetDistanceToPoint(camera.position);
            };
        }

        static System.Func<SurfaceReference, float> FacesSceneView()
        {
            var sceneView = SceneView.lastActiveSceneView;
            return sceneView && sceneView.camera ? FacesCamera(sceneView.camera.transform, sceneView.camera.orthographic) : null;
        }

        // Counter-clockwise to the left and up, as each surface is seen, around the middle of them all
        internal static void Rotate(Vector2Int key)
        {
            if (!TryGetSelectedBounds(out var bounds))
                return;
            var angle = (key.x < 0 || key.y > 0 ? 1 : -1) * Snapping.RotateSnappingStep;
            ChiselUVToolCommon.ChangeSelectedSurfaces(() =>
            {
                if (!ChiselLockGUI.TryRecord(ChiselUVToolCommon.s_SelectedNodes, "Rotate UV coordinates"))
                    return;
                for (int i = 0; i < ChiselUVToolCommon.s_SelectedSurfaceReferences.Length; i++)
                {
                    var normal = ChiselUVToolCommon.DrawnNormal(ChiselUVToolCommon.s_SelectedSurfaceReferences[i]);
                    if (normal.HasValue)
                        ChiselUVRotateTool.RotateSurfaceInWorldSpace(i, bounds.center, normal.Value, angle);
                }
            }, FacesSceneView());
        }

        // Larger to the right and up, around the middle of the selected surfaces
        internal static void Scale(Vector2Int key)
        {
            if (!TryGetSelectedBounds(out var bounds))
                return;
            var larger = key.x > 0 || key.y > 0;
            var step   = 1 + Mathf.Max(Snapping.ScaleSnappingStep, 0.01f);
            // a hotspot's density snaps to powers of two with the grid, and is scaled by the square root of this
            var snaps  = (ChiselUVToolCommon.CurrentSnapSettings & SnapSettings.UVGeometryGrid) != SnapSettings.None;
            var hotspotStep = snaps ? 4 : step * step;
            ChiselUVToolCommon.ChangeSelectedSurfaces(() =>
                ChiselUVScaleTool.ScaleSurfacesInWorldSpace(bounds.center, Vector3.up, larger ? 1 / step : step, larger ? 1.0f / hotspotStep : hotspotStep), FacesSceneView());
        }

        // What the selected surfaces take up in the world
        internal static bool TryGetSelectedBounds(out Bounds bounds)
        {
            bounds = new Bounds();
            var first = true;
            foreach (var surface in ChiselSurfaceSelectionManager.Selection)
            {
                if (Encapsulate(surface, ref bounds, first))
                    first = false;
            }
            return !first;
        }

        static bool Encapsulate(SurfaceReference surface, ref Bounds bounds, bool first)
        {
            if (surface == null || !surface.node || !surface.brush.Valid)
                return false;
            var start        = first;
            var localToWorld = surface.LocalToWorldSpace;
            // what is visible of it, when anything is. The outline has the vertices of the whole brush
            var outline = ChiselOutlineRenderer.GetSurfaceWireframe(surface);
            if (outline != null && outline.Dirty)
                outline.UpdateWireframe();
            var lines = outline?.VisibleOuterLines;
            if (lines != null && lines.Length > 0)
            {
                foreach (var index in lines)
                    Encapsulate(ref bounds, localToWorld.MultiplyPoint3x4(outline.Vertices[index]), ref first);
            } else
            {
                foreach (var vertex in surface.PolygonVertices)
                    Encapsulate(ref bounds, localToWorld.MultiplyPoint3x4(vertex), ref first);
            }
            return !start || !first;
        }

        static void Encapsulate(ref Bounds bounds, Vector3 point, ref bool first)
        {
            if (first)
                bounds = new Bounds(point, Vector3.zero);
            else
                bounds.Encapsulate(point);
            first = false;
        }
    }
}
