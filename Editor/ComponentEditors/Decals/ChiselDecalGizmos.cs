using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A selected decal's gizmo, in the Decal Handles color: its volume, or for a polygon decal its shape where its
    // surface has it now. Only when selected: an imported map has thousands of decals. A trim decal's box means nothing:
    // its editor draws its outline instead
    static class ChiselDecalGizmos
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawSelected(ChiselDecalComponent decal, GizmoType gizmoType)
        {
            if (decal.Shape == ChiselDecalShape.Box)
                ChiselDecalBoundsLines.DrawGizmo(decal, ChiselColors.DecalHandles.Value);
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawPolygon(ChiselPolygonDecalComponent decal, GizmoType gizmoType)
        {
            ChiselSurfaceShapes.Resolve(decal, out var frame, out var shape);
            ChiselPolygonDecalLines.Get(shape, s_Lines);
            Gizmos.color  = ChiselColors.DecalHandles.Value;
            Gizmos.matrix = frame;
            foreach (var line in s_Lines)
                Gizmos.DrawLineStrip(line, looped: false);
            Gizmos.matrix = Matrix4x4.identity;
        }

        // the smallest a decal without a size is drawn, so it can be found
        const float kMinimumDrawnSize = 0.1f;

        static readonly List<Vector3[]> s_Lines = new();
        static readonly Vector3[]     s_VolumeCorners = new Vector3[8];

        // The decals that draw nothing (ChiselDecalManager.DecalsDrawingNothing), selected or not, in the Problem Outline
        // color: few, so drawn at every repaint, and they follow their transforms and surfaces
        internal static void DrawDecalsDrawingNothing()
        {
            var decals = ChiselDecalManager.DecalsDrawingNothing;
            if (decals.Count == 0)
                return;
            var color = ChiselColors.ProblemOutline.Value;
            foreach (var decal in decals)
            {
                if (!decal)
                    continue;
                switch (decal)
                {
                    case ChiselPolygonDecalComponent polygonDecal:
                    {
                        ChiselSurfaceShapes.Resolve(polygonDecal, out var frame, out var shape);
                        using var scope = new Handles.DrawingScope(color, frame);
                        if (shape.controlPoints.Length < 2)
                        {
                            Handles.DrawWireCube(shape.controlPoints.Length == 1 ? shape.controlPoints[0].position : Vector2.zero, Vector3.one * kMinimumDrawnSize);
                            break;
                        }
                        ChiselPolygonDecalLines.Get(shape, s_Lines);
                        foreach (var line in s_Lines)
                        {
                            for (int i = 0; i + 1 < line.Length; i++)
                                Handles.DrawLine(line[i], line[i + 1]);
                        }
                        break;
                    }
                    case ChiselDecalComponent trim when trim.Shape == ChiselDecalShape.Trim:
                        DrawTrimProblem(trim, color);
                        break;
                    case ChiselDecalComponent boxDecal:
                        // a selected one shows where it meets the geometry, as any other does
                        if (Selection.Contains(boxDecal.gameObject) && !boxDecal.HasNoSize)
                            ChiselDecalBoundsLines.Draw(boxDecal, color);
                        else
                            DrawVolumeOutline(boxDecal, color);
                        break;
                }
            }
        }

        /// <summary>How a trim decal that draws nothing is outlined</summary>
        internal enum TrimProblemOutline
        {
            /// <summary>its halves and its edge, as when selected: it has an edge and a size (no material)</summary>
            Halves,
            /// <summary>the edge it lies on: it has no size</summary>
            Edge,
            /// <summary>its two surfaces: they share no edge</summary>
            Surfaces,
            /// <summary>a small box where it was last on an edge, or was made: it isn't on two surfaces</summary>
            Marker
        }

        internal static TrimProblemOutline TrimProblemOutlineOf(ChiselDecalComponent trim)
        {
            if (trim.Targets.Count < 2)
                return TrimProblemOutline.Marker;
            if (!ChiselTrimDecals.TryFindEdge(trim, out _, out _, out _))
                return TrimProblemOutline.Surfaces;
            return trim.HasNoSize ? TrimProblemOutline.Edge : TrimProblemOutline.Halves;
        }

        static readonly List<Vector3> s_SurfaceOutline = new();

        static void DrawTrimProblem(ChiselDecalComponent trim, Color color)
        {
            switch (TrimProblemOutlineOf(trim))
            {
                case TrimProblemOutline.Halves:
                    if (ChiselTrimHandles.DrawOutline(trim, color))
                        return;
                    break;
                case TrimProblemOutline.Edge:
                    if (ChiselTrimDecals.TryFindEdge(trim, out var model, out var edgeFrom, out var edgeTo) && model)
                    {
                        using (new Handles.DrawingScope(color, model.transform.localToWorldMatrix))
                            Handles.DrawAAPolyLine(4.0f, edgeFrom, edgeTo);
                        return;
                    }
                    break;
                case TrimProblemOutline.Surfaces:
                {
                    var drawn = false;
                    using (new Handles.DrawingScope(color))
                    {
                        for (int t = 0; t < 2; t++)
                        {
                            var target = trim.Targets[t];
                            if (!target.brush || !ChiselSurfaceShapes.SurfaceOutline(target.brush, target.surfaceIndex, s_SurfaceOutline, out _) ||
                                s_SurfaceOutline.Count < 2)
                                continue;
                            for (int i = 0; i < s_SurfaceOutline.Count; i++)
                                Handles.DrawLine(s_SurfaceOutline[i], s_SurfaceOutline[(i + 1) % s_SurfaceOutline.Count]);
                            drawn = true;
                        }
                    }
                    if (drawn)
                        return;
                    break;
                }
            }
            // with nothing else to show: where it is
            using (new Handles.DrawingScope(color))
                Handles.DrawWireCube(trim.transform.position, Vector3.one * kMinimumDrawnSize);
        }

        static void DrawVolumeOutline(ChiselDecalComponent decal, Color color)
        {
            var settings = decal.Settings;
            using var scope = new Handles.DrawingScope(color, decal.transform.localToWorldMatrix * (Matrix4x4)ChiselDecalSettings.SkewMatrix(settings.skew));
            if (decal.HasNoSize || settings.projection == ChiselDecalProjection.Omni)
            {
                var size = Vector3.Max(math.abs(settings.size), Vector3.one * kMinimumDrawnSize);
                if (settings.projection == ChiselDecalProjection.Omni)
                    size = Vector3.one * size.z;
                Handles.DrawWireCube(settings.center, size);
                return;
            }
            decal.GetCorners(s_VolumeCorners);
            for (int i = 0; i < 4; i++)
            {
                var next = (i + 1) % 4;
                Handles.DrawLine(s_VolumeCorners[i],     s_VolumeCorners[next]);
                Handles.DrawLine(s_VolumeCorners[4 + i], s_VolumeCorners[4 + next]);
                Handles.DrawLine(s_VolumeCorners[i],     s_VolumeCorners[4 + i]);
            }
        }
    }
}
