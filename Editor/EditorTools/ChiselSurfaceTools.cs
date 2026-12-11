using System;
using UnityEditor.EditorTools;

namespace Chisel.Editors
{
    /// <summary>
    /// The tools that work on surfaces. While one is in use a selected brush or generator stands for all its surfaces;
    /// with any other tool selecting one selects none of them
    /// </summary>
    public static class ChiselSurfaceTools
    {
        public static bool IsSurfaceTool(Type toolType)
        {
            return toolType == typeof(ChiselUVTool)        ||
                   toolType == typeof(ChiselExtrudeTool)   ||
                   toolType == typeof(ChiselPaintTool)     ||
                   toolType == typeof(ChiselSurfaceShapeTool);
        }

        public static bool IsActive => IsSurfaceTool(ToolManager.activeToolType);
    }
}
