using System;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselEditGeneratorToolTests
    {
        TestActiveTool    activeTool;
        VisualizationMode previousMode;

        [SetUp]
        public void SetUp()
        {
            activeTool   = new TestActiveTool();
            previousMode = ChiselOutlineRenderer.VisualizationMode;
        }

        [TearDown]
        public void TearDown()
        {
            activeTool.Dispose();
            ChiselOutlineRenderer.VisualizationMode = previousMode;
        }

        // Another tool, like move, can leave every brush's outline shown; coming back to the edit tool hides them again
        [Test]
        public void ComingBackFromTheMoveTool_HidesTheBrushOutlines()
        {
            ToolManager.SetActiveTool<ChiselEditGeneratorTool>();
            Tools.current = Tool.Move;
            ChiselOutlineRenderer.VisualizationMode = VisualizationMode.Outline;

            ToolManager.SetActiveTool<ChiselEditGeneratorTool>();

            Assert.That(ChiselOutlineRenderer.VisualizationMode, Is.EqualTo(VisualizationMode.None));
        }
    }
}
