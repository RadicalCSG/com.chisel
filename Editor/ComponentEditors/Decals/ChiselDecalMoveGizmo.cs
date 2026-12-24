using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>
    /// The move gizmo on a selected decal, as on a generator: with the Move tool it always has one, while editing (the
    /// Edit Generator tool) only when the Chisel View Options move gizmo toggle says so (<see cref="ChiselEditorSettings.ShowMoveGizmo"/>).
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselDecalMoveGizmo
    {
        const string kUndoName = "Move Decal";

        // Unity's move handle was hidden here, so it is shown here again
        static bool s_HidTools;

        /// <summary>Whether a decal has a move gizmo, with the tool in use and editing or not</summary>
        internal static bool Shown(Tool tool, bool editing) => editing ? ChiselEditorSettings.ShowMoveGizmo : tool == Tool.Move;

        /// <summary>While editing, the move gizmo of a decal without handles of its own, as the toggle says; with the
        /// Move tool Unity draws its own</summary>
        internal static void DrawWhileEditing(Transform transform)
        {
            if (!ChiselEditGeneratorTool.IsActive() || !Shown(Tools.current, editing: true))
                return;
            using (new Handles.DrawingScope(transform.localToWorldMatrix))
                ChiselEditorHandles.MoveGizmo(transform, Vector3.zero, kUndoName);
        }

        /// <summary>Hides Unity's move handle, for a decal that draws its own; false shows it again</summary>
        internal static void HideUnityHandle(bool hide)
        {
            if (!hide)
            {
                RestoreUnityHandle();
                return;
            }
            if (Tools.hidden)
                return;
            Tools.hidden = true;
            s_HidTools = true;
        }

        /// <summary>Shows Unity's move handle again, when it was hidden here</summary>
        internal static void RestoreUnityHandle()
        {
            if (!s_HidTools)
                return;
            Tools.hidden = false;
            s_HidTools = false;
        }
    }
}
