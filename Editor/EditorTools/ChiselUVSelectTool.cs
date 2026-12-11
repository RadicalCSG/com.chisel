using System.Collections.Generic;
using Chisel.Components;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors
{
    // The UV tool's Select mode: a click selects the surface under the mouse, dragging a rectangle every surface that can
    // be seen and is completely inside it; nothing under the mouse or inside the rectangle deselects everything. The keys held when the mouse was pressed decide whether they're added or taken away. The drag's state
    // is reset on entering play mode, as a domain reload would.
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.AutoStaticsCleanup]
#endif
    static partial class ChiselUVSelectTool
    {
        internal enum Step
        {
            None,
            Pressed,
            Dragged,
            Clicked,    // released without dragging
            Released,   // released after dragging
            Cancelled
        }

        static readonly int kSurfaceSelectHash = "SurfaceSelect".GetHashCode();

        static int           s_ControlID;
        static Vector2       s_Start;
        static Vector2       s_Current;
        static bool          s_Dragged;
        static SelectionType s_PressType;
        // the key up of an Escape that cancelled a drag, which would otherwise deselect everything
        static bool          s_SwallowEscape;

        static bool Holding => s_ControlID != 0 && GUIUtility.hotControl == s_ControlID;
        internal static bool Dragging => Holding && s_Dragged;
        internal static SelectionType PressType => s_PressType;

        internal static Rect Rect => Rect.MinMaxRect(Mathf.Min(s_Start.x, s_Current.x), Mathf.Min(s_Start.y, s_Current.y),
                                                     Mathf.Max(s_Start.x, s_Current.x), Mathf.Max(s_Start.y, s_Current.y));

        internal static void Cancel()
        {
            if (Holding)
                GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
            s_Dragged = false;
        }

        // What the event means for the press that's held, or starts one (canStart). Raw event types: a drag or release
        // outside the current clip reads as Ignore.
        internal static Step HandleEvent(Event evt, int id, bool canStart)
        {
            switch (evt.rawType)
            {
                case EventType.MouseDown:
                {
                    if (!canStart || evt.button != 0 || evt.alt || GUIUtility.hotControl != 0)
                        return Step.None;
                    GUIUtility.hotControl = GUIUtility.keyboardControl = id;
                    s_ControlID     = id;
                    s_Start         = evt.mousePosition;
                    s_Current       = evt.mousePosition;
                    s_Dragged       = false;
                    s_SwallowEscape = false;
                    s_PressType     = ChiselRectSelectionManager.GetSelectionType(evt);
                    evt.Use();
                    return Step.Pressed;
                }
                case EventType.MouseDrag:
                {
                    if (!Holding)
                        return Step.None;
                    s_Current = evt.mousePosition;
                    evt.Use();
                    if (!s_Dragged && (s_Current - s_Start).magnitude <= ChiselBrushMarquee.kDragThreshold)
                        return Step.None;
                    s_Dragged = true;
                    return Step.Dragged;
                }
                case EventType.MouseUp:
                {
                    if (evt.button != 0 || !Holding)
                        return Step.None;
                    s_Current = evt.mousePosition;
                    var dragged = s_Dragged;
                    Cancel();
                    evt.Use();
                    return dragged ? Step.Released : Step.Clicked;
                }
                case EventType.KeyDown:
                {
                    if (evt.keyCode != ChiselKeyboardDefaults.kCancelKey || !Holding)
                        return Step.None;
                    Cancel();
                    s_SwallowEscape = true;
                    evt.Use();
                    return Step.Cancelled;
                }
                case EventType.KeyUp:
                {
                    if (evt.keyCode != ChiselKeyboardDefaults.kCancelKey || !s_SwallowEscape)
                        return Step.None;
                    s_SwallowEscape = false;
                    evt.Use();
                    return Step.None;
                }
            }
            return Step.None;
        }

        // True when the Scene view needs a repaint
        internal static bool OnSceneGUI(Rect dragArea)
        {
            var id  = GUIUtility.GetControlID(kSurfaceSelectHash, FocusType.Keyboard, dragArea);
            var evt = Event.current;

            var repaint = false;
            if (!Holding)
                repaint = ChiselUVToolCommon.UpdateSurfaceHover(dragArea, ChiselRectSelectionManager.GetCurrentSelectionType());

            if (evt.type == EventType.Layout)
                HandleUtility.AddControl(id, ChiselUVToolCommon.kMaxControlDistance);

            var canStart = ChiselUVToolCommon.InEditCameraMode && HandleUtility.nearestControl == id && dragArea.Contains(evt.mousePosition);
            switch (HandleEvent(evt, id, canStart))
            {
                case Step.Dragged:
                {
                    ChiselSurfaceSelectionManager.SetHovering(s_PressType, SurfacesInside(Rect));
                    return true;
                }
                case Step.Clicked:
                {
                    SelectSurfaces(s_PressType, ChiselUVToolCommon.HoverSurfaces);
                    return true;
                }
                case Step.Released:
                {
                    SelectSurfaces(s_PressType, SurfacesInside(Rect));
                    ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, null);
                    return true;
                }
                case Step.Cancelled:
                {
                    ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, null);
                    return true;
                }
            }

            switch (evt.type)
            {
                case EventType.KeyDown:
                case EventType.KeyUp:
                {
                    if (evt.keyCode == ChiselKeyboardDefaults.kCancelKey)
                        ChiselUVToolCommon.DeselectOnCancel(evt);
                    break;
                }
                case EventType.Repaint:
                {
                    if (Dragging)
                        SceneHandleUtility.DrawSelectionRectangle(Rect);
                    break;
                }
            }
            return repaint;
        }

        internal static void SelectSurfaces(SelectionType selectionType, HashSet<SurfaceReference> surfaces)
        {
            if (surfaces.Count > 0)
                ChiselSurfaceSelectionManager.UpdateSelection(selectionType, surfaces);
            else if (selectionType == SelectionType.Replace)
                // leaves the selected objects as they are: were they to change, what stays selected would have all its
                // surfaces selected again (ChiselSurfaceSelectionManager.FollowSelectedObjects)
                ChiselSurfaceSelectionManager.DeselectAll();
        }

        static HashSet<SurfaceReference> SurfacesInside(Rect rect)
        {
            var found  = new HashSet<SurfaceReference>();
            var camera = Camera.current;
            if (camera)
                ChiselVisibleSurfaces.FindInside(camera, ChiselVisibleSurfaces.ViewportRect(camera, rect), found);
            return found;
        }
    }
}
