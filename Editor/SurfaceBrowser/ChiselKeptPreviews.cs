using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The previews a view draws, each kept until the next one of its material is there: Unity destroys a preview as soon
    // as its material changes, and has none until it has rendered it again. Unity can render it while being asked for it,
    // which loses the rest of what is being painted, so it is only asked while laying out, and what is kept is painted.
    // Holds copies of only what was drawn last
    sealed class ChiselKeptPreviews : IDisposable
    {
        struct Kept
        {
            public Texture2D copy;
            public EntityId  source;    // the preview it is a copy of
            public int       paint;     // when it was drawn last
        }

        readonly Dictionary<EntityId, Kept> kept = new();
        readonly List<EntityId> notDrawn = new();
        int paint;

        internal int Count => kept.Count;

        public ChiselKeptPreviews() { AssemblyReloadEvents.beforeAssemblyReload += Dispose; }

        public void Dispose()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= Dispose;
            foreach (var entry in kept.Values)
                UnityEngine.Object.DestroyImmediate(entry.copy);
            kept.Clear();
        }

        /// <summary>Gets the material's preview from Unity if it has a new one; not to be called while painting</summary>
        public void Ask(Material material)
        {
            var id      = material.GetEntityId();
            var preview = AssetPreview.GetAssetPreview(material);
            var known   = kept.TryGetValue(id, out var entry) && entry.copy != null;
            if (preview == null && !known)
                return;
            if (preview != null && (!known || entry.source != preview.GetEntityId()))
            {
                entry.copy   = CopyOf(preview, known ? entry.copy : null);
                entry.source = preview.GetEntityId();
            }
            entry.paint = paint;
            kept[id] = entry;
        }

        /// <summary>The material's preview as it was when last asked for, the one before while it is rendered again; null
        /// when it never had one</summary>
        public Texture Of(Material material)
        {
            var id = material.GetEntityId();
            if (!kept.TryGetValue(id, out var entry) || entry.copy == null)
                return null;
            entry.paint = paint;
            kept[id] = entry;
            return entry.copy;
        }

        /// <summary>All of a view was drawn: what it no longer shows is let go</summary>
        public void EndPaint()
        {
            foreach (var pair in kept)
            {
                if (pair.Value.paint != paint)
                    notDrawn.Add(pair.Key);
            }
            foreach (var id in notDrawn)
            {
                UnityEngine.Object.DestroyImmediate(kept[id].copy);
                kept.Remove(id);
            }
            notDrawn.Clear();
            paint++;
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
                    name      = "Chisel kept preview",
                    hideFlags = HideFlags.HideAndDontSave
                };
                reuse.Apply(false, true);
            }
            Graphics.CopyTexture(preview, reuse);
            return reuse;
        }
    }
}
