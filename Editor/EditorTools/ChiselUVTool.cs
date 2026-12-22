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
    [EditorTool("Chisel UV Tool", null, typeof(ChiselToolsContext), ChiselToolsContext.kUVToolPriority, null)]
    sealed class ChiselUVTool : ChiselEditToolBase
    {
        const string kToolName = "UV";
        public override string ToolName => kToolName;
        protected override string Description => "select surfaces, and move, rotate or scale their textures";

        public static bool IsActive() { return ToolManager.activeToolType == typeof(ChiselUVTool); }

        #region Keyboard Shortcut
        const string kEditModeShortcutName = kToolName + " Mode";
        internal const string kShortcutId = ChiselKeyboardDefaults.ShortCutEditModeBase + kEditModeShortcutName;
        [Shortcut(kShortcutId, ChiselKeyboardDefaults.SwitchToUVMode, displayName = kEditModeShortcutName)]
        public static void ActivateTool() { ToolManager.SetActiveTool<ChiselUVTool>(); }
        #endregion

        const string kModeKey = "Chisel.UVMode";

        // kept until the editor closes
        internal static ChiselUVMode Mode
        {
            get { return (ChiselUVMode)SessionState.GetInt(kModeKey, (int)ChiselUVMode.Select); }
            set
            {
                if (!ChiselSurfaceSelectionManager.HaveSelection)
                    value = ChiselUVMode.Select;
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

        // by ChiselUVMode
        internal static readonly (ChiselIcon icon, string name, string tooltip)[] kModes =
        {
            (ChiselIcon.UVSelect,  "Select",  "Click or drag a rectangle to select surfaces. Shift adds, Control removes"),
            (ChiselIcon.UVMove,    "Move",    "Drag to move the texture of the selected surfaces. Control switches snapping on or off"),
            (ChiselIcon.UVRotate,  "Rotate",  "Drag to rotate the texture of the selected surfaces. Control switches snapping on or off"),
            (ChiselIcon.UVScale,   "Scale",   "Drag to scale the texture of the selected surfaces. Control switches snapping on or off"),
            (ChiselIcon.UVConnect, "Connect", "Drag from one hotspot surface to another to connect or disconnect them. Click an edge to hide its border or bring it back")
        };
        static readonly string[]  kModeShortcutIds = { ChiselUVShortcuts.kSelectId, ChiselUVShortcuts.kMoveId, ChiselUVShortcuts.kRotateId, ChiselUVShortcuts.kScaleId, ChiselUVShortcuts.kConnectId };
        static readonly GUIContent[] s_ModeContents = { new(), new(), new(), new(), new() };
        const int kModeIconSize      = 16;
        const int kModeButtonPadding = 4;
        const int kModeButtonMargin  = 1;
        static GUIStyle s_ModeStyle;

        // The style of a mode's button, and its size: its icon's
        internal static (GUIStyle style, Vector2 size) ModeButton(GUIContent content)
        {
            var style = s_ModeStyle ??= ModeStyle();
            if (!content.image)
                return (style, style.CalcSize(content));
            var padding = new Vector2(style.padding.horizontal, style.padding.vertical);
            return (style, new Vector2(kModeIconSize, kModeIconSize) + padding);
        }

        static GUIStyle ModeStyle()
        {
            return new GUIStyle(EditorStyles.miniButton)
            {
                padding     = new RectOffset(kModeButtonPadding, kModeButtonPadding, kModeButtonPadding, kModeButtonPadding),
                margin      = new RectOffset(kModeButtonMargin, kModeButtonMargin, kModeButtonMargin, kModeButtonMargin),
                fixedWidth  = 0,
                fixedHeight = 0
            };
        }

        // A mode's button: its icon, or its name while that isn't there, and what it's for with the key for it
        internal static GUIContent ModeContent(ChiselUVMode mode, bool on)
        {
            var (icon, name, tooltip) = kModes[(int)mode];
            var content  = s_ModeContents[(int)mode];
            var image    = ChiselEditorResources.GetIconContent(icon, tooltip)[on ? 1 : 0].image;
            var shortcut = ShortcutManager.instance.GetShortcutBinding(kModeShortcutIds[(int)mode]).ToString();
            content.image   = image;
            content.text    = image ? null : name;
            content.tooltip = string.IsNullOrEmpty(shortcut) ? $"{name}: {tooltip}" : $"{name} ({shortcut}): {tooltip}";
            return content;
        }

        // With nothing selected the only mode is Select
        internal static void SelectWhenNothingIsSelected()
        {
            if (!ChiselSurfaceSelectionManager.HaveSelection)
                Mode = ChiselUVMode.Select;
        }

        internal static void ModeButtonsGUI()
        {
            SelectWhenNothingIsSelected();
            var chosen = Mode;
            using (new EditorGUILayout.HorizontalScope())
            {
                for (int i = 0; i < kModes.Length; i++)
                {
                    var mode    = (ChiselUVMode)i;
                    var content = ModeContent(mode, Mode == mode);
                    var (style, size) = ModeButton(content);
                    using (new EditorGUI.DisabledScope(mode != ChiselUVMode.Select && !ChiselSurfaceSelectionManager.HaveSelection))
                    {
                        if (GUILayout.Toggle(Mode == mode, content, style, GUILayout.Width(size.x), GUILayout.Height(size.y)) && Mode != mode)
                            chosen = mode;
                    }
                }
                GUILayout.FlexibleSpace();
            }
            Mode = chosen;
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

            SelectWhenNothingIsSelected();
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
