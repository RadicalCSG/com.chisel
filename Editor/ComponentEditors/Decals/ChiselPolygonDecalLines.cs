using System.Collections.Generic;
using Chisel.Core;
using UnityEngine;

namespace Chisel.Editors
{
    /// <summary>The lines of a polygon decal's shape, for drawing it</summary>
    static class ChiselPolygonDecalLines
    {
        /// <summary>Every outline of a shape and its mirror images, each a closed line with its curves as the handles draw
        /// them, in the XY plane</summary>
        internal static void Get(Curve2D shape, List<Vector3[]> lines)
        {
            lines.Clear();
            if (shape?.controlPoints == null || shape.controlPoints.Length < 2)
                return;
            var outline = SceneHandles.Curve2DHandleUtility.GetOutline(shape, SceneHandles.kCurveEdges);
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                var start = outline.sideStarts[shape.OutlineStart(o)];
                var end   = outline.sideStarts[shape.OutlineEnd(o)];
                lines.Add(outline.points[start..end]);
            }
            SceneHandles.Curve2DHandleUtility.GetMirrorImages(shape, outline, lines);
        }
    }
}
