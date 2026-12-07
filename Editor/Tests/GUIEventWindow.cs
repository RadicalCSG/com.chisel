using System;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>Runs code with a given event as Event.current, which Unity only has inside of a window's GUI</summary>
    sealed class GUIEventWindow : EditorWindow
    {
        Event     sent;
        int       keyboardControl;
        Action    action;
        Exception exception;
        bool      ran;

        /// <summary>Runs the action once with the event, while keyboardControl has the keyboard</summary>
        public static void Run(Event sent, Action action, int keyboardControl = 0)
        {
            var focused = focusedWindow;
            var window  = CreateInstance<GUIEventWindow>();
            try
            {
                window.sent            = sent;
                window.keyboardControl = keyboardControl;
                window.action          = action;
                window.ShowUtility();
                window.SendEvent(new Event { type = EventType.Layout });
                if (window.exception != null)
                    throw window.exception;
                if (!window.ran)
                    throw new InvalidOperationException("The window's GUI didn't run");
            }
            finally
            {
                window.Close();
                if (focused)
                    focused.Focus();
            }
        }

        void OnGUI()
        {
            if (ran || action == null)
                return;
            ran = true;
            var current     = Event.current;
            var hotControl  = GUIUtility.hotControl;
            var hadKeyboard = GUIUtility.keyboardControl;
            try
            {
                Event.current = sent;
                GUIUtility.keyboardControl = keyboardControl;
                action();
            }
            catch (Exception e) { exception = e; }
            finally
            {
                GUIUtility.hotControl      = hotControl;
                GUIUtility.keyboardControl = hadKeyboard;
                Event.current = current;
            }
        }
    }
}
