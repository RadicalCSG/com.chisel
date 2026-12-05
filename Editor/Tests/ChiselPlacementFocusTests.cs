using System.Linq;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Focus leaving the scene view a generator is drawn in, to another window or away from the editor, stops the
    // drawing in whatever phase it is: what was made of it is taken back
    public sealed class ChiselPlacementFocusTests
    {
        EditorWindow drawnIn, other;

        [SetUp]
        public void SetUp()
        {
            drawnIn = ScriptableObject.CreateInstance<EditorWindow>();
            other   = ScriptableObject.CreateInstance<EditorWindow>();
        }

        [TearDown]
        public void TearDown()
        {
            Object.DestroyImmediate(drawnIn);
            Object.DestroyImmediate(other);
        }

        [Test]
        public void FocusOnAnotherWindow_WhileDrawing_StopsIt()
        {
            Assert.That(ChiselPlacementToolInstance.FocusStopsDrawing(true, drawnIn, other), Is.True);
        }

        // nothing focused: the editor itself lost focus
        [Test]
        public void TheEditorLosingFocus_WhileDrawing_StopsIt()
        {
            Assert.That(ChiselPlacementToolInstance.FocusStopsDrawing(true, drawnIn, null), Is.True);
        }

        [Test]
        public void FocusStayingOnTheSceneViewDrawnIn_TheDrawingGoesOn()
        {
            Assert.That(ChiselPlacementToolInstance.FocusStopsDrawing(true, drawnIn, drawnIn), Is.False);
        }

        [Test]
        public void NotDrawing_FocusMovingStopsNothing()
        {
            Assert.That(ChiselPlacementToolInstance.FocusStopsDrawing(false, drawnIn, other), Is.False);
            Assert.That(ChiselPlacementToolInstance.FocusStopsDrawing(false, drawnIn, null), Is.False);
        }

        [Test]
        public void StoppingTheDrawing_TakesBackWhatWasMade()
        {
            var tool = ChiselGeneratorManager.s_GeneratorModes.First();
            Undo.IncrementCurrentGroup();
            var made = new GameObject("made while drawing");
            Undo.RegisterCreatedObjectUndo(made, "made while drawing");
            GUIUtility.hotControl = 12345;
            try
            {
                tool.StopDrawing();

                Assert.That(made == null, Is.True, "what was made is taken back");
                Assert.That(GUIUtility.hotControl, Is.EqualTo(0), "the mouse is let go of");
                Assert.That(tool.IsGenerating, Is.False);
            }
            finally
            {
                GUIUtility.hotControl = 0;
                if (made)
                    Object.DestroyImmediate(made);
            }
        }
    }
}
