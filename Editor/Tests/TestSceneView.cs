using System;
using System.Collections.Generic;
using UnityEditor;
using UnityEditor.TestTools.TestRunner.Api;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    /// <summary>The tests' Scene view. Unity keeps every Scene view it ever opened in memory (its lighting colours stay
    /// subscribed to a static event when it closes), so the tests share one, kept open between them and set back to how
    /// it was made each time it is opened. It is closed when a test run ends and before the scripts reload.</summary>
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class TestSceneView
    {
        sealed class State
        {
            public Rect                          position;
            public Vector3                       pivot;
            public Quaternion                    rotation;
            public float                         size;
            public bool                          orthographic;
            public bool                          in2DMode;
            public bool                          isRotationLocked;
            public SceneView.CameraMode          cameraMode;
            public bool                          sceneLighting;
            public bool                          drawGizmos;
            public SceneView.SceneViewState      sceneViewState;
            public bool                          overlaysEnabled;
            public Dictionary<string, (bool displayed, bool collapsed)> overlays;
        }

        static SceneView s_View;
        static State     s_Made;
        static bool      s_InUse;

        /// <summary>The Scene view, as it was made, focused; the test gives it back with Close.</summary>
        public static SceneView Open()
        {
            if (s_InUse)
                throw new InvalidOperationException("The test Scene view is already open: close it before opening it again");
            if (!s_View)
            {
                s_View = Create();
                s_Made = Read(s_View);
                AssemblyReloadEvents.beforeAssemblyReload -= CloseShared;
                AssemblyReloadEvents.beforeAssemblyReload += CloseShared;
            } else
                Restore(s_View, s_Made);
            s_View.Focus();
            MakeLastActive(s_View);
            s_InUse = true;
            return s_View;
        }

        /// <summary>Runs the action in a layout and then a repaint of the Scene view, 800 by 600, looking at the origin from
        /// 5 away, from above and to its side; the action is in Event.current. Fails when it wasn't repainted.</summary>
        public static void Paint(Action action)
        {
            var focused   = EditorWindow.focusedWindow;
            var sceneView = Open();
            var repainted = false;
            void OnSceneGUI(SceneView view)
            {
                if (view != sceneView || repainted)
                    return;
                repainted = Event.current.type == EventType.Repaint;
                action();
            }
            SceneView.duringSceneGui += OnSceneGUI;
            try
            {
                sceneView.position = new Rect(100, 100, 800, 600);
                // a new Scene view is turned as the last one was, and the outline of something round depends on it
                sceneView.LookAt(Vector3.zero, Quaternion.Euler(30, 45, 0), 5, false, true);
                sceneView.SendEvent(new Event { type = EventType.Layout });
                sceneView.SendEvent(new Event { type = EventType.Repaint });
            }
            finally
            {
                SceneView.duringSceneGui -= OnSceneGUI;
                Close(sceneView);
                if (focused)
                    focused.Focus();
            }
            NUnit.Framework.Assert.That(repainted, NUnit.Framework.Is.True, "repainted");
        }

        /// <summary>Makes it SceneView.lastActiveSceneView. Unity only does so when a view is told it got the focus, which
        /// it isn't while another application is in front, nor when it already had it.</summary>
        internal static void MakeLastActive(SceneView view)
        {
            typeof(SceneView).GetProperty(nameof(SceneView.lastActiveSceneView)).GetSetMethod(nonPublic: true).Invoke(null, new object[] { view });
        }

        /// <summary>Gives the view back; one the test made itself (Create) is closed.</summary>
        public static void Close(SceneView view)
        {
            if (view && view == s_View)
            {
                s_InUse = false;
                return;
            }
            if (view)
                view.Close();
        }

        /// <summary>A new Scene view of the test's own, which it has to close. Only for what happens when one opens: Unity
        /// never frees it.</summary>
        public static SceneView Create()
        {
            // With its tools out of date Unity updates them halfway through filling the new view's Tool Contexts overlay,
            // which then fills itself twice and logs an error
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            return EditorWindow.CreateWindow<SceneView>();
        }

        /// <summary>Closes the shared view, when the tests are done with it</summary>
        public static void CloseShared()
        {
            AssemblyReloadEvents.beforeAssemblyReload -= CloseShared;
            if (s_View)
                s_View.Close();
            s_View  = null;
            s_Made  = null;
            s_InUse = false;
        }

        static State Read(SceneView view)
        {
            var state = new State
            {
                position         = view.position,
                pivot            = view.pivot,
                rotation         = view.rotation,
                size             = view.size,
                orthographic     = view.orthographic,
                in2DMode         = view.in2DMode,
                isRotationLocked = view.isRotationLocked,
                cameraMode       = view.cameraMode,
                sceneLighting    = view.sceneLighting,
                drawGizmos       = view.drawGizmos,
                sceneViewState   = new SceneView.SceneViewState(view.sceneViewState),
                overlaysEnabled  = view.overlayCanvas.overlaysEnabled,
                overlays         = new Dictionary<string, (bool, bool)>()
            };
            foreach (var overlay in view.overlayCanvas.overlays)
                state.overlays[overlay.id] = (overlay.displayed, overlay.collapsed);
            return state;
        }

        static void Restore(SceneView view, State state)
        {
            view.position         = state.position;
            view.in2DMode         = state.in2DMode;
            view.isRotationLocked = state.isRotationLocked;
            view.LookAt(state.pivot, state.rotation, state.size, state.orthographic, instant: true);
            // a matrix set on the camera stays in place of the one it makes from where it is
            view.camera.ResetWorldToCameraMatrix();
            view.camera.ResetProjectionMatrix();
            view.camera.ResetCullingMatrix();
            view.cameraMode       = state.cameraMode;
            view.sceneLighting    = state.sceneLighting;
            view.drawGizmos       = state.drawGizmos;
            view.sceneViewState   = new SceneView.SceneViewState(state.sceneViewState);
            view.overlayCanvas.overlaysEnabled = state.overlaysEnabled;
            foreach (var overlay in view.overlayCanvas.overlays)
            {
                if (!state.overlays.TryGetValue(overlay.id, out var made))
                    continue;
                overlay.displayed = made.displayed;
                overlay.collapsed = made.collapsed;
            }
        }
    }

    // The shared Scene view closed once a test run is done
    sealed class TestSceneViewCleanup : ICallbacks
    {
        [InitializeOnLoadMethod]
        static void Register() => ScriptableObject.CreateInstance<TestRunnerApi>().RegisterCallbacks(new TestSceneViewCleanup());

        public void RunFinished(ITestResultAdaptor result) => TestSceneView.CloseShared();
        public void RunStarted(ITestAdaptor testsToRun) { }
        public void TestStarted(ITestAdaptor test) { }
        public void TestFinished(ITestResultAdaptor result) { }
    }
}
