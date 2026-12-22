using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    // A thumbnail is shown until the next one is there
    public sealed class ChiselPreviewCacheTests
    {
        const string kFolder = "Assets/__ChiselPreviewCacheTests";
        const double kMaxSeconds = 10;

        ChiselPreviewCache previews;
        ChiselSurfaceBrowserWindow window;
        Material material;

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.DeleteAsset(kFolder);
            AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            material = new Material(Shader.Find("Universal Render Pipeline/Lit"));
            AssetDatabase.CreateAsset(material, kFolder + "/CachedPreview.mat");
            AssetDatabase.SaveAssetIfDirty(material);
            previews = new ChiselPreviewCache();
        }

        [TearDown]
        public void TearDown()
        {
            previews.Dispose();
            if (window) window.Close();
            AssetDatabase.DeleteAsset(kFolder);
        }

        bool IsLoading => AssetPreview.IsLoadingAssetPreview(material.GetEntityId());

        // as a view does: laid out, where its preview is asked for, then painted
        Texture Shown()
        {
            previews.Ask(material);
            return ChiselMaterialThumbnail.PreviewOf(material, false, previews);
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

        void SetColor(Color color)
        {
            Undo.RecordObject(material, "color");
            material.color = color;
            Undo.FlushUndoRecordObjects();
        }

        IEnumerator Load()
        {
            var until = EditorApplication.timeSinceStartup + kMaxSeconds;
            while (AssetPreview.GetAssetPreview(material) == null || IsLoading)
            {
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "its preview loads");
                yield return null;
            }
        }

        [UnityTest]
        public IEnumerator WhileAPreviewIsMadeAgain_TheOneBeforeIsShown()
        {
            yield return Load();
            var before = Shown();
            var size   = new Vector2Int(before.width, before.height);
            var picture = MiddleOf(before);
            AssetDatabase.ImportAsset(AssetDatabase.GetAssetPath(material), ImportAssetOptions.ForceUpdate);

            var icon  = AssetPreview.GetMiniThumbnail(material);
            var none  = 0;
            var until = EditorApplication.timeSinceStartup + kMaxSeconds;
            do
            {
                if (AssetPreview.GetAssetPreview(material) == null)
                    none++;
                var shown = Shown();
                Assert.That(shown, Is.Not.SameAs(icon), "never the icon");
                Assert.That(new Vector2Int(shown.width, shown.height), Is.EqualTo(size));
                Assert.That((Vector4)(MiddleOf(shown) - picture), Is.EqualTo(Vector4.zero).Using<Vector4>((a, b) => (a - b).magnitude < 0.05f ? 0 : 1));
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "its preview loads");
                yield return null;
            }
            while (IsLoading || AssetPreview.GetAssetPreview(material) == null);
            Assert.That(none, Is.GreaterThan(0), "there was a time without a preview");
        }

        // Unity renders a preview while it is asked for, which loses the rest of what is being painted
        [UnityTest]
        public IEnumerator PaintingAChangedMaterial_NeverRendersItsPreview()
        {
            SetColor(Color.red);
            yield return null;
            yield return Load();
            Assert.That(MiddleOf(Shown()).r, Is.GreaterThan(0.4f));
            SetColor(Color.green);

            var rect = new Rect(0, 0, 64, 64);
            GUIEventWindow.Run(new Event { type = EventType.Repaint }, () => ChiselMaterialThumbnail.Draw(rect, material, null, previews));
            var painted = MiddleOf(previews.Of(material));
            Assert.That(painted.r, Is.GreaterThan(painted.g), "painted as it was");
            var until = EditorApplication.timeSinceStartup + kMaxSeconds;
            Color middle;
            do
            {
                GUIEventWindow.Run(new Event { type = EventType.Layout }, () => ChiselMaterialThumbnail.Draw(rect, material, null, previews));
                middle = MiddleOf(previews.Of(material));
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "then laid out, with the new one");
                yield return null;
            }
            while (middle.g < middle.r);
        }

        [UnityTest]
        public IEnumerator WhatIsNoLongerDrawn_IsLetGo()
        {
            yield return Load();
            Shown();
            previews.EndPaint();
            Assert.That(previews.Count, Is.EqualTo(1), "just drawn");
            previews.EndPaint();
            Assert.That(previews.Count, Is.Zero);
        }

        IEnumerator ShowUntilUpToDate(Material shown)
        {
            var until = EditorApplication.timeSinceStartup + kMaxSeconds;
            do
            {
                previews.EndPaint();
                previews.Ask(shown);
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "its preview is made");
                yield return null;
            }
            while (previews.Of(shown) == null || previews.IsBehind);
        }

        // Unity only makes a variant's preview again once the material it is a variant of is saved
        [UnityTest]
        public IEnumerator AVariant_IsShownAsItsUnsavedParentMakesIt()
        {
            SetColor(Color.red);
            AssetDatabase.SaveAssetIfDirty(material);
            var variant = new Material(material) { parent = material };
            AssetDatabase.CreateAsset(variant, kFolder + "/Variant.mat");
            AssetDatabase.SaveAssetIfDirty(variant);
            var parent = material;
            material = variant;
            yield return Load();
            yield return ShowUntilUpToDate(variant);
            var before = MiddleOf(previews.Of(variant));
            Assert.That(before.r, Is.GreaterThan(before.g), "as its parent was");

            material = parent;
            AssetDatabase.SaveAssetIfDirty(variant);
            Assert.That(EditorUtility.IsDirty(variant), Is.False, "nothing of it is changed");
            SetColor(Color.green);
            var unitys = AssetPreview.GetAssetPreview(variant);
            Assert.That(unitys == null || MiddleOf(unitys).r > MiddleOf(unitys).g, Is.True, "Unity doesn't follow the parent");
            yield return ShowUntilUpToDate(variant);
            var after = MiddleOf(previews.Of(variant));
            Assert.That(after.g, Is.GreaterThan(after.r), "as its parent is now");
            var picture = previews.Of(variant);
            previews.Ask(variant);
            Assert.That(previews.Of(variant), Is.SameAs(picture), "not made again while nothing changed");
            Assert.That(EditorUtility.IsDirty(variant), Is.False, "it isn't changed itself");
            // only read now: that marks a variant as changed when its parent was
            Assert.That(variant.color, Is.EqualTo(Color.green), "it has its parent's color");

            // saved, Unity makes its own; never the old one meanwhile
            AssetDatabase.SaveAssetIfDirty(parent);
            material = variant;
            var until = EditorApplication.timeSinceStartup + 1;
            while (EditorApplication.timeSinceStartup < until || IsLoading)
            {
                previews.EndPaint();
                previews.Ask(variant);
                var middle = MiddleOf(previews.Of(variant));
                Assert.That(middle.g, Is.GreaterThan(middle.r));
                yield return null;
            }
        }

        // a material changed again and again, as by dragging one of its values, takes no more memory each time
        [UnityTest]
        public IEnumerator NoCopiesAreLeftBehind()
        {
            Texture copy = null;
            for (int i = 0; i < 3; i++)
            {
                SetColor(new Color(i * 0.5f, 0, 0));
                yield return null;
                yield return Load();
                var shown = Shown();
                previews.EndPaint();
                Assert.That(shown, Is.Not.Null);
                if (copy != null)
                    Assert.That(shown, Is.SameAs(copy), "the same one, used again");
                copy = shown;
            }
            previews.Dispose();
            Assert.That(copy == null, Is.True, "destroyed");
        }

        [UnityTest]
        public IEnumerator TheSurfaceBrowser_KeepsWhatItShows()
        {
            window = EditorWindow.CreateWindow<ChiselSurfaceBrowserWindow>();
            window.position = new Rect(100, 100, 1000, 600);
            window.SetMode(ChiselSurfaceBrowserModel.Mode.Materials);
            window.ShowQuickAccess(ChiselSurfaceBrowserModel.QuickAccess.All);
            window.IndexNow();
            window.SetSearch("CachedPreview");
            Assert.That(window.Shown.Count, Is.EqualTo(1));
            yield return Load();
            var until = EditorApplication.timeSinceStartup + kMaxSeconds;
            while (window.previews.Count != 1)
            {
                Assert.That(EditorApplication.timeSinceStartup, Is.LessThan(until), "its card's preview is kept");
                window.Repaint();
                yield return null;
            }
        }
    }
}
