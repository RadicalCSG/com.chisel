using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A material's or a preset's menu in the Surface Browser selects it, so the inspector shows it
    public sealed class ChiselSurfaceBrowserMenuTests
    {
        [Test]
        public void AMaterialsMenu_SelectsItInTheInspector()
        {
            var window   = ScriptableObject.CreateInstance<ChiselSurfaceBrowserWindow>();
            var material = new Material(Shader.Find("Hidden/InternalErrorShader")) { hideFlags = HideFlags.HideAndDontSave };
            var selected = Selection.objects;
            try
            {
                var item  = new ChiselSurfaceBrowserModel.Item { guid = string.Empty, path = string.Empty, name = material.name };
                var found = ChiselMenuItems.Named(window.MaterialMenu(item, material), "Select in Inspector");
                Assert.That(found.Enabled, Is.True);
                Selection.objects = new Object[0];
                found.func();
                Assert.That(Selection.activeObject, Is.SameAs(material));
            }
            finally
            {
                Selection.objects = selected;
                Object.DestroyImmediate(material);
                Object.DestroyImmediate(window);
            }
        }

        [Test]
        public void APresetsMenu_SelectsItInTheInspector()
        {
            var window   = ScriptableObject.CreateInstance<ChiselSurfaceBrowserWindow>();
            var preset   = ScriptableObject.CreateInstance<ChiselGeneratorMaterialPreset>();
            preset.hideFlags = HideFlags.HideAndDontSave;
            var selected = Selection.objects;
            try
            {
                var item  = new ChiselSurfaceBrowserModel.Item { guid = string.Empty, path = string.Empty, name = preset.name, preset = true };
                var found = ChiselMenuItems.Named(window.PresetMenu(item, preset), "Select in Inspector");
                Assert.That(found.Enabled, Is.True);
                Selection.objects = new Object[0];
                found.func();
                Assert.That(Selection.activeObject, Is.SameAs(preset));
            }
            finally
            {
                Selection.objects = selected;
                Object.DestroyImmediate(preset);
                Object.DestroyImmediate(window);
            }
        }
    }
}
