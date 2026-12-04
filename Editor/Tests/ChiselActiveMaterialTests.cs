using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The material picked in the Surface Browser is the active material, which new brushes get on every surface
    [TestFixture]
    public sealed class ChiselActiveMaterialTests
    {
        const string kFolder = "Assets/__ChiselActiveMaterialTests";

        readonly List<GameObject> objects = new();
        readonly Dictionary<string, string> savedPrefs = new();
        ChiselSurfaceBrowserWindow window;
        Material brick, decal;
        Object[] savedSelection;
        HashSet<SurfaceReference> savedSurfaces;

        [SetUp]
        public void SetUp()
        {
            savedSelection = Selection.objects;
            savedSurfaces  = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            foreach (var key in ChiselSurfaceBrowserPrefs.StorageKeys)
                savedPrefs[key] = EditorPrefs.GetString(key, null);
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            brick = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(brick, kFolder + "/Brick.mat");
            decal = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(decal, kFolder + "/Decal.mat");
            var metadata = decal.AddMetadataOfType<ChiselSurfaceMetadata>();
            var defaults = ChiselDecalDefaults.Default;
            defaults.isDecal = true;
            metadata.decalDefaults = defaults;
            ChiselSurfaceBrowserPrefs.ActiveMaterial = null;
        }

        [TearDown]
        public void TearDown()
        {
            if (window) window.Close();
            Selection.objects = savedSelection;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, savedSurfaces);
            foreach (var go in objects)
                if (go) Object.DestroyImmediate(go);
            objects.Clear();
            AssetDatabase.DeleteAsset(kFolder);
            foreach (var (key, value) in savedPrefs)
            {
                if (value == null) EditorPrefs.DeleteKey(key);
                else EditorPrefs.SetString(key, value);
            }
            savedPrefs.Clear();
        }

        ChiselSurfaceBrowserWindow OpenWindow(bool presets)
        {
            window = EditorWindow.CreateWindow<ChiselSurfaceBrowserWindow>();
            window.SetPresetMode(presets);
            return window;
        }

        T Generator<T>() where T : ChiselGeneratorComponent
        {
            var go = new GameObject(typeof(T).Name);
            objects.Add(go);
            var generator = go.AddComponent<T>();
            generator.OnValidate();
            return generator;
        }

        // Picking a material makes it the active material, a decal doesn't, and deselecting leaves none
        [Test]
        public void APickedMaterial_IsTheActiveMaterial_UntilDeselected()
        {
            // nothing selected, so picking changes nothing in the scene
            Selection.objects = new Object[0];
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>());
            OpenWindow(presets: false);

            window.ApplyOnSelection(brick);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick));

            window.ApplyOnSelection(decal);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick), "a decal is placed, not made active");

            window.Deselect();
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.Null);
        }

        // Deselecting a preset leaves the active material as it is
        [Test]
        public void DeselectingAPreset_KeepsTheActiveMaterial()
        {
            ChiselSurfaceBrowserPrefs.ActiveMaterial = brick;
            OpenWindow(presets: true);
            window.Deselect();
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick));
        }

        // A new brush gets the active material on every surface, the parts a generator has its own default for too
        [Test]
        public void ANewBrush_GetsTheActiveMaterial_OnEverySurface()
        {
            ChiselSurfaceBrowserPrefs.ActiveMaterial = brick;
            foreach (var generator in new ChiselGeneratorComponent[] { Generator<ChiselBoxComponent>(), Generator<ChiselLinearStairsComponent>() })
            {
                Assert.That(ChiselActiveMaterial.GiveTo(generator), Is.True);
                var surfaces = generator.SurfaceDefinition.surfaces;
                Assume.That(surfaces.Length, Is.GreaterThan(0));
                foreach (var surface in surfaces)
                    Assert.That(surface.RenderMaterial, Is.EqualTo(brick), generator.name);
            }
        }

        // A generator selected, with none of its surfaces picked on their own, is All: a material picked goes on every
        // side, whatever its parts had
        ChiselBoxComponent SelectedBoxWithMixedSides()
        {
            var box = Generator<ChiselBoxComponent>();
            box.SurfaceDefinition.surfaces[0].RenderMaterial = decal;
            Selection.activeGameObject = box.gameObject;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>());
            return box;
        }

        [Test]
        public void WithAGeneratorSelected_APickedMaterialGoesOnEverySide()
        {
            var box = SelectedBoxWithMixedSides();
            OpenWindow(presets: false);

            window.ApplyOnSelection(brick);
            foreach (var surface in box.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(brick));
        }

        // The card already selected, clicked again, is put on the selection again (not when its name is clicked, which
        // renames it)
        [Test]
        public void TheSelectedCard_ClickedAgain_IsPutOnTheSelectionAgain()
        {
            var box = SelectedBoxWithMixedSides();
            OpenWindow(presets: false);
            var item = ChiselSurfaceBrowserPrefs.ItemOf(brick);
            var path = AssetDatabase.GetAssetPath(brick);
            window.ClickCard(item, path, brick, onName: false);
            box.SurfaceDefinition.surfaces[0].RenderMaterial = decal;

            Assert.That(window.ClickCard(item, path, brick, onName: true), Is.True, "a click on its name renames it");
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal), "and isn't put on the selection");

            window.ClickCard(item, path, brick, onName: false);
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(brick));
        }

        // Without an active material a new brush keeps the project's defaults
        [Test]
        public void WithoutAnActiveMaterial_ANewBrushKeepsItsDefaults()
        {
            var box = Generator<ChiselBoxComponent>();
            Assert.That(ChiselActiveMaterial.GiveTo(box), Is.False);
            foreach (var surface in box.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(ChiselProjectSettings.DefaultWallMaterial));
        }
    }
}
