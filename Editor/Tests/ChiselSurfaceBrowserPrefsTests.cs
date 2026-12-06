using NUnit.Framework;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselSurfaceBrowserPrefsTests
    {
        TestPreferences preferences;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
        }

        [TearDown]
        public void TearDown()
        {
            preferences?.Dispose();
        }

        // string.GetHashCode differs between runs of the editor on CoreCLR, which lost the active material, the
        // favorites and the recently used on every restart
        [Test]
        public void AProject_IsKnownByTheSameNameInEveryRunOfTheEditor()
        {
            Assert.That(ChiselSurfaceBrowserPrefs.ProjectName("C:/Projects/My Game/Assets"), Is.EqualTo("7414f792ef5ef0e85f029724b2c2ddeb"));
        }

        [Test]
        public void WhatWasStoredUnderTheOldKeys_IsMovedToTheNewOnes()
        {
            var oldKeys = ChiselSurfaceBrowserPrefs.OldKeys;
            EditorPrefs.SetString(oldKeys[0], "favorite-a;favorite-b");
            EditorPrefs.SetString(oldKeys[1], "recent-a");

            ChiselSurfaceBrowserPrefs.MoveOldKeys();

            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { "favorite-a", "favorite-b" }));
            Assert.That(ChiselSurfaceBrowserPrefs.Recent, Is.EqualTo(new[] { "recent-a" }));
            foreach (var oldKey in oldKeys)
                Assert.That(EditorPrefs.HasKey(oldKey), Is.False, oldKey);
        }

        [Test]
        public void WhatIsStoredUnderTheNewKeys_IsKeptOverTheOldOnes()
        {
            ChiselSurfaceBrowserPrefs.SetFavorite("favorite-new", true);
            EditorPrefs.SetString(ChiselSurfaceBrowserPrefs.OldKeys[0], "favorite-old");

            ChiselSurfaceBrowserPrefs.MoveOldKeys();

            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { "favorite-new" }));
            Assert.That(EditorPrefs.HasKey(ChiselSurfaceBrowserPrefs.OldKeys[0]), Is.False);
        }
    }
}
