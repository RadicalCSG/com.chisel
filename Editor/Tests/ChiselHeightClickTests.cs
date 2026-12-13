using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A generator's height is finished by a click of its own: the release of the click that finished its base doesn't,
    // also when the mouse moved while that button was down
    public sealed class ChiselHeightClickTests
    {
        const int kControlID = 234567;

        // the events one after the other, as the height gets them; what each gave
        static ExtrusionState[] Send(params Event[] events)
        {
            var states = new ExtrusionState[events.Length];
            // the height follows the mouse as seen by a camera
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(0, 0, -10);
                GUIEventWindow.Run(new Event { type = EventType.Layout }, () =>
                {
                    Camera.SetupCurrent(camera);
                    GUIUtility.hotControl = 0;
                    for (int i = 0; i < events.Length; i++)
                    {
                        Event.current = events[i];
                        var position = Vector3.zero;
                        states[i] = ExtrusionHandle.Do(kControlID, ref position, Axis.Y, (float?)1.0f);
                    }
                }, kControlID);
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
            return states;
        }

        static Event Mouse(EventType type) => new() { type = type, button = 0, mousePosition = new Vector2(10, 10) };

        [Test]
        public void TheReleaseOfTheBasesClick_DoesntFinishIt()
        {
            var states = Send(Mouse(EventType.MouseDrag), Mouse(EventType.MouseUp));
            Assert.That(states[1], Is.Not.EqualTo(ExtrusionState.Commit));
        }

        [Test]
        public void AClickAfterIt_FinishesIt([Values] bool movedWhilePressed)
        {
            var states = movedWhilePressed
                       ? Send(Mouse(EventType.MouseDrag), Mouse(EventType.MouseUp), Mouse(EventType.MouseMove), Mouse(EventType.MouseDown), Mouse(EventType.MouseUp))
                       : Send(Mouse(EventType.MouseMove), Mouse(EventType.MouseDown), Mouse(EventType.MouseUp));
            Assert.That(states[^1], Is.EqualTo(ExtrusionState.Commit));
        }

        // pressed and dragged during the height, its release finishes it
        [Test]
        public void ADragDuringIt_FinishesItOnRelease()
        {
            var states = Send(Mouse(EventType.MouseMove), Mouse(EventType.MouseDown), Mouse(EventType.MouseDrag), Mouse(EventType.MouseUp));
            Assert.That(states[^1], Is.EqualTo(ExtrusionState.Commit));
        }
    }
}
