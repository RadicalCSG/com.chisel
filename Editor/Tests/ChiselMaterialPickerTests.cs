using System.Collections.Generic;
using Chisel.Components;
using Chisel.Components.Tests;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Chisel's material field and its picker: what is picked reaches the field it was picked for, the eyedropper takes a
    // surface's material, and the picker lists the recently used and every material the field takes
    [TestFixture]
    public class ChiselMaterialPickerTests
    {
        const string kFolder = "Assets/__ChiselMaterialPickerTests";

        readonly List<GameObject> objects = new();
        TestPreferences preferences;
        Material brick, stone;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            brick = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(brick, kFolder + "/Brick.mat");
            stone = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(stone, kFolder + "/Stone.mat");
            ChiselMaterialField.ClearPicked();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselMaterialField.StopEyedropper();
            ChiselMaterialField.ClearPicked();
            foreach (var go in objects)
                if (go) Object.DestroyImmediate(go);
            objects.Clear();
            AssetDatabase.DeleteAsset(kFolder);
            ChiselMaterialCatalog.Reset();
            preferences?.Dispose();
        }

        // A surface's field takes any material but a decal one, a decal's field only decal ones: dragged on, or
        // eyedropped
        [Test]
        public void AField_TakesOnlyTheMaterialsItsFor()
        {
            var crack = Decal();
            Assert.That(ChiselMaterialField.Accepts(brick, decals: false), Is.True);
            Assert.That(ChiselMaterialField.Accepts(crack, decals: false), Is.False);
            Assert.That(ChiselMaterialField.Accepts(crack, decals: true), Is.True);
            Assert.That(ChiselMaterialField.Accepts(brick, decals: true), Is.False);
            Assert.That(ChiselMaterialField.Accepts(null, decals: true), Is.False);
        }

        // a renderer's first material slot, as a material property
        SerializedProperty MaterialSlot(out SerializedObject serialized)
        {
            var go = new GameObject("material picker test");
            objects.Add(go);
            var renderer = go.AddComponent<MeshRenderer>();
            renderer.sharedMaterials = new Material[1];
            serialized = new SerializedObject(renderer);
            return serialized.FindProperty("m_Materials.Array.data[0]");
        }

        // What is picked goes to the field it was picked for, once, and is marked recently used
        [Test]
        public void APick_ReachesOnlyItsOwnField()
        {
            var slot = MaterialSlot(out var serialized);
            var other = MaterialSlot(out _);
            ChiselMaterialField.Pick(serialized.targetObject, slot.propertyPath, brick);

            Assert.That(ChiselMaterialField.ApplyPicked(other), Is.False, "another object's field");
            Assert.That(ChiselMaterialField.ApplyPicked(slot), Is.True);
            Assert.That(slot.objectReferenceValue, Is.EqualTo(brick));
            Assert.That(ChiselMaterialField.ApplyPicked(slot), Is.False, "taken once");
            Assert.That(ChiselSurfaceBrowserPrefs.Recent[0], Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(brick)));

            ChiselMaterialField.Pick(serialized.targetObject, slot.propertyPath, null);
            Assert.That(ChiselMaterialField.ApplyPicked(slot), Is.True, "None");
            Assert.That(slot.objectReferenceValue, Is.Null);
        }

        // The eyedropper takes the material of the surface clicked, for the field it was started from, and stops
        [Test]
        public void TheEyedropper_TakesASurfacesMaterial()
        {
            LoadedModels.AssertNone();
            var root = new GameObject("material picker model");
            objects.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var go = new GameObject("box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            box.Max = new float3(1, 1, 1);
            box.Min = new float3(0, 0, 0);
            for (int i = 0; i < 3; i++) { ChiselNodeHierarchyManager.Update(); ChiselModelManager.Instance.UpdateModels(); }
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(stone);
            box.OnValidate();
            for (int i = 0; i < 3; i++) { ChiselNodeHierarchyManager.Update(); ChiselModelManager.Instance.UpdateModels(); }
            var surfaces = new List<SurfaceReference>();
            ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, surfaces);
            Assume.That(surfaces.Count, Is.GreaterThan(0));

            var slot = MaterialSlot(out var serialized);
            Assert.That(ChiselMaterialField.PickFrom(surfaces[0]), Is.False, "no eyedropper started");
            ChiselMaterialField.StartEyedropper(serialized.targetObject, slot.propertyPath);
            Assert.That(ChiselMaterialField.EyedropperActive, Is.True);
            Assert.That(ChiselMaterialField.PickFrom(surfaces[0]), Is.True);
            Assert.That(ChiselMaterialField.EyedropperActive, Is.False, "stopped after a pick");
            Assert.That(ChiselMaterialField.ApplyPicked(slot), Is.True);
            Assert.That(slot.objectReferenceValue, Is.EqualTo(stone));
        }

        // The eyedropper button is Unity's eyedropper icon
        [Test]
        public void TheEyedropperButton_IsAnIcon()
        {
            Assert.That(ChiselMaterialPicker.EyedropperContent().image, Is.Not.Null);
        }

        // a decal material of the test's
        Material Decal()
        {
            var decal = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(decal, kFolder + "/Crack.mat");
            var metadata = decal.AddMetadataOfType<ChiselSurfaceMetadata>();
            var defaults = ChiselDecalDefaults.Default;
            defaults.isDecal = true;
            metadata.decalDefaults = defaults;
            return decal;
        }

        static ChiselMaterialPicker Picker(Material current, bool decals)
        {
            // what the project holds now, all indexed, as an open picker has it once it has indexed them
            ChiselMaterialCatalog.Reset();
            ChiselMaterialCatalog.IndexAll();
            return new ChiselMaterialPicker(current, decals, _ => { });
        }

        // The recently used are materials the field takes, not decal images of a sheet, nor in hidden folders, each
        // once, the latest first
        [Test]
        public void TheRecentRow_LeavesOutHiddenAndOtherItems()
        {
            var paths = new Dictionary<string, string>
            {
                ["a"] = "Assets/Walls/Brick.mat", ["b"] = "Assets/Hidden/Secret.mat", ["c"] = "Assets/Walls/Brick.png",
                ["d"] = "Assets/Decals/Crack.mat", ["e"] = "Assets/Walls/Stone.mat",
            };
            var recent = ChiselMaterialPicker.MaterialPaths(new[] { "e", "a", "b", "c", "d", "a:3", "a", "gone" },
                                                          guid => paths.TryGetValue(guid, out var path) ? path : string.Empty,
                                                          path => path.StartsWith("Assets/Hidden"),
                                                          path => !path.StartsWith("Assets/Decals"));
            Assert.That(recent, Is.EqualTo(new[] { "Assets/Walls/Stone.mat", "Assets/Walls/Brick.mat" }));
        }

        // The recently used of a surface's field are the surface materials used, of a decal's the decal materials
        [Test]
        public void TheRecentRow_HasOnlyWhatTheFieldTakes()
        {
            var crack = Decal();
            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(stone));
            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(crack));
            ChiselSurfaceBrowserPrefs.MarkUsed(ChiselSurfaceBrowserPrefs.ItemOf(brick));

            Assert.That(Picker(brick, decals: false).RecentlyUsed, Is.EqualTo(new[] { kFolder + "/Brick.mat", kFolder + "/Stone.mat" }));
            Assert.That(Picker(crack, decals: true).RecentlyUsed, Is.EqualTo(new[] { kFolder + "/Crack.mat" }));
        }

        // The favorites of a surface's field are the surface materials made favorites, of a decal's the decal materials,
        // in the order they were made favorites; a decal image of a sheet isn't a material
        [Test]
        public void TheFavoritesRow_HasOnlyWhatTheFieldTakes()
        {
            var crack = Decal();
            ChiselSurfaceBrowserPrefs.SetFavorite(ChiselSurfaceBrowserPrefs.ItemOf(stone), true);
            ChiselSurfaceBrowserPrefs.SetFavorite(ChiselSurfaceBrowserPrefs.ItemOf(crack), true);
            ChiselSurfaceBrowserPrefs.SetFavorite(ChiselSurfaceBrowserPrefs.ItemOf(crack, 2), true);
            ChiselSurfaceBrowserPrefs.SetFavorite(ChiselSurfaceBrowserPrefs.ItemOf(brick), true);

            Assert.That(Picker(brick, decals: false).FavoriteMaterials, Is.EqualTo(new[] { kFolder + "/Stone.mat", kFolder + "/Brick.mat" }));
            Assert.That(Picker(crack, decals: true).FavoriteMaterials, Is.EqualTo(new[] { kFolder + "/Crack.mat" }));
        }

        // A surface's field lists every material but the decal ones, a decal's only the decal ones, by name; a search
        // keeps those whose name has it, ignoring case
        [Test]
        public void TheGrid_ListsEveryMaterialTheFieldTakes()
        {
            Decal();
            var surfaces = Picker(brick, decals: false);
            Assert.That(surfaces.Listed, Does.Contain(kFolder + "/Brick.mat"));
            Assert.That(surfaces.Listed, Does.Contain(kFolder + "/Stone.mat"));
            Assert.That(surfaces.Listed, Does.Contain(AssetDatabase.GetAssetPath(ChiselProjectSettings.DefaultWallMaterial)), "not only the current material's folder");
            Assert.That(surfaces.Listed, Does.Not.Contain(kFolder + "/Crack.mat"));
            Assert.That(surfaces.Listed.IndexOf(kFolder + "/Brick.mat"), Is.LessThan(surfaces.Listed.IndexOf(kFolder + "/Stone.mat")), "by name");

            var decals = Picker(null, decals: true);
            Assert.That(decals.Listed, Does.Contain(kFolder + "/Crack.mat"));
            Assert.That(decals.Listed, Does.Not.Contain(kFolder + "/Brick.mat"));

            surfaces.Search = "stONE";
            Assert.That(surfaces.Listed, Does.Contain(kFolder + "/Stone.mat"));
            Assert.That(surfaces.Listed, Does.Not.Contain(kFolder + "/Brick.mat"));
        }

        // A material used (also as a decal image of its), made a favorite and active, then deleted: it's no longer
        // remembered, nothing shows it, nothing logs; what's still there is kept
        [Test]
        public void ADeletedMaterial_IsForgottenQuietly()
        {
            var item  = ChiselSurfaceBrowserPrefs.ItemOf(stone);
            var image = ChiselSurfaceBrowserPrefs.ItemOf(stone, 3);
            var remaining  = ChiselSurfaceBrowserPrefs.ItemOf(brick);
            ChiselSurfaceBrowserPrefs.MarkUsed(remaining);
            ChiselSurfaceBrowserPrefs.MarkUsed(image);
            ChiselSurfaceBrowserPrefs.MarkUsed(item);
            ChiselSurfaceBrowserPrefs.SetFavorite(item, true);
            ChiselSurfaceBrowserPrefs.SetFavorite(image, true);
            ChiselSurfaceBrowserPrefs.SetFavorite(remaining, true);
            ChiselSurfaceBrowserPrefs.ActiveMaterial = stone;
            Picker(brick, decals: false);
            AssetDatabase.DeleteAsset(kFolder + "/Stone.mat");

            Assert.That(ChiselSurfaceBrowserPrefs.Recent, Is.EqualTo(new[] { remaining }));
            Assert.That(ChiselSurfaceBrowserPrefs.Favorites, Is.EqualTo(new[] { remaining }));
            Assert.That(ChiselSurfaceBrowserPrefs.IsFavorite(item), Is.False);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.Null);
            Assert.That(System.IO.File.ReadAllText(TestPreferences.kStoragePath), Does.Not.Contain(item), "nor in the file");

            var picker = Picker(brick, decals: false);
            Assert.That(picker.RecentlyUsed, Is.EqualTo(new[] { kFolder + "/Brick.mat" }));
            Assert.That(picker.Listed, Does.Not.Contain(kFolder + "/Stone.mat"));
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }

        // The active material deleted is forgotten; another stays active
        [Test]
        public void TheActiveMaterial_StaysActive_WhenAnotherIsDeleted()
        {
            ChiselSurfaceBrowserPrefs.ActiveMaterial = brick;
            AssetDatabase.DeleteAsset(kFolder + "/Stone.mat");
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick));
        }

        // The arrows move through the grid: left and right by one, up and down by a row, never out of it
        [Test]
        public void TheArrows_MoveThroughTheGrid()
        {
            // 10 materials, 4 to a row
            Assert.That(ChiselMaterialPicker.Step(5, KeyCode.RightArrow, 4, 10), Is.EqualTo(6));
            Assert.That(ChiselMaterialPicker.Step(5, KeyCode.LeftArrow, 4, 10), Is.EqualTo(4));
            Assert.That(ChiselMaterialPicker.Step(5, KeyCode.DownArrow, 4, 10), Is.EqualTo(9));
            Assert.That(ChiselMaterialPicker.Step(5, KeyCode.UpArrow, 4, 10), Is.EqualTo(1));
            Assert.That(ChiselMaterialPicker.Step(7, KeyCode.DownArrow, 4, 10), Is.EqualTo(7), "no material below");
            Assert.That(ChiselMaterialPicker.Step(0, KeyCode.LeftArrow, 4, 10), Is.EqualTo(0));
            Assert.That(ChiselMaterialPicker.Step(9, KeyCode.RightArrow, 4, 10), Is.EqualTo(9));
            Assert.That(ChiselMaterialPicker.Step(-1, KeyCode.DownArrow, 4, 10), Is.EqualTo(0), "none highlighted yet: the first");
            Assert.That(ChiselMaterialPicker.Step(0, KeyCode.DownArrow, 4, 0), Is.EqualTo(-1), "nothing listed");
        }

        // Materials in hidden folders aren't listed
        [Test]
        public void HiddenFolders_AreLeftOut()
        {
            Assume.That(ChiselProjectSettings.HideFolder(kFolder), Is.True);
            try
            {
                Assert.That(Picker(brick, decals: false).Listed, Does.Not.Contain(kFolder + "/Brick.mat"));
            }
            finally { ChiselProjectSettings.UnhideFolder(kFolder); }
            Assert.That(Picker(brick, decals: false).Listed, Does.Contain(kFolder + "/Brick.mat"));
        }
    }
}
