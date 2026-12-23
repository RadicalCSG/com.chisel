using System;
using System.Collections.Generic;
using Chisel.Core;
using UnityEditor;
using UnityEngine;
using UnityEngine.UIElements;

namespace Chisel.Editors
{
    // The types of the point under the mouse, a 2D shape's or a path's, in the Scene view's context menu. The handles
    // list their points during a layout; at its end the one of the control it found nearest is the point under the mouse.
    // The type chosen is set by the point's own handle, when the command the menu sends to the Scene view reaches it, so
    // the change is recorded, and made to a shared shape or path, as a click's change is
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class ChiselPointTypeMenu
    {
        internal const string kCommand = "ChiselSetPointType";

        internal enum Kind : byte { Shape, Path }

        internal static readonly (ControlPointConstraint type, string name, string hint)[] kShapeTypes =
        {
            (ControlPointConstraint.Straight, "Straight", "The sides meet in a corner"),
            (ControlPointConstraint.Mirrored, "Smooth",   "A curve goes through it, its two tangents in one line"),
            (ControlPointConstraint.Broken,   "Broken",   "Curves meet in it, each with its own tangent"),
            (ControlPointConstraint.Rounded,  "Rounded",  "The corner is rounded off by an arc"),
        };

        // As the inspector names them. Named on first use: Unity refuses its naming while a ScriptableObject is constructed,
        // which a window's static fields, using this class's, can be
        static (ChiselPathTangentMode mode, string name)[] s_PathModes;
        static (ChiselPathTangentMode mode, string name)[] PathModes => s_PathModes ??= Array.ConvertAll(
            (ChiselPathTangentMode[])Enum.GetValues(typeof(ChiselPathTangentMode)), mode => (mode, ObjectNames.NicifyVariableName(mode.ToString())));

        struct Target
        {
            public int  control;    // 0 for none
            public int  point;
            public int  type;
            public Kind kind;
        }

        // the points the handles put down in the layout going on
        static readonly List<Target> s_InLayout = new();
        // the point each Scene view's last layout found under the mouse, control 0 for none
        static readonly List<(SceneView view, Target target)> s_UnderMouse = new();
        // the Scene view that had the last mouse event: the mouse is in it
        static SceneView s_MouseView;
        // the type chosen in the menu, for the point of the handle it was opened on
        static Target    s_Chosen;
        // the Scene view whose layout is going on, null outside of one: handles drawn elsewhere, as in the 2D shape
        // window, which has a menu of its own, list no points
        static SceneView s_LayoutView;

        /// <summary>Called before anything else in a Scene view gets the event: a layout starts a new list of points.
        /// Only the Scene view the mouse is in gets mouse events</summary>
        internal static void BeforeSceneGUI(SceneView sceneView)
        {
            var evt = Event.current;
            if (evt.type == EventType.Layout)
            {
                s_InLayout.Clear();
                s_LayoutView = sceneView;
            } else if (evt.isMouse)
                s_MouseView = sceneView;
        }

        /// <summary>Called after the handles in a Scene view: the layout has found the control nearest the mouse, which is
        /// what a click picks. That is kept until the view's next layout: by the next event the editor has started
        /// on another nearest control</summary>
        internal static void DuringSceneGUI(SceneView sceneView)
        {
            if (Event.current.type != EventType.Layout)
                return;
            s_LayoutView = null;
            var underMouse = default(Target);
            var nearest    = HandleUtility.nearestControl;
            if (nearest != 0)
            {
                foreach (var target in s_InLayout)
                {
                    if (target.control != nearest)
                        continue;
                    underMouse = target;
                    break;
                }
            }
            for (int i = s_UnderMouse.Count - 1; i >= 0; i--)
            {
                if (!s_UnderMouse[i].view || s_UnderMouse[i].view == sceneView)
                    s_UnderMouse.RemoveAt(i);
            }
            if (underMouse.control != 0)
                s_UnderMouse.Add((sceneView, underMouse));
        }

        /// <summary>How many points the layout going on, or the last one, has listed</summary>
        internal static int PointsInLayout => s_InLayout.Count;

        static bool TryGetUnderMouse(out SceneView view, out Target target)
        {
            view   = s_MouseView;
            target = default;
            if (!view)
                return false;
            foreach (var entry in s_UnderMouse)
            {
                if (entry.view != view)
                    continue;
                target = entry.target;
                return true;
            }
            return false;
        }

        static void InLayout(int control, int point, int type, Kind kind)
        {
            if (control == 0 || Event.current.type != EventType.Layout || !s_LayoutView)
                return;
            s_InLayout.Add(new Target { control = control, point = point, type = type, kind = kind });
        }

        /// <summary>A point of a 2D shape found nearest the mouse by its handle, in a layout</summary>
        internal static void ShapePointInLayout(int control, int point, ControlPointConstraint type) => InLayout(control, point, (int)type, Kind.Shape);

        /// <summary>A point of a path, with a control of its own, in a layout</summary>
        internal static void PathPointInLayout(int control, int point, ChiselPathTangentMode mode) => InLayout(control, point, (int)mode, Kind.Path);

        /// <summary>The types of the point under the mouse, the one it has checked; nothing without one</summary>
        internal static void Populate(DropdownMenu menu)
        {
            if (!TryGetUnderMouse(out var view, out var target))
                return;
            if (menu.MenuItems().Count > 0)
                menu.AppendSeparator();
            if (target.kind == Kind.Shape)
            {
                foreach (var (type, name, _) in kShapeTypes)
                    Append(menu, name, target, (int)type, view);
            } else
            {
                foreach (var (mode, name) in PathModes)
                    Append(menu, name, target, (int)mode, view);
            }
        }

        static void Append(DropdownMenu menu, string name, Target target, int type, SceneView view)
        {
            var chosen = target;
            chosen.type = type;
            menu.AppendAction(name, _ => Choose(chosen, view), target.type == type ? DropdownMenuAction.Status.Checked : DropdownMenuAction.Status.Normal);
        }

        static void Choose(Target chosen, SceneView view)
        {
            if (!view)
                return;
            s_Chosen = chosen;
            try     { view.SendEvent(EditorGUIUtility.CommandEvent(kCommand)); }
            finally { s_Chosen = default; }
        }

        /// <summary>The type chosen in the menu, when the current event is the command carrying it to a handle of this kind:
        /// the control and point it is for, which the handle checks are its own before it calls Taken</summary>
        internal static bool TryGetChosen(Kind kind, out int control, out int point, out int type)
        {
            var evt = Event.current;
            control = s_Chosen.control;
            point   = s_Chosen.point;
            type    = s_Chosen.type;
            return control != 0 && s_Chosen.kind == kind && evt != null &&
                   evt.type == EventType.ExecuteCommand && evt.commandName == kCommand;
        }

        /// <summary>The chosen type set by its handle: no other handle sets it again</summary>
        internal static void Taken()
        {
            s_Chosen = default;
            Event.current.Use();
        }
    }
}
