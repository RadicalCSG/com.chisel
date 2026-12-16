using System;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEditor.Experimental;
using UnityEngine;

namespace Chisel.Editors
{
    // A material's thumbnail as the Surface Browser and the material picker draw it: a decal's image flat, a sheet (a
    // hotspot layout) its texture flat, any other material its preview
    static class ChiselMaterialThumbnail
    {
        /// <summary>Its thumbnail's texture: its last preview while a new one is rendered, Unity's icon for it when it has
        /// none yet</summary>
        internal static Texture PreviewOf(Material material, bool flat, ChiselKeptPreviews previews)
        {
            if (material == null)
                return null;
            var mainTexture = flat ? ChiselTextureScale.MainTextureOf(material) : null;
            if (mainTexture != null)
                return mainTexture;
            var preview = previews.Of(material);
            return preview != null ? preview : AssetPreview.GetMiniThumbnail(material);
        }

        /// <summary>Changes when a value of the material does, also one it has from its parents, saved or not</summary>
        internal static int VersionOf(Material material)
        {
            // a variant's own checksum leaves out what it has from its parent
            var version = 0;
            for (var current = material; current != null; current = current.parent)
                version = unchecked(version * 31 + current.ComputeCRC());
            return version;
        }

        // Unity keeps a saved material's preview as an asset made by an importer of its own
        static readonly Type kPreviewImporter = typeof(AssetDatabase).Assembly.GetType("UnityEditor.PreviewImporter");

        // refreshing for longer than this shows how far it is
        const double kShowProgressSeconds = 0.5;

        /// <summary>Makes the thumbnails of these materials anew, with what they use as it is on disk now. Changes not
        /// saved are kept and shown</summary>
        internal static void Refresh(IReadOnlyCollection<Material> materials)
        {
            AssetDatabase.Refresh();
            var paths = new List<string>(materials.Count);
            foreach (var material in materials)
            {
                if (material == null)
                    continue;
                // each change not saved has its preview rendered again
                if (EditorUtility.IsDirty(material))
                    EditorUtility.SetDirty(material);
                else if (AssetDatabase.GetAssetPath(material) is { Length: > 0 } path)
                    paths.Add(path);
            }
            RenderStoredPreviews(paths);
            // what shows a preview only takes the new one once its material is imported
            AssetDatabase.StartAssetEditing();
            try
            {
                foreach (var path in paths)
                    AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceUpdate);
            }
            finally { AssetDatabase.StopAssetEditing(); }
        }

        // importing a material that didn't change gives the preview kept of it, also when that went wrong
        static void RenderStoredPreviews(List<string> paths)
        {
            if (kPreviewImporter == null)
                return;
            var clock = System.Diagnostics.Stopwatch.StartNew();
            try
            {
                for (int i = 0; i < paths.Count; i++)
                {
                    if (clock.Elapsed.TotalSeconds > kShowProgressSeconds &&
                        EditorUtility.DisplayCancelableProgressBar("Refreshing thumbnails", paths[i], i / (float)paths.Count))
                        break;
                    AssetDatabaseExperimental.ForceProduceArtifact(new ArtifactKey(AssetDatabase.GUIDFromAssetPath(paths[i]), kPreviewImporter));
                }
            }
            finally { EditorUtility.ClearProgressBar(); }
        }

        // hotspot and decal materials are sheets: shown flat
        internal static bool IsSheet(Material material)
        {
            var metadata = material != null ? material.GetMetadataOfType<ChiselSurfaceMetadata>() : null;
            return metadata != null && (metadata.hotspotLayout != null || metadata.decalDefaults.isDecal);
        }

        /// <summary>Draws a material's thumbnail in rect, its last one while a new one is made; to be called for the
        /// layout event too, where its preview is asked for. False while its preview is still loading, and the view should
        /// be painted again</summary>
        internal static bool Draw(Rect rect, Material material, Texture checker, ChiselKeptPreviews previews)
        {
            var type = Event.current.type;
            if (material == null || (type != EventType.Layout && type != EventType.Repaint))
                return true;
            if (type == EventType.Layout)
            {
                if (!ChiselSurfaceBrowserDecals.IsDecal(material) && (!IsSheet(material) || ChiselTextureScale.MainTextureOf(material) == null))
                    previews.Ask(material);
                return true;
            }
            if (ChiselSurfaceBrowserDecals.IsDecal(material))
            {
                DrawDecalImage(rect, material, 0, checker);     // flat: a decal draws nothing on a preview sphere
                return true;
            }
            var texture = PreviewOf(material, IsSheet(material), previews);
            if (texture == null)
                return false;
            GUI.DrawTexture(rect, texture, ScaleMode.ScaleToFit);
            return !previews.IsBehind && !AssetPreview.IsLoadingAssetPreview(material.GetEntityId());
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
