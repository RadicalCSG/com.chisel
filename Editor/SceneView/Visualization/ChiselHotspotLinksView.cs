using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The links made by hand (ChiselHotspotLinks), drawn while the UV tool's Connect mode, which makes them, is on: a line
    // along each part of the edge the two surfaces share, with its order and what it sets; dotted between the surfaces
    // while they do not touch (the link waits)
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselHotspotLinksView
    {
        // a link that only sets the border
        static readonly Color kBorderOnlyColor = Color.white;

        static readonly List<Vector3> s_PolygonA = new(), s_PolygonB = new(), s_Shared = new();
        static GUIStyle s_LabelStyle;

        // Returns how many links are drawn: one whose surface is gone is not
        internal static int Draw()
        {
            var drawn = 0;
            s_LabelStyle ??= new GUIStyle(EditorStyles.whiteMiniLabel) { alignment = TextAnchor.MiddleCenter };
            var previousColor = Handles.color;
            foreach (var model in ChiselModelManager.Instance.Models)
            {
                if (!model || !model.isActiveAndEnabled)
                    continue;
                var links = ChiselHotspotLinks.LinksOf(model);
                if (links.Count == 0)
                    continue;
                var modelMatrix = model.transform.localToWorldMatrix;
                foreach (var link in links)
                {
                    // the border along one edge of a surface by itself: along that edge
                    if (link.single)
                    {
                        if (!ChiselHotspotLinks.Resolve(link, out var brush, out _) || !Polygon(brush, link.surfaceA, modelMatrix, s_PolygonA) ||
                            link.edge < 0 || link.edge >= s_PolygonA.Count)
                            continue;
                        var from = s_PolygonA[link.edge]; var to = s_PolygonA[(link.edge + 1) % s_PolygonA.Count];
                        Handles.color = kBorderOnlyColor;
                        Handles.DrawAAPolyLine(6, from, to);
                        Handles.Label((from + to) * 0.5f, $"#{link.order} border " + (link.border == ChiselHotspotBorderState.Hidden ? "hidden" : "shown"), s_LabelStyle);
                        drawn++;
                        continue;
                    }
                    if (!ChiselHotspotLinks.Resolve(link, out var brushA, out var brushB) ||
                        !Polygon(brushA, link.surfaceA, modelMatrix, s_PolygonA) || !Polygon(brushB, link.surfaceB, modelMatrix, s_PolygonB))
                        continue;
                    var color = link.automatic ? kBorderOnlyColor : (link.connect ? ChiselColors.HotspotConnect.Value : ChiselColors.HotspotDisconnect.Value);
                    var text  = $"#{link.order} " + (link.automatic ? "" : (link.connect ? "connected" : "disconnected")) +
                                (link.border == ChiselHotspotBorderState.Shown ? " border shown" : link.border == ChiselHotspotBorderState.Hidden ? " border hidden" : "");
                    Handles.color = color;
                    SharedSegments(s_PolygonA, s_PolygonB, s_Shared);
                    Vector3 at;
                    if (s_Shared.Count > 0)
                    {
                        for (int i = 0; i + 1 < s_Shared.Count; i += 2)
                            Handles.DrawAAPolyLine(6, s_Shared[i], s_Shared[i + 1]);
                        at = (s_Shared[0] + s_Shared[1]) * 0.5f;
                    } else
                    {
                        var ca = Center(s_PolygonA); var cb = Center(s_PolygonB);
                        Handles.DrawDottedLine(ca, cb, 4);
                        at = (ca + cb) * 0.5f;
                        text += " (not touching)";
                    }
                    Handles.Label(at, text.Trim(), s_LabelStyle);
                    drawn++;
                }
            }
            Handles.color = previousColor;
            return drawn;
        }

        // A brush polygon's corners in world space
        static bool Polygon(CSGTreeBrush brush, int polygon, Matrix4x4 modelMatrix, List<Vector3> corners)
        {
            corners.Clear();
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            if (!blob.IsCreated)
                return false;
            ref var mesh = ref blob.Value;
            if (polygon < 0 || polygon >= mesh.polygons.Length)
                return false;
            var matrix = modelMatrix * (Matrix4x4)brush.NodeToTreeSpaceMatrix;
            var first = mesh.polygons[polygon].firstEdge;
            for (int e = 0; e < mesh.polygons[polygon].edgeCount; e++)
                corners.Add(matrix.MultiplyPoint3x4(mesh.localVertices[mesh.halfEdges[first + e].vertexIndex]));
            return corners.Count >= 3;
        }

        static Vector3 Center(List<Vector3> corners)
        {
            var sum = Vector3.zero;
            foreach (var p in corners)
                sum += p;
            return sum / corners.Count;
        }

        // Where an edge of one polygon lies along an edge of the other: the parts both have, two points each
        static void SharedSegments(List<Vector3> a, List<Vector3> b, List<Vector3> shared)
        {
            shared.Clear();
            for (int i = 0; i < a.Count; i++)
            {
                var p0 = a[i]; var p1 = a[(i + 1) % a.Count];
                var length = Vector3.Distance(p0, p1);
                if (!(length > 0))
                    continue;
                var d = (p1 - p0) / length;
                var tolerance = 1e-4f * Mathf.Max(1, length);
                for (int j = 0; j < b.Count; j++)
                {
                    var q0 = b[j]; var q1 = b[(j + 1) % b.Count];
                    var t0 = Vector3.Dot(q0 - p0, d); var t1 = Vector3.Dot(q1 - p0, d);
                    if (Vector3.Distance(p0 + d * t0, q0) > tolerance || Vector3.Distance(p0 + d * t1, q1) > tolerance)
                        continue;
                    var from = Mathf.Max(0, Mathf.Min(t0, t1)); var to = Mathf.Min(length, Mathf.Max(t0, t1));
                    if (to - from <= tolerance)
                        continue;
                    shared.Add(p0 + d * from);
                    shared.Add(p0 + d * to);
                }
            }
        }
    }
}
