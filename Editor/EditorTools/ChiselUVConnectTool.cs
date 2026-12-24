using System.Collections.Generic;
using Chisel.Core;
using Chisel.Components;
using UnityEngine;
using UnityEditor;

namespace Chisel.Editors
{
    // The UV tool's Connect mode.
    // Dragging from a hotspot mapped surface onto another connects the two: the other takes the first one's material, and
    // loses its own links when it had another hotspot material. Dragging between two that are connected disconnects them.
    // Clicking an edge of a hotspot mapped surface (it lights up under the mouse) hides the border along it, or brings it back.
    // The links there are, made here or in the surface settings, are shown (ChiselHotspotLinksView).
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselUVConnectTool
    {
        readonly static int kSurfaceConnectHash  = "SurfaceConnect".GetHashCode();

        // True when the Scene view needs a repaint
        internal static bool OnSceneGUI(Rect dragArea)
        {
            var repaint = false;
            // under what is dragged or under the mouse
            if (Event.current.type == EventType.Repaint)
                ChiselHotspotLinksView.Draw();
            if (Event.current.type == EventType.MouseMove)
                repaint = UpdateHoverEdge(Event.current.mousePosition);
            repaint = ChiselUVToolCommon.UpdateSurfaceHover(dragArea, SelectionType.Replace) || repaint;
            return SurfaceConnectTool(dragArea) || repaint;
        }

        static bool             s_Connecting;
        static SurfaceReference s_Target;
        static bool             s_Disconnects;
        static Vector3          s_End;
        static readonly List<SurfaceReference> s_FoundSurfaces = new();

        static bool SurfaceConnectTool(Rect dragArea)
        {
            var id = GUIUtility.GetControlID(kSurfaceConnectHash, FocusType.Keyboard, dragArea);
            switch (Event.current.GetTypeForControl(id))
            {
                case EventType.MouseDown: s_Connecting = false; s_Target = null; break;
                // before the tool lets go of what it dragged
                case EventType.MouseUp:
                {
                    if (s_Connecting && ChiselUVToolCommon.ToolIsDragging && ChiselUVToolCommon.IsToolEnabled(id))
                        ConnectDragged();
                    else if (!ChiselUVToolCommon.ToolIsDragging && ChiselUVToolCommon.IsToolEnabled(id) && s_Edge >= 0)
                        ToggleEdgeBorder();
                    s_Connecting = false;
                    break;
                }
            }
            if (!ChiselUVToolCommon.SurfaceToolBase(id, dragArea, anySurface: true))
                return false;

            var needRepaint = false;
            switch (Event.current.GetTypeForControl(id))
            {
                case EventType.Repaint:
                {
                    if (ChiselUVToolCommon.ToolIsDragging && s_Connecting)
                        RenderConnection();
                    else if (!ChiselUVToolCommon.ToolIsDragging && s_Edge >= 0)
                        RenderHoverEdge();
                    break;
                }
                case EventType.MouseDrag:
                {
                    if (!ChiselUVToolCommon.IsToolEnabled(id))
                        break;
                    var mousePosition = Event.current.mousePosition;
                    if (ChiselUVToolCommon.StartToolDragging())
                        s_Connecting = ChiselUVToolCommon.IsHotspotMapped(ChiselUVToolCommon.StartSurfaceReference);
                    if (s_Connecting)
                    {
                        UpdateTarget(mousePosition);
                        needRepaint = true;
                    }
                    break;
                }
            }
            return needRepaint;
        }

        // The edge of a hotspot mapped surface under the mouse, if it is this close to one (pixels)
        const float kEdgePickDistance = 6;
        static SurfaceReference s_EdgeSurface;
        static int              s_Edge = -1;
        static Vector3          s_EdgeFrom, s_EdgeTo;

        static bool UpdateHoverEdge(Vector2 mousePosition)
        {
            var before = s_Edge; var beforeSurface = s_EdgeSurface;
            s_Edge = -1; s_EdgeSurface = null;
            s_FoundSurfaces.Clear();
            if (ChiselClickSelectionManager.FindSurfaceReferences(mousePosition, false, s_FoundSurfaces, out _, out var surface) &&
                !ReferenceEquals(surface, null) && ChiselUVToolCommon.IsHotspotMapped(surface))
            {
                var modelMatrix = ChiselNodeHierarchyManager.FindModelTransformMatrixOfTransform(surface.node.transform);
                var best = kEdgePickDistance;
                for (int edge = 0; ChiselHotspotLinks.EdgeOf(surface.brush, surface.surfaceIndex, edge, out var from, out var to); edge++)
                {
                    var a = modelMatrix.MultiplyPoint3x4(from); var b = modelMatrix.MultiplyPoint3x4(to);
                    var distance = HandleUtility.DistanceToLine(a, b);
                    if (distance >= best)
                        continue;
                    best = distance;
                    s_Edge = edge; s_EdgeSurface = surface; s_EdgeFrom = a; s_EdgeTo = b;
                }
            }
            return s_Edge != before || !Equals(s_EdgeSurface, beforeSurface);
        }

        // clicking hides the border along it, or, when it has none, brings it back
        static void RenderHoverEdge()
        {
            var hidden = ChiselHotspotLinks.EdgeBorderOf(s_EdgeSurface, s_Edge) == ChiselHotspotBorderState.Hidden;
            ChiselOutlineRenderer.DrawLine(s_EdgeFrom, s_EdgeTo, hidden ? ChiselColors.HotspotHiddenEdgeBorder.Value : ChiselColors.HotspotEdgeBorder.Value, LineMode.NoZTest, 4, 0);
        }

        static void ToggleEdgeBorder()
        {
            var model = s_EdgeSurface.node ? s_EdgeSurface.node.hierarchyItem.Model : null;
            if (!model || !ChiselLockGUI.TryRecord(model, "Hotspot Edge Border"))
                return;
            var hidden = ChiselHotspotLinks.EdgeBorderOf(s_EdgeSurface, s_Edge) == ChiselHotspotBorderState.Hidden;
            ChiselHotspotLinks.SetEdgeBorder(s_EdgeSurface, s_Edge, hidden ? ChiselHotspotBorderState.Automatic : ChiselHotspotBorderState.Hidden);
            EditorUtility.SetDirty(model);
        }

        static void UpdateTarget(Vector2 mousePosition)
        {
            var start = ChiselUVToolCommon.StartSurfaceReference;
            s_Target = null;
            s_End    = ChiselUVToolCommon.s_WorldIntersection;
            s_FoundSurfaces.Clear();
            if (!ChiselClickSelectionManager.FindSurfaceReferences(mousePosition, false, s_FoundSurfaces, out var intersection, out var surface) ||
                ReferenceEquals(surface, null) || ReferenceEquals(start, null) || start.Equals(surface))
                return;
            s_End = intersection.worldPlaneIntersection;
            if (!ChiselHotspotLinks.ModelOfSurfaces(start, surface))
                return;
            s_Target      = surface;
            s_Disconnects = ChiselHotspotLinks.StateOf(start, surface) == ChiselHotspotLinkState.Connected;
        }

        // they will be connected, or they are and will be disconnected; white: nothing to connect to
        static void RenderConnection()
        {
            var color = ReferenceEquals(s_Target, null) ? Color.white : (s_Disconnects ? ChiselColors.HotspotDisconnect.Value : ChiselColors.HotspotConnect.Value);
            ChiselOutlineRenderer.DrawLine(ChiselUVToolCommon.s_WorldStartPosition, s_End, color, LineMode.NoZTest, 4, 0);
            HandleRendering.RenderVertexBox(s_End);
        }

        static void ConnectDragged()
        {
            var source = ChiselUVToolCommon.StartSurfaceReference;
            var target = s_Target;
            s_Target = null;
            if (ReferenceEquals(source, null) || ReferenceEquals(target, null) || source.Equals(target))
                return;
            var model = ChiselHotspotLinks.ModelOfSurfaces(source, target);
            if (!model)
                return;
            if (s_Disconnects)
            {
                if (!ChiselLockGUI.TryRecord(model, "Hotspot Disconnect"))
                    return;
                ChiselHotspotLinks.Disconnect(source, target);
                EditorUtility.SetDirty(model);
                return;
            }
            if (!ChiselLockGUI.TryRecord(new Object[] { model, target.node }, "Hotspot Connect"))
                return;
            var material = source.RenderMaterial;
            if (target.RenderMaterial != material)
            {
                if (ChiselUVToolCommon.IsHotspotMapped(target))
                    ChiselHotspotLinks.ResetAllOf(target);
                target.RenderMaterial = material;
            }
            ChiselHotspotLinks.Connect(source, target);
            EditorUtility.SetDirty(model);
            EditorUtility.SetDirty(target.node);
        }
    }
}
