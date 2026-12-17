using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A card of the Surface Browser clicked on: once shows where its asset is, twice selects it
    public sealed class ChiselSurfaceBrowserClickTests
    {
        const string kFolder = "Assets/__ChiselSurfaceBrowserClickTests";

        readonly List<Object> pinged = new();
        ChiselSurfaceBrowserWindow window;
        TestPreferences preferences;
        TestActiveTool activeTool;
        Object[]   selection;
        GameObject box;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            selection   = Selection.objects;
            // with a surface tool, a material clicked on also goes on what is selected
            activeTool  = new TestActiveTool();
            Tools.current = Tool.Move;
            AssetDatabase.DeleteAsset(kFolder);
            AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            box = new GameObject("Box", typeof(ChiselBoxComponent));
            box.GetComponent<ChiselBoxComponent>().OnValidate();
            Selection.objects = new Object[] { box };
            ChiselOutlineRenderer.PingSurfaces(null);
            pinged.Clear();
        }

        [TearDown]
        public void TearDown()
        {
            if (window) window.Close();
            ChiselOutlineRenderer.PingSurfaces(null);
            Selection.objects = selection;
            Object.DestroyImmediate(box);
            AssetDatabase.DeleteAsset(kFolder);
            activeTool?.Dispose();
            preferences?.Dispose();
        }

        static Object NewAsset(ChiselSurfaceBrowserModel.Mode mode)
        {
            if (mode == ChiselSurfaceBrowserModel.Mode.Presets)
            {
                var preset = ScriptableObject.CreateInstance<ChiselGeneratorMaterialPreset>();
                AssetDatabase.CreateAsset(preset, kFolder + "/Clicked.asset");
                return preset;
            }
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(material, kFolder + "/Clicked.mat");
            if (mode == ChiselSurfaceBrowserModel.Mode.Decals)
                (material.GetMetadataOfType<ChiselSurfaceMetadata>() ?? material.AddMetadataOfType<ChiselSurfaceMetadata>()).decalDefaults.isDecal = true;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        // a window with a card for one new asset only
        Object Show(ChiselSurfaceBrowserModel.Mode mode)
        {
            var asset = NewAsset(mode);
            window = EditorWindow.CreateWindow<ChiselSurfaceBrowserWindow>();
            window.position  = new Rect(100, 100, 1000, 600);
            window.pingAsset = pinged.Add;
            window.SetMode(mode);
            window.ShowQuickAccess(ChiselSurfaceBrowserModel.QuickAccess.All);
            window.LearnNow();
            window.SetSearch("Clicked");
            Assert.That(window.Shown.Count, Is.EqualTo(1), "only its card is shown");
            window.SendEvent(new Event { type = EventType.Layout });
            return asset;
        }

        // in the middle of the first card's thumbnail, under the window's tab, its toolbar and the grid's header
        static Vector2 OnCard => new(ChiselSurfaceBrowserWindow.kSidebarWidth + 50, 24 + ChiselSurfaceBrowserWindow.ToolbarHeight + 24 + 45);

        void Click(int clickCount)
        {
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = clickCount, mousePosition = OnCard });
            window.SendEvent(new Event { type = EventType.MouseUp,   button = 0, clickCount = clickCount, mousePosition = OnCard });
        }

        [Test]
        public void Once_ItIsShownInTheProject([Values] ChiselSurfaceBrowserModel.Mode mode)
        {
            var asset = Show(mode);
            Click(1);
            Assert.That(pinged, Is.EqualTo(new[] { asset }));
            Assert.That(window.SelectedGuid, Is.EqualTo(AssetDatabase.AssetPathToGUID(AssetDatabase.GetAssetPath(asset))), "picked in the browser");
            Assert.That(Selection.objects, Is.EqualTo(new Object[] { box }), "what was selected still is");
        }

        [Test]
        public void Twice_ItIsSelected([Values] ChiselSurfaceBrowserModel.Mode mode)
        {
            var asset = Show(mode);
            Click(1);
            Click(2);
            Assert.That(Selection.objects, Is.EqualTo(new[] { asset }));
            Assert.That(pinged.Count, Is.EqualTo(1), "shown by the first click only");
            Assert.That(window.IsRenamingCard, Is.False);
        }

        // as the material field does: what is selected and uses it is outlined
        [Test]
        public void Once_WhatUsesTheMaterialIsOutlined()
        {
            var material  = (Material)Show(ChiselSurfaceBrowserModel.Mode.Materials);
            var generator = box.GetComponent<ChiselBoxComponent>();
            generator.SurfaceDefinition.surfaces[2].SetMaterial(material);
            Click(1);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(new[] { new GeneratorSurface(generator, 2) }));
        }

        // pressed on it and let go elsewhere is no click
        [Test]
        public void LetGoElsewhere_ItIsNotShown()
        {
            Show(ChiselSurfaceBrowserModel.Mode.Materials);
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = OnCard });
            window.SendEvent(new Event { type = EventType.MouseUp,   button = 0, clickCount = 1, mousePosition = OnCard + new Vector2(0, 250) });
            Assert.That(pinged, Is.Empty);
        }
    }
}
