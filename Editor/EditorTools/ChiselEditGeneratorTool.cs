using UnityEngine;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEditor.ShortcutManagement;
#if !UNITY_2020_2_OR_NEWER
using ToolManager = UnityEditor.EditorTools;
#endif

namespace Chisel.Editors
{
    [EditorTool("Chisel Edit Generator Tool", null, typeof(ChiselToolsContext), ChiselToolsContext.kEditGeneratorToolPriority, null)]
    class ChiselEditGeneratorTool : ChiselEditToolBase
    {
        const string kToolName = "Edit Generator";
        public override string ToolName => kToolName;
        protected override string Description => "drag the handles of the selected generators to change their shape";

        public static bool IsActive() { return ToolManager.activeToolType == typeof(ChiselEditGeneratorTool); }

        // a brush among the selection, which this tool edits
        internal static bool IsABrushSelected()
        {
            foreach (var gameObject in Selection.gameObjects)
            {
                if (gameObject.TryGetComponent<Chisel.Components.ChiselBrushComponent>(out _))
                    return true;
            }
            return false;
        }

        public override SnapSettings ToolUsedSnappingModes { get { return Chisel.Editors.SnapSettings.AllGeometry; } }


        #region Keyboard Shortcut
        const string kEditModeShotcutName = kToolName + " Mode";
        [Shortcut(ChiselKeyboardDefaults.ShortCutEditModeBase + kEditModeShotcutName, ChiselKeyboardDefaults.SwitchToShapeEditMode, displayName = kEditModeShotcutName)]
        public static void ActivateTool() { ToolManager.SetActiveTool<ChiselEditGeneratorTool>(); }
        #endregion

        public override void OnActivate()
        {
            base.OnActivate();
            ChiselOutlineRenderer.VisualizationMode = VisualizationMode.None;
        }

        // another tool, like move, shows every brush's outline; activating this one doesn't always undo that, so it's
        // kept hidden while this tool is used
        internal static void HideBrushOutlines()
        {
            if (ChiselOutlineRenderer.VisualizationMode != VisualizationMode.None)
                ChiselOutlineRenderer.VisualizationMode = VisualizationMode.None;
        }

        public override void OnSceneGUI(SceneView sceneView, Rect dragArea)
        {
            HideBrushOutlines();

            var evt = Event.current;
            switch (evt.type)
            {
                case EventType.KeyDown:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        if (GUIUtility.hotControl == 0)
                        {
                            evt.Use();
                            break;
                        }
                    }
                    break;
                }
                case EventType.KeyUp:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                    {
                        if (GUIUtility.hotControl == 0) 
                        {
                            Selection.activeTransform = null;
                            evt.Use();
                            GUIUtility.ExitGUI(); // avoids a nullreference exception in sceneview
                            break;
                        }
                    }
                    break;
                }
            }
        }
    }
}
