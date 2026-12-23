using System;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using Object = UnityEngine.Object;

namespace Chisel.Editors.Tests
{
    // A vector of two numbers fills its row, as Unity draws its own, with no empty space after its numbers
    [TestFixture]
    public sealed class ChiselVectorFieldWidthTests
    {
        const float kWidth = 400;

        sealed class Window : EditorWindow
        {
            public Action<Rect> gui;
            public Vector2      origin;

            void OnGUI()
            {
                origin = -Event.current.mousePosition;
                var wideMode   = EditorGUIUtility.wideMode;
                var labelWidth = EditorGUIUtility.labelWidth;
                EditorGUIUtility.wideMode   = true;
                EditorGUIUtility.labelWidth = 150;
                gui?.Invoke(new Rect(0, 0, kWidth, 200));
                EditorGUIUtility.wideMode   = wideMode;
                EditorGUIUtility.labelWidth = labelWidth;
            }
        }

        GameObject   gameObject;
        Window       window;
        EditorWindow focused;

        [SetUp]
        public void SetUp() { focused = EditorWindow.focusedWindow; }

        [TearDown]
        public void TearDown()
        {
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            if (window)
                window.Close();
            if (gameObject)
                Object.DestroyImmediate(gameObject);
            if (focused)
                focused.Focus();
        }

        void Open(Action<Rect> gui)
        {
            window = EditorWindow.CreateWindow<Window>();
            window.position = new Rect(100, 100, kWidth, 200);
            window.gui = gui;
            window.SendEvent(new Event { type = EventType.Layout });
        }

        // a press on a number edits it, or starts dragging it; a press beside it does neither
        bool NumberAt(float x, float y)
        {
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            var mouse = new Vector2(x, y) + window.origin;
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = mouse });
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = mouse });
            var number = EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0;
            // the press is ended, so the next starts on its own
            window.SendEvent(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = mouse });
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            return number;
        }

        static float RowMiddle(int row) => row * (EditorGUIUtility.singleLineHeight + 2) + EditorGUIUtility.singleLineHeight / 2;

        static SerializedProperty FirstOfType(SerializedObject serializedObject, string type)
        {
            var property = serializedObject.GetIterator();
            while (property.Next(true))
            {
                if (property.type == type)
                    return property.Copy();
            }
            Assert.Fail($"no {type} to draw");
            return null;
        }

        [Test]
        public void ADecalsUVScale_FillsItsRow()
        {
            gameObject = new GameObject("Decal");
            using var serializedObject = new SerializedObject(gameObject.AddComponent<ChiselDecalComponent>());
            var uvScale = serializedObject.FindProperty("settings.uvScale");
            Open(row => ChiselVectorFields.Field(new Rect(row.x, row.y, row.width, EditorGUIUtility.singleLineHeight), uvScale, new GUIContent("UV Scale"), ChiselVectorFields.kUV));
            Assert.That(NumberAt(kWidth - 200, RowMiddle(0)), Is.True, "its numbers are where they were looked for");
            Assert.That(NumberAt(kWidth - 20,  RowMiddle(0)), Is.True, "its numbers reach the end of the row");
        }

        // its translation and its scale
        [Test]
        public void ASurfacesUVs_FillTheirRows()
        {
            gameObject = new GameObject("Shape");
            using var serializedObject = new SerializedObject(gameObject.AddComponent<ChiselExtrudedShapeComponent>());
            var uv = FirstOfType(serializedObject, "UVMatrix");
            Open(row => EditorGUI.PropertyField(new Rect(row.x, row.y, row.width, EditorGUI.GetPropertyHeight(uv)), uv));
            for (int row = 0; row < 2; row++)
            {
                Assert.That(NumberAt(kWidth - 200, RowMiddle(row)), Is.True, $"row {row}: its numbers are where they were looked for");
                Assert.That(NumberAt(kWidth - 20,  RowMiddle(row)), Is.True, $"row {row}: its numbers reach the end of the row");
            }
        }

        // where its tile is moved to, and its scale
        [Test]
        public void ASurfacesHotspot_FillsItsRows()
        {
            gameObject = new GameObject("Shape");
            using var serializedObject = new SerializedObject(gameObject.AddComponent<ChiselExtrudedShapeComponent>());
            var hotspot = FirstOfType(serializedObject, "HotspotSurface");
            Open(row => HotspotTransformGUI.OnGUI(row, hotspot));
            for (int row = 0; row < 2; row++)
            {
                Assert.That(NumberAt(kWidth - 200, RowMiddle(row)), Is.True, $"row {row}: its numbers are where they were looked for");
                Assert.That(NumberAt(kWidth - 20,  RowMiddle(row)), Is.True, $"row {row}: its numbers reach the end of the row");
            }
        }
    }
}
