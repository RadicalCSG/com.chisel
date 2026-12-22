using System;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // Every material of the project for Chisel's material picker: listed once by path without loading them, then indexed
    // a batch at a time (whether each is a decal), and kept up as assets are imported, moved, deleted or changed
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselMaterialCatalog
    {
        static ChiselSurfaceBrowserModel s_Model;
        static string s_HiddenFoldersKey;

        internal static ChiselSurfaceBrowserModel Model
        {
            get
            {
                EnsureListed();
                return s_Model;
            }
        }

        /// <summary>Whether materials are waiting to be indexed</summary>
        internal static bool IsIndexing => Model.IsIndexing;

        /// <summary>Indexes materials until the time (in seconds) is up</summary>
        internal static void IndexSome(double seconds)
        {
            if (Model.IsIndexing)
                Model.IndexSome(seconds);
        }

        /// <summary>Indexes every material that's waiting, all at once</summary>
        internal static void IndexAll()
        {
            while (Model.IsIndexing)
                Model.IndexSome(double.MaxValue);
        }

        /// <summary>Lists every material again, as when first asked</summary>
        internal static void Reset()
        {
            ChiselSurfaceBrowserAssetChanges.Changed -= OnAssetsChanged;
            ObjectChangeEvents.changesPublished      -= OnChangesPublished;
            s_Model = null;
        }

        static void EnsureListed()
        {
            if (s_Model != null)
            {
                // hidden folders are changed in the project settings: every material is indexed again
                var key = HiddenFoldersKey();
                if (key != s_HiddenFoldersKey)
                {
                    s_HiddenFoldersKey = key;
                    s_Model.MarkAllStale();
                }
                return;
            }
            ChiselProjectSettingsEditor.EnsureDefaultHiddenFolders();
            s_HiddenFoldersKey = HiddenFoldersKey();
            s_Model = new ChiselSurfaceBrowserModel
            {
                isDecal = item => ChiselSurfaceBrowserDecals.IsDecal(AssetDatabase.LoadAssetAtPath<Material>(item.path)),
                recent  = () => ChiselSurfaceBrowserPrefs.Recent
            };
            s_Model.SetItems(ListAll(presets: false));
            ChiselSurfaceBrowserAssetChanges.Changed -= OnAssetsChanged;
            ChiselSurfaceBrowserAssetChanges.Changed += OnAssetsChanged;
            ObjectChangeEvents.changesPublished      -= OnChangesPublished;
            ObjectChangeEvents.changesPublished      += OnChangesPublished;
        }

        internal static string HiddenFoldersKey() { return string.Join("\n", ChiselProjectSettings.HiddenFolders); }

        /// <summary>The visible materials indexed, whose name matches the search, sorted by name: the decal materials, or
        /// all the others</summary>
        internal static List<ChiselSurfaceBrowserModel.Item> Applicable(string search, bool decals)
        {
            var model = Model;
            model.mode = decals ? ChiselSurfaceBrowserModel.Mode.Decals : ChiselSurfaceBrowserModel.Mode.Materials;
            var found = model.Filter(search, ChiselSurfaceBrowserModel.QuickAccess.All);
            found.RemoveAll(item => !IsApplicable(item, decals));
            return found;
        }

        /// <summary>Whether a material indexed is one a field for decals, or for surfaces, takes</summary>
        internal static bool IsApplicable(ChiselSurfaceBrowserModel.Item item, bool decals)
        {
            return item != null && item.known && !item.hidden && !item.preset && item.decal == decals;
        }

        #region Listing
        internal static bool IsMaterialPath(string path) { return path.EndsWith(".mat", StringComparison.OrdinalIgnoreCase); }

        internal static ChiselSurfaceBrowserModel.Item ItemAt(string path, string guid, bool preset)
        {
            return new ChiselSurfaceBrowserModel.Item { guid = guid, path = path, name = System.IO.Path.GetFileNameWithoutExtension(path), preset = preset };
        }

        /// <summary>Every material in the project, and with presets every generator material preset, by path</summary>
        internal static List<ChiselSurfaceBrowserModel.Item> ListAll(bool presets)
        {
            var items = new List<ChiselSurfaceBrowserModel.Item>();
            foreach (var guid in AssetDatabase.FindAssets("t:Material", new[] { "Assets", "Packages" }))
            {
                var path = AssetDatabase.GUIDToAssetPath(guid);
                if (IsMaterialPath(path))
                    items.Add(ItemAt(path, guid, preset: false));
            }
            if (presets)
            {
                foreach (var guid in AssetDatabase.FindAssets("t:" + nameof(ChiselGeneratorMaterialPreset), new[] { "Assets", "Packages" }))
                {
                    var path = AssetDatabase.GUIDToAssetPath(guid);
                    if (AssetDatabase.GetMainAssetTypeAtPath(path) == typeof(ChiselGeneratorMaterialPreset))
                        items.Add(ItemAt(path, guid, preset: true));
                }
            }
            return items;
        }

        /// <summary>Takes assets imported, deleted or moved into a model: only those are indexed again, and all of them
        /// when a shader changed, which can change what any material is. Whether anything changed</summary>
        internal static bool ApplyAssetChanges(ChiselSurfaceBrowserModel model, string[] imported, string[] deleted, string[] moved, bool presets)
        {
            var changed = false;
            foreach (var path in deleted)
            {
                foreach (var item in model.Items)
                {
                    if (item.path == path)
                    {
                        model.Remove(item.guid);
                        changed = true;
                        break;
                    }
                }
            }
            var all = false;
            foreach (var paths in new[] { imported, moved })
            {
                foreach (var path in paths)
                {
                    var type = AssetDatabase.GetMainAssetTypeAtPath(path);
                    if (type == typeof(Shader) || path.EndsWith(".shadergraph", StringComparison.OrdinalIgnoreCase))
                        all = true;
                    var isMaterial = type == typeof(Material) && IsMaterialPath(path);
                    var isPreset   = presets && type == typeof(ChiselGeneratorMaterialPreset);
                    if (!isMaterial && !isPreset)
                        continue;
                    if (!path.StartsWith("Assets/", StringComparison.Ordinal) && !path.StartsWith("Packages/", StringComparison.Ordinal))
                        continue;
                    model.AddOrUpdate(ItemAt(path, AssetDatabase.AssetPathToGUID(path), isPreset));
                    changed = true;
                }
            }
            if (all)
                model.MarkAllStale();
            return changed || all;
        }

        /// <summary>Marks the items of assets changed in the editor (their settings, their metadata) to be indexed again;
        /// whether any was</summary>
        internal static bool ApplyObjectChanges(ChiselSurfaceBrowserModel model, ref ObjectChangeEventStream stream)
        {
            var changed = false;
            for (int i = 0; i < stream.length; i++)
            {
                if (stream.GetEventType(i) != ObjectChangeKind.ChangeAssetObjectProperties)
                    continue;
                stream.GetChangeAssetObjectPropertiesEvent(i, out var change);
                var item = model.ItemOf(change.guid.ToString());
                if (item == null)
                    continue;
                model.MarkStale(item);
                changed = true;
            }
            return changed;
        }
        #endregion

        static void OnAssetsChanged(string[] imported, string[] deleted, string[] moved, string[] movedFrom)
        {
            if (s_Model != null)
                ApplyAssetChanges(s_Model, imported, deleted, moved, presets: false);
        }

        static void OnChangesPublished(ref ObjectChangeEventStream stream)
        {
            if (s_Model != null)
                ApplyObjectChanges(s_Model, ref stream);
        }
    }
}
