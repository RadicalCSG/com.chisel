using System.Collections.Generic;
using UnityEngine;

namespace Chisel.Core
{
    // Draws the lines of a cube sphere's grid (BrushMeshFactory.GetCubeSphereLines), as the other sphere's are
    static class CubeSphereOutline
    {
        public static void Draw(IChiselHandleRenderer renderer, List<Vector3> lines)
        {
            var previous = renderer.color;
            renderer.color = ChiselHandleColors.Segment(previous);
            for (int i = 0; i < lines.Count; i += 2)
                renderer.RenderLine(lines[i], lines[i + 1]);
            renderer.color = previous;
        }
    }
}
