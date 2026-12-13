using System.Collections;
using System.Collections.Generic;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.SceneManagement;
using UnityEngine;
using UnityEngine.SceneManagement;
using UnityEngine.TestTools;
using static Chisel.Components.Tests.ChiselBakeScene;

namespace Chisel.Components.Tests
{
    // The package's paint test shaders light like URP Lit: a painted sphere looks the same as a Lit sphere whose albedo
    // is the painted albedo, pixel for pixel, in a scene of their own with a light and a camera
    [TestFixture]
    public class ChiselPaintShaderTests
    {
        const string kPaintColor = "Chisel/Test/Paint Color";
        const string kPaintValue = "Chisel/Test/Paint Value";
        const string kLit        = "Universal Render Pipeline/Lit";
        const int    kSize       = 48;
        const int    kTolerance  = 2;  // of 255, for rounding

        static readonly Color kBaseColor  = new(0.8f, 0.6f, 0.4f, 1);
        static readonly Color kValueColor = new(0.1f, 0.3f, 0.9f, 1);
        static readonly Color kPaint      = new(0.5f, 1.0f, 0.25f, 1);

        readonly List<Object> created = new();
        Scene scene;

        [SetUp]
        public void SetUp()
        {
            scene = EditorSceneManager.NewPreviewScene();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var obj in created)
            {
                if (obj) Object.DestroyImmediate(obj);
            }
            created.Clear();
            EditorSceneManager.ClosePreviewScene(scene);
        }

        [UnityTest]
        public IEnumerator ColorPaint_Unpainted_LooksLikeLit()
        {
            return Compared(Material(kPaintColor, kBaseColor), Color.white, 0, Material(kLit, kBaseColor));
        }

        [UnityTest]
        public IEnumerator ColorPaint_MultipliesTheAlbedo_LikeLitWithThePaintedAlbedo()
        {
            return Compared(Material(kPaintColor, kBaseColor), kPaint, 0, Material(kLit, Multiplied(kBaseColor, kPaint)));
        }

        [UnityTest]
        public IEnumerator ValuePaint_AtZero_LooksLikeLit()
        {
            return Compared(ValueMaterial(), Color.white, 0, Material(kLit, kBaseColor));
        }

        [UnityTest]
        public IEnumerator ValuePaint_AtOne_LooksLikeLitWithTheValueColor()
        {
            return Compared(ValueMaterial(), Color.white, 1, Material(kLit, kValueColor));
        }

        // Each pass compiles, the deferred one too, which the forward renderer doesn't draw with
        [TestCase(kPaintColor)]
        [TestCase(kPaintValue)]
        public void PaintShader_CompilesEveryPass(string shaderName)
        {
            var material = Material(shaderName, kBaseColor);
            for (int pass = 0; pass < material.passCount; pass++)
                ShaderUtil.CompilePass(material, pass, forceSync: true);
            var errors = new List<string>();
            foreach (var message in ShaderUtil.GetShaderMessages(material.shader))
            {
                if (message.severity == UnityEditor.Rendering.ShaderCompilerMessageSeverity.Error)
                    errors.Add($"{message.message} ({message.file}:{message.line})");
            }
            Assert.That(errors, Is.Empty);
            Assert.That(material.FindPass("GBuffer"), Is.GreaterThanOrEqualTo(0), "the deferred pass");
        }

        // Lit's albedo for a base color times a vertex color: vertex colors are used as they are, colors set on a
        // material are converted to the color space
        static Color Multiplied(Color baseColor, Color vertexColor)
        {
            if (QualitySettings.activeColorSpace != ColorSpace.Linear)
                return baseColor * vertexColor;
            return (baseColor.linear * vertexColor).gamma;
        }

        Material Material(string shaderName, Color baseColor)
        {
            var shader = Shader.Find(shaderName);
            Assert.That(shader, Is.Not.Null, shaderName);
            var material = new Material(shader);
            created.Add(material);
            material.SetColor("_BaseColor", baseColor);
            return material;
        }

