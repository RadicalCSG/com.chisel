using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselSurfaceBrowserDataTests
    {
        List<string> savedHidden;
        TestPreferences preferences;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            savedHidden = new List<string>(ChiselProjectSettings.HiddenFolders);
            foreach (var folder in savedHidden)
                ChiselProjectSettings.UnhideFolder(folder);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var folder in new List<string>(ChiselProjectSettings.HiddenFolders))
                ChiselProjectSettings.UnhideFolder(folder);
            foreach (var folder in savedHidden)
                ChiselProjectSettings.HideFolder(folder);
            preferences?.Dispose();
        }

        // A hidden folder hides everything under it; a folder hidden under it is then hidden through it, and only
        // unhiding the folder itself shows it again
        [Test]
        public void HidingAFolder_HidesEverythingUnderIt()
        {
            ChiselProjectSettings.HideFolder("Assets/Models/Characters");
            ChiselProjectSettings.HideFolder("Assets/Models/");

            Assert.That(ChiselProjectSettings.HiddenFolders, Is.EqualTo(new[] { "Assets/Models" }), "the one under it goes through it");
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Models/Characters/Guard.mat"), Is.True);
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Models"), Is.True);
            Assert.That(ChiselProjectSettings.IsHidden("Assets/ModelsOther/Rock.mat"), Is.False, "a folder whose name only starts the same");
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Materials/Rock.mat"), Is.False);

            Assert.That(ChiselProjectSettings.UnhideFolder("Assets/Models/Characters"), Is.False, "unhidden through its parent");
            Assert.That(ChiselProjectSettings.UnhideFolder("Assets/Models"), Is.True);
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Models/Characters/Guard.mat"), Is.False);
        }

        [Test]
        public void HidingAFolder_CanBeUndone()
        {
            ChiselProjectSettings.HideFolder("Assets/Particles");
            Undo.PerformUndo();
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Particles/Smoke.mat"), Is.False);
        }

        [Test]
        public void HidingSeveralFolders_IsOneUndo()
        {
            ChiselSurfaceBrowserWindow.HideFolders(new[] { "Assets/Particles", "Assets/Models" });
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Particles/Smoke.mat"), Is.True);
            Assert.That(ChiselProjectSettings.IsHidden("Assets/Models/Guard.mat"), Is.True);
            Undo.PerformUndo();
            Assert.That(ChiselProjectSettings.HiddenFolders, Is.Empty);
        }

        [Test]
        public void RecentlyUsed_KeepsTheLatestFirst_AndNoMoreThanItsLimit()
        {
            var items = TestPreferences.Items(ChiselSurfaceBrowserPrefs.kMaxRecent + 5);
            foreach (var item in items)
                ChiselSurfaceBrowserPrefs.MarkUsed(item);
            ChiselSurfaceBrowserPrefs.MarkUsed(items[3]);

            var recent = ChiselSurfaceBrowserPrefs.Recent;
            Assert.That(recent.Count, Is.EqualTo(ChiselSurfaceBrowserPrefs.kMaxRecent));
            Assert.That(recent[0], Is.EqualTo(items[3]), "used again: first, once");
            Assert.That(recent[1], Is.EqualTo(items[^1]));
            Assert.That(new HashSet<string>(recent).Count, Is.EqualTo(recent.Count));
        }

        // The scene's use of a material and of each decal image, counted once and again only after a change
        [Test]
        public void SceneUsage_IsCountedOnce_UntilSomethingChanges()
        {
            var created = new List<UnityEngine.Object>();
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                created.Add(material);

                var brushObject = new UnityEngine.GameObject("Brush");
                created.Add(brushObject);
                var brush = brushObject.AddComponent<Chisel.Components.ChiselBrushComponent>();
                var surfaces = brush.SurfaceDefinition?.surfaces;
                Assert.That(surfaces, Is.Not.Null.And.Not.Empty, "a new brush has surfaces");
                foreach (var surface in surfaces)
                    surface.RenderMaterial = material;

                for (int i = 0; i < 3; i++)
                {
                    var decalObject = new UnityEngine.GameObject("Decal");
                    created.Add(decalObject);
                    var decal = decalObject.AddComponent<Chisel.Components.ChiselDecalComponent>();
                    decal.Material  = material;
                    decal.ImageTile = i < 2 ? 1 : 0;
                }

                ChiselSceneMaterialUsage.SetDirty();
                Assert.That(ChiselSceneMaterialUsage.SurfacesUsing(material), Is.EqualTo(surfaces.Length));
                Assert.That(ChiselSceneMaterialUsage.DecalsUsing(material, 1), Is.EqualTo(2));
                Assert.That(ChiselSceneMaterialUsage.DecalsUsing(material, 0), Is.EqualTo(1));
                Assert.That(ChiselSceneMaterialUsage.DecalsUsing(material), Is.EqualTo(3));

                var counted = ChiselSceneMaterialUsage.RecountCount;
                ChiselSceneMaterialUsage.SurfacesUsing(material);
                ChiselSceneMaterialUsage.DecalsUsing(material, 1);
                Assert.That(ChiselSceneMaterialUsage.RecountCount, Is.EqualTo(counted), "asked again without a change: not counted again");

                UnityEngine.Object.DestroyImmediate(created[^1]);
                created.RemoveAt(created.Count - 1);
                ChiselSceneMaterialUsage.SetDirty();
                Assert.That(ChiselSceneMaterialUsage.DecalsUsing(material, 0), Is.EqualTo(0), "counted again after a change");
            }
            finally
            {
                for (int i = created.Count - 1; i >= 0; i--)
                {
                    if (created[i])
                        UnityEngine.Object.DestroyImmediate(created[i]);
                }
                ChiselSceneMaterialUsage.SetDirty();
            }
        }

        // A material the scene's decals use is in the scene, as one its surfaces use is
        [Test]
        public void ADecalsMaterial_IsUsedInTheScene()
        {
            const string kPath = "Assets/ChiselUsageTest.mat";
            var created = new List<UnityEngine.Object>();
            UnityEngine.GameObject New(string name) { var made = new UnityEngine.GameObject(name); created.Add(made); return made; }
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, kPath);
                var guid = AssetDatabase.AssetPathToGUID(kPath);
                ChiselSceneMaterialUsage.SetDirty();
                Assert.That(ChiselSceneMaterialUsage.UsesOf(guid), Is.EqualTo(0));

                for (int i = 0; i < 2; i++)
                {
                    var decal = New("Decal").AddComponent<Chisel.Components.ChiselDecalComponent>();
                    decal.Material  = material;
                    decal.ImageTile = i;
                }
                New("Polygon Decal").AddComponent<Chisel.Components.ChiselPolygonDecalComponent>().Material = material;
                ChiselSceneMaterialUsage.SetDirty();
                Assert.That(ChiselSceneMaterialUsage.UsesOf(guid), Is.EqualTo(3), "decals, whatever image they show");

                var surfaces = New("Brush").AddComponent<Chisel.Components.ChiselBrushComponent>().SurfaceDefinition.surfaces;
                foreach (var surface in surfaces)
                    surface.RenderMaterial = material;
                ChiselSceneMaterialUsage.SetDirty();
                Assert.That(ChiselSceneMaterialUsage.UsesOf(guid), Is.EqualTo(3 + surfaces.Length), "and surfaces");
            }
            finally
            {
                foreach (var made in created)
                    UnityEngine.Object.DestroyImmediate(made);
                AssetDatabase.DeleteAsset(kPath);
                ChiselSceneMaterialUsage.SetDirty();
            }
        }

        // Moving something can't change what the scene uses: the counts aren't made again on every frame of a drag.
        // Anything else, a brush's properties among it, can
        [Test]
        public void SceneUsage_IsNotCountedAgain_ForMoves()
        {
            var brushObject = new UnityEngine.GameObject("Brush");
            try
            {
                var brush = brushObject.AddComponent<Chisel.Components.ChiselBrushComponent>();
                var transformChange = new ChangeGameObjectOrComponentPropertiesEventArgs(brushObject.transform.GetEntityId(), brushObject.scene);
                var brushChange     = new ChangeGameObjectOrComponentPropertiesEventArgs(brush.GetEntityId(), brushObject.scene);
                var created         = new CreateGameObjectHierarchyEventArgs(brushObject.GetEntityId(), brushObject.scene);

                Assert.That(MayChangeUsage((ref ObjectChangeEventStream.Builder b) => { b.PushChangeGameObjectOrComponentPropertiesEvent(ref transformChange); b.PushChangeGameObjectOrComponentPropertiesEvent(ref transformChange); }),
                            Is.False, "moves");
                Assert.That(MayChangeUsage((ref ObjectChangeEventStream.Builder b) => { b.PushChangeGameObjectOrComponentPropertiesEvent(ref transformChange); b.PushChangeGameObjectOrComponentPropertiesEvent(ref brushChange); }),
                            Is.True, "a brush's properties");
                Assert.That(MayChangeUsage((ref ObjectChangeEventStream.Builder b) => b.PushCreateGameObjectHierarchyEvent(ref created)), Is.True, "something made");
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(brushObject);
                ChiselSceneMaterialUsage.SetDirty();
            }
        }

        delegate void PushChanges(ref ObjectChangeEventStream.Builder builder);

        static bool MayChangeUsage(PushChanges push)
        {
            var builder = new ObjectChangeEventStream.Builder(Unity.Collections.Allocator.Temp);
            try
            {
                push(ref builder);
                var stream = builder.ToStream(Unity.Collections.Allocator.Temp);
                try { return ChiselSceneMaterialUsage.MayChangeUsage(ref stream); }
                finally { stream.Dispose(); }
            }
            finally { builder.Dispose(); }
        }

        // Unity's undo doesn't cover labels; adding and removing them here can be undone and redone
        [Test]
        public void Labels_CanBeUndoneAndRedone()
        {
            const string kFolder = "Assets/ChiselLabelTests";
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", "ChiselLabelTests");
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, kFolder + "/labeled.mat");

                ChiselAssetLabels.Add(material, "metal");
                Undo.IncrementCurrentGroup();
                ChiselAssetLabels.Add(material, "METAL");
                Assert.That(ChiselAssetLabels.Get(material), Is.EqualTo(new[] { "metal" }), "the same label in another case isn't added twice");
                ChiselAssetLabels.Add(material, "Trim");
                Undo.IncrementCurrentGroup();
                Assert.That(ChiselAssetLabels.Get(material), Is.EquivalentTo(new[] { "metal", "Trim" }));

                Undo.PerformUndo();
                Assert.That(ChiselAssetLabels.Get(material), Is.EqualTo(new[] { "metal" }));
                Undo.PerformRedo();
                Assert.That(ChiselAssetLabels.Get(material), Is.EquivalentTo(new[] { "metal", "Trim" }));

                ChiselAssetLabels.Remove(material, "metal");
                Undo.IncrementCurrentGroup();
                Assert.That(ChiselAssetLabels.Get(material), Is.EqualTo(new[] { "Trim" }));
                Undo.PerformUndo();
                Assert.That(ChiselAssetLabels.Get(material), Is.EquivalentTo(new[] { "metal", "Trim" }));
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        [Test]
        public void Rename_RenamesTheMaterialAsset()
        {
            const string kFolder = "Assets/ChiselRenameTests";
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", "ChiselRenameTests");
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, kFolder + "/before.mat");
                var guid = AssetDatabase.AssetPathToGUID(kFolder + "/before.mat");
                Assert.That(ChiselSurfaceBrowserWindow.Rename(kFolder + "/before.mat", "  after "), Is.Null);
                Assert.That(AssetDatabase.GUIDToAssetPath(guid), Is.EqualTo(kFolder + "/after.mat"));
                Assert.That(ChiselSurfaceBrowserWindow.Rename(kFolder + "/after.mat", "after"), Is.Null, "the same name: nothing to do");
                Assert.That(ChiselSurfaceBrowserWindow.Rename(kFolder + "/after.mat", " "), Is.Not.Null, "no empty names");
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        // A click on a selected name starts renaming after a second, as long as the mouse stays still
        [Test]
        public void RenameStarts_AfterAStillPause()
        {
            var at = new UnityEngine.Vector2(100, 100);
            Assert.That(ChiselSurfaceBrowserWindow.ShouldStartRename(10, 10.9, at, at), Is.False, "too soon");
            Assert.That(ChiselSurfaceBrowserWindow.ShouldStartRename(10, 11, at, at), Is.True, "a second");
            Assert.That(ChiselSurfaceBrowserWindow.ShouldStartRename(10, 12, at, at + new UnityEngine.Vector2(2, 2)), Is.True, "a little jitter");
            Assert.That(ChiselSurfaceBrowserWindow.ShouldStartRename(10, 12, at, at + new UnityEngine.Vector2(20, 0)), Is.False, "moved");
        }

        // The metadata package's label is never shown, and kept when the labels change
        [Test]
        public void TheAssetMetadataLabel_IsHiddenAndPreserved()
        {
            const string kFolder = "Assets/ChiselInternalLabelTests";
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", "ChiselInternalLabelTests");
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, kFolder + "/labeled.mat");
                AssetDatabase.SetLabels(material, new[] { "AssetMetadata", "Metal" });
                Assert.That(ChiselAssetLabels.Get(material), Is.EqualTo(new[] { "Metal" }));
                ChiselAssetLabels.Remove(material, "Metal");
                Assert.That(AssetDatabase.GetLabels(material), Is.EqualTo(new[] { "AssetMetadata" }), "kept");
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        [Test]
        public void AddingSurfaceParameters_GivesTheMaterialMetadata()
        {
            const string kFolder = "Assets/ChiselAddParametersTests";
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", "ChiselAddParametersTests");
            try
            {
                var material = new UnityEngine.Material(UnityEngine.Shader.Find("Standard"));
                AssetDatabase.CreateAsset(material, kFolder + "/plain.mat");
                Assert.That(material.GetMetadataOfType<ChiselSurfaceMetadata>(), Is.Null);
                Assert.That(ChiselSurfaceBrowserWindow.AddSurfaceParameters(material), Is.True);
                Assert.That(material.GetMetadataOfType<ChiselSurfaceMetadata>(), Is.Not.Null);
                Assert.That(ChiselSurfaceBrowserWindow.AddSurfaceParameters(material), Is.False, "it has them already");
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        [Test]
        public void Favorites_AreAddedAndRemoved()
        {
            var items = TestPreferences.Items(2);
            var a = items[0];
            var b = items[1] + ":3";
            ChiselSurfaceBrowserPrefs.SetFavorite(a, true);
            ChiselSurfaceBrowserPrefs.SetFavorite(b, true);
            ChiselSurfaceBrowserPrefs.SetFavorite(a, true);
            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { a, b }));
            ChiselSurfaceBrowserPrefs.SetFavorite(a, false);
            Assert.That(ChiselSurfaceBrowserPrefs.IsFavorite(a), Is.False);
            Assert.That(ChiselSurfaceBrowserPrefs.IsFavorite(b), Is.True);
        }
    }
}
