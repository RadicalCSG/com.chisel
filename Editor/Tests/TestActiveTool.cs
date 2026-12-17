using System;
using UnityEditor;
using UnityEditor.EditorTools;

namespace Chisel.Editors.Tests
{
    /// <summary>The Scene view's tool and its context, put back as they were when disposed. Without a tool
    /// ever in use it is Unity's Move tool afterwards: one left on would go on with what it was doing in the next test, and
    /// with none a Scene view's handles can't be taken hold of.</summary>
    sealed class TestActiveTool : IDisposable
    {
        readonly Type context, tool;

        public TestActiveTool() : this(ToolManager.activeContextType, ToolManager.activeToolType) { }

        // tool: null when none was ever in use since Unity started, as when it runs tests from the command line
        internal TestActiveTool(Type context, Type tool)
        {
            this.context = context;
            this.tool    = tool;
        }

        public void Dispose()
        {
            if (context != null && ToolManager.activeContextType != context)
                ToolManager.SetActiveContext(context);
            if (ToolManager.activeToolType == tool)
                return;
            if (tool != null)
                ToolManager.SetActiveTool(tool);
            else
                Tools.current = Tool.Move;
        }
    }
}
