using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A torus's texture as it's drawn, in the mesh its model makes
    [TestFixture]
    public class ChiselTorusUVMeshTests
    {
        readonly List<GameObject> roots = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
                if (root) Object.DestroyImmediate(root);
            roots.Clear();
            Update();
            SceneLeftClean.Restore(remembered);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // Where each of its pieces meets the next, the texture is as far along the ring all the way round the tube, but for
        // where the ring's texture starts and ends
        [Test]
        public void RoundItsTube_TheTextureDoesNotShift()
        {
            var model = new GameObject("model").AddComponent<ChiselModelComponent>();
            roots.Add(model.gameObject);
            var torus = new GameObject("torus").AddComponent<ChiselTorusComponent>();
            torus.transform.SetParent(model.transform, false);
            torus.transform.localPosition = new Vector3(3, -2, 5);
            torus.transform.localRotation = Quaternion.Euler(20, 40, 10);
            torus.definition.settings.outerDiameter      = 4;
            torus.definition.settings.tubeWidth          = 1.5f;
            torus.definition.settings.tubeHeight         = 1;
            torus.definition.settings.horizontalSegments = 8;
            torus.definition.settings.verticalSegments   = 6;
            torus.OnValidate();
            Update();

            var usAtAngle = new Dictionary<int, List<float>>();
            var toTorus   = Matrix4x4.TRS(torus.transform.localPosition, torus.transform.localRotation, Vector3.one).inverse;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || !renderable.HasGeometry ||
                    (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var vertices = renderable.sharedMesh.vertices;
                var uvs      = renderable.sharedMesh.uv;
                for (int v = 0; v < vertices.Length; v++)
                {
                    var position = toTorus.MultiplyPoint3x4(vertices[v]);
                    var angle    = ((Mathf.RoundToInt(Mathf.Atan2(position.z, position.x) * Mathf.Rad2Deg * 10) % 3600) + 3600) % 3600;
                    if (!usAtAngle.TryGetValue(angle, out var us))
                        usAtAngle[angle] = us = new List<float>();
                    if (!us.Exists(u => Mathf.Abs(u - uvs[v].x) < 1e-3f))
                        us.Add(uvs[v].x);
                }
            }
            Assert.That(usAtAngle.Count, Is.EqualTo(8), "the places its pieces meet");
            var cuts = 0;
            foreach (var (angle, us) in usAtAngle)
            {
                if (us.Count == 1)
                    continue;
                cuts++;
                Assert.That(us.Count, Is.EqualTo(2), $"at {angle * 0.1f} degrees: {string.Join(", ", us)}");
            }
            Assert.That(cuts, Is.EqualTo(1), "where its texture starts and ends");
        }
    }
}
