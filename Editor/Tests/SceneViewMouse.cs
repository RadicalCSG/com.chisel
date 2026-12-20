using System;
using System.Reflection;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>A Scene view of its own that shows only the given handles, and a mouse to drag them with. Nothing snaps
    /// while it is open.</summary>
    sealed class SceneViewMouse : IDisposable
    {
        readonly SceneView         sceneView;
        readonly EditorWindow      focused;
        readonly FieldInfo         duringSceneGui;
        readonly Action<SceneView> handlers;
        readonly Action            handles;
        readonly SnapSettings      snapSettings;
        readonly TestActiveTool    activeTool;
        // the window's point that is the Scene view camera's GUI point
        readonly Vector2           windowOffset;
        Action                     measure;

        public SceneViewMouse(Action handles, Vector3 pivot, Quaternion rotation, float size)
        {
            this.handles = handles;
            focused      = EditorWindow.focusedWindow;
            activeTool   = new TestActiveTool();
            // a tool with a handle of its own, such as Move Pivot, can take the press
            if (Tools.current == Tool.Custom)
                Tools.current = Tool.Move;
            sceneView    = TestSceneView.Open();
            sceneView.position = new Rect(100, 100, 800, 600);
            sceneView.LookAt(pivot, rotation, size, ortho: false, instant: true);
            // only the handles: what else is drawn in a Scene view takes part in a Layout only with the mouse over it
            duringSceneGui = typeof(SceneView).GetField("duringSceneGui", BindingFlags.Static | BindingFlags.NonPublic);
            handlers       = (Action<SceneView>)duringSceneGui.GetValue(null);
            duringSceneGui.SetValue(null, (Action<SceneView>)OnSceneGUI);
            var origin = Vector2.zero;
            Measure(() => origin = Event.current.mousePosition);
            windowOffset = -origin;
            // the first Scene view opened since the scripts loaded reads the saved settings
            snapSettings = Snapping.SnapSettings;
            Snapping.SnapSettings = SnapSettings.None;
        }

        public void Dispose()
        {
            duringSceneGui.SetValue(null, handlers);
            GUIUtility.hotControl = GUIUtility.keyboardControl = 0;
            Snapping.SnapSettings = snapSettings;
            if (sceneView)
                TestSceneView.Close(sceneView);
            if (focused)
                focused.Focus();
            activeTool.Dispose();
        }

        public void LookAt(Vector3 pivot, Quaternion rotation, float size, bool orthographic = false)
        {
            sceneView.LookAt(pivot, rotation, size, orthographic, instant: true);
            // the first GUI after a change of projection has a camera that is only partly changed
            Measure(() => { });
        }

        void OnSceneGUI(SceneView view)
        {
            if (view != sceneView)
                return;
            if (measure != null)
                measure();
            else
                handles();
        }

        /// <summary>Runs the action in the Scene view's GUI, in place of the handles</summary>
        public void Measure(Action action)
        {
            measure = action;
            try     { SendEvent(new Event { type = EventType.Layout }); }
            finally { measure = null; }
        }

        public void SendEvent(Event evt) => sceneView.SendEvent(evt);

        public Vector2 OnScreen(Vector3 world)
        {
            var result = Vector2.zero;
            Measure(() => result = HandleUtility.WorldToGUIPoint(world));
            return result;
        }

        /// <summary>Sends a mouse event, after the layout that finds what is nearest the mouse, as Unity does</summary>
        public void Send(EventType type, Vector2 mousePosition, Vector2 delta = default, EventModifiers modifiers = EventModifiers.None)
        {
            var position = mousePosition + windowOffset;
            SendEvent(new Event { type = EventType.Layout, mousePosition = position, modifiers = modifiers });
            SendEvent(new Event { type = type, button = 0, clickCount = 1, mousePosition = position, delta = delta, modifiers = modifiers });
        }

        /// <summary>Presses at from, drags to to in steps, and stays there</summary>
        public void DragTo(Vector3 from, Vector3 to, EventModifiers modifiers = EventModifiers.None)
        {
            Vector2 mouse = OnScreen(from), end = OnScreen(to), start = mouse;
            Send(EventType.MouseMove, mouse);
            Send(EventType.MouseDown, mouse);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "taken hold of");
            for (int step = 1; step <= 5; step++)
            {
                var next = Vector2.Lerp(start, end, step / 5f);
                Send(EventType.MouseDrag, next, next - mouse, modifiers);
                mouse = next;
            }
        }
    }
}
