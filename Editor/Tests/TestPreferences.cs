using System;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>
    /// Until disposed, the Surface Browser's favorites, recently used and active material, Chisel's colors and the paint
    /// brush's settings are kept under keys of the test's own, starting with nothing set, and the project settings
    /// aren't written to their file. Project settings a test changes in memory it still puts back, before disposing this.
    /// </summary>
    sealed class TestPreferences : IDisposable
    {
        public TestPreferences()
        {
            // the first use moves the user's old keys, which has to happen without the prefix
            _ = ChiselSurfaceBrowserPrefs.StorageKeys;

            // EditorPrefs are shared by every project on the machine, which can be running tests too
            ChiselUserPrefs.TestPrefix = "Chisel.Tests." + ChiselSurfaceBrowserPrefs.ProjectName(Application.dataPath) + ".";
            ChiselProjectSettings.instance.keepUnsaved = true;
            DeleteStored();
        }

        public void Dispose()
        {
            if (ChiselUserPrefs.TestPrefix == null)
                return;
            DeleteStored();
            ChiselUserPrefs.TestPrefix = null;
            ChiselProjectSettings.instance.keepUnsaved = false;
            ChiselColorSetting.ReadAgain();
        }

        static void DeleteStored()
        {
            foreach (var key in ChiselSurfaceBrowserPrefs.StorageKeys)
                EditorPrefs.DeleteKey(key);
            foreach (var key in ChiselPaintTool.kSettingsPrefs)
                EditorPrefs.DeleteKey(ChiselUserPrefs.Key(key));
            foreach (var setting in ChiselColors.All)
                setting.Reset();
        }
    }
}
