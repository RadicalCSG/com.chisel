using System;
using System.Collections.Generic;
using System.IO;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // What the surface tools remember for this user in this project: favorite and recently used materials and decal
    // images, and the active material. An item is an asset's GUID, and for a decal image of a sheet its tile ("guid:tile").
    // Kept in the project's UserSettings folder, which is the user's own and not put in source control
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public static class ChiselSurfaceBrowserPrefs
    {
        public const int kMaxRecent = 20;

        internal const string kStoragePath = "UserSettings/Chisel/SurfaceBrowser.json";

        /// <summary>Where they're kept while a test runs, null otherwise</summary>
        internal static string TestStoragePath { get; set; }

        internal static string StoragePath => TestStoragePath ?? kStoragePath;

        [Serializable]
        sealed class Stored
        {
            public List<string> favorites = new();
            public List<string> recent    = new();
            public string       activeMaterial = string.Empty;
        }

        static Stored s_Stored;
        static string s_StoredPath;
        static readonly HashSet<string> s_FavoriteSet = new();

        /// <summary>Changes when the favorites or the recently used change</summary>
        public static int Version { get; private set; }

        // per project, as preferences are shared by every project on the machine. Not string.GetHashCode, which
        // differs between runs of the editor on CoreCLR
        internal static string ProjectName(string dataPath) { return Hash128.Compute(dataPath).ToString(); }

        #region Kept in the editor's preferences before
        const string kFavoritesKey = "Chisel.SurfaceBrowser.Favorites";
        const string kRecentKey    = "Chisel.SurfaceBrowser.Recent";
        const string kActiveKey    = "Chisel.SurfaceBrowser.ActiveMaterial";

        static string PreferenceKey(string name) => ChiselUserPrefs.Key(name + "." + ProjectName(Application.dataPath));
        // before that, with string.GetHashCode: the same in every run only on Mono
        static string OldPreferenceKey(string name) => ChiselUserPrefs.Key(name + "." + Application.dataPath.GetHashCode().ToString("x8"));

        /// <summary>The editor preferences they were kept in: favorites, recent, active, then the same under the older
        /// keys</summary>
        internal static string[] PreferenceKeys => new[]
        {
            PreferenceKey(kFavoritesKey),    PreferenceKey(kRecentKey),    PreferenceKey(kActiveKey),
            OldPreferenceKey(kFavoritesKey), OldPreferenceKey(kRecentKey), OldPreferenceKey(kActiveKey)
        };

        // what the editor preferences held, the newer keys first; the keys are removed
        static Stored TakeFromPreferences()
        {
            var keys = PreferenceKeys;
            Stored found = null;
            for (int i = 0; i < keys.Length; i++)
            {
                if (!EditorPrefs.HasKey(keys[i]))
                    continue;
                var value = EditorPrefs.GetString(keys[i]);
                EditorPrefs.DeleteKey(keys[i]);
                found ??= new Stored();
                switch (i % 3)
                {
                    case 0: if (found.favorites.Count == 0) found.favorites = Split(value); break;
                    case 1: if (found.recent.Count == 0)    found.recent    = Split(value); break;
                    case 2: if (string.IsNullOrEmpty(found.activeMaterial)) found.activeMaterial = value; break;
                }
            }
            return found;
        }

        static List<string> Split(string value) => new(value.Split(new[] { ';' }, StringSplitOptions.RemoveEmptyEntries));
        #endregion

        static Stored Current
        {
            get
            {
                if (s_Stored == null || s_StoredPath != StoragePath)
                    Read();
                return s_Stored;
            }
        }

        static void Read()
        {
            s_StoredPath = StoragePath;
            s_Stored = null;
            if (File.Exists(s_StoredPath))
            {
                try { s_Stored = JsonUtility.FromJson<Stored>(File.ReadAllText(s_StoredPath)); }
                catch (ArgumentException) { s_Stored = null; }
                catch (IOException) { s_Stored = null; }
            }
            // the file wins over what the preferences still hold; those are taken out either way
            var fromPreferences = TakeFromPreferences();
            if (s_Stored == null && fromPreferences != null)
            {
                s_Stored = fromPreferences;
                Write();
            }
            s_Stored ??= new Stored();
            s_Stored.favorites ??= new List<string>();
            s_Stored.recent    ??= new List<string>();
            s_Stored.activeMaterial ??= string.Empty;
            s_FavoriteSet.Clear();
            s_FavoriteSet.UnionWith(s_Stored.favorites);
            Version++;
        }

        static void Write()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(s_StoredPath));
            File.WriteAllText(s_StoredPath, JsonUtility.ToJson(s_Stored, true));
            Version++;
        }

        /// <summary>Reads the file again, as when the editor starts</summary>
        internal static void ReadAgain() { s_Stored = null; }

        public static string ItemOf(UnityEngine.Object asset, int tile = 0)
        {
            if (asset == null || !AssetDatabase.TryGetGUIDAndLocalFileIdentifier(asset, out string guid, out long _))
                return null;
            return tile != 0 ? guid + ":" + tile : guid;
        }

        #region Items of deleted assets
        // An item's asset is looked up when the item is read: an item whose asset is gone is forgotten then. Not while the
        // asset database is still importing, when assets that are there may not be known yet
        static bool CanRemoveDeleted => !EditorApplication.isUpdating;

        internal static bool Exists(string item)
        {
            var colon = item.IndexOf(':');
            var path = AssetDatabase.GUIDToAssetPath(colon < 0 ? item : item.Substring(0, colon));
            return !string.IsNullOrEmpty(path) && AssetDatabase.GetMainAssetTypeAtPath(path) != null;
        }

        // removes the items whose asset is gone; whether any was
        static bool RemoveDeleted(List<string> items)
        {
            if (!CanRemoveDeleted)
                return false;
            var removed = items.RemoveAll(item => !Exists(item));
            return removed > 0;
        }

        static void RemoveDeleted()
        {
            var stored = Current;
            var changed = RemoveDeleted(stored.recent);
            if (RemoveDeleted(stored.favorites))
            {
                s_FavoriteSet.Clear();
                s_FavoriteSet.UnionWith(stored.favorites);
                changed = true;
            }
            if (changed)
                Write();
        }
        #endregion

        public static IReadOnlyList<string> Favorites
        {
            get
            {
                RemoveDeleted();
                return Current.favorites;
            }
        }

        public static bool IsFavorite(string item)
        {
            if (string.IsNullOrEmpty(item))
                return false;
            _ = Current;    // read, with the set of favorites
            if (!s_FavoriteSet.Contains(item))
                return false;
            if (!CanRemoveDeleted || Exists(item))
                return true;
            RemoveDeleted();
            return false;
        }

        public static void SetFavorite(string item, bool favorite)
        {
            if (string.IsNullOrEmpty(item))
                return;
            var stored = Current;
            if (stored.favorites.Contains(item) == favorite)
                return;
            if (favorite) { stored.favorites.Add(item); s_FavoriteSet.Add(item); }
            else          { stored.favorites.Remove(item); s_FavoriteSet.Remove(item); }
            Write();
        }

        /// <summary>The most recently used first</summary>
        public static IReadOnlyList<string> Recent
        {
            get
            {
                RemoveDeleted();
                return Current.recent;
            }
        }

        /// <summary>Puts an item first in the recently used, keeping at most <see cref="kMaxRecent"/></summary>
        public static void MarkUsed(string item)
        {
            if (string.IsNullOrEmpty(item))
                return;
            var recent = Current.recent;
            if (recent.Count > 0 && recent[0] == item)
                return;
            recent.Remove(item);
            recent.Insert(0, item);
            if (recent.Count > kMaxRecent)
                recent.RemoveRange(kMaxRecent, recent.Count - kMaxRecent);
            Write();
        }

        /// <summary>The material last picked in the Surface Browser, which new brushes get; none once deselected</summary>
        public static Material ActiveMaterial
        {
            get
            {
                var guid = Current.activeMaterial;
                if (string.IsNullOrEmpty(guid))
                    return null;
                var material = AssetDatabase.LoadAssetAtPath<Material>(AssetDatabase.GUIDToAssetPath(guid));
                if (material == null && CanRemoveDeleted && !Exists(guid))
                {
                    Current.activeMaterial = string.Empty;
                    Write();
                }
                return material;
            }
            set
            {
                var guid = ItemOf(value) ?? string.Empty;
                if (Current.activeMaterial == guid)
                    return;
                Current.activeMaterial = guid;
                Write();
            }
        }
    }
}