        Material ValueMaterial()
        {
            var material = Material(kPaintValue, kBaseColor);
            material.SetColor("_ValueColor", kValueColor);
            return material;
        }

        IEnumerator Compared(Material painted, Color vertexColor, float value, Material lit)
        {
            var camera = Setup(out var renderer, vertexColor, value);
            Color32[] paintedImage = null, litImage = null;
            renderer.sharedMaterial = painted;
            yield return Measured(() => Image(camera), image => paintedImage = image);
            renderer.sharedMaterial = lit;
            yield return Measured(() => Image(camera), image => litImage = image);

            var largest = 0;
            var lit255  = 0;
            for (int i = 0; i < paintedImage.Length; i++)
            {
                largest = Mathf.Max(largest, Mathf.Abs(paintedImage[i].r - litImage[i].r),
                                             Mathf.Abs(paintedImage[i].g - litImage[i].g),
                                             Mathf.Abs(paintedImage[i].b - litImage[i].b));
                lit255 = Mathf.Max(lit255, litImage[i].r, litImage[i].g, litImage[i].b);
            }
            Assert.That(lit255, Is.GreaterThan(32), "the sphere is drawn and lit");
            Assert.That(largest, Is.LessThanOrEqualTo(kTolerance), "the largest difference to Lit, of 255");
        }

        // A sphere with a vertex color and a TEXCOORD2.x for all its vertices, a light from above left of the camera so
        // the sphere has a highlight, and the camera looking at it
        Camera Setup(out MeshRenderer renderer, Color vertexColor, float value)
        {
            var builtin = Resources.GetBuiltinResource<Mesh>("New-Sphere.fbx");
            Assert.That(builtin, Is.Not.Null, "Unity's sphere");
            var mesh = Object.Instantiate(builtin);
            created.Add(mesh);
            var colors = new Color[mesh.vertexCount];
            var values = new Vector4[mesh.vertexCount];
            for (int i = 0; i < colors.Length; i++)
            {
                colors[i] = vertexColor;
                values[i] = new Vector4(value, 0, 0, 0);
            }
            mesh.colors = colors;
            mesh.SetUVs(2, values);

            var sphere = new GameObject("sphere");
            created.Add(sphere);
            SceneManager.MoveGameObjectToScene(sphere, scene);
            sphere.AddComponent<MeshFilter>().sharedMesh = mesh;
            renderer = sphere.AddComponent<MeshRenderer>();

            var lightObject = new GameObject("light");
            created.Add(lightObject);
            SceneManager.MoveGameObjectToScene(lightObject, scene);
            lightObject.transform.rotation = Quaternion.LookRotation(new Vector3(0.4f, -0.5f, 1));
            var light = lightObject.AddComponent<Light>();
            light.type = LightType.Directional;

            var cameraObject = new GameObject("camera");
            created.Add(cameraObject);
            SceneManager.MoveGameObjectToScene(cameraObject, scene);
            cameraObject.transform.SetPositionAndRotation(new Vector3(0, 0, -2.5f), Quaternion.identity);
            var camera = cameraObject.AddComponent<Camera>();
            camera.enabled         = false;
            camera.scene           = scene;
            camera.clearFlags      = CameraClearFlags.SolidColor;
            camera.backgroundColor = Color.black;
            camera.fieldOfView     = 30;
            return camera;
        }

        static Color32[] Image(Camera camera)
        {
            var target = RenderTexture.GetTemporary(kSize, kSize, 24);
            var image  = new Texture2D(kSize, kSize, TextureFormat.RGBA32, false);
            var active = RenderTexture.active;
            try
            {
                camera.targetTexture = target;
                camera.Render();
                RenderTexture.active = target;
                image.ReadPixels(new Rect(0, 0, kSize, kSize), 0, 0);
                image.Apply();
                return image.GetPixels32();
            }
            finally
            {
                RenderTexture.active = active;
                camera.targetTexture = null;
                RenderTexture.ReleaseTemporary(target);
                Object.DestroyImmediate(image);
            }
        }
    }
}
