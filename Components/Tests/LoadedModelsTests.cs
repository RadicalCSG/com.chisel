using NUnit.Framework;
using UnityEngine;
using UnityEngine.SceneManagement;

namespace Chisel.Components.Tests
{
    public sealed class LoadedModelsTests
    {
        GameObject root;
        (Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            if (root)
                Object.DestroyImmediate(root);
            SceneLeftClean.Restore(remembered);
        }

        [Test]
        public void WithoutAModel_ThereIsNothingToReport()
        {
            Assert.That(LoadedModels.Describe(), Is.Null);
        }

        [Test]
        public void ALoadedModel_IsReportedByName([Values(true, false)] bool active)
        {
            root = new GameObject("Left behind");
            root.SetActive(active);
            root.AddComponent<ChiselModelComponent>();

            Assert.That(LoadedModels.Describe(), Does.Contain("'Left behind'"));
        }
    }
}
