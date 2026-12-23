using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A shared shape or path by itself. One in a scene is changed there too, where its object is; locked, it is only drawn
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public abstract class ChiselSharedDataEditor : ChiselEditorBase
    {
        static readonly ChiselEditorHandles s_Handles       = new();
        static readonly ChiselLockedHandles s_LockedHandles = new(s_Handles);

        protected override void OnChiselInspectorGUI()
        {
            if (target is IChiselSharedShape)
                ChiselSharedDataGUI.EditIn2D(targets);
            serializedObject.Update();
            var property = serializedObject.GetIterator();
            for (var enter = true; property.NextVisible(enter); enter = false)
            {
                if (property.name != "m_Script")
                    EditorGUILayout.PropertyField(property, true);
            }
            if (!serializedObject.hasModifiedProperties)
                return;

            // the generators using it change with it, so they are undone with it
            foreach (var shared in targets)
            {
                if (!ChiselSharedData.TryRecord(shared, null, EditName(shared)))
                {
                    serializedObject.Update();
                    return;
                }
            }
            ChiselEditability.TryApply(serializedObject);
        }

        /// <summary>The undo step's name for an edit of it in the inspector: what was edited, as the user knows it</summary>
        internal static string EditName(Object shared) => shared is IChiselSharedPath ? "Edit Path" : "Edit 2D Shape";

        protected virtual void OnEdit(IChiselHandles handles) { }

        protected void EditInScene()
        {
            if (target is not Component component)
                return;
            using (new Handles.DrawingScope(SceneHandles.HandleColor, component.transform.localToWorldMatrix))
            {
                s_Handles.StartShared(component, SceneView.currentDrawingSceneView);
                try { OnEdit(ChiselEditability.IsLocked(component) ? s_LockedHandles : s_Handles); }
                finally { s_Handles.End(); }
            }
        }
    }

    [CustomEditor(typeof(ChiselShapeAsset)), CanEditMultipleObjects]
    public sealed class ChiselShapeAssetEditor : ChiselSharedDataEditor { }

    [CustomEditor(typeof(ChiselPathAsset)), CanEditMultipleObjects]
    public sealed class ChiselPathAssetEditor : ChiselSharedDataEditor { }

    [CustomEditor(typeof(ChiselShapeComponent)), CanEditMultipleObjects]
    public sealed class ChiselShapeComponentEditor : ChiselSharedDataEditor
    {
        void OnSceneGUI() { EditInScene(); }

        protected override void OnEdit(IChiselHandles handles)
        {
            var shared = (ChiselShapeComponent)target;
            var shape  = shared.Shape;
            if (handles.DoShapeHandle(ref shape))
                shared.Shape = shape;
            else if (handles.disabled)
                handles.RenderShape(shape, 0);
        }
    }

    [CustomEditor(typeof(ChiselPathComponent)), CanEditMultipleObjects]
    public sealed class ChiselPathComponentEditor : ChiselSharedDataEditor
    {
        void OnSceneGUI() { EditInScene(); }

        protected override void OnEdit(IChiselHandles handles)
        {
            var shared = (ChiselPathComponent)target;
            var path   = shared.Path;
            if (handles.DoPathHandle(ref path))
                shared.Path = path;
        }
    }
}
