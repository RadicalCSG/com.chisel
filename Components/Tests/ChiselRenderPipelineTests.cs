using NUnit.Framework;
using UnityEngine.Rendering;
using UnityEngine.Rendering.Universal;

namespace Chisel.Components.Tests
{
    // Chisel only supports the Universal Render Pipeline (URP): its materials and shaders are made for it. The tests only
    // work on URP too: without it every material draws with the error shader, and the tests that render (light, shadows,
    // lightmaps) fail for reasons that have nothing to do with Chisel. This test says so when the project isn't set up.
    [TestFixture]
    public sealed class ChiselRenderPipelineTests
    {
        [Test]
        public void TheTestsRunOnURP() => AssertURP();

        /// <summary>Fails when the project doesn't render with URP: for the SetUp of tests that look at what is rendered</summary>
        public static void AssertURP()
        {
            Assert.That(GraphicsSettings.currentRenderPipeline, Is.InstanceOf<UniversalRenderPipelineAsset>(),
                        "the project doesn't render with URP (Project Settings > Graphics, and Quality)");
        }
    }
}
