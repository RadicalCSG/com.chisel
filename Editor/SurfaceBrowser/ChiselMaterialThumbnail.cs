using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A material's thumbnail as the Surface Browser and the material picker draw it: a decal's image flat, a sheet (a
    // hotspot layout) its texture flat, any other material its preview
    static class ChiselMaterialThumbnail
    {
        internal static Texture PreviewOf(Material material, bool flat)
        {
            if (material == null)
                return null;
            var mainTexture = flat ? ChiselTextureScale.MainTextureOf(material) : null;
            if (mainTexture != null)
                return mainTexture;
            var preview = AssetPreview.GetAssetPreview(material);
            return preview != null ? preview : AssetPreview.GetMiniThumbnail(material);
        }

        // hotspot and decal materials are sheets: shown flat
        internal static bool IsSheet(Material material)
        {
            var metadata = material != null ? material.GetMetadataOfType<ChiselSurfaceMetadata>() : null;
            return metadata != null && (metadata.hotspotLayout != null || metadata.decalDefaults.isDecal);
        }

        /// <summary>Draws a material's thumbnail in rect; false while its preview is still loading, and the view should
        /// be painted again</summary>
        internal static bool Draw(Rect rect, Material material, Texture checker)
        {
            if (material == null)
                return true;
            if (ChiselSurfaceBrowserDecals.IsDecal(material))
            {
                DrawDecalImage(rect, material, 0, checker);     // flat: a decal draws nothing on a preview sphere
                return true;
            }
            var texture = PreviewOf(material, IsSheet(material));
            if (texture == null)
                return false;
            GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            return !AssetPreview.IsLoadingAssetPreview(material.GetEntityId());
        }

        /// <summary>A decal's image flat, only its own tile (0 for the whole texture), at its aspect, over a checkerboard,
        /// fitted into rect</summary>
        internal static void DrawDecalImage(Rect rect, Material material, int tile, Texture checker)
        {
            var texture = ChiselSurfaceBrowserDecals.ImageTextureOf(material);
            var aspect  = ChiselDecalComponent.ImageAspectOf(material, tile);
            var fitted  = rect;
            if (aspect > rect.width / rect.height)
            {
                fitted.height = rect.width / aspect;
                fitted.y += (rect.height - fitted.height) / 2;
            } else
            {
                fitted.width = rect.height * aspect;
                fitted.x += (rect.width - fitted.width) / 2;
            }
            if (checker != null)
                GUI.DrawTextureWithTexCoords(fitted, checker, new Rect(0, 0, fitted.width / 16, fitted.height / 16));
            // tinted by the material's color; a material without a texture is its color
            var tint = ChiselSurfaceBrowserDecals.ColorOf(material);
            if (texture == null)
            {
                EditorGUI.DrawRect(fitted, tint);
                return;
            }
            var prev = GUI.color;
            GUI.color = prev * tint;
            GUI.DrawTextureWithTexCoords(fitted, texture, ChiselDecalComponent.ImageRectOf(material, tile), true);
            GUI.color = prev;
        }
    }
}
