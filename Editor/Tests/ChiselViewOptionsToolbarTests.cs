using System;
using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.Overlays;
using UnityEditor.ShortcutManagement;
using UnityEditor.Toolbars;
using UnityEngine;
using UnityEngine.UIElements;

namespace Chisel.Editors.Tests
{
    // The Chisel View Options toolbar: each toggle switches a setting of its own, and shows it however it is changed
    [TestFixture]
    public sealed class ChiselViewOptionsToolbarTests
    {
        const string kHelperSurfaceFlagsKey = "HelperSurfaceFlags";

        DrawModeFlags helperSurfaces;
        bool subtractive, intersecting, backFaces, moveGizmo;
        EditorWindow window;

        [SetUp]
        public void SetUp()
        {
            helperSurfaces = ChiselEditorSettings.HelperSurfaceFlags;
            subtractive    = ChiselEditorSettings.ShowSubtractiveOutlines;
            intersecting   = ChiselEditorSettings.ShowIntersectingOutlines;
            backFaces      = ChiselEditorSettings.SelectBackFaces;
            moveGizmo      = ChiselEditorSettings.ShowMoveGizmo;
            window = ScriptableObject.CreateInstance<EditorWindow>();
            window.ShowUtility();
        }

        [TearDown]
        public void TearDown()
        {
            window.Close();
            ChiselCarvingOutlines.Show(CSGOperationType.Subtractive,  subtractive);
            ChiselCarvingOutlines.Show(CSGOperationType.Intersecting, intersecting);
            ChiselEditorSettings.HelperSurfaceFlags = helperSurfaces;
            ChiselEditorSettings.SelectBackFaces    = backFaces;
            ChiselEditorSettings.ShowMoveGizmo      = moveGizmo;
            ChiselViewOptions.OnChanged();
        }

        static IEnumerable<string> ElementsOf(Type toolbar) => ((ToolbarOverlay)Activator.CreateInstance(toolbar, nonPublic: true)).toolbarElements;

        // The toolbar's toggles, in its order, shown in the window
        List<ChiselViewOptionToggle> ShowToggles()
        {
            var types = TypeCache.GetTypesWithAttribute<EditorToolbarElementAttribute>()
                                 .ToLookup(type => ((EditorToolbarElementAttribute)Attribute.GetCustomAttribute(type, typeof(EditorToolbarElementAttribute))).id);
            var toggles = ElementsOf(typeof(ChiselViewOptionsToolbar)).Select(id => (ChiselViewOptionToggle)Activator.CreateInstance(types[id].Single())).ToList();
            foreach (var toggle in toggles)
                window.rootVisualElement.Add(toggle);
            return toggles;
        }

        // The settings the toggles are for, in the toolbar's order
        static bool[] Settings()
        {
            var flags = ChiselEditorSettings.HelperSurfaceFlags;
            return new[]
            {
                (flags & DrawModeFlags.ShowColliders)       != 0,
                (flags & DrawModeFlags.ShowDiscarded)       != 0,
                (flags & DrawModeFlags.ShowUserHidden)      != 0,
                (flags & DrawModeFlags.ShowShadowOnly)      != 0,
                (flags & DrawModeFlags.ShowShadowCasters)   != 0,
                (flags & DrawModeFlags.ShowShadowReceivers) != 0,
                ChiselEditorSettings.ShowSubtractiveOutlines,
                ChiselEditorSettings.ShowIntersectingOutlines,
                ChiselEditorSettings.SelectBackFaces,
                !ChiselEditorSettings.ShowMoveGizmo
            };
        }

        [Test]
        public void EachToggle_SwitchesOnlyItsOwnSetting()
        {
            var toggles = ShowToggles();
            Assert.That(toggles, Has.Count.EqualTo(Settings().Length));
            for (int i = 0; i < toggles.Count; i++)
            {
                for (int twice = 0; twice < 2; twice++)
                {
                    var expected = Settings();
                    expected[i] = !expected[i];
                    toggles[i].value = expected[i];
                    Assert.That(Settings(), Is.EqualTo(expected), toggles[i].GetType().Name);
                }
            }
        }

