using System.Collections;
using System.Collections.Generic;
using System.IO;
using System.Reflection;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    // Refresh in the menu of a material, a decal or a preset in the Surface Browser makes its thumbnail anew
    public sealed class ChiselSurfaceBrowserRefreshTests
    {
        const string kFolder = "Assets/__ChiselSurfaceBrowserRefreshTests";
        const string kImage  = kFolder + "/image.png";

        ChiselSurfaceBrowserWindow window;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(kFolder);
            AssetDatabase.CreateFolder("Assets", Path.GetFileName(kFolder));
            window = ScriptableObject.CreateInstance<ChiselSurfaceBrowserWindow>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(window);
            AssetDatabase.DeleteAsset(kFolder);
        }

        static void WriteImage(Color color)
        {
            var texture = new Texture2D(4, 4);
            var pixels  = new Color[16];
            System.Array.Fill(pixels, color);
            texture.SetPixels(pixels);
            File.WriteAllBytes(kImage, texture.EncodeToPNG());
            Object.DestroyImmediate(texture);
        }

        static Material NewMaterial(string name, Color color)
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = color };
            AssetDatabase.CreateAsset(material, $"{kFolder}/{name}.mat");
            AssetDatabase.SaveAssetIfDirty(material);
            return material;
        }

        static ChiselSurfaceBrowserModel.Item ItemOf(Object asset, bool preset = false)
        {
            var path = AssetDatabase.GetAssetPath(asset);
            return ChiselMaterialCatalog.ItemAt(path, AssetDatabase.AssetPathToGUID(path), preset);
        }

        static void Refresh(GenericMenu menu)
        {
            // the editor keeps a menu's items in a field of its own
            var items = (IList)typeof(GenericMenu).GetField("m_MenuItems", BindingFlags.Instance | BindingFlags.NonPublic).GetValue(menu);
            foreach (var item in items)
            {
                if (((GUIContent)item.GetType().GetField("content").GetValue(item)).text != "Refresh")
                    continue;
                var func = (GenericMenu.MenuFunction)item.GetType().GetField("func").GetValue(item);
                Assert.That(func, Is.Not.Null, "Refresh can be picked");
                func();
                return;
            }
            Assert.Fail("the menu has no Refresh");
        }

        // a preview is rendered while the editor runs on; until then there is none, or one not finished
        static IEnumerator Load(Material material)
        {
            var until = EditorApplication.timeSinceStartup + 10;
            while (AssetPreview.GetAssetPreview(material) == null || AssetPreview.IsLoadingAssetPreview(material.GetEntityId()))
            {
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "its preview loads");
                yield return null;
            }
        }

        // what is at the middle of a texture, which can't always be read itself
        static Color MiddleOf(Texture texture)
        {
            var target = RenderTexture.GetTemporary(texture.width, texture.height, 0);
            var active = RenderTexture.active;
            Graphics.Blit(texture, target);
            RenderTexture.active = target;
            var pixel = new Texture2D(1, 1, TextureFormat.RGBA32, false);
            pixel.ReadPixels(new Rect(texture.width / 2, texture.height / 2, 1, 1), 0, 0);
            RenderTexture.active = active;
            RenderTexture.ReleaseTemporary(target);
            var color = pixel.GetPixel(0, 0);
            Object.DestroyImmediate(pixel);
            return color;
        }

        // a preview that shows something else than its material: painted over, as nothing else keeps one wrong for certain
        static Texture2D Spoil(Material material)
        {
            var preview = AssetPreview.GetAssetPreview(material);
            var black   = new Texture2D(preview.width, preview.height, preview.format, false);
            Graphics.CopyTexture(black, preview);
            Object.DestroyImmediate(black);
            return preview;
        }

        [UnityTest]
        public IEnumerator AMaterial_IsShownAsItIs([Values] bool saved)
        {
            var material = NewMaterial("red", Color.red);
            yield return Load(material);
            if (!saved)
            {
                material.color = Color.green;
                EditorUtility.SetDirty(material);
                yield return null;
                yield return Load(material);
            }
            var wrong = Spoil(material);
            Refresh(window.MaterialMenu(ItemOf(material), material));
            yield return null;
            yield return Load(material);

            var preview = AssetPreview.GetAssetPreview(material);
            Assert.That(preview, Is.Not.SameAs(wrong));
            var middle = MiddleOf(preview);
            Assert.That(saved ? middle.r : middle.g, Is.GreaterThan(0.4f), middle.ToString());
            Assert.That(EditorUtility.IsDirty(material), Is.EqualTo(!saved), "what wasn't saved still isn't, and nothing else is to be saved");
            Assert.That(material.color, Is.EqualTo(saved ? Color.red : Color.green));
        }

        // where there is no card only Refresh can be picked, which is for every card in view
        [UnityTest]
        public IEnumerator WhereThereIsNoCard_TheCardsInViewAreRefreshed()
        {
            var materials = new[] { NewMaterial("RefreshInView1", Color.red), NewMaterial("RefreshInView2", Color.green) };
            var wrong     = new List<Texture2D>();
            foreach (var material in materials)
            {
                yield return Load(material);
                wrong.Add(Spoil(material));
            }
            window.SetMode(ChiselSurfaceBrowserModel.Mode.Materials);
            window.ShowQuickAccess(ChiselSurfaceBrowserModel.QuickAccess.All);
            window.IndexNow();
            window.SetSearch("RefreshInView");
            var inView = window.MaterialsOf(0, 10);
            Assert.That(inView, Is.EquivalentTo(materials));
            var menu = window.GridMenu(inView);
            Assert.That(menu.GetItemCount(), Is.EqualTo(1));
            Refresh(menu);
            yield return null;
            for (int i = 0; i < materials.Length; i++)
            {
                yield return Load(materials[i]);
                Assert.That(AssetPreview.GetAssetPreview(materials[i]), Is.Not.SameAs(wrong[i]), materials[i].name);
            }
        }

        [Test]
        public void ADecal_ShowsItsImageAsOnDisk()
        {
            WriteImage(Color.red);
            AssetDatabase.ImportAsset(kImage);
            var material = NewMaterial("decal", Color.white);
            material.mainTexture = AssetDatabase.LoadAssetAtPath<Texture2D>(kImage);
            material.AddMetadataOfType<ChiselSurfaceMetadata>().decalDefaults.isDecal = true;
            EditorUtility.SetDirty(material);
            AssetDatabase.SaveAssetIfDirty(material);
            Assert.That(ChiselSurfaceBrowserDecals.IsDecal(material), Is.True);
            WriteImage(Color.green);

            Refresh(window.MaterialMenu(ItemOf(material), material));
            var middle = MiddleOf(ChiselSurfaceBrowserDecals.ImageTextureOf(material));
            Assert.That(middle.g, Is.GreaterThan(0.9f), middle.ToString());
            Assert.That(middle.r, Is.LessThan(0.1f), middle.ToString());
        }

        [UnityTest]
        public IEnumerator APreset_HasItsMaterialsShownAsTheyAre()
        {
            var preset = ScriptableObject.CreateInstance<ChiselGeneratorMaterialPreset>();
            var wrong  = new List<Texture2D>();
            var materials = new[] { NewMaterial("one", Color.red), NewMaterial("two", Color.green) };
            foreach (var material in materials)
                preset.parts.Add(new ChiselGeneratorMaterialPreset.Part { name = material.name, material = material });
            AssetDatabase.CreateAsset(preset, kFolder + "/preset.asset");
            foreach (var material in materials)
            {
                yield return Load(material);
                wrong.Add(Spoil(material));
            }
            Refresh(window.PresetMenu(ItemOf(preset, preset: true), preset));
            yield return null;
            for (int i = 0; i < materials.Length; i++)
            {
                yield return Load(materials[i]);
                Assert.That(AssetPreview.GetAssetPreview(materials[i]), Is.Not.SameAs(wrong[i]), materials[i].name);
            }
        }
    }
}
