using UnityEditor;

namespace Chisel.Editors.Tests
{
    static class TestSceneView
    {
        /// <summary>Opens a Scene view of the test's own, which it has to close.</summary>
        public static SceneView Open()
        {
            // With its tools out of date Unity updates them halfway through filling the new view's Tool Contexts overlay,
            // which then fills itself twice and logs an error
            ActiveEditorTracker.sharedTracker.ForceRebuild();
            return EditorWindow.CreateWindow<SceneView>();
        }
    }
}
