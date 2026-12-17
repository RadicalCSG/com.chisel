using System;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Looking at a material doesn't change it: one that is marked as changed is written to disk, and checked out, with the
    // next save of the project
    [TestFixture]
    public sealed class ChiselMaterialReadTests
    {
        const string kFolder = "Assets/__ChiselMaterialReadTests";
        const string kPath   = kFolder + "/material.mat";

        [SetUp]
        public void SetUp()
        {
            AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
        }

        [TearDown]
        public void TearDown()
        {
            AssetDatabase.DeleteAsset(kFolder);
        }

        static readonly (string name, Action<Material> read)[] s_Reads =
        {
            ("main texture",  material => ChiselTextureScale.MainTextureOf(material)),
            ("texture scale", material => ChiselTextureScale.TextureScaleOf(material)),
            ("decal image",   material => ChiselSurfaceBrowserDecals.ImageTextureOf(material)),
            ("decal color",   material => ChiselSurfaceBrowserDecals.ColorOf(material)),
            ("sky",           material => ChiselSkyCubemap.SkyFor(material, null, Vector4.zero)),
            ("surface",       material => ChiselSurface.Create(material).GetHashCode()),
        };

        static readonly string[] s_ReadNames = Array.ConvertAll(s_Reads, read => read.name);

        // As a material of the project is when nothing read it yet: what was read before is kept with the loaded object
        static Material Loaded(string shaderName)
        {
            var shader = Shader.Find(shaderName);
            Assume.That(shader, Is.Not.Null, shaderName);
            var made = new Material(shader);
            AssetDatabase.CreateAsset(made, kPath);
            AssetDatabase.SaveAssetIfDirty(made);
            Resources.UnloadAsset(made);
            var material = AssetDatabase.LoadAssetAtPath<Material>(kPath);
            Assert.That(EditorUtility.IsDirty(material), Is.False, "just loaded");
            return material;
        }

        [Test]
        public void ReadingAMaterial_DoesNotMarkItAsChanged([ValueSource(nameof(s_ReadNames))] string read,
                                                            [Values("Universal Render Pipeline/Lit", "Universal Render Pipeline/Unlit", "Skybox/Cubemap")] string shader)
        {
            var material = Loaded(shader);
            Array.Find(s_Reads, r => r.name == read).read(material);
            Assert.That(EditorUtility.IsDirty(material), Is.False);
        }

        [Test]
        public void AChangedMaterial_IsStillChanged_AfterReadingIt([ValueSource(nameof(s_ReadNames))] string read)
        {
            var material = Loaded("Universal Render Pipeline/Lit");
            material.SetColor("_BaseColor", Color.red);
            Assert.That(EditorUtility.IsDirty(material), Is.True, "changed");
            Array.Find(s_Reads, r => r.name == read).read(material);
            Assert.That(EditorUtility.IsDirty(material), Is.True, "changed and read");
        }
    }
}
