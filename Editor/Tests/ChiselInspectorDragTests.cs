using System;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // A value dragged by its label in the inspector, there and back, leaves the generator as it was: what validating
    // corrects on the way isn't kept
    [TestFixture]
    public class ChiselInspectorDragTests
    {
        const float kEpsilon = 1e-4f;
        static readonly Rect kField = new(10, 700, 300, 18);

        sealed class Window : EditorWindow
        {
            public Action gui;
            void OnGUI() { gui?.Invoke(); }
        }

        // the generator's inspector, with one of its values at a place that is known
        sealed class CapsuleInspector : ChiselGeneratorDefinitionEditor<ChiselCapsuleComponent, ChiselCapsuleDefinition>
        {
            public string path;
            protected override void OnInspector() { EditorGUI.PropertyField(kField, serializedObject.FindProperty(path)); }
        }

        sealed class ExtrudedShapeInspector : ChiselGeneratorDefinitionEditor<ChiselExtrudedShapeComponent, ChiselExtrudedShapeDefinition>
        {
            public string path;
            protected override void OnInspector() { EditorGUI.PropertyField(kField, serializedObject.FindProperty(path)); }
        }

        GameObject[] objects = Array.Empty<GameObject>();
        Editor       editor;
        Window       window;
        EditorWindow focused;
        Vector2      mouse;
        Vector2      windowOffset;

        [SetUp]
        public void SetUp() { focused = EditorWindow.focusedWindow; }

        [TearDown]
        public void TearDown()
        {
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            if (window)
                window.Close();
            if (editor)
                Object.DestroyImmediate(editor);
            foreach (var gameObject in objects)
                Object.DestroyImmediate(gameObject);
            objects = Array.Empty<GameObject>();
            if (focused)
                focused.Focus();
        }

        T[] Create<T>(params Action<T>[] set) where T : ChiselGeneratorComponent
        {
            var generators = new T[set.Length];
            objects = new GameObject[set.Length];
            for (int i = 0; i < set.Length; i++)
            {
                objects[i]    = new GameObject(typeof(T).Name);
                generators[i] = objects[i].AddComponent<T>();
                generators[i].Reset();
                set[i](generators[i]);
                generators[i].OnValidate();
            }
            return generators;
        }

        void Open(Object[] generators, Type inspector, string path)
        {
            editor = Editor.CreateEditor(generators, inspector);
            inspector.GetField("path").SetValue(editor, path);
            window = EditorWindow.CreateWindow<Window>();
            window.position = new Rect(100, 100, 400, 800);
            // where the window's GUI starts in it
            window.gui = () => windowOffset = -Event.current.mousePosition;
            window.SendEvent(new Event { type = EventType.Layout });
            window.gui = editor.OnInspectorGUI;
        }

        void Send(EventType type, Vector2 delta = default)
        {
            mouse += delta;
            var position = mouse + windowOffset;
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = position });
            window.SendEvent(new Event { type = type, button = 0, clickCount = 1, mousePosition = position, delta = delta });
        }

        void Press()
        {
            mouse = new Vector2(kField.x + 20, kField.center.y);
            Send(EventType.MouseDown);
            Assert.That(GUIUtility.hotControl, Is.Not.Zero, "its label is held");
            // a drag starts after a few pixels, which don't count
            Send(EventType.MouseDrag, new Vector2(5, 0));
        }

        static Action<ChiselCapsuleComponent> Capsule(float height, float ends) => capsule =>
        {
            ref var settings = ref capsule.definition.settings;
            settings.height = height; settings.topHeight = ends; settings.bottomHeight = ends;
        };

        // lowered until its rounded ends don't fit in it, and up again
        [Test]
        public void ACapsulesHeight_KeepsItsRoundedEnds()
        {
            var capsule = Create(Capsule(3, 1))[0];
            Open(new Object[] { capsule }, typeof(CapsuleInspector), "definition.settings.height");
            Press();
            while (capsule.definition.settings.height > 1)
            {
                var before = capsule.definition.settings.height;
                Send(EventType.MouseDrag, new Vector2(-5, 0));
                Assert.That(capsule.definition.settings.height, Is.LessThan(before), "dragged down");
            }
            Assert.That(capsule.definition.settings.topHeight, Is.LessThan(0.6f), "its ends are made to fit");
            while (capsule.definition.settings.height < 2.5f)
            {
                var before = capsule.definition.settings.height;
                Send(EventType.MouseDrag, new Vector2(5, 0));
                Assert.That(capsule.definition.settings.height, Is.GreaterThan(before), "dragged up");
            }
            Assert.That(capsule.definition.settings.topHeight,    Is.EqualTo(1).Within(kEpsilon), "top");
            Assert.That(capsule.definition.settings.bottomHeight, Is.EqualTo(1).Within(kEpsilon), "bottom");
            Send(EventType.MouseUp);
            Assert.That(capsule.definition.settings.topHeight,    Is.EqualTo(1).Within(kEpsilon), "let go of");
        }

        // a next drag starts from what the last one left
        [Test]
        public void TheNextDrag_StartsFromWhereTheLastOneEnded()
        {
            var capsule = Create(Capsule(3, 1))[0];
            Open(new Object[] { capsule }, typeof(CapsuleInspector), "definition.settings.height");
            Press();
            while (capsule.definition.settings.height > 1)
                Send(EventType.MouseDrag, new Vector2(-5, 0));
            Send(EventType.MouseUp);
            var ends = capsule.definition.settings.topHeight;
            Press();
            while (capsule.definition.settings.height < 2.5f)
                Send(EventType.MouseDrag, new Vector2(5, 0));
            Assert.That(capsule.definition.settings.topHeight, Is.EqualTo(ends).Within(kEpsilon));
        }

        // selected together, each keeps its own
        [Test]
        public void CapsulesDraggedTogether_EachKeepTheirOwnRoundedEnds()
        {
            var capsules = Create(Capsule(3, 1), Capsule(3, 0.75f));
            Open(capsules, typeof(CapsuleInspector), "definition.settings.height");
            Press();
            while (capsules[0].definition.settings.height > 1)
                Send(EventType.MouseDrag, new Vector2(-5, 0));
            while (capsules[0].definition.settings.height < 2.5f)
                Send(EventType.MouseDrag, new Vector2(5, 0));
            Assert.That(capsules[1].definition.settings.height,    Is.EqualTo(capsules[0].definition.settings.height).Within(kEpsilon), "as high");
            Assert.That(capsules[0].definition.settings.topHeight, Is.EqualTo(1).Within(kEpsilon),     "the first's");
            Assert.That(capsules[1].definition.settings.topHeight, Is.EqualTo(0.75f).Within(kEpsilon), "the second's");
        }

        [Test]
        public void ADrag_IsUndoneAtOnce()
        {
            var capsule = Create(Capsule(3, 1))[0];
            Open(new Object[] { capsule }, typeof(CapsuleInspector), "definition.settings.height");
            Undo.IncrementCurrentGroup();
            Press();
            while (capsule.definition.settings.height > 1)
                Send(EventType.MouseDrag, new Vector2(-5, 0));
            Send(EventType.MouseUp);
            Undo.PerformUndo();
            Assert.That(capsule.definition.settings.height,    Is.EqualTo(3).Within(kEpsilon), "its height");
            Assert.That(capsule.definition.settings.topHeight, Is.EqualTo(1).Within(kEpsilon), "its ends");
        }

        // a point of its path dragged onto the next one, which is pushed away from it, and back
        [Test]
        public void APointOfAPath_KeepsTheOtherPoints()
        {
            var extruded = Create<ChiselExtrudedShapeComponent>(shape => shape.definition.path = new ChiselPath(new[]
            {
                new ChiselPathPoint(new Vector3(0, 0, 0)), new ChiselPathPoint(new Vector3(0.8f, 0, 4)), new ChiselPathPoint(new Vector3(2, 0, 4)),
            }))[0];
            Vector3 Point(int index) => extruded.definition.path.segments[index].position;

            Open(new Object[] { extruded }, typeof(ExtrudedShapeInspector), "definition.path.segments.Array.data[1].position.x");
            Press();
            // a small value changes by 0.03 for every pixel
            Send(EventType.MouseDrag, new Vector2(40, 0));
            Assert.That(Point(1).x, Is.EqualTo(2).Within(0.005f), "on the next point");
            Assert.That(Vector3.Distance(Point(2), new Vector3(2, 0, 4)), Is.GreaterThan(0.001f), "which is pushed away");
            Send(EventType.MouseDrag, new Vector2(-40, 0));
            Assert.That(Point(1).x, Is.LessThan(1.5f), "dragged back");
            Assert.That(Vector3.Distance(Point(2), new Vector3(2, 0, 4)), Is.LessThan(kEpsilon), "where it was");
        }
    }
}
