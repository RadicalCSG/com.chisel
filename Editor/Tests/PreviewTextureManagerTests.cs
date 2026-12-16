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
            PreviewTextureManager.Clear();
            material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { color = Color.red };
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(material);
            PreviewTextureManager.CleanUp();
        }

        static Texture2D Paint(Material shown)
        {
            Texture2D texture = null;
            GUIEventWindow.Run(new Event { type = EventType.Repaint },
                               () => texture = PreviewTextureManager.GetPreviewTexture(kRegion, Vector3.zero, shown));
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
    }
}
