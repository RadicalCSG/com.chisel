using System;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;

namespace Chisel.Editors.Tests
{
    [TestFixture]
    public sealed class ChiselEditGeneratorToolTests
    {
        Type              previousTool;
        VisualizationMode previousMode;

        [SetUp]
        public void SetUp()
        {
            previousTool = ToolManager.activeToolType;
            previousMode = ChiselOutlineRenderer.VisualizationMode;
        }

        [TearDown]
        public void TearDown()
        {
            if (ToolManager.activeToolType != previousTool && previousTool != null)
                ToolManager.SetActiveTool(previousTool);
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
