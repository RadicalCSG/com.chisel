using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    public sealed class TestActiveToolTests
    {
        TestActiveTool activeTool;

        [SetUp]    public void SetUp()    { activeTool = new TestActiveTool(); }
        [TearDown] public void TearDown() { activeTool.Dispose(); }

        // without a tool in use, the one a test used isn't in use any more
        [Test]
        public void WithoutATool_TheTestsToolIsPutAway()
        {
            Tools.current = Tool.None;
            var before = ToolManager.activeToolType;
            using (new TestActiveTool())
            {
                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
                Assume.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselPolygonDecalTool)));
            }
            Assert.That(ToolManager.activeToolType, Is.EqualTo(before));
            Assert.That(Tools.current, Is.EqualTo(Tool.None));
        }

        // nor is it when no tool was ever in use: a Scene view's handles can be dragged afterwards
        [Test]
        public void WithoutAToolEver_TheTestsToolIsPutAway()
        {
            using (new TestActiveTool(ToolManager.activeContextType, null))
                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
            Assert.That(Tools.current, Is.EqualTo(Tool.Move));
            var position = Vector3.zero;
            using var view = new SceneViewMouse(() => position = SceneHandles.Slider1DHandle(1234, Axis.X, position, Vector3.right, 1, 0.2f, null),
                                                Vector3.zero, Quaternion.Euler(50, 20, 0), 2);
            view.DragTo(Vector3.zero, Vector3.right);
            Assert.That(position.x, Is.EqualTo(1).Within(0.005f));
        }

        [Test]
        public void TheToolAndContextBefore_AreUsedAgain()
        {
            ToolManager.SetActiveContext<ChiselToolsContext>();
            ToolManager.SetActiveTool<ChiselUVTool>();
            using (new TestActiveTool())
            {
                ToolManager.SetActiveContext<GameObjectToolContext>();
                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
            }
            Assert.That(ToolManager.activeContextType, Is.EqualTo(typeof(ChiselToolsContext)));
            Assert.That(ToolManager.activeToolType,    Is.EqualTo(typeof(ChiselUVTool)));
        }
    }
}
