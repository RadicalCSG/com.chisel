using System.Collections;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    public sealed class TestSceneViewTests
    {
        // An error logged while it opens fails the test
        [UnityTest]
        public IEnumerator ASceneView_OpenedAfterTheSelectionChanged_LogsNoErrors([Values] bool destroyed)
        {
            var selected   = Selection.objects;
            var focused    = EditorWindow.focusedWindow;
            var gameObject = new GameObject("selected");
            SceneView sceneView = null;
            try
            {
                Selection.activeGameObject = gameObject;
                // the editor finds its tools out of date in the next update
                yield return null;
                if (destroyed)
                    Object.DestroyImmediate(gameObject);
                sceneView = TestSceneView.Open();
                sceneView.SendEvent(new Event { type = EventType.Layout });
                sceneView.SendEvent(new Event { type = EventType.Repaint });
            }
            finally
            {
                if (sceneView)
                    sceneView.Close();
                if (focused)
                    focused.Focus();
                Selection.objects = selected;
                if (gameObject)
                    Object.DestroyImmediate(gameObject);
            }
        }
    }
}
