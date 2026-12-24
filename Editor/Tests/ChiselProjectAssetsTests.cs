using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Every project gets a contents list and paint settings with defaults, and a build preloads them, so a player
    // building brushes has the same types and profiles as the editor
    [TestFixture]
    public class ChiselProjectAssetsTests
    {
        TestPreferences preferences;
        ChiselContentsList storedList;
        ChiselContentsList storedInstance;
        ChiselPaintSettings storedPaint;
        Object[] storedPreloaded;
        readonly List<string> createdPaths = new();

        [SetUp]
        public void SetUp()
        {
            preferences     = new TestPreferences();
            storedList      = ChiselProjectSettings.ContentsList;
            storedInstance  = ChiselContentsList.Instance;
            storedPaint     = ChiselPaintSettings.Project;
            storedPreloaded = PlayerSettings.GetPreloadedAssets();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselProjectSettings.ContentsList = storedList;
            ChiselContentsList.Instance = storedList != null ? storedList : storedInstance;
            CompactHierarchyManager.ApplyContentsList();
            ChiselPaintSettings.Project = storedPaint;
            PlayerSettings.SetPreloadedAssets(storedPreloaded);
            foreach (var path in createdPaths)
                AssetDatabase.DeleteAsset(path);
            createdPaths.Clear();
            preferences?.Dispose();
        }

        T Created<T>(T asset) where T : Object
        {
            var path = AssetDatabase.GetAssetPath(asset);
            if (!string.IsNullOrEmpty(path))
                createdPaths.Add(path);
            return asset;
        }

        static bool IsPreloaded(Object asset) => System.Array.IndexOf(PlayerSettings.GetPreloadedAssets(), asset) >= 0;

        [Test]
        public void AProjectWithoutAContentsList_GetsOne_ThatABuildPreloads()
        {
            ChiselProjectSettings.ContentsList = null;
            var hadOne = AssetDatabase.FindAssets("t:" + nameof(ChiselContentsList)).Length > 0;

            var list = ChiselContentsSettings.EnsureProjectList();
            if (!hadOne)
                Created(list);

            Assert.That(list, Is.Not.Null);
            Assert.That(AssetDatabase.Contains(list), Is.True);
            Assert.That(ChiselProjectSettings.ContentsList, Is.SameAs(list));
            Assert.That(ChiselContentsList.Instance, Is.SameAs(list));
            Assert.That(IsPreloaded(list), Is.True);
        }

        [Test]
        public void ANewContentsList_HasTheDefaultTypes_AndIsPreloaded()
        {
            var list = Created(ChiselContentsSettings.Create());

            Assert.That(list.Names, Is.EqualTo(new[] { ChiselContentsList.kSolidName }));
            Assert.That(ChiselProjectSettings.ContentsList, Is.SameAs(list));
            Assert.That(IsPreloaded(list), Is.True);
        }

        [Test]
        public void AProjectsPaintSettings_AreMadeWhenMissing_AndPreloaded()
        {
            var settings = ChiselPaintSettingsProvider.EnsureProjectSettings();
            if (settings != storedPaint)
                Created(settings);

            Assert.That(settings, Is.Not.Null);
            Assert.That(ChiselPaintSettings.Project, Is.SameAs(settings));
            Assert.That(IsPreloaded(settings), Is.True);
        }

        // Settings saved before a default material existed have none for it, and show the package's own from then on. One
        // that is chosen stays, also while it can't be found (it can still have to be imported)
        [Test]
        public void EmptyDefaultMaterials_AreFilledIn_AndTheOthersStay()
        {
            var defaults = ChiselDefaultMaterials.Defaults;
            var stored   = ChiselProjectSettings.Materials;
            var chosen   = new Material(defaults.defaultWallMaterial);
            var missing  = new Material(defaults.defaultWallMaterial);
            try
            {
                ChiselProjectSettings.Materials = new ChiselPipelineMaterialsSet { defaultFloorMaterial = chosen, defaultColumnMaterial = missing };
                Object.DestroyImmediate(missing);

                Assert.That(ChiselProjectSettings.FillEmptyMaterials(), Is.True);
                var filled = ChiselProjectSettings.Materials;
                Assert.That(filled.defaultFloorMaterial, Is.SameAs(chosen), "chosen");
                Assert.That(filled.defaultColumnMaterial == null, Is.True, "missing");
                Assert.That(filled.defaultStepNoseMaterial, Is.Not.Null);
                foreach (var field in typeof(ChiselPipelineMaterialsSet).GetFields())
                {
                    if (field.IsLiteral || field.Name is nameof(filled.defaultFloorMaterial) or nameof(filled.defaultColumnMaterial))
                        continue;
                    Assert.That(field.GetValue(filled), Is.SameAs(field.GetValue(defaults)), field.Name);
                }
                Assert.That(ChiselProjectSettings.FillEmptyMaterials(), Is.False, "nothing left to fill in");
            }
            finally
            {
                ChiselProjectSettings.Materials = stored;
                Object.DestroyImmediate(chosen);
            }
        }

        // The package's own set stays as it is, whatever a project then makes of its materials
        [Test]
        public void TheMaterials_AreACopyOfTheDefaults([Values] bool reset)
        {
            var defaults = ChiselDefaultMaterials.Defaults;
            var wall     = defaults.defaultWallMaterial;
            var stored   = ChiselProjectSettings.Materials;
            try
            {
                ChiselProjectSettings.Materials = null;
                if (reset)
                    ChiselProjectSettings.instance.ResetMaterials();
                Assert.That(ChiselProjectSettings.DefaultWallMaterial, Is.SameAs(wall));

                ChiselProjectSettings.DefaultWallMaterial = defaults.defaultFloorMaterial;
                Assert.That(defaults.defaultWallMaterial, Is.SameAs(wall));
                Assert.That(ChiselProjectSettings.DebugVisualizationMaterials, Is.Not.SameAs(defaults.DebugVisualizationMaterials));
            }
            finally
            {
                defaults.defaultWallMaterial = wall;
                ChiselProjectSettings.Materials = stored;
            }
        }

        // The settings page's reset button
        [Test]
        public void ResettingTheMaterials_IsSaved_AndCanBeUndone()
        {
            var settings = ChiselProjectSettings.instance;
            var stored   = ChiselProjectSettings.Materials;
            var chosen   = new Material(ChiselDefaultMaterials.Defaults.defaultWallMaterial);
            try
            {
                ChiselProjectSettings.Materials = new ChiselPipelineMaterialsSet { defaultWallMaterial = chosen };
                var saves = settings.savesHeldBack;

                ChiselProjectSettingsEditor.ResetMaterials();
                Undo.FlushUndoRecordObjects();
                Assert.That(ChiselProjectSettings.DefaultWallMaterial, Is.SameAs(ChiselDefaultMaterials.Defaults.defaultWallMaterial));
                Assert.That(settings.savesHeldBack, Is.EqualTo(saves + 1), "saved");

                Undo.PerformUndo();
                Assert.That(ChiselProjectSettings.DefaultWallMaterial, Is.SameAs(chosen), "undone");
            }
            finally
            {
                Undo.ClearUndo(settings);
                ChiselProjectSettings.Materials = stored;
                Object.DestroyImmediate(chosen);
            }
        }

        // Making a project asset saves only that asset: one changed elsewhere stays as unsaved as it was
        [Test]
        public void MakingTheProjectsAssets_LeavesOtherAssetsUnsaved()
        {
            var other = new Material(Shader.Find("Standard"));
            AssetDatabase.CreateAsset(other, AssetDatabase.GenerateUniqueAssetPath("Assets/ChiselTestUnsaved.mat"));
            Created(other);
            AssetDatabase.SaveAssetIfDirty(other);
            EditorUtility.SetDirty(other);

            Created(ChiselContentsList.CreateProjectAsset());
            Assert.That(EditorUtility.IsDirty(other), Is.True, "a contents list");
            EditorUtility.SetDirty(other);
            Created(ChiselPaintSettingsProvider.CreateProjectAsset());
            Assert.That(EditorUtility.IsDirty(other), Is.True, "paint settings");
        }

        // The package's paint shaders can be painted without setting anything up
        [Test]
        public void NewPaintSettings_PaintThePackagesShaders_AndArePreloaded()
        {
            var settings = Created(ChiselPaintSettingsProvider.CreateProjectAsset());

            var color = Shader.Find("Chisel/Test/Paint Color");
            var value = Shader.Find("Chisel/Test/Paint Value");
            Assert.That(color, Is.Not.Null);
            Assert.That(value, Is.Not.Null);
            Assert.That(ChiselPaintSettings.Project, Is.SameAs(settings));
            Assert.That(ChiselPaintProfiles.Find(color), Is.Not.Null);
            Assert.That(ChiselPaintProfiles.Find(value), Is.Not.Null);
            Assert.That(IsPreloaded(settings), Is.True);
            Assert.That(PlayerSettings.GetPreloadedAssets(), Has.Exactly(1).InstanceOf<ChiselPaintSettings>());
        }
    }
}
