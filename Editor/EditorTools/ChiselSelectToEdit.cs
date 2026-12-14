using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// Something just made (a placed generator, a drawn polygon decal) selected, then edited with the Edit Generator tool.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselSelectToEdit
    {
        internal static void Select(GameObject made)
        {
            // the tool switches once Unity tells of the selection change, not before
            Selection.selectionChanged -= OnSelected;
            Selection.selectionChanged += OnSelected;
            Selection.activeGameObject = made;
        }

        static void OnSelected()
        {
            Selection.selectionChanged -= OnSelected;
            ToolManager.SetActiveTool(typeof(ChiselEditGeneratorTool));
        }
    }
}
