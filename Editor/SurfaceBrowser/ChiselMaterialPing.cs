using System.Collections.Generic;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // What clicking a material does, wherever Chisel shows one: as in Unity's own material field
    static class ChiselMaterialPing
    {
        /// <summary>Clicked once: shows it in the Project window, and what is selected that uses it in the scene</summary>
        public static void Show(Material material)
        {
            if (material == null)
                return;
            EditorGUIUtility.PingObject(material);
            Outline(material);
        }

        /// <summary>Outlines what is selected that uses it in the scene, for a moment</summary>
        public static void Outline(Material material) => ChiselOutlineRenderer.PingSurfaces(SelectedSurfacesUsing(material));

        /// <summary>Clicked twice: opens it, which selects it</summary>
        public static void Open(Material material)
        {
            if (material != null)
                AssetDatabase.OpenAsset(material);
        }

        /// <summary>The surfaces that use a material, of the generators selected or in what is selected</summary>
        internal static HashSet<GeneratorSurface> SelectedSurfacesUsing(Material material)
        {
            var found = new HashSet<GeneratorSurface>();
            foreach (var gameObject in Selection.gameObjects)
            {
                foreach (var generator in gameObject.GetComponentsInChildren<ChiselGeneratorComponent>())
                {
                    var surfaces = generator.SurfaceDefinition?.surfaces;
                    if (surfaces == null)
                        continue;
                    for (int i = 0; i < surfaces.Length; i++)
                    {
                        if (surfaces[i] != null && surfaces[i].RenderMaterial == material)
                            found.Add(new GeneratorSurface(generator, i));
                    }
                }
            }
            return found;
        }
    }
}
