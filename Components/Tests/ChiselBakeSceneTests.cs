using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;
using static Chisel.Components.Tests.ChiselBakeScene;

namespace Chisel.Components.Tests
{
    // How the tests that look at lighting measure it (ChiselBakeScene): what a camera sees is what is drawn, however the
    // renderers are drawn, with shaders new to the project and with the light the scene had before
    [TestFixture]
    public class ChiselBakeSceneTests
    {
        const string kFolder = "Assets/ChiselBakeSceneTests";

        readonly List<GameObject> roots = new();
        readonly List<Object> assets = new();
        readonly List<Light> switchedOff = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
            UpdateModels();
            foreach (var asset in assets)
            {
                if (asset)
                    Object.DestroyImmediate(asset);
            }
            assets.Clear();
            foreach (var light in switchedOff)
            {
                if (light)
                    light.enabled = true;
            }
            switchedOff.Clear();
            if (AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.DeleteAsset(kFolder);
        }

        ChiselModelComponent Floor()
        {
            var root = new GameObject("floor");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var brush = new GameObject("box");
            brush.transform.SetParent(root.transform, false);
            var box = brush.AddComponent<ChiselBoxComponent>();
            box.Min = new Unity.Mathematics.float3(-4, -1, -4);
            box.Max = new Unity.Mathematics.float3( 4,  0,  4);
            UpdateModels();
            return model;
        }

        // A copy of URP's unlit shader under a name no shader had before: none of its variants are compiled yet
        Shader NeverCompiledShader()
        {
            var original = Shader.Find("Universal Render Pipeline/Unlit");
            if (!original)
                Assert.Ignore("the project doesn't use the Universal Render Pipeline");
            var name = "Hidden/ChiselBakeSceneTests " + System.Guid.NewGuid().ToString("N");
            var text = System.IO.File.ReadAllText(System.IO.Path.GetFullPath(AssetDatabase.GetAssetPath(original)));
            Assume.That(text.StartsWith("Shader \"Universal Render Pipeline/Unlit\""), Is.True, "the shader's name starts it");
            text = "Shader \"" + name + "\"" + text.Substring("Shader \"Universal Render Pipeline/Unlit\"".Length);
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            var path = kFolder + "/unlit.shader";
            System.IO.File.WriteAllText(System.IO.Path.GetFullPath(path), text);
            AssetDatabase.ImportAsset(path, ImportAssetOptions.ForceSynchronousImport);
            var shader = AssetDatabase.LoadAssetAtPath<Shader>(path);
            Assume.That(shader, Is.Not.Null, "the copy is imported");
            Assume.That(ShaderUtil.ShaderHasError(shader), Is.False, "the copy has no errors");
            return shader;
        }

        // A shader variant drawn for the first time is still compiling: what is drawn with it is measured once it's drawn
        [UnityTest]
        public IEnumerator AShaderNeverDrawnBefore_IsMeasuredOnceItsDrawn()
        {
            var model    = Floor();
            var material = new Material(NeverCompiledShader()) { color = Color.white };
            assets.Add(material);
            foreach (var renderable in Renderables(model))
            {
                var materials = renderable.meshRenderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    materials[i] = material;
                renderable.meshRenderer.sharedMaterials = materials;
            }
            var camera = Looking(roots, new Vector3(0, 2, 0), Vector3.down);

            var brightness = 0f;
            yield return Measured(() => InTheDark(() => Brightness(camera)), measured => brightness = measured);
            Assert.That(brightness, Is.GreaterThan(0.9f), "the white floor fills the camera's view");
        }

        // A variant of a shader drawn before, drawn for the first time, is drawn black at first without anything said to be
        // compiling: what is drawn with it is measured once it's drawn
        [UnityTest]
        public IEnumerator AVariantNeverDrawnBefore_IsMeasuredOnceItsDrawn()
        {
            var model    = Floor();
            var material = new Material(NeverCompiledShader()) { color = Color.white };
            assets.Add(material);
            foreach (var renderable in Renderables(model))
            {
                var materials = renderable.meshRenderer.sharedMaterials;
                for (int i = 0; i < materials.Length; i++)
                    materials[i] = material;
                renderable.meshRenderer.sharedMaterials = materials;
            }
            var camera = Looking(roots, new Vector3(0, 2, 0), Vector3.down);
            var brightness = 0f;
            yield return Measured(() => InTheDark(() => Brightness(camera)), measured => brightness = measured);
            Assume.That(brightness, Is.GreaterThan(0.9f), "the shader is drawn");

            material.EnableKeyword("_ALPHATEST_ON");
            material.SetFloat("_Cutoff", 0);
            yield return Measured(() => InTheDark(() => Brightness(camera)), measured => brightness = measured);
            Assert.That(brightness, Is.GreaterThan(0.9f), "the white floor fills the camera's view");
        }

        // In the dark a floor without a lamp is black, also where it was drawn lit by the sky just before
        [UnityTest]
        public IEnumerator InTheDark_AFloorDrawnInTheLightBefore_IsBlack()
        {
            // the scene's own lights stay on in the dark: the floor is lit by the sky alone
            foreach (var light in Object.FindObjectsByType<Light>(FindObjectsInactive.Exclude))
            {
                if (!light.enabled)
                    continue;
                light.enabled = false;
                switchedOff.Add(light);
            }
            Floor();
            var camera = Looking(roots, new Vector3(0, 2, 0), Vector3.down);
            var inTheLight = 0f;
            yield return Measured(() => Brightness(camera), measured => inTheLight = measured);
            Assume.That(inTheLight, Is.GreaterThan(0.02f), "the sky lights the floor");

            var inTheDark = 1f;
            yield return Measured(() => InTheDark(() => Brightness(camera)), measured => inTheDark = measured);
            Assert.That(inTheDark, Is.LessThan(0.002f), "in the dark, the floor is black");
        }
    }
}
