using UnityEditor;

namespace Chisel.Editors
{
    /// <summary>
    /// The base of every Chisel inspector: what it draws is read-only, under a message saying why, when one of the
    /// objects it shows is locked (<see cref="Chisel.Core.ChiselEditability"/>). Inspectors draw themselves in
    /// <see cref="OnChiselInspectorGUI"/>.
    /// </summary>
    public abstract class ChiselEditorBase : Editor
    {
        public sealed override void OnInspectorGUI()
        {
            using (new ChiselLockGUI.Scope(targets))
                OnChiselInspectorGUI();
        }

        /// <summary>The inspector, drawn read-only when its objects are locked; by default Unity's</summary>
        protected virtual void OnChiselInspectorGUI()
        {
            base.OnInspectorGUI();
        }
    }
}
