using System;
using System.IO;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>
    /// Until disposed, the Surface Browser's favorites, recently used and active material are kept in a file of the
    /// test's own, and Chisel's colors and the paint brush's settings under keys of the test's own, all starting with
    /// nothing set, and the project settings aren't written to their file. Project settings a test changes in memory it
    /// still puts back, before disposing this.
    /// </summary>
    sealed class TestPreferences : IDisposable
    {
        internal const string kStoragePath = "Library/ChiselTests/SurfaceBrowser.json";

        /// <summary>Items of assets that are there to remember (the package's own), as many as asked, sorted; an item of an
        /// asset that's gone is forgotten when read</summary>
        internal static string[] Items(int count)
        {
            var guids = AssetDatabase.FindAssets(string.Empty, new[] { "Packages/com.chisel" });
            Array.Sort(guids, StringComparer.Ordinal);
            NUnit.Framework.Assert.That(guids.Length, NUnit.Framework.Is.GreaterThanOrEqualTo(count), "the package's assets");
            return guids[..count];
        }

        public TestPreferences()
        {
            // EditorPrefs are shared by every project on the machine, which can be running tests too
            ChiselUserPrefs.TestPrefix = "Chisel.Tests." + ChiselSurfaceBrowserPrefs.ProjectName(Application.dataPath) + ".";
            ChiselSurfaceBrowserPrefs.TestStoragePath = kStoragePath;
            ChiselProjectSettings.instance.keepUnsaved = true;
            DeleteStored();
        }

        public void Dispose()
        {
            if (ChiselUserPrefs.TestPrefix == null)
                return;
            DeleteStored();
            ChiselUserPrefs.TestPrefix = null;
            ChiselSurfaceBrowserPrefs.TestStoragePath = null;
            ChiselSurfaceBrowserPrefs.ReadAgain();
            ChiselProjectSettings.instance.keepUnsaved = false;
            ChiselColorSetting.ReadAgain();
        }

        static void DeleteStored()
        {
            if (File.Exists(kStoragePath))
                File.Delete(kStoragePath);
            foreach (var key in ChiselSurfaceBrowserPrefs.PreferenceKeys)
                EditorPrefs.DeleteKey(key);
            ChiselSurfaceBrowserPrefs.ReadAgain();
            foreach (var key in ChiselPaintTool.kSettingsPrefs)
                EditorPrefs.DeleteKey(ChiselUserPrefs.Key(key));
            foreach (var setting in ChiselColors.All)
                setting.Reset();
        }
    }
}
