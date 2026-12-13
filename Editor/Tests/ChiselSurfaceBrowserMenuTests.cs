using System.Collections;
using System.Reflection;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A material's or a preset's menu in the Surface Browser selects it, so the inspector shows it
    public sealed class ChiselSurfaceBrowserMenuTests
    {
        // the items of a menu: the editor keeps them in a field of its own, with what each does
        static (string name, bool enabled, GenericMenu.MenuFunction func)[] Items(GenericMenu menu)
        {
            var field = typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic);
            Assert.That(field, Is.Not.Null, "the editor no longer keeps a menu's items in m_MenuItems");
            var list   = (IList)field.GetValue(menu);
            var result = new (string, bool, GenericMenu.MenuFunction)[list.Count];
            for (int i = 0; i < list.Count; i++)
            {
                var item    = list[i];
                var type    = item.GetType();
                var content = (GUIContent)type.GetField("content").GetValue(item);
                var func    = (GenericMenu.MenuFunction)type.GetField("func").GetValue(item);
                result[i] = (content.text, func != null, func);
            }
            return result;
        }

        [Test]
        public void AMaterialsMenu_SelectsItInTheInspector()
        {
            var window   = ScriptableObject.CreateInstance<ChiselSurfaceBrowserWindow>();
            var material = new Material(Shader.Find("Hidden/InternalErrorShader")) { hideFlags = HideFlags.HideAndDontSave };
            var selected = Selection.objects;
            try
            {
                var item  = new ChiselSurfaceBrowserModel.Item { guid = string.Empty, path = string.Empty, name = material.name };
                var found = System.Array.Find(Items(window.MaterialMenu(item, material)), entry => entry.name == "Select in Inspector");
                Assert.That(found.name, Is.Not.Null, "the menu has the item");
                Assert.That(found.enabled, Is.True);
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
                var found = System.Array.Find(Items(window.PresetMenu(item, preset)), entry => entry.name == "Select in Inspector");
                Assert.That(found.name, Is.Not.Null, "the menu has the item");
                Assert.That(found.enabled, Is.True);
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
