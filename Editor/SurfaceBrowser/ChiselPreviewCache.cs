using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The previews a view draws, each kept until the next one of its material is there: Unity destroys a preview as soon
    // as its material changes, and has none until it has rendered it again. Unity can render it while being asked for it,
    // which loses the rest of what is being painted, so it is only asked while laying out, and what is kept is painted.
    // Unity doesn't make a variant's preview again for changes to its parent that aren't saved, so those are rendered here.
    // Holds copies of only what was drawn last
    sealed class ChiselPreviewCache : IDisposable
    {
        const string kName = "Chisel cached preview";

        struct Entry
        {
            public Texture2D copy;
            public EntityId  source;    // Unity's preview when it was made
            public bool      rendered;  // rendered here, not a copy of Unity's
            public int       material;  // what the material was like when it was rendered here
            public int       paint;     // when it was drawn last
        }

        readonly Dictionary<EntityId, Entry> entries = new();
        readonly List<EntityId> notDrawn = new();
        int paint;

        // how long one paint may spend on rendering previews; the others wait for the next
        const double kRenderSeconds = 0.008;
        const int    kRenderSize    = 128;
        double renderedSeconds;

        internal int Count => entries.Count;

        /// <summary>Whether a preview couldn't be made yet, and the view should be painted again</summary>
        public bool IsBehind { get; private set; }

        public ChiselPreviewCache() { AssemblyReloadEvents.beforeAssemblyReload += Dispose; }

        public void Dispose()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            foreach (var entry in entries.Values)
                UnityEngine.Object.DestroyImmediate(entry.copy);
            entries.Clear();
        }

        /// <summary>Gets the material's preview from Unity if it has a new one; not to be called while painting</summary>
        public void Ask(Material material)
        {
            var id      = material.GetEntityId();
            var preview = AssetPreview.GetAssetPreview(material);
            var known   = entries.TryGetValue(id, out var entry) && entry.copy != null;
            var source  = preview != null ? preview.GetEntityId() : default;
            if (HasUnsavedParent(material))
            {
                var current = ChiselMaterialThumbnail.VersionOf(material);
                if ((!known || !entry.rendered || entry.material != current) && Render(material) is { } texture)
                {
                    if (known)
                        UnityEngine.Object.DestroyImmediate(entry.copy);
                    entry = new Entry { copy = texture, source = source, rendered = true, material = current };
                    known = true;
                }
                else if (!known && preview != null)
                {
                    // rather than none
                    entry.copy   = CopyOf(preview, null);
                    entry.source = source;
                    known = true;
                }
            }
            else if (preview != null && known && entry.rendered && entry.source == source && entry.material == ChiselMaterialThumbnail.VersionOf(material))
            {
                // its parent was saved, and Unity still has the preview from before
            }
            else if (preview != null && (!known || entry.rendered || entry.source != source))
            {
                entry.copy     = CopyOf(preview, known ? entry.copy : null);
                entry.source   = source;
                entry.rendered = false;
                known = true;
            }
            if (!known)
                return;
            entry.paint = paint;
            entries[id] = entry;
        }

        /// <summary>The material's preview as it was when last asked for, the one before while it is rendered again; null
        /// when it never had one</summary>
        public Texture Of(Material material)
        {
            var id = material.GetEntityId();
            if (!entries.TryGetValue(id, out var entry) || entry.copy == null)
                return null;
            entry.paint = paint;
            entries[id] = entry;
            return entry.copy;
        }

        /// <summary>All of a view was drawn: what it no longer shows is let go</summary>
        public void EndPaint()
        {
            foreach (var pair in entries)
            {
                if (pair.Value.paint != paint)
                    notDrawn.Add(pair.Key);
            }
            foreach (var id in notDrawn)
            {
                UnityEngine.Object.DestroyImmediate(entries[id].copy);
                entries.Remove(id);
            }
            notDrawn.Clear();
            paint++;
            renderedSeconds = 0;
            IsBehind = false;
        }

        static bool HasUnsavedParent(Material material)
        {
            for (var parent = material.parent; parent != null; parent = parent.parent)
            {
                if (EditorUtility.IsDirty(parent))
                    return true;
            }
            return false;
        }

        // null when this paint has spent its time, or the material has no preview
        Texture2D Render(Material material)
        {
            if (renderedSeconds >= kRenderSeconds)
            {
                IsBehind = true;
                return null;
            }
            var clock  = System.Diagnostics.Stopwatch.StartNew();
            // a copy: an editor can change the material it is made for
            var copy   = new Material(material) { hideFlags = HideFlags.HideAndDontSave };
            var editor = UnityEditor.Editor.CreateEditor(copy);
            try
            {
                var texture = editor.RenderStaticPreview(AssetDatabase.GetAssetPath(material), null, kRenderSize, kRenderSize);
                if (texture == null)
                    return null;
                texture.name      = kName;
                texture.hideFlags = HideFlags.HideAndDontSave;
                return texture;
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(editor);
                UnityEngine.Object.DestroyImmediate(copy);
                renderedSeconds += clock.Elapsed.TotalSeconds;
            }
        }

        // on the GPU only, in the texture it had before when that fits
        static Texture2D CopyOf(Texture2D preview, Texture2D reuse)
        {
            if (reuse != null && (reuse.width != preview.width || reuse.height != preview.height ||
                                  reuse.format != preview.format || reuse.mipmapCount != preview.mipmapCount))
            {
                UnityEngine.Object.DestroyImmediate(reuse);
                reuse = null;
            }
            if (reuse == null)
            {
                reuse = new Texture2D(preview.width, preview.height, preview.format, preview.mipmapCount > 1, !preview.isDataSRGB)
                {
                    name      = kName,
                    hideFlags = HideFlags.HideAndDontSave
                };
                reuse.Apply(false, true);
            }
            Graphics.CopyTexture(preview, reuse);
            return reuse;
        }
    }
}
