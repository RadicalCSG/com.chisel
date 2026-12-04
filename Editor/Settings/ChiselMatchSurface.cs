using Chisel.Components;
using Chisel.Core;

namespace Chisel.Editors
{
    // Match Surface: a brush drawn on a Chisel surface starts with that surface's material and UV scale, so it fits in
    // with what it is drawn on
    public static class ChiselMatchSurface
    {
        /// <summary>What every surface of a new generator starts with: with Match Surface on and drawn on a Chisel surface
        /// (beneath), that surface's material and UV scale; else the active material and the default UV scale</summary>
        public static void GiveTo(ChiselGeneratorComponent generator, ChiselSurface beneath)
        {
            if (!generator)
                return;
            if (!ChiselEditorSettings.MatchSurface || beneath == null)
            {
                ChiselActiveMaterial.GiveTo(generator);
                ChiselDefaultUVScale.GiveTo(generator);
                return;
            }
            ChiselActiveMaterial.GiveTo(generator, beneath.RenderMaterial);
            beneath.surfaceDetails.UV0.Decompose(out _, out _, out var scale);
            ChiselDefaultUVScale.GiveTo(generator, scale);
        }
    }
}
