using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Match Surface: a brush drawn on a Chisel surface starts with that surface's material and UV scale, so it fits in
    // with what it is drawn on
    public static class ChiselMatchSurface
    {
        /// <summary>What every surface of a new generator starts with: with Match Surface on and drawn on a Chisel surface
        /// (beneath), that surface's material and UV scale; else the active material and the default UV scale</summary>
        public static void ApplyTo(ChiselGeneratorComponent generator, ChiselSurface beneath)
        {
            if (!generator)
                return;
            if (!ChiselEditorSettings.MatchSurface || beneath == null)
            {
                ChiselActiveMaterial.ApplyTo(generator);
                ChiselDefaultUVScale.ApplyTo(generator);
                return;
            }
            ChiselActiveMaterial.ApplyTo(generator, beneath.RenderMaterial);
            beneath.surfaceDetails.UV0.Decompose(out _, out _, out var scale);
            ChiselDefaultUVScale.ApplyTo(generator, scale);
        }

        /// <summary>What a polygon decal drawn on a surface with this material gets: with Match Surface on, that material,
        /// so it can be extruded out of the surface it looks like; else the active material, the surface's when there is none</summary>
        public static Material DecalMaterial(Material surfaceMaterial)
        {
            if (ChiselEditorSettings.MatchSurface)
                return surfaceMaterial;
            var active = ChiselSurfaceBrowserPrefs.ActiveMaterial;
            return active != null ? active : surfaceMaterial;
        }

        /// <summary>The Match Surface toggle, its check box on the left; a change is saved at once</summary>
        public static void ToggleGUI(Rect rect, GUIContent content)
        {
            var matchSurface = EditorGUI.ToggleLeft(rect, content, ChiselEditorSettings.MatchSurface);
            if (matchSurface == ChiselEditorSettings.MatchSurface)
                return;
            ChiselEditorSettings.MatchSurface = matchSurface;
            ChiselEditorSettings.Save();
        }
    }
}
