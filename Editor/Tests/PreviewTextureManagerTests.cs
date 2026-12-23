using Chisel.Components.Tests;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The large material preview of the UV tools
    public sealed class PreviewTextureManagerTests
    {
        static readonly Rect kRegion = new(0, 0, 64, 64);

        Material material;

        [SetUp]
        public void SetUp()
        {
            ChiselRenderPipelineTests.AssertURP();
            PreviewTextureManager.Clear();
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.red };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(material);
            PreviewTextureManager.CleanUp();
        }

        static Texture2D Paint(Material shown) => Paint(shown, kRegion, Vector3.zero);

        static Texture2D Paint(Material shown, Rect region, Vector3 direction)
        {
            Texture2D texture = null;
            GUIEventWindow.Run(new Event { type = EventType.Repaint },
                               () => texture = PreviewTextureManager.GetPreviewTexture(region, direction, shown));
            return texture;
        }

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

        [Test]
        public void AChangedMaterial_IsRenderedAgain()
        {
            var before = MiddleOf(Paint(material));
            Assert.That(before.r, Is.GreaterThan(before.g));
            material.color = Color.green;
            var after = MiddleOf(Paint(material));
            Assert.That(after.g, Is.GreaterThan(after.r));
        }

        [Test]
        public void AVariant_IsRenderedAgain_WhenItsParentChanges()
        {
            var variant = new Material(material) { parent = material };
            try
            {
                var before = MiddleOf(Paint(variant));
                Assert.That(before.r, Is.GreaterThan(before.g));
                material.color = Color.green;
                var after = MiddleOf(Paint(variant));
                Assert.That(after.g, Is.GreaterThan(after.r));
            }
            finally { Object.DestroyImmediate(variant); }
        }

        [Test]
        public void AnUnchangedMaterial_IsNotRenderedAgain()
        {
            var texture = Paint(material);
            Assert.That(texture, Is.Not.Null);
            Assert.That(Paint(material), Is.SameAs(texture));
        }

        // Two surfaces with one material, turned differently or shown at another size, don't take each other's preview
        [Test]
        public void PreviewsOfOneMaterial_KeepTheirOwnTexture()
        {
            var first  = Paint(material);
            var turned = Paint(material, kRegion, new Vector3(30, 0, 0));
            var larger = Paint(material, new Rect(0, 0, 96, 96), Vector3.zero);
            Assert.That(first && turned && larger, Is.True, "none of them destroyed");
            Assert.That(Paint(material), Is.SameAs(first));
            Assert.That(Paint(material, kRegion, new Vector3(30, 0, 0)), Is.SameAs(turned));
        }

        // Turning a preview makes a texture for every step: the ones used longest ago are destroyed
        [Test]
        public void TurningAPreview_KeepsALimitedNumberOfTextures()
        {
            var region   = new Rect(0, 0, 8, 8);
            var textures = new System.Collections.Generic.List<Texture2D>();
            GUIEventWindow.Run(new Event { type = EventType.Repaint }, () =>
            {
                for (int i = 0; i < PreviewTextureManager.kMostPreviews + 10; i++)
                {
                    textures.Add(PreviewTextureManager.GetPreviewTexture(region, new Vector3(i, 0, 0), material));
                    PreviewTextureManager.GetPreviewTexture(region, Vector3.zero, material);
                }
            });
            Assert.That(PreviewTextureManager.PreviewCount, Is.EqualTo(PreviewTextureManager.kMostPreviews));
            Assert.That(textures.FindAll(texture => texture).Count, Is.EqualTo(PreviewTextureManager.kMostPreviews), "the others are destroyed");
            Assert.That(textures[0] && textures[^1], Is.True, "the ones in use are kept");
        }
    }
}
