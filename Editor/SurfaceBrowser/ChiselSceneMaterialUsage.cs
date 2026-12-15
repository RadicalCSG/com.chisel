using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // How many surfaces of the open scenes use each material, and how many placed decals each decal image. Counted
    // again only when something in a scene that can change them has changed since, never on every repaint
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    [InitializeOnLoad]
    public static class ChiselSceneMaterialUsage
    {
        static readonly Dictionary<Material, int> s_Surfaces = new();
        // surfaces and decals by the material's GUID, so a list of assets can ask without loading them
        static readonly Dictionary<string, int> s_UsesByGuid = new();
        static readonly Dictionary<(Material, int), int> s_Decals = new();
        static bool s_Dirty = true;
        static int s_Version;

        /// <summary>Changes each time the counts are made again (counting them first when something changed)</summary>
        public static int Version
        {
            get
            {
                Recount();
                return s_Version;
            }
        }

        /// <summary>How many times the counts were made; for tests</summary>
        internal static int RecountCount { get; private set; }

        static ChiselSceneMaterialUsage()
        {
            ObjectChangeEvents.changesPublished -= OnChangesPublished;
            ObjectChangeEvents.changesPublished += OnChangesPublished;
            ChiselNodeHierarchyManager.NodeHierarchyModified -= SetDirty;
            ChiselNodeHierarchyManager.NodeHierarchyModified += SetDirty;
            Undo.undoRedoPerformed -= SetDirty;
            Undo.undoRedoPerformed += SetDirty;
            EditorApplication.hierarchyChanged -= SetDirty;
            EditorApplication.hierarchyChanged += SetDirty;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened -= OnSceneOpened;
            UnityEditor.SceneManagement.EditorSceneManager.sceneOpened += OnSceneOpened;
            // asked for while the scene is still coming back after a reload, nothing is counted; count again once settled
            EditorApplication.delayCall += SetDirty;
        }

        static void OnSceneOpened(UnityEngine.SceneManagement.Scene scene, UnityEditor.SceneManagement.OpenSceneMode mode) { SetDirty(); }

        static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (MayChangeUsage(ref stream))
                SetDirty();
        }

        /// <summary>Whether published changes can change the counts: moving, turning or scaling something can't</summary>
        internal static bool MayChangeUsage(ref ObjectChangeEventStream stream)
        {
            for (int i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.ChangeGameObjectOrComponentProperties)
                    return true;
                stream.GetChangeGameObjectOrComponentPropertiesEvent(i, out var change);
                if (Resources.EntityIdToObject(change.entityId) is not Transform)
                    return true;
            }
            return false;
        }

        /// <summary>Counts again the next time they're asked for</summary>
        public static void SetDirty() { s_Dirty = true; }

        /// <summary>The surfaces using a material: a surface without one uses the project's default</summary>
        public static int SurfacesUsing(Material material)
        {
            Recount();
            return material != null && s_Surfaces.TryGetValue(material, out var count) ? count : 0;
        }

        /// <summary>The surfaces and placed decals using the material with this GUID</summary>
        public static int UsesOf(string guid)
        {
            Recount();
            return guid != null && s_UsesByGuid.TryGetValue(guid, out var count) ? count : 0;
        }

        /// <summary>The placed decals showing an image: a tile of a material, or 0 for its whole texture</summary>
        public static int DecalsUsing(Material material, int tile)
        {
            Recount();
            return material != null && s_Decals.TryGetValue((material, tile), out var count) ? count : 0;
        }

        /// <summary>The placed decals with a material, whatever their image</summary>
        public static int DecalsUsing(Material material)
        {
            Recount();
            if (material == null)
                return 0;
            var count = 0;
            foreach (var pair in s_Decals)
            {
                if (pair.Key.Item1 == material)
                    count += pair.Value;
            }
            return count;
        }

        static void Recount()
        {
            if (!s_Dirty)
                return;
            s_Dirty = false;
            RecountCount++;
            s_Version++;
            s_Surfaces.Clear();
            s_UsesByGuid.Clear();
            s_Decals.Clear();

            foreach (var generator in Object.FindObjectsByType<ChiselGeneratorComponent>(FindObjectsInactive.Exclude))
            {
                if (EditorUtility.IsPersistent(generator))
                    continue;
                var surfaces = generator.SurfaceDefinition?.surfaces;
                if (surfaces == null)
                    continue;
                foreach (var surface in surfaces)
                {
                    if (surface == null)
                        continue;
                    var material = surface.RenderMaterial;
                    if (material == null)
                        continue;
                    s_Surfaces.TryGetValue(material, out var count);
                    s_Surfaces[material] = count + 1;
                }
            }
            foreach (var decal in Object.FindObjectsByType<ChiselDecalBaseComponent>(FindObjectsInactive.Exclude))
            {
                // a decal that is never saved (the preview while dragging) isn't placed
                if (EditorUtility.IsPersistent(decal) || decal.Material == null || (decal.gameObject.hideFlags & HideFlags.DontSave) != 0)
                    continue;
                var key = (decal.Material, decal is ChiselDecalComponent boxDecal ? boxDecal.ImageTile : 0);
                s_Decals.TryGetValue(key, out var count);
                s_Decals[key] = count + 1;
            }

            foreach (var pair in s_Surfaces)
                AddUses(pair.Key, pair.Value);
            foreach (var pair in s_Decals)
                AddUses(pair.Key.Item1, pair.Value);
        }

        static void AddUses(Material material, int uses)
        {
            if (!AssetDatabase.TryGetGUIDAndLocalFileIdentifier(material, out string guid, out long _))
                return;
            s_UsesByGuid.TryGetValue(guid, out var count);
            s_UsesByGuid[guid] = count + uses;
        }
    }
}
