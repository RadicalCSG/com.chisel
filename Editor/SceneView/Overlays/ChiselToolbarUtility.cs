using System;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;
using Chisel.Components;
using UnityEditor.Toolbars;

namespace Chisel.Editors
{
    static class ChiselToolbarUtility
    {
        // listen runs when the element is shown and stopListening when it no longer is: the editor's events are static,
        // so an element that listened for its whole life would be kept, and called, after its toolbar is gone
        public static void ListenWhileShown(VisualElement element, Action listen, Action stopListening)
        {
            element.RegisterCallback<AttachToPanelEvent>(_ => listen());
            element.RegisterCallback<DetachFromPanelEvent>(_ => stopListening());
        }

        public static void SetupToolbarElement(EditorToolbarToggle element, ChiselIcon icon, string tooltipName)
        {
            element.text   = string.Empty;
            var icons   = ChiselEditorResources.LoadIconImages(icon);
            if (icons != null && icons[0] != null && icons[1] != null)
            {
                element.onIcon = icons[0];
                element.offIcon = icons[1];
            }
            element.tooltip = tooltipName;
        }

        public static void SetupToolbarElement(EditorToolbarButton element, ChiselIcon icon, string tooltipName)
        {
            element.text = string.Empty;
            var icons = ChiselEditorResources.LoadIconImages(icon);
            if (icons != null && icons[0] != null)
                element.icon = icons[0];
            element.tooltip = tooltipName;
        }
        
        public static bool HaveNodesInSelection()
        {
            if (Selection.count == 0)
                return false;
            if (Selection.count == 1)
            {
                var chiselNode = Selection.activeObject as ChiselNodeComponent;
                if (chiselNode != null)
                    return true;

                var gameObject = Selection.activeObject as GameObject;
                if (gameObject != null)
                    if (gameObject.TryGetComponent<ChiselNodeComponent>(out _))
                        return true;
            }
            return Selection.GetFiltered<ChiselNodeComponent>(SelectionMode.Editable).Length > 0;
        }
    }
}
