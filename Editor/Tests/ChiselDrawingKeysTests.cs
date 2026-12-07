using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Enter while drawing: the numeric keypad's does what the main one does
    public sealed class ChiselDrawingKeysTests
    {
        const int kControlID = 123456;

        [SetUp]
        public void SetUp() { PointDrawing.Reset(); }

        [TearDown]
        public void TearDown() { PointDrawing.Reset(); }

        static ExtrusionState SendToHeight(Event evt)
        {
            var state = ExtrusionState.None;
            GUIEventWindow.Run(evt, () =>
            {
                var position = Vector3.zero;
                state = ExtrusionHandle.Do(kControlID, ref position, Axis.Y, (float?)1.0f);
            }, kControlID);
            return state;
        }

        [Test]
        public void Enter_FinishesTheHeight([Values(KeyCode.Return, KeyCode.KeypadEnter)] KeyCode key)
        {
            var down = new Event { type = EventType.KeyDown, keyCode = key };
            Assert.That(SendToHeight(down), Is.EqualTo(ExtrusionState.None), "on the key's release");
            Assert.That(down.type, Is.EqualTo(EventType.Used), "nothing else gets the key");

            Assert.That(SendToHeight(new Event { type = EventType.KeyUp, keyCode = key }), Is.EqualTo(ExtrusionState.Commit));
        }

        [Test]
        public void AnotherKey_LeavesTheHeightAlone()
        {
            Assert.That(SendToHeight(new Event { type = EventType.KeyUp, keyCode = KeyCode.Keypad0 }), Is.EqualTo(ExtrusionState.None));
        }

        static List<Vector3> SendToPoints(Event evt, int keyboardControl = kControlID)
        {
            var points = new List<Vector3> { Vector3.zero };
            // an empty area: there is nowhere to place a point, which stops the drawing
            GUIEventWindow.Run(evt, () => PointDrawing.Do(kControlID, default, ref points, out _, out _), keyboardControl);
            return points;
        }

        [Test]
        public void Enter_PlacesThePoint([Values(KeyCode.Return, KeyCode.KeypadEnter)] KeyCode key)
        {
            var down = new Event { type = EventType.KeyDown, keyCode = key };
            Assert.That(SendToPoints(down), Has.Count.EqualTo(1), "on the key's release");
            Assert.That(down.type, Is.EqualTo(EventType.Used), "nothing else gets the key");

            Assert.That(SendToPoints(new Event { type = EventType.KeyUp, keyCode = key }), Is.Empty, "a point was to be placed, outside of the area");
        }

        [Test]
        public void EnterReleased_AfterTheDrawingWasStopped_PlacesNoPoint()
        {
            SendToPoints(new Event { type = EventType.KeyDown, keyCode = KeyCode.Return });
            PointDrawing.Reset();

            Assert.That(SendToPoints(new Event { type = EventType.KeyUp, keyCode = KeyCode.Return }), Has.Count.EqualTo(1));
        }

        // a surface shape is finished by the press: the release then doesn't start another one
        [Test]
        public void EnterReleased_WhenItsPressWasUsedElsewhere_PlacesNoPoint([Values(KeyCode.Return, KeyCode.KeypadEnter)] KeyCode key)
        {
            Assert.That(SendToPoints(new Event { type = EventType.KeyUp, keyCode = key }, keyboardControl: 0), Has.Count.EqualTo(1));
        }
    }
}
