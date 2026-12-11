using System.Collections.Generic;
using UnityEngine;

namespace Chisel.Core
{
    // Draws the lines of a cube sphere's grid (BrushMeshFactory.GetCubeSphereLines), as the other sphere's are
    static class CubeSphereOutline
    {
        const float kLineThickness = 0.75f;

        public static void Draw(IChiselHandles handles, List<Vector3> lines, Color baseColor)
        {
            Draw(handles, lines, handles.GetStateColor(baseColor, false, false), LineMode.ZTest);
            Draw(handles, lines, handles.GetStateColor(baseColor, false, true),  LineMode.NoZTest);
            handles.color = baseColor;
        }

        static void Draw(IChiselHandles handles, List<Vector3> lines, Color color, LineMode lineMode)
        {
            color.a *= 0.6f;
            handles.color = color;
            for (int i = 0; i < lines.Count; i += 2)
                handles.DrawLine(lines[i], lines[i + 1], lineMode: lineMode, thickness: kLineThickness);
        }

        // as a placement preview
        public static void DrawDotted(IChiselHandleRenderer renderer, List<Vector3> lines)
        {
            var previous = renderer.color;
            var color    = previous;
            color.a *= 0.6f;
            renderer.color = color;
            for (int i = 0; i < lines.Count; i += 2)
                renderer.RenderLine(lines[i], lines[i + 1]);
            renderer.color = previous;
        }
    }
}
