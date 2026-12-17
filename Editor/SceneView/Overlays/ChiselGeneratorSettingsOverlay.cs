using Chisel.Components;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEngine;

namespace Chisel.Editors
{
    // While a generator is edited in the scene view: its settings that have no handle there, and that it uses as it is now
    [Overlay(typeof(SceneView), kOverlayTitle)]
    [Icon(ChiselNodeComponent.kIconBasePath + "shape_edit" + ChiselNodeComponent.kIconExtension)]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselGeneratorSettingsOverlay : IMGUIOverlay, ITransientOverlay
    {
        const string kOverlayTitle = "Generator Settings";
        const float  kLabelWidth   = 135;
        // around the settings in the scene view: the overlay's own title and edges, and the toolbars it is between
        const float  kMargin       = 120;

        public bool visible => ChiselEditGeneratorTool.IsActive() && EditorInUse() != null;

        // Unity's editors of what is selected, the same ones that show the handles
        internal static ChiselNodeEditorBase EditorInUse()
        {
            foreach (var editor in ActiveEditorTracker.sharedTracker.activeEditors)
            {
                if (editor is ChiselNodeEditorBase { HasSceneSettings: true } generatorEditor)
                    return generatorEditor;
            }
            return null;
        }

        Vector2 scrollPosition;
        float   contentHeight;
        bool    scrolls;

        public override void OnGUI()
        {
            var editor = EditorInUse();
            if (editor == null)
                return;
            if (Event.current.type == EventType.Layout)
            {
                var title = "Edit " + ((ChiselNodeComponent)editor.target).ChiselNodeTypeName;
                if (displayName != title)
                    displayName = title;
            }

            // more settings than fit in the scene view are scrolled
            var available = containerWindow ? Mathf.Max(100, containerWindow.position.height - kMargin) : float.MaxValue;
            if (Event.current.type == EventType.Layout)
                scrolls = contentHeight > available;

            EditorGUILayout.GetControlRect(false, 0, ChiselPlacementOptionsOverlay.kMinWidthLayout);
            var labelWidth = EditorGUIUtility.labelWidth;
            if (scrolls)
                scrollPosition = EditorGUILayout.BeginScrollView(scrollPosition, GUILayout.Height(available));
            try
            {
                EditorGUIUtility.labelWidth = kLabelWidth;
                var area = EditorGUILayout.BeginVertical();
                editor.SceneSettingsGUI();
                EditorGUILayout.EndVertical();
                if (Event.current.type == EventType.Repaint)
                    contentHeight = area.height;
                // not when the GUI is left early (converting to brushes): its groups are gone then
                if (scrolls)
                    EditorGUILayout.EndScrollView();
            }
            finally
            {
                EditorGUIUtility.labelWidth = labelWidth;
            }
        }
    }
}