        // The settings are of all Scene views, and the outlines have shortcuts
        [Test]
        public void TheToggles_ShowTheirSettings_WhereverTheyAreChanged()
        {
            var first  = ShowToggles();
            var second = ShowToggles();
            Assert.That(first.Select(toggle => toggle.value), Is.EqualTo(Settings()), "when shown");
            foreach (var toggle in first)
            {
                toggle.value = !toggle.value;
                Assert.That(second.Select(other => other.value), Is.EqualTo(Settings()), $"after {toggle.GetType().Name} in another toolbar");
            }
            ChiselCarvingOutlines.Show(CSGOperationType.Subtractive, !ChiselCarvingOutlines.Shows(CSGOperationType.Subtractive));
            Assert.That(first.Select(toggle => toggle.value), Is.EqualTo(Settings()), "after the outlines' shortcut");
        }

        [Test]
        public void EveryHelperSurface_HasAToggle()
        {
            Assert.That(ShowToggles().OfType<HelperSurfaceToggle>().Select(toggle => toggle.flag), Is.EquivalentTo(ChiselGeneratedObjects.kGeneratedVisualizationShowFlags));
        }

        // A toggle shows only its icon, so its icon is its own and its tooltip starts with its name
        [Test]
        public void EveryToggle_HasAnIconOfItsOwn_AndItsNameInItsTooltip()
        {
            var toggles = ShowToggles();
            Assert.That(toggles.Select(toggle => toggle.onIcon),  Is.Unique.And.None.Null);
            Assert.That(toggles.Select(toggle => toggle.offIcon), Is.Unique.And.None.Null);
            foreach (var toggle in toggles)
                Assert.That(toggle.tooltip, Does.Match(@"^[A-Z][A-Za-z ]+( \([^)]+\))?: [a-z].*[^.]$"));
        }

        [Test]
        public void TheMoveGizmoToggle_IsInThisToolbarOnly()
        {
            Assert.That(ElementsOf(typeof(ChiselViewOptionsToolbar)), Has.Member(MoveGizmoToggle.id));
            Assert.That(ElementsOf(typeof(ChiselGlobalToolbar)),      Has.No.Member(MoveGizmoToggle.id));
        }

        // A saved value can have flags that are no helper surface: only the helper surfaces are taken from it
        [Test]
        public void LoadingTheSettings_TakesOnlyTheHelperSurfaces()
        {
            ChiselEditorSettings.Save();
            var saved = EditorPrefs.GetInt(kHelperSurfaceFlagsKey, 0);
            try
            {
                EditorPrefs.SetInt(kHelperSurfaceFlagsKey, 1 | (int)(DrawModeFlags.ShowPickingModel | DrawModeFlags.ShowColliders));
                ChiselEditorSettings.Load();
                Assert.That(ChiselEditorSettings.HelperSurfaceFlags, Is.EqualTo(DrawModeFlags.ShowColliders));
            }
            finally
            {
                EditorPrefs.SetInt(kHelperSurfaceFlagsKey, saved);
                ChiselEditorSettings.Load();
            }
        }

        [Test]
        public void EveryHelperSurface_IsSavedAndLoaded()
        {
            ChiselEditorSettings.Save();
            var saved = EditorPrefs.GetInt(kHelperSurfaceFlagsKey, 0);
            try
            {
                foreach (var flag in ChiselGeneratedObjects.kGeneratedVisualizationShowFlags)
                {
                    EditorPrefs.SetInt(kHelperSurfaceFlagsKey, (int)flag);
                    ChiselEditorSettings.Load();
                    Assert.That(ChiselEditorSettings.HelperSurfaceFlags, Is.EqualTo(flag));
                }
            }
            finally
            {
                EditorPrefs.SetInt(kHelperSurfaceFlagsKey, saved);
                ChiselEditorSettings.Load();
            }
        }

        // The tooltips look the keys up by these
        [Test]
        public void OutlineShortcuts_AreThere()
        {
            var ids = ShortcutManager.instance.GetAvailableShortcutIds().ToList();
            Assert.That(ids, Does.Contain(ChiselCarvingOutlines.kSubtractiveOutlinesId));
            Assert.That(ids, Does.Contain(ChiselCarvingOutlines.kIntersectingOutlinesId));
        }
    }
}
