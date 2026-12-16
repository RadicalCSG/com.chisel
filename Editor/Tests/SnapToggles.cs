using System;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    /// <summary>Unity's snap toggles set for a test, with everything Chisel can snap to chosen; put back as they were
    /// when it is disposed</summary>
    sealed class SnapToggles : IDisposable
    {
        readonly bool         move, rotate, scale;
        readonly SnapSettings settings, mask;

        public SnapToggles(bool move, bool rotate, bool scale)
        {
            this.move   = EditorSnapSettings.snapEnabled;
            this.rotate = EditorSnapSettings.angleSnapEnabled;
            this.scale  = EditorSnapSettings.scaleSnapEnabled;
            settings    = Snapping.SnapSettings;
            mask        = Snapping.SnapMask;
            Set(move, rotate, scale);
            Snapping.SnapSettings = SnapSettings.All;
            Snapping.SnapMask     = SnapSettings.All;
        }

        public SnapToggles(bool all) : this(all, all, all) { }

        static void Set(bool move, bool rotate, bool scale)
        {
            EditorSnapSettings.snapEnabled      = move;
            EditorSnapSettings.angleSnapEnabled = rotate;
            EditorSnapSettings.scaleSnapEnabled = scale;
        }

        public void Dispose()
        {
            Set(move, rotate, scale);
            Snapping.SnapSettings = settings;
            Snapping.SnapMask     = mask;
        }
    }
}
