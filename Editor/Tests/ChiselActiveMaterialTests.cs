using System.Collections.Generic;
using System.Linq;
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
        const string kUniqueName = "ChiselActiveMaterialTestsBrick";

        readonly List<GameObject> objects = new();
        TestPreferences preferences;
        ChiselSurfaceBrowserWindow window;
        Material brick, decal;
        Object[] savedSelection;
        HashSet<SurfaceReference> savedSurfaces;

        [SetUp]
        public void SetUp()
        {
            savedSelection = Selection.objects;
            savedSurfaces  = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            preferences = new TestPreferences();
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            brick = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(brick, kFolder + "/" + kUniqueName + ".mat");
            decal = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(decal, kFolder + "/Decal.mat");
            var metadata = decal.AddMetadataOfType<ChiselSurfaceMetadata>();
            var defaults = ChiselDecalDefaults.Default;
            defaults.isDecal = true;
            metadata.decalDefaults = defaults;
        }

        [TearDown]
        public void TearDown()
        {
            if (window) window.Close();
            GUIUtility.hotControl = 0;
            DragAndDrop.PrepareStartDrag();
            Selection.objects = savedSelection;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, savedSurfaces);
            foreach (var go in objects)
                if (go) Object.DestroyImmediate(go);
            objects.Clear();
            AssetDatabase.DeleteAsset(kFolder);
            preferences?.Dispose();
        }

        ChiselSurfaceBrowserWindow OpenWindow(ChiselSurfaceBrowserModel.Mode mode)
        {
            window = EditorWindow.CreateWindow<ChiselSurfaceBrowserWindow>();
            window.SetMode(mode);
            return window;
        }

        // every material listed and indexed, all of them shown
        void ListEverything()
        {
            window.position = new Rect(100, 100, 1000, 600);
            window.ShowQuickAccess(ChiselSurfaceBrowserModel.QuickAccess.All);
            window.SendEvent(new Event { type = EventType.Layout });
            window.IndexNow();
        }

        bool Lists(Material material) => window.Shown.Any(item => item.guid == ChiselSurfaceBrowserPrefs.ItemOf(material));

        // Decal materials are listed among the decals only, the other materials among the materials only; the decals
        // have no parts beside them, which are for materials
        [Test]
        public void DecalMaterials_AreListedOnlyAmongTheDecals()
        {
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);
            ListEverything();
            Assert.That(Lists(brick), Is.True);
            Assert.That(Lists(decal), Is.False, "a decal among the materials");
            Assert.That(window.ShowsParts, Is.True);

            window.SetMode(ChiselSurfaceBrowserModel.Mode.Decals);
            Assert.That(Lists(decal), Is.True);
            Assert.That(Lists(brick), Is.False, "a material among the decals");
            Assert.That(window.ShowsParts, Is.False);
            Assert.That(window.QuickAccessShown, Has.No.Member(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp));
            Assert.That(window.FiltersShown, Is.EquivalentTo(new[] { "Box decal", "Trim decal" }), "the decals' own filters");

            window.SetMode(ChiselSurfaceBrowserModel.Mode.Materials);
            Assert.That(window.QuickAccessShown, Has.Member(ChiselSurfaceBrowserModel.QuickAccess.NotSetUp));
            Assert.That(window.FiltersShown, Has.No.Member("Box decal").And.No.Member("Trim decal"));
            Assert.That(window.FiltersShown, Has.Member("Paintable").And.Member("Plain"));

            window.SetMode(ChiselSurfaceBrowserModel.Mode.Presets);
            Assert.That(window.FiltersShown, Is.Empty);
        }

        // The browser opened on a material shows it where it's listed: a decal among the decals, a material among the
        // materials
        [Test]
        public void ShowingAMaterial_PicksItsMode()
        {
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Presets);
            ListEverything();
            window.ShowMaterial(decal);
            Assert.That(window.Mode, Is.EqualTo(ChiselSurfaceBrowserModel.Mode.Decals));
            Assert.That(window.SelectedGuid, Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(decal)));
            window.ShowMaterial(brick);
            Assert.That(window.Mode, Is.EqualTo(ChiselSurfaceBrowserModel.Mode.Materials));
            Assert.That(window.SelectedGuid, Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(brick)));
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
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);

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
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Presets);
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
                Assert.That(ChiselActiveMaterial.ApplyTo(generator), Is.True);
                var surfaces = generator.SurfaceDefinition.surfaces;
                Assume.That(surfaces.Length, Is.GreaterThan(0));
                foreach (var surface in surfaces)
                    Assert.That(surface.RenderMaterial, Is.EqualTo(brick), generator.name);
            }
        }

        // A generator selected, with none of its surfaces picked on their own, is All: in a surface tool a material
        // picked goes on every side, whatever its parts had
        ChiselBoxComponent SelectedBoxWithMixedSides()
        {
            var box = Generator<ChiselBoxComponent>();
            box.SurfaceDefinition.surfaces[0].RenderMaterial = decal;
            Selection.activeGameObject = box.gameObject;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>());
            return box;
        }

        [Test]
        public void WithAGeneratorSelected_APickedMaterialGoesOnEverySide_InASurfaceTool()
        {
            var box = SelectedBoxWithMixedSides();
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);

            window.ApplyOnSelection(brick, surfaceTool: true);
            foreach (var surface in box.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(brick));
        }

        // Outside the surface tools a material picked is only the default for new brushes: the selection keeps its own
        [Test]
        public void WithAGeneratorSelected_APickedMaterialIsOnlyTheDefault_OutsideTheSurfaceTools()
        {
            var box = SelectedBoxWithMixedSides();
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);

            window.ApplyOnSelection(brick, surfaceTool: false);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick));
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal));
            Assert.That(box.SurfaceDefinition.surfaces[1].RenderMaterial, Is.Not.EqualTo(brick));
        }

        // The card already selected, clicked again, is put on the selection again (not when its name is clicked, which
        // renames it)
        [Test]
        public void TheSelectedCard_ClickedAgain_IsPutOnTheSelectionAgain()
        {
            var box = SelectedBoxWithMixedSides();
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);
            var item = ChiselSurfaceBrowserPrefs.ItemOf(brick);
            var path = AssetDatabase.GetAssetPath(brick);
            window.ClickCard(item, path, brick, onName: false, surfaceTool: true);
            box.SurfaceDefinition.surfaces[0].RenderMaterial = decal;

            Assert.That(window.ClickCard(item, path, brick, onName: true, surfaceTool: true), Is.True, "a click on its name renames it");
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal), "and isn't put on the selection");

            window.ClickCard(item, path, brick, onName: false, surfaceTool: true);
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(brick));
        }

        // The card being tested, alone in the grid, and a point inside its thumbnail
        Vector2 ShowOnlyTheBrickCard()
        {
            OpenWindow(ChiselSurfaceBrowserModel.Mode.Materials);
            window.position = new Rect(100, 100, 1000, 600);
            window.ShowQuickAccess(ChiselSurfaceBrowserModel.QuickAccess.All);
            window.SendEvent(new Event { type = EventType.Layout });
            window.SetSearch(kUniqueName);
            Assume.That(window.Shown.Count, Is.EqualTo(1));
            Assume.That(window.Shown[0].guid, Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(brick)));
            // under the window's tab, which an event sent to the window is placed below, the toolbar and the grid's header
            const float kTab = 24, kHeader = 22;
            return new Vector2(ChiselSurfaceBrowserWindow.kSidebarWidth + 8 + 4 + 30,
                               kTab + EditorGUIUtility.singleLineHeight + 6 + kHeader + 2 + 4 + 4 + 30);
        }

        void SendMouse(EventType type, Vector2 position)
        {
            window.SendEvent(new Event { type = type, button = 0, mousePosition = position, clickCount = 1 });
        }

        // A card pressed may become a drag, dropped on surfaces of its own choosing: it's picked (selected, made the
        // default, and in a surface tool put on the selection) only when the mouse is let go on it again without having
        // moved, a click
        [Test]
        public void ACardPressed_IsPicked_OnlyWhenClicked()
        {
            var box = SelectedBoxWithMixedSides();
            var onCard = ShowOnlyTheBrickCard();

            SendMouse(EventType.MouseDown, onCard);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "pressed, the card holds the mouse (and shows it)");
            Assert.That(window.SelectedGuid, Is.Null, "but isn't selected yet");
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.Null, "nor made the default");
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal), "nor put on the selection");

            // a little jitter is still a click
            var jitter = onCard + new Vector2(2, 2);
            SendMouse(EventType.MouseDrag, jitter);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "not yet a drag");
            SendMouse(EventType.MouseUp, jitter);
            Assert.That(GUIUtility.hotControl, Is.Zero, "let go");
            Assert.That(window.SelectedGuid, Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(brick)));
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(brick));
        }

        // Let go after moving further than a click's jitter, on the card or away from it, it isn't a click; the card lets
        // go of the mouse either way
        [TestCase(10)]
        [TestCase(400)]
        public void ACardPressed_AndMoved_IsNotPutOnTheSelection(float moved)
        {
            var box = SelectedBoxWithMixedSides();
            var onCard = ShowOnlyTheBrickCard();

            SendMouse(EventType.MouseDown, onCard);
            SendMouse(EventType.MouseUp, onCard + new Vector2(moved, 0));
            Assert.That(GUIUtility.hotControl, Is.Zero);
            Assert.That(window.SelectedGuid, Is.Null);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.Null);
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal));
        }

        // Moved further than a click's jitter, a pressed card is dragged, without being picked. The drag is started from
        // the drag event before it's used: Unity refuses one started from a used event
        [Test]
        public void ACardPressed_AndMoved_StartsADrag()
        {
            var box = SelectedBoxWithMixedSides();
            var onCard = ShowOnlyTheBrickCard();
            var startedFrom = new List<EventType>();
            window.startDrag = _ => startedFrom.Add(Event.current.type);

            SendMouse(EventType.MouseDown, onCard);
            SendMouse(EventType.MouseDrag, onCard + new Vector2(10, 0));
            Assert.That(startedFrom, Is.EqualTo(new[] { EventType.MouseDrag }));
            Assert.That(DragAndDrop.objectReferences, Is.EqualTo(new Object[] { brick }), "dragging the material");
            Assert.That(window.DraggedCardGuid, Is.EqualTo(ChiselSurfaceBrowserPrefs.ItemOf(brick)));
            Assert.That(GUIUtility.hotControl, Is.Zero, "the drag has the mouse now");
            Assert.That(window.SelectedGuid, Is.Null);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.Null);
            Assert.That(box.SurfaceDefinition.surfaces[0].RenderMaterial, Is.EqualTo(decal));
        }

        // The mouse stays still within a few pixels; further, a press is a drag
        [Test]
        public void TheMouseStaysStill_WithinFourPixels()
        {
            var at = new Vector2(50, 50);
            Assert.That(ChiselSurfaceBrowserWindow.StayedStill(at, at), Is.True);
            Assert.That(ChiselSurfaceBrowserWindow.StayedStill(at, at + new Vector2(4, 0)), Is.True);
            Assert.That(ChiselSurfaceBrowserWindow.StayedStill(at, at + new Vector2(4, 1)), Is.False);
        }

        // Without an active material a new brush keeps the project's defaults
        [Test]
        public void WithoutAnActiveMaterial_ANewBrushKeepsItsDefaults()
        {
            var box = Generator<ChiselBoxComponent>();
            Assert.That(ChiselActiveMaterial.ApplyTo(box), Is.False);
            foreach (var surface in box.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(ChiselProjectSettings.DefaultWallMaterial));
        }
    }
}
