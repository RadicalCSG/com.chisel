using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The lines round a box decal dragged with the mouse in a Scene view
    [TestFixture]
    public sealed class ChiselDecalResizeDragTests
    {
        SceneViewMouse       view;
        ChiselDecalComponent decal;

        // 1 wide and high on the floor, seen from above
        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            decal = new GameObject("Decal").AddComponent<ChiselDecalComponent>();
            decal.transform.rotation = Quaternion.LookRotation(Vector3.down, Vector3.forward);
            decal.Size = new Vector3(1, 1, 0.2f);
            view = new SceneViewMouse(Handles, Vector3.zero, Quaternion.Euler(60, 0, 0), 2);
        }

        [TearDown]
        public void TearDown()
        {
            view?.Dispose();
            view = null;
            ChiselDecalResizeHandle.End();
            if (decal)
                Object.DestroyImmediate(decal.gameObject);
        }

        void Handles()
        {
            ChiselDecalResizeHandle.Handle(decal);
            // as when the decal is shown twice: the second time the event is used
            if (Event.current.type == EventType.Used)
                ChiselDecalResizeHandle.Handle(decal);
        }

        void AssertBox(float width, float height, float x, float y, string message, float depth = 0.2f)
        {
            var size = decal.Size;
            Assert.That(new[] { size.x, size.y, decal.Center.x, decal.Center.y }, Is.EqualTo(new[] { width, height, x, y }).Within(0.005f), message);
            Assert.That(size.z, Is.EqualTo(depth).Within(0.005f), "how deep");
        }

        [Test]
        public void ALineDragged_MovesItsSide()
        {
            view.DragTo(new Vector3(0.5f, 0, 0.2f), new Vector3(0.8f, 0, 0.2f));
            AssertBox(1.3f, 1, 0.15f, 0, "its right side");
            view.Send(EventType.MouseUp, view.OnScreen(new Vector3(0.8f, 0, 0.2f)));
            Assert.That(GUIUtility.hotControl, Is.Zero, "let go of");
            Undo.PerformUndo();
            AssertBox(1, 1, 0, 0, "one undo step");
        }

        [TestCase(EventModifiers.None,  1.3f, 1.2f, 0.15f, -0.1f)]
        [TestCase(EventModifiers.Shift, 1.3f, 1.3f, 0.15f, -0.15f)]
        [TestCase(EventModifiers.Alt,   1.6f, 1.4f, 0, 0)]
        public void ACornerDragged_MovesBothItsSides(EventModifiers modifiers, float width, float height, float x, float y)
        {
            view.DragTo(new Vector3(0.5f, 0, -0.5f), new Vector3(0.8f, 0, -0.7f), modifiers);
            AssertBox(width, height, x, y, modifiers.ToString());
        }

        [Test]
        public void Escape_PutsItsSideBack()
        {
            view.DragTo(new Vector3(0, 0, 0.5f), new Vector3(0, 0, 0.9f));
            AssertBox(1, 1.4f, 0, 0.2f, "its top");
            view.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            AssertBox(1, 1, 0, 0, "back");
            Assert.That(GUIUtility.hotControl, Is.Zero);
        }

        // the mouse stays on the dot, in a perspective view too
        [Test]
        public void TheDotInFront_Dragged_MakesItDeeper()
        {
            view.DragTo(new Vector3(0, 0.1f, 0), new Vector3(0, 0.6f, 0));
            AssertBox(1, 1, 0, 0, "only deeper", 0.7f);
            Assert.That(decal.Center.z, Is.EqualTo(-0.25f).Within(0.005f), "its back stays");
        }

        // nearly along the surface, where the mouse can hardly point at a place on it
        [Test]
        public void ALineDragged_SeenAlongTheSurface_MovesItsSide()
        {
            view.LookAt(Vector3.zero, Quaternion.Euler(3, 0, 0), 2);
            view.DragTo(new Vector3(0.5f, 0, 0), new Vector3(0.8f, 0, 0));
            AssertBox(1.3f, 1, 0.15f, 0, "its right side");
        }

        // above the horizon there is no place on the surface to drag to
        [Test]
        public void ACornerDraggedAboveTheHorizon_StaysWhereItWas()
        {
            view.LookAt(Vector3.zero, Quaternion.Euler(15, 0, 0), 2);
            view.DragTo(new Vector3(0.5f, 0, 0.5f), new Vector3(0.8f, 0, 0.7f));
            AssertBox(1.3f, 1.2f, 0.15f, 0.1f, "its corner");
            view.Send(EventType.MouseDrag, new Vector2(400, 1), new Vector2(0, -2000));
            AssertBox(1.3f, 1.2f, 0.15f, 0.1f, "as it was");
        }

        [Test]
        public void WithShift_NothingIsTakenHoldOf_SoADragCopies()
        {
            var at = view.OnScreen(new Vector3(0.5f, 0, 0.2f));
            view.Send(EventType.MouseMove, at, modifiers: EventModifiers.Shift);
            view.Send(EventType.MouseDown, at, modifiers: EventModifiers.Shift);
            Assert.That(GUIUtility.hotControl, Is.Zero);
        }
    }
}
