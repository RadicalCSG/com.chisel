using System.Collections.Generic;
using Chisel.Components;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Chisel.Editors
{
    /// <summary>
    /// The names in an inspector's list of surfaces highlight their surface in the scene while the mouse is over them.
    /// Unity's inspectors don't pass the mouse moving on to what IMGUI draws in them, so their windows' pointer events are
    /// followed instead, and compared with where the names were last drawn on screen. What is under the mouse is only
    /// settled as a name is drawn there: one drawn before may be gone (its component collapsed), so a window is drawn again
    /// when the mouse reaches one.
    /// </summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselInspectorSurfaceHover
    {
        // where the names were last drawn, on screen
        static readonly Dictionary<GeneratorSurface, Rect> s_Rows = new();
        static readonly HashSet<EditorWindow>              s_Watched = new();
        static Vector2?          s_Pointer;
        static GeneratorSurface? s_Hovered;

        static ChiselInspectorSurfaceHover()
        {
            // other inspectors show then
            Selection.selectionChanged += Reset;
        }

        /// <summary>A name in a list of surfaces, as it's drawn there</summary>
        public static void RowGUI(Rect rect, ChiselGeneratorComponent generator, int descriptionIndex)
        {
            if (Event.current.type != EventType.Repaint || !generator)
                return;
            var screenRect = GUIUtility.GUIToScreenRect(rect);
            Watch(screenRect.center);
            RowDrawn(new GeneratorSurface(generator, descriptionIndex), screenRect);
        }

        internal static void RowDrawn(GeneratorSurface surface, Rect screenRect)
        {
            s_Rows[surface] = screenRect;
            if (s_Pointer.HasValue && screenRect.Contains(s_Pointer.Value))
                SetHovered(surface);
            else if (s_Hovered == surface)
                SetHovered(null);
        }

        /// <summary>The mouse moved in a window with such a list; true when that window is to be drawn again</summary>
        internal static bool PointerMoved(Vector2 screenPosition)
        {
            s_Pointer = screenPosition;
            if (s_Hovered.HasValue && s_Rows.TryGetValue(s_Hovered.Value, out var hoveredRow) && hoveredRow.Contains(screenPosition))
                return false;
            SetHovered(null);
            foreach (var row in s_Rows.Values)
            {
                if (!row.Contains(screenPosition))
                    continue;
                s_Rows.Clear();
                return true;
            }
            return false;
        }

        internal static void PointerLeft()
        {
            s_Pointer = null;
            SetHovered(null);
        }

        internal static void Reset()
        {
            s_Rows.Clear();
            SetHovered(null);
        }

        static void SetHovered(GeneratorSurface? surface)
        {
            if (s_Hovered == surface)
                return;
            s_Hovered = surface;
            ChiselOutlineRenderer.HighlightSurfaces(surface.HasValue ? new[] { surface.Value } : null);
        }

        // Follows the mouse in the window that draws there
        static void Watch(Vector2 screenPosition)
        {
            foreach (var window in s_Watched)
            {
                if (DrawsAt(window, screenPosition))
                    return;
            }
            s_Watched.RemoveWhere(window => !window);
            foreach (var window in Resources.FindObjectsOfTypeAll<EditorWindow>())
            {
                if (!DrawsAt(window, screenPosition) || !s_Watched.Add(window))
                    continue;
                var root = window.rootVisualElement;
                root.RegisterCallback<PointerMoveEvent>(evt => OnPointerMove(evt, window), TrickleDown.TrickleDown);
                root.RegisterCallback<PointerLeaveEvent>(_ => PointerLeft());
            }
        }

        // a window behind another's tab isn't on a panel
        static bool DrawsAt(EditorWindow window, Vector2 screenPosition) =>
            window && window.rootVisualElement.panel != null && window.position.Contains(screenPosition);

        static void OnPointerMove(PointerMoveEvent evt, EditorWindow window)
        {
            // the names are drawn in what is scrolled; some of them may be out of sight, behind the preview under it
            if (evt.target is not IMGUIContainer container || container.GetFirstAncestorOfType<ScrollView>() == null)
            {
                PointerLeft();
                return;
            }
            // converted as the names' rectangles are: a docked window's position isn't where its content starts
            if (PointerMoved(GUIUtility.GUIToScreenPoint(evt.position)))
                window.Repaint();
        }
    }
}
