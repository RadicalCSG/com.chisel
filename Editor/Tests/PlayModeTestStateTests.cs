using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    public sealed class PlayModeTestStateTests
    {
        const string kRootName = "Play mode test state test";

        [TearDown]
        public void TearDown() { PlayModeTestState.Restore(); }

        [Test]
        public void Restore_PutsBackWhatATestChanged_Once()
        {
            var enabled        = EditorSettings.enterPlayModeOptionsEnabled;
            var options        = EditorSettings.enterPlayModeOptions;
            var visualizations = CompactHierarchyManager.DebugVisualizations;

            PlayModeTestState.Store(kRootName);
            var root = new GameObject(kRootName);
            EditorSettings.enterPlayModeOptionsEnabled  = !enabled;
            EditorSettings.enterPlayModeOptions         = options ^ EnterPlayModeOptions.DisableSceneReload;
            CompactHierarchyManager.DebugVisualizations = visualizations ^ 1;
            PlayModeTestState.Restore();

            Assert.That(EditorSettings.enterPlayModeOptionsEnabled, Is.EqualTo(enabled));
            Assert.That(EditorSettings.enterPlayModeOptions, Is.EqualTo(options));
            Assert.That(CompactHierarchyManager.DebugVisualizations, Is.EqualTo(visualizations));
            Assert.That(root == null, "the test's object is still there");

            // nothing is stored any more: a later change is left alone
            root = new GameObject(kRootName);
            PlayModeTestState.Restore();
            var left = root != null;
            Object.DestroyImmediate(root);
            Assert.That(left);
        }
    }
}
