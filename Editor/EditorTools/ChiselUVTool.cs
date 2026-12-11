using UnityEngine;
using UnityEditor;
using UnityEditor.ShortcutManagement;
using UnityEditor.EditorTools;

namespace Chisel.Editors
{
    internal enum ChiselUVMode
    {
        Select,
        Move,
        Rotate,
        Scale,
        Connect
    }

    // Selects surfaces and changes how their texture lies on them. The Surface Options window has a button for each of
    // its modes; only Select changes which surfaces are selected, so the others have Shift and Control to themselves
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    sealed class ChiselUVTool : ChiselEditToolBase
    {
        const string kToolName = "UV";
        public override string ToolName => kToolName;

        public static bool IsActive() { return ToolManager.activeToolType == typeof(ChiselUVTool); }

        #region Keyboard Shortcut
        const string kEditModeShotcutName = kToolName + " Mode";
        internal const string kShortcutId = ChiselKeyboardDefaults.ShortCutEditModeBase + kEditModeShotcutName;
        [Shortcut(kShortcutId, ChiselKeyboardDefaults.SwitchToUVMode, displayName = kEditModeShotcutName)]
        public static void ActivateTool() { ToolManager.SetActiveTool<ChiselUVTool>(); }
        #endregion

        const string kModeKey = "Chisel.UVMode";

        // kept until the editor closes
        internal static ChiselUVMode Mode
        {
            get { return (ChiselUVMode)SessionState.GetInt(kModeKey, (int)ChiselUVMode.Select); }
            set
            {
                if (Mode == value)
                    return;
                SessionState.SetInt(kModeKey, (int)value);
                if (s_Active)
                    s_Active.UpdateSnapMask();
                SceneView.RepaintAll();
            }
        }

        static ChiselUVTool s_Active;

        public override SnapSettings ToolUsedSnappingModes => Mode == ChiselUVMode.Connect ? SnapSettings.None : SnapSettings.AllUV;

        public override void OnActivate()
        {
            s_Active = this;
            base.OnActivate();
            ChiselUVToolCommon.Instance.OnActivate();
            ChiselOutlineRenderer.VisualizationMode = VisualizationMode.Surface;
        }

        public override void OnDeactivate()
        {
            s_Active = null;
            base.OnDeactivate();
            ChiselUVSelectTool.Cancel();
            ChiselUVToolCommon.Instance.OnDeactivate();
        }

        static readonly GUIContent[] kModeContents =
        {
            new("Select",  "Click or drag a rectangle to select surfaces. Shift adds, Control removes"),
            new("Move",    "Drag to move the texture of the selected surfaces. Control switches snapping on or off"),
            new("Rotate",  "Drag to rotate the texture of the selected surfaces. Control switches snapping on or off"),
            new("Scale",   "Drag to scale the texture of the selected surfaces. Control switches snapping on or off"),
            new("Connect", "Drag from one hotspot surface to another to connect or disconnect them. Click an edge to hide its border or bring it back")
        };

        internal static void ModeButtonsGUI()
        {
            Mode = (ChiselUVMode)GUILayout.Toolbar((int)Mode, kModeContents);
        }

        static MouseCursor CursorOf(ChiselUVMode mode, SelectionType selectionType)
        {
            switch (mode)
            {
                case ChiselUVMode.Move:    return MouseCursor.MoveArrow;
                case ChiselUVMode.Rotate:  return MouseCursor.RotateArrow;
                case ChiselUVMode.Scale:   return MouseCursor.ScaleArrow;
                case ChiselUVMode.Connect: return MouseCursor.Link;
            }
            switch (selectionType)
            {
                case SelectionType.Additive:    return MouseCursor.ArrowPlus;
                case SelectionType.Subtractive: return MouseCursor.ArrowMinus;
                default:                        return MouseCursor.Arrow;
            }
        }

        readonly static int kSurfaceEditModeHash = "SurfaceUVEditMode".GetHashCode();

        public override void OnSceneGUI(SceneView sceneView, Rect dragArea)
        {
            var defaultID = GUIUtility.GetControlID(kSurfaceEditModeHash, FocusType.Passive, dragArea);
            HandleUtility.AddDefaultControl(defaultID);

            var mode    = Mode;
            var repaint = false;
            switch (mode)
            {
                case ChiselUVMode.Select:  repaint = ChiselUVSelectTool .OnSceneGUI(dragArea); break;
                case ChiselUVMode.Move:    repaint = ChiselUVMoveTool   .OnSceneGUI(dragArea); break;
                case ChiselUVMode.Rotate:  repaint = ChiselUVRotateTool .OnSceneGUI(dragArea); break;
                case ChiselUVMode.Scale:   repaint = ChiselUVScaleTool  .OnSceneGUI(dragArea); break;
                case ChiselUVMode.Connect: repaint = ChiselUVConnectTool.OnSceneGUI(dragArea); break;
            }

            EditorGUIUtility.AddCursorRect(dragArea, CursorOf(mode, ChiselRectSelectionManager.GetCurrentSelectionType()));

            // Repaint the scene-views if we need to
            if (repaint &&
                // avoid infinite loop
                Event.current.type != EventType.Layout &&
                Event.current.type != EventType.Repaint)
                SceneView.RepaintAll();
        }
    }
}
