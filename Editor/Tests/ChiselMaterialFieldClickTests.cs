using System;
using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // Chisel's material field clicked on: the material at its left shows where it is and what uses it, the button at its
    // right opens the dropdown
    [TestFixture]
    public class ChiselMaterialFieldClickTests
    {
        const string kFolder = "Assets/__ChiselMaterialFieldClickTests";
        static readonly Rect    kField      = new(10, 10, 200, 18);
        static readonly Vector2 kOnMaterial = new(40, 19);
        static readonly Vector2 kOnButton   = new(205, 19);

        readonly List<GameObject> objects = new();
        // where the field is drawn, changed for every test: Unity opens no popup where one closed less than 0.2 seconds ago
        float           offset;
        TestPreferences preferences;
        Object[] selection;
        Material brick, stone;

        [SetUp]
        public void SetUp()
        {
            offset      = offset == 0 ? 30 : 0;
            preferences = new TestPreferences();
            selection   = Selection.objects;
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            brick = CreateMaterial("Brick");
            stone = CreateMaterial("Stone");
            Selection.objects = Array.Empty<Object>();
            ChiselOutlineRenderer.PingSurfaces(null);
        }

        [TearDown]
        public void TearDown()
        {
            ChiselOutlineRenderer.PingSurfaces(null);
            foreach (var popup in OpenPopups())
                popup.Close();
            Selection.objects = selection;
            foreach (var gameObject in objects)
                if (gameObject) Object.DestroyImmediate(gameObject);
            objects.Clear();
            AssetDatabase.DeleteAsset(kFolder);
            ChiselMaterialCatalog.Reset();
            preferences?.Dispose();
        }

        static Material CreateMaterial(string name)
        {
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(material, $"{kFolder}/{name}.mat");
            return material;
        }

        static PopupWindow[] OpenPopups() => Resources.FindObjectsOfTypeAll<PopupWindow>();

        // a box with its first two surfaces of brick, the others of stone
        ChiselBoxComponent Box(Transform parent = null)
        {
            var gameObject = new GameObject("Box");
            objects.Add(gameObject);
            gameObject.transform.SetParent(parent, false);
            var box = gameObject.AddComponent<ChiselBoxComponent>();
            box.OnValidate();
            var surfaces = box.SurfaceDefinition.surfaces;
            for (int i = 0; i < surfaces.Length; i++)
                surfaces[i].SetMaterial(i < 2 ? brick : stone);
            return box;
        }

        static GeneratorSurface[] BrickOf(params ChiselGeneratorComponent[] generators) =>
            generators.SelectMany(generator => new[] { new GeneratorSurface(generator, 0), new GeneratorSurface(generator, 1) }).ToArray();

        void Click(Vector2 position, Material material, int clickCount = 1, bool mixed = false, bool enabled = true)
        {
            position.y += offset;
            var field = new Rect(kField.x, kField.y + offset, kField.width, kField.height);
            GUIEventWindow.Run(new Event { type = EventType.MouseDown, button = 0, clickCount = clickCount, mousePosition = position }, () =>
            {
                var wasEnabled = GUI.enabled;
                GUI.enabled = enabled;
                try { ChiselMaterialField.Draw(field, material, mixed, false, GUIContent.none, _ => { }); }
                catch (ExitGUIException) { }
                finally { GUI.enabled = wasEnabled; }
            });
        }

        [Test]
        public void TheMaterial_ShowsTheSelectedSurfacesThatUseIt()
        {
            var selected = Box();
            Box();
            Selection.objects = new Object[] { selected.gameObject };
            Click(kOnMaterial, brick);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(BrickOf(selected)));
            Assert.That(OpenPopups(), Is.Empty, "the dropdown");
            Assert.That(Selection.objects, Is.EqualTo(new Object[] { selected.gameObject }), "still selected");
        }

        // selected together with a box in it, that box counts once
        [Test]
        public void TheMaterial_ShowsWhatUsesItInsideWhatIsSelected()
        {
            var parent = new GameObject("Composite");
            objects.Add(parent);
            parent.AddComponent<ChiselCompositeComponent>();
            var first  = Box(parent.transform);
            var second = Box(parent.transform);
            Selection.objects = new Object[] { parent, second.gameObject };
            Click(kOnMaterial, brick);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(BrickOf(first, second)));
        }

        [Test]
        public void TheMaterialClickedTwice_IsSelected()
        {
            Click(kOnMaterial, brick, clickCount: 2);
            Assert.That(Selection.activeObject, Is.EqualTo(brick));
            Assert.That(OpenPopups(), Is.Empty, "the dropdown");
        }

        [Test]
        public void TheButton_OpensTheDropdown()
        {
            Selection.objects = new Object[] { Box().gameObject };
            Click(kOnButton, brick);
            Assert.That(OpenPopups(), Is.Not.Empty);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.Empty);
        }

        // without one material to show, only the button does something
        [TestCase(false)]
        [TestCase(true)]
        public void WithoutOneMaterial_OnlyTheButtonDoesSomething(bool mixed)
        {
            Selection.objects = new Object[] { Box().gameObject };
            var material = mixed ? brick : null;
            Click(kOnMaterial, material, mixed: mixed);
            Click(kOnMaterial, material, clickCount: 2, mixed: mixed);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.Empty);
            Assert.That(OpenPopups(), Is.Empty);
            Assert.That(Selection.activeObject, Is.Not.EqualTo(brick));
            Click(kOnButton, material, mixed: mixed);
            Assert.That(OpenPopups(), Is.Not.Empty);
        }

        // grayed out, such as for a locked object, its material can still be looked at, as in Unity's field
        [Test]
        public void GrayedOut_ItsMaterialIsStillShown()
        {
            var selected = Box();
            Selection.objects = new Object[] { selected.gameObject };
            Click(kOnButton, brick, enabled: false);
            Assert.That(OpenPopups(), Is.Empty, "the dropdown");
            Click(kOnMaterial, brick, enabled: false);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(BrickOf(selected)));
        }

        sealed class Window : EditorWindow
        {
            public Action gui;
            void OnGUI() { gui?.Invoke(); }
        }

        // scrolled out of sight, a click where it would be isn't one on it
        [TestCase(true)]
        [TestCase(false)]
        public void OutOfSight_ItIsNotClicked(bool enabled)
        {
            var selected = Box();
            Selection.objects = new Object[] { selected.gameObject };
            var focused = EditorWindow.focusedWindow;
            var window  = ScriptableObject.CreateInstance<Window>();
            try
            {
                window.ShowUtility();
                var offset = Vector2.zero;
                // where the window's GUI starts in it
                window.gui = () => offset = -Event.current.mousePosition;
                window.SendEvent(new Event { type = EventType.Layout });

                void ClickWithHeightInSight(float height)
                {
                    window.gui = () =>
                    {
                        GUI.enabled = enabled;
                        GUI.BeginClip(new Rect(0, 0, 300, height));
                        try { ChiselMaterialField.Draw(kField, brick, false, false, GUIContent.none, _ => { }); }
                        finally { GUI.EndClip(); GUI.enabled = true; }
                    };
                    window.SendEvent(new Event { type = EventType.Layout, mousePosition = kOnMaterial + offset });
                    window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = kOnMaterial + offset });
                }
                ClickWithHeightInSight(5);
                Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.Empty);
                ClickWithHeightInSight(50);
                Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(BrickOf(selected)), "in sight");
            }
            finally
            {
                window.Close();
                if (focused)
                    focused.Focus();
            }
        }

        // the highlight of what the mouse is over doesn't end it, nor the other way round
        [Test]
        public void ThePing_IsApartFromTheHighlight()
        {
            var box = Box();
            ChiselOutlineRenderer.PingSurfaces(BrickOf(box));
            ChiselOutlineRenderer.HighlightSurfaces(new[] { new GeneratorSurface(box, 3) });
            ChiselOutlineRenderer.HighlightSurfaces(null);
            Assert.That(ChiselOutlineRenderer.PingedSurfaces, Is.EquivalentTo(BrickOf(box)));
        }

        [Test]
        public void ThePing_FadesOutInASecond()
        {
            Assert.That(ChiselOutlineRenderer.PingAlpha(0),    Is.EqualTo(1));
            Assert.That(ChiselOutlineRenderer.PingAlpha(0.5),  Is.EqualTo(0.5f).Within(1e-4f));
            Assert.That(ChiselOutlineRenderer.PingAlpha(0.9),  Is.GreaterThan(0).And.LessThan(0.1f));
            Assert.That(ChiselOutlineRenderer.PingAlpha(1),    Is.EqualTo(0));
            Assert.That(ChiselOutlineRenderer.PingAlpha(1000), Is.EqualTo(0));
        }
    }
}
