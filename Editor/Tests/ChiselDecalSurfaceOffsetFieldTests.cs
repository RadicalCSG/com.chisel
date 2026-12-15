using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // How far a decal is off its surfaces, in the inspector: one that cuts or replaces its surface is never off it
    [TestFixture]
    public sealed class ChiselDecalSurfaceOffsetFieldTests
    {
        sealed class Window : EditorWindow
        {
            [System.NonSerialized] public SerializedObject serialized;
            public Rect             lastField;
            public Vector2          offset;

            void OnGUI()
            {
                if (serialized == null)
                    return;
                serialized.Update();
                offset = -Event.current.mousePosition;
                ChiselDecalEditor.FadeAndBorderFields(serialized.FindProperty(ChiselDecalBaseComponent.kSettingsName), serialized.targetObjects);
                if (Event.current.type != EventType.Layout && Event.current.type != EventType.Used)
                    lastField = GUILayoutUtility.GetLastRect();
                serialized.ApplyModifiedPropertiesWithoutUndo();
            }
        }

        GameObject           holder;
        ChiselDecalComponent decal;
        Window               window;
        EditorWindow         focused;
        Vector2              origin;

        [SetUp]
        public void SetUp()
        {
            focused = EditorWindow.focusedWindow;
            holder  = new GameObject("Decal");
            decal   = holder.AddComponent<ChiselDecalComponent>();
            window  = EditorWindow.CreateWindow<Window>();
            window.position   = new Rect(100, 100, 400, 300);
            window.serialized = new SerializedObject(decal);
            window.wantsMouseMove = true;
            // where the window's GUI starts in it
            window.SendEvent(new Event { type = EventType.Layout });
            origin = window.offset;
        }

        [TearDown]
        public void TearDown()
        {
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            window.serialized.Dispose();
            window.Close();
            Object.DestroyImmediate(holder);
            if (focused)
                focused.Focus();
        }

        void Send(EventType type, Vector2 mouse, Vector2 delta = default)
        {
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = mouse + origin });
            window.SendEvent(new Event { type = type, button = 0, clickCount = 1, mousePosition = mouse + origin, delta = delta });
        }

        // drags the label of the last field sideways
        void DragLastField(float distance)
        {
            Send(EventType.MouseMove, Vector2.zero);
            Assert.That(window.lastField.height, Is.GreaterThan(0), "the last field was drawn");
            var mouse = new Vector2(window.lastField.x + 20, window.lastField.center.y);
            Send(EventType.MouseDown, mouse);
            // a drag starts after a few pixels, which don't count
            foreach (var step in new[] { 5, distance })
            {
                mouse.x += step;
                Send(EventType.MouseDrag, mouse, new Vector2(step, 0));
            }
            Send(EventType.MouseUp, mouse);
        }

        [Test]
        public void OfADecalOverItsSurface_IsChanged_AndNeverBelowTheSurface()
        {
            DragLastField(40);
            Assert.That(decal.SurfaceOffset, Is.GreaterThan(ChiselDecalSettings.kDefaultSurfaceOffset), "dragged up");
            DragLastField(-200);
            Assert.That(decal.SurfaceOffset, Is.Zero, "dragged down");
        }

        [Test]
        public void OfADecalThatCutsItsSurface_IsNotShown()
        {
            decal.CutsSurface = true;
            DragLastField(40);
            Assert.That(decal.SurfaceOffset, Is.EqualTo(ChiselDecalSettings.kDefaultSurfaceOffset));
        }

        // a polygon decal replaces its surface unless it's told not to
        [Test]
        public void OfADecalThatReplacesItsSurface_IsNotShown()
        {
            window.serialized.Dispose();
            window.serialized = null;
            Object.DestroyImmediate(decal);
            var polygon = holder.AddComponent<ChiselPolygonDecalComponent>();
            Assert.That(polygon.ReplacesSurface, Is.True);
            window.serialized = new SerializedObject(polygon);
            var offset = polygon.SurfaceOffset;
            DragLastField(40);
            Assert.That(polygon.SurfaceOffset, Is.EqualTo(offset));
        }
    }
}
