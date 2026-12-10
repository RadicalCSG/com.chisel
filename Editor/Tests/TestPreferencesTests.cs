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
            return ChiselSurfaceBrowserPrefs.PreferenceKeys
                .Append(ChiselUserPrefs.Key(ChiselColors.SelectedOutline.Key))
                .Append(ChiselUserPrefs.Key(ChiselPaintTool.kSettingsPrefs[0])).ToArray();
        }

        static List<string> Stored(string[] keys) => keys.Select(key => EditorPrefs.HasKey(key) ? EditorPrefs.GetString(key) : null).ToList();

        static string FileText(string path) => File.Exists(path) ? File.ReadAllText(path) : null;

        static string SettingsFile() => FileText(ChiselProjectSettings.kSettingsFilePath);

        [Test]
        public void WhatATestStores_LeavesTheUsersPreferencesAlone_AndIsRemoved()
        {
            // read first: the first read moves what the preferences held into the file
            var favorites = ChiselSurfaceBrowserPrefs.Favorites.ToArray();
            var userKeys  = StoredKeys();
            var userPrefs = Stored(userKeys);
            var userColor = ChiselColors.SelectedOutline.Value;
            var userFile  = FileText(ChiselSurfaceBrowserPrefs.kStoragePath);
            string[] testKeys;
            using (new TestPreferences())
            {
                testKeys = StoredKeys();
                Assert.That(testKeys.Intersect(userKeys), Is.Empty, "a test's key is the user's");
                Assert.That(ChiselSurfaceBrowserPrefs.StoragePath, Is.Not.EqualTo(ChiselSurfaceBrowserPrefs.kStoragePath), "a test's file is the user's");
                Assert.That(ChiselColors.SelectedOutline.IsSet, Is.False, "starts with a color set");
                Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.Empty);

                ChiselColors.SelectedOutline.Value = new Color(0.1f, 0.2f, 0.3f, 0.4f);
                ChiselSurfaceBrowserPrefs.SetFavorite("favorite", true);
                ChiselSurfaceBrowserPrefs.MarkUsed("used");
                ChiselSurfaceBrowserPrefs.ActiveMaterial = ChiselProjectSettings.DefaultWallMaterial;
                ChiselPaintTool.SaveSettings();

                Assert.That(Stored(userKeys), Is.EqualTo(userPrefs), "while the test runs");
                Assert.That(FileText(ChiselSurfaceBrowserPrefs.kStoragePath), Is.EqualTo(userFile), "the user's file while the test runs");
            }
            Assert.That(Stored(userKeys), Is.EqualTo(userPrefs), "afterwards");
            Assert.That(FileText(ChiselSurfaceBrowserPrefs.kStoragePath), Is.EqualTo(userFile), "the user's file afterwards");
            Assert.That(ChiselColors.SelectedOutline.Value, Is.EqualTo(userColor));
            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(favorites));
            Assert.That(testKeys.Where(EditorPrefs.HasKey), Is.Empty, "left behind");
            Assert.That(File.Exists(TestPreferences.kStoragePath), Is.False, "the test's file left behind");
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
