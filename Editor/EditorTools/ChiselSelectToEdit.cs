using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// Something just made (a placed generator, a drawn polygon decal) selected, then edited with the Edit Generator tool
    /// if it still is selected by then.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselSelectToEdit
    {
        static GameObject s_Made;

        internal static void Select(GameObject made)
        {
            s_Made = made;
            // the tool switches once Unity tells of the selection change, not before
            Selection.selectionChanged -= OnSelected;
            Selection.selectionChanged += OnSelected;
            Selection.activeGameObject = made;
        }

        static void OnSelected()
        {
            Selection.selectionChanged -= OnSelected;
            var made = s_Made;
            s_Made = null;
            if (made && Selection.activeGameObject == made)
                ToolManager.SetActiveTool(typeof(ChiselEditGeneratorTool));
        }
    }
}
