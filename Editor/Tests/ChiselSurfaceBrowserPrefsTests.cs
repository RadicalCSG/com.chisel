using System.IO;
using NUnit.Framework;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselSurfaceBrowserPrefsTests
    {
        TestPreferences preferences;
        // items of materials that are there: one of a deleted material is forgotten when read
        string favoriteA, favoriteB, recentA, recentB;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            var items = TestPreferences.Items(4);
            (favoriteA, favoriteB, recentA, recentB) = (items[0], items[1], items[2], items[3]);
        }

        [TearDown]
        public void TearDown()
        {
            preferences?.Dispose();
        }

        // string.GetHashCode differs between runs of the editor on CoreCLR: what tests store is kept under keys of the
        // project's, the same in every run
        [Test]
        public void AProject_IsKnownByTheSameNameInEveryRunOfTheEditor()
        {
            Assert.That(ChiselSurfaceBrowserPrefs.ProjectName("C:/Projects/My Game/Assets"), Is.EqualTo("7414f792ef5ef0e85f029724b2c2ddeb"));
        }

        // Kept per user in the project, where source control doesn't take it: Unity's UserSettings folder
        [Test]
        public void TheFavoritesAndRecentlyUsed_AreKeptInTheProjectsUserSettings()
        {
            Assert.That(ChiselSurfaceBrowserPrefs.kStoragePath, Does.StartWith("UserSettings/"));

            ChiselSurfaceBrowserPrefs.SetFavorite(favoriteA, true);
            ChiselSurfaceBrowserPrefs.MarkUsed(recentA);
            ChiselSurfaceBrowserPrefs.MarkUsed(recentB);

            ChiselSurfaceBrowserPrefs.ReadAgain();
            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { favoriteA }));
            Assert.That(ChiselSurfaceBrowserPrefs.Recent, Is.EqualTo(new[] { recentB, recentA }));
            Assert.That(File.Exists(ChiselSurfaceBrowserPrefs.StoragePath), Is.True);
        }

        [Test]
        public void WhatThePreferencesHeld_IsMovedToTheFile_Once()
        {
            var keys = ChiselSurfaceBrowserPrefs.PreferenceKeys;
            EditorPrefs.SetString(keys[0], favoriteA + ";" + favoriteB);
            EditorPrefs.SetString(keys[1], recentA);

            ChiselSurfaceBrowserPrefs.ReadAgain();

            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { favoriteA, favoriteB }));
            Assert.That(ChiselSurfaceBrowserPrefs.Recent, Is.EqualTo(new[] { recentA }));
            Assert.That(File.Exists(ChiselSurfaceBrowserPrefs.StoragePath), Is.True);
            foreach (var key in keys)
                Assert.That(EditorPrefs.HasKey(key), Is.False, key);
        }

        [Test]
        public void WhatTheFileHolds_IsKeptOverThePreferences()
        {
            ChiselSurfaceBrowserPrefs.SetFavorite(favoriteA, true);
            EditorPrefs.SetString(ChiselSurfaceBrowserPrefs.PreferenceKeys[0], favoriteB);

            ChiselSurfaceBrowserPrefs.ReadAgain();

            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { favoriteA }));
            Assert.That(EditorPrefs.HasKey(ChiselSurfaceBrowserPrefs.PreferenceKeys[0]), Is.False);
        }

        // a file that can't be read is the same as none: nothing is remembered, and it is written again
        [Test]
        public void ABrokenFile_RemembersNothing()
        {
            Directory.CreateDirectory(Path.GetDirectoryName(ChiselSurfaceBrowserPrefs.StoragePath));
            File.WriteAllText(ChiselSurfaceBrowserPrefs.StoragePath, "{ not json");
            ChiselSurfaceBrowserPrefs.ReadAgain();

            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.Empty);
            ChiselSurfaceBrowserPrefs.MarkUsed(recentA);
            ChiselSurfaceBrowserPrefs.ReadAgain();
            Assert.That(ChiselSurfaceBrowserPrefs.Recent, Is.EqualTo(new[] { recentA }));
        }
    }
}
