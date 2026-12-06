using System.Collections.Generic;
using System.IO;
using System.Linq;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    public sealed class TestPreferencesTests
    {
        const string kFolder = "Assets/__TestPreferencesTests";

        static string[] StoredKeys()
        {
            return ChiselSurfaceBrowserPrefs.StorageKeys
                .Append(ChiselUserPrefs.Key(ChiselColors.SelectedOutline.Key))
                .Append(ChiselUserPrefs.Key(ChiselPaintTool.kSettingsPrefs[0])).ToArray();
        }

        static List<string> Stored(string[] keys) => keys.Select(key => EditorPrefs.HasKey(key) ? EditorPrefs.GetString(key) : null).ToList();

        static string SettingsFile() => File.Exists(ChiselProjectSettings.kSettingsFilePath) ? File.ReadAllText(ChiselProjectSettings.kSettingsFilePath) : null;

        [Test]
        public void WhatATestStores_LeavesTheUsersPreferencesAlone_AndIsRemoved()
        {
            var userKeys  = StoredKeys();
            var userPrefs = Stored(userKeys);
            var userColor = ChiselColors.SelectedOutline.Value;
            var favorites = ChiselSurfaceBrowserPrefs.Favorites.ToArray();
            string[] testKeys;
            using (new TestPreferences())
            {
                testKeys = StoredKeys();
                Assert.That(testKeys.Intersect(userKeys), Is.Empty, "a test's key is the user's");
                Assert.That(ChiselColors.SelectedOutline.IsSet, Is.False, "starts with a color set");
                Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.Empty);

                ChiselColors.SelectedOutline.Value = new Color(0.1f, 0.2f, 0.3f, 0.4f);
                ChiselSurfaceBrowserPrefs.SetFavorite("favorite", true);
                ChiselSurfaceBrowserPrefs.MarkUsed("used");
                ChiselSurfaceBrowserPrefs.ActiveMaterial = ChiselProjectSettings.DefaultWallMaterial;
                ChiselPaintTool.SaveSettings();

                Assert.That(Stored(userKeys), Is.EqualTo(userPrefs), "while the test runs");
            }
            Assert.That(Stored(userKeys), Is.EqualTo(userPrefs), "afterwards");
            Assert.That(ChiselColors.SelectedOutline.Value, Is.EqualTo(userColor));
            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(favorites));
            Assert.That(testKeys.Where(EditorPrefs.HasKey), Is.Empty, "left behind");
        }

        [Test]
        public void ChangingTheProjectSettings_LeavesTheirFileAlone()
        {
            var before = SettingsFile();
            using (new TestPreferences())
            {
                Assert.That(ChiselProjectSettings.HideFolder(kFolder), Is.True);
                var during = SettingsFile();
                ChiselProjectSettings.UnhideFolder(kFolder);
                Assert.That(during, Is.EqualTo(before));
            }
            Assert.That(ChiselProjectSettings.instance.keepUnsaved, Is.False, "saved again afterwards");
        }
    }
}
