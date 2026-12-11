using System;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Clicking an arrow or square of the move handle, without dragging it, leaves every axis usable
    public sealed class ChiselPositionHandleTests
    {
        // Runs the action with the event as Event.current, while a Scene view is being drawn
        internal static void RunInSceneView(Event sent, Action action)
        {
            var focused   = EditorWindow.focusedWindow;
            var sceneView = EditorWindow.CreateWindow<SceneView>();
            Exception exception = null;
            var ran = false;
            void OnSceneGUI(SceneView view)
            {
                if (view != sceneView || ran)
                    return;
                ran = true;
                var current     = Event.current;
                var hotControl  = GUIUtility.hotControl;
                var hadKeyboard = GUIUtility.keyboardControl;
                try
                {
                    Event.current = sent;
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

            SceneView.duringSceneGui += OnSceneGUI;
            try
            {
                sceneView.SendEvent(new Event { type = EventType.Layout });
            }
            finally
            {
                SceneView.duringSceneGui -= OnSceneGUI;
                sceneView.Close();
                if (focused)
                    focused.Focus();
            }
            if (exception != null)
                System.Runtime.ExceptionServices.ExceptionDispatchInfo.Capture(exception).Throw();
            Assert.That(ran, Is.True, "the Scene view's GUI didn't run");
        }

        [TestCase(Axes.X)]
        [TestCase(Axes.Y)]
        [TestCase(Axes.Z)]
        [TestCase(Axes.XZ)]
        [TestCase(Axes.XY)]
        [TestCase(Axes.YZ)]
        public void ClickingAnArrowOrSquare_LeavesEveryAxisUsable(Axes clicked)
        {
            RunInSceneView(new Event { type = EventType.MouseUp, button = 0 }, () =>
            {
                var ids = new SceneHandles.PositionHandleIDs();
                SceneHandles.Initialize(ref ids);
                var clickedId = clicked switch
                {
                    Axes.X  => ids.xAxisId,
                    Axes.Y  => ids.yAxisId,
                    Axes.Z  => ids.zAxisId,
                    Axes.XZ => ids.xzPlaneId,
                    Axes.XY => ids.xyPlaneId,
                    _       => ids.yzPlaneId
                };

                GUIUtility.hotControl = clickedId;
                SceneHandles.PositionHandle(ref ids, new[] { Vector3.zero }, Vector3.zero, Quaternion.identity);
                Assert.That(GUIUtility.hotControl, Is.Zero, "the click never reached the handle");

                SceneHandles.Initialize(ref ids);
                var states = new[] { ids.xAxisState, ids.yAxisState, ids.zAxisState, ids.xzPlaneState, ids.xyPlaneState, ids.yzPlaneState };
                foreach (var state in states)
                    Assert.That(state & ControlState.Disabled, Is.EqualTo(ControlState.None), string.Join(", ", states));
            });
        }
    }
}
