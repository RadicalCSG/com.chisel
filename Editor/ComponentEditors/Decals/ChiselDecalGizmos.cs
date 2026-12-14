using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // A selected decal's gizmo, in the Decal Handles color: its volume, or for a polygon decal its outline where its
    // surface has it now. Only when selected: an imported map has thousands of decals. A trim decal's box means nothing:
    // its editor draws its outline instead
    static class ChiselDecalGizmos
    {
        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawSelected(ChiselDecalComponent decal, GizmoType gizmoType)
        {
            if (decal.Shape == ChiselDecalShape.Box)
                DrawVolume(decal);
        }

        [DrawGizmo(GizmoType.Selected | GizmoType.Active)]
        static void DrawPolygon(ChiselPolygonDecalComponent decal, GizmoType gizmoType)
        {
            var corners = new List<Vector2>(decal.Polygon.Count);
            ChiselSurfaceShapes.Resolve(decal, out var frame, corners);
            Gizmos.color  = ChiselColors.DecalHandles.Value;
            Gizmos.matrix = frame;
            for (int i = 0; i < corners.Count; i++)
                Gizmos.DrawLine(corners[i], corners[(i + 1) % corners.Count]);
            Gizmos.matrix = Matrix4x4.identity;
        }

        // the smallest a decal without a size is drawn, so it can be found
        const float kMinimumDrawnSize = 0.1f;

        static readonly List<Vector2> s_Corners = new();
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
                        ChiselSurfaceShapes.Resolve(polygonDecal, out var frame, s_Corners);
                        using var scope = new Handles.DrawingScope(color, frame);
                        if (s_Corners.Count < 2)
                        {
                            Handles.DrawWireCube(s_Corners.Count == 1 ? s_Corners[0] : Vector2.zero, Vector3.one * kMinimumDrawnSize);
                            break;
                        }
                        for (int i = 0; i < s_Corners.Count; i++)
                            Handles.DrawLine(s_Corners[i], s_Corners[(i + 1) % s_Corners.Count]);
                        break;
                    }
                    case ChiselDecalComponent trim when trim.Shape == ChiselDecalShape.Trim:
                        DrawTrimProblem(trim, color);
                        break;
                    case ChiselDecalComponent boxDecal:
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
                    if (ChiselDecalEditor.DrawTrimOutline(trim, color))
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

        static void DrawVolume(ChiselDecalComponent decal)
        {
            var settings = decal.Settings;
            Gizmos.color = ChiselColors.DecalHandles.Value;
            if (settings.projection == ChiselDecalProjection.Omni)
            {
                // how far it reaches; the image lies on each surface it reaches
                Gizmos.matrix = decal.transform.localToWorldMatrix;
                var reach = math.abs(settings.size.z);
                if (settings.reach == ChiselDecalReach.Cube)
                    Gizmos.DrawWireCube(settings.center, new Vector3(reach, reach, reach));
                else
                    Gizmos.DrawWireSphere(settings.center, reach * 0.5f);
                Gizmos.matrix = Matrix4x4.identity;
                return;
            }
            Gizmos.matrix = decal.transform.localToWorldMatrix * (Matrix4x4)ChiselDecalSettings.SkewMatrix(settings.skew);
            var corners = new Vector3[8];
            decal.GetCorners(corners);
            for (int i = 0; i < 4; i++)
            {
                var next = (i + 1) % 4;
                Gizmos.DrawLine(corners[i], corners[next]);
                Gizmos.DrawLine(corners[4 + i], corners[4 + next]);
                Gizmos.DrawLine(corners[i], corners[4 + i]);
            }
            // Which way the image goes, and which way is up in it
            var center = (Vector3)settings.center;
            var depth  = math.abs(settings.size.z) * 0.5f;
            Gizmos.DrawLine(center, center + new Vector3(0, 0, depth));
            var height = math.abs(settings.size.y) * 0.5f;
            Gizmos.DrawLine(center, center + new Vector3(0, height * 0.5f, 0));
            Gizmos.matrix = Matrix4x4.identity;
        }
    }
}
