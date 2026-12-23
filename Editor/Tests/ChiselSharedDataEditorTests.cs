using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Sharing a generator's shape or path, having another use it, and giving one its own again
    [TestFixture]
    public sealed class ChiselSharedDataEditorTests
    {
        const string kFolder = "Assets/__ChiselSharedDataEditorTests";

        readonly List<Object> created = new();
        ChiselModelComponent  model;
        int                   undoGroup;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            model = new GameObject("__ChiselSharedDataEditorTests").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            // what undo doesn't know of, it warns about when the group is taken back
            Undo.RegisterCreatedObjectUndo(model.gameObject, "Test");
        }

        [TearDown]
        public void TearDown()
        {
            Undo.RevertAllDownToGroup(undoGroup);
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            AssetDatabase.DeleteAsset(kFolder);
        }

        ChiselExtrudedShapeComponent Extruded()
        {
            var generator = new GameObject("Shape").AddComponent<ChiselExtrudedShapeComponent>();
            generator.transform.SetParent(model.transform, false);
            Undo.RegisterCreatedObjectUndo(generator.gameObject, "Test");
            generator.transform.SetLocalPositionAndRotation(new Vector3(1, 2, 3), Quaternion.Euler(0, 90, 0));
            generator.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(3, 0), new CurveControlPoint2D(0, 3));
            return generator;
        }

        static ChiselSharedDataGUI Kind(bool path) => path ? ChiselSharedDataGUI.Path : ChiselSharedDataGUI.Shape;

        static Object SharedBy(ChiselExtrudedShapeComponent generator, bool path) => path ? generator.SharedPath : generator.SharedShape;

        // dragged from the Hierarchy it is the GameObject that is dropped
        [Test]
        public void ASharedObjectDropped_IsTaken_AnythingElseIsNot([Values] bool path, [Values] bool dropGameObject)
        {
            var shared = Kind(path).ShareInScene(Extruded());
            var other  = Kind(!path).ShareInScene(Extruded());
            Object Drop(Object dropped)
            {
                Object taken = null;
                DragAndDrop.PrepareStartDrag();
                DragAndDrop.objectReferences = new[] { dropGameObject ? ((Component)dropped).gameObject : dropped };
                GUIEventWindow.Run(new Event { type = EventType.DragPerform, mousePosition = new Vector2(200, 10) },
                                   () => taken = Kind(path).SharedField(new Rect(0, 0, 300, 20), null, true));
                DragAndDrop.objectReferences = System.Array.Empty<Object>();
                return taken;
            }
            Assert.That(Drop(shared), Is.SameAs(shared));
            Assert.That(Drop(other), Is.Null);
        }

        [Test]
        public void SharedInTheScene_ItIsBesideTheGenerator_AndOneUndoTakesItBack([Values] bool path)
        {
            var generator = Extruded();
            Undo.IncrementCurrentGroup();

            var shared = (Component)Kind(path).ShareInScene(generator);

            Assert.That(shared, Is.Not.Null);
            Assert.That(SharedBy(generator, path), Is.SameAs(shared));
            Assert.That(shared.transform.parent, Is.SameAs(model.transform));
            Assert.That(shared.transform.position, Is.EqualTo(generator.transform.position));
            if (path) Assert.That(((IChiselSharedPath)shared).Path.segments, Is.EqualTo(generator.Path.segments));
            else      Assert.That(((IChiselSharedShape)shared).Shape.controlPoints, Is.EqualTo(generator.Shape.controlPoints));

            Undo.PerformUndo();
            Assert.That(shared == null, Is.True, "gone");
            Assert.That(SharedBy(generator, path) == null, Is.True, "its own again");
        }

        [Test]
        public void SharedAsAnAsset_TheGeneratorUsesTheAsset([Values] bool path)
        {
            AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            var generator = Extruded();

            var shared = Kind(path).ShareAsAsset(generator, kFolder + "/Shared.asset");

            Assert.That(AssetDatabase.GetAssetPath(shared), Is.EqualTo(kFolder + "/Shared.asset"));
            Assert.That(SharedBy(generator, path), Is.SameAs(shared));
        }

        [Test]
        public void ItsGameObjectWillDo_AndSomethingElseIsRefused()
        {
            var generator = Extruded();
            var other     = Extruded();
            var shared    = (Component)ChiselSharedDataGUI.Shape.ShareInScene(generator);

            Assert.That(ChiselSharedDataGUI.Shape.Use(new Object[] { other }, shared.gameObject), Is.True);
            Assert.That(other.SharedShape, Is.SameAs(shared));
            Assert.That(ChiselSharedDataGUI.Path.Use(new Object[] { other }, shared), Is.False, "a shape is no path");
            Assert.That(other.SharedPath == null, Is.True);
        }

        [Test]
        public void Unlinked_TheGeneratorKeepsTheShape_AndUndoLinksItAgain()
        {
            var generator = Extruded();
            var shared    = ChiselSharedDataGUI.Shape.ShareInScene(generator);
            Undo.IncrementCurrentGroup();

            ChiselSharedDataGUI.Shape.Use(new Object[] { generator }, null);
            Assert.That(generator.SharedShape == null, Is.True);
            Assert.That(generator.Shape.controlPoints.Length, Is.EqualTo(3));
            generator.Shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(1, 0), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(0, 1));
            Assert.That(((IChiselSharedShape)shared).Shape.controlPoints.Length, Is.EqualTo(3), "the shared one is left alone");

            Undo.PerformUndo();
            Assert.That(generator.SharedShape, Is.SameAs(shared));
            Assert.That(generator.Shape.controlPoints.Length, Is.EqualTo(3));
        }

        [Test]
        public void OnlyHere_GeneratorsCannotChangeIt()
        {
            var generator = Extruded();
            var shared    = ChiselSharedDataGUI.Shape.ShareInScene(generator);

            Assert.That(ChiselSharedData.IsLockedForUsers(shared), Is.False, "anywhere, to start with");
            ((IChiselSharedData)shared).EditableFrom = ChiselEditableFrom.OnlyHere;
            Assert.That(ChiselSharedData.IsLockedForUsers(shared), Is.True);
            Assert.That(ChiselSharedData.IsLockedForUsers(null), Is.False, "a generator's own shape");
        }

        ChiselRevolvedShapeComponent Revolved(Object sharedShape = null)
        {
            var generator = new GameObject("Revolved").AddComponent<ChiselRevolvedShapeComponent>();
            generator.transform.SetParent(model.transform, false);
            Undo.RegisterCreatedObjectUndo(generator.gameObject, "Test");
            generator.Shape = new Curve2D(new CurveControlPoint2D(1, 0), new CurveControlPoint2D(3, 0), new CurveControlPoint2D(3, 2), new CurveControlPoint2D(1, 2));
            if (sharedShape)
                generator.SharedShape = sharedShape;
            return generator;
        }

        static float Width(Curve2D shape) => shape.controlPoints[1].position.x;

        static ChiselEditorHandles HandlesOf(ChiselRevolvedShapeComponent generator)
        {
            var handles = new ChiselEditorHandles();
            handles.Start(generator);
            return handles;
        }

        static Curve2D TwiceAsWide(Curve2D shape)
        {
            var changed = new Curve2D(shape);
            for (int i = 0; i < changed.controlPoints.Length; i++)
                changed.controlPoints[i].position.x *= 2;
            return changed;
        }

        // a size typed for a shape gives it another one: a shared shape is changed, for every generator using it
        [Test]
        public void AnotherShapeGivenToAGenerator_IsTheSharedOnes_AndOneUndoTakesItBack([Values] bool isShared)
        {
            var generator = Revolved();
            var shared    = isShared ? ChiselSharedDataGUI.Shape.ShareInScene(generator) : null;
            var other     = Revolved(shared);
            Undo.IncrementCurrentGroup();

            var handles = HandlesOf(generator);
            Assert.That(handles.shapeHandles, Is.SameAs(handles));
            Assert.That(handles.DoShapeChange(ref generator.definition.shape, TwiceAsWide(generator.Shape)), Is.True);
            Assert.That(handles.modified, Is.True);
            handles.End();
            generator.OnValidate();

            Assert.That(Width(generator.Shape), Is.EqualTo(6));
            Assert.That(Width(other.Shape), Is.EqualTo(isShared ? 6 : 3));
            if (isShared)
                Assert.That(Width(((IChiselSharedShape)shared).Shape), Is.EqualTo(6));

            Undo.PerformUndo();
            Assert.That(Width(generator.Shape), Is.EqualTo(3));
            Assert.That(Width(other.Shape), Is.EqualTo(3));
            if (isShared)
                Assert.That(Width(((IChiselSharedShape)shared).Shape), Is.EqualTo(3));
        }

        [Test]
        public void OnlyHere_AGeneratorsSizesAreOnlyShown()
        {
            var generator = Revolved();
            var shared    = ChiselSharedDataGUI.Shape.ShareInScene(generator);
            ((IChiselSharedData)shared).EditableFrom = ChiselEditableFrom.OnlyHere;

            var handles = HandlesOf(generator);
            Assert.That(handles.shapeHandles, Is.InstanceOf<ChiselLockedHandles>());
            Assert.That(handles.DoShapeChange(ref generator.definition.shape, TwiceAsWide(generator.Shape)), Is.False);
            Assert.That(handles.modified, Is.False);
            handles.End();

            Assert.That(Width(generator.Shape), Is.EqualTo(3));
            Assert.That(Width(((IChiselSharedShape)shared).Shape), Is.EqualTo(3));
        }

        // the inspector's buttons change the shape through its property
        [Test]
        public void OutlinesAddedAndRemovedInTheInspector_AreTheShapes()
        {
            var generator        = Extruded();
            var serializedObject = new SerializedObject(generator);
            var property         = serializedObject.FindProperty("definition.shape");
            var ids              = System.Array.ConvertAll(generator.Shape.controlPoints, point => point.id);

            Curve2DPropertyDrawer.Change(property, shape => shape.WithOutlineInTheMiddle(ShapeLibrary.Square()));
            serializedObject.ApplyModifiedProperties();

            Assert.That(generator.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(generator.Shape.controlPoints.Length, Is.EqualTo(7));
            Assert.That(generator.SurfaceDefinition.surfaces.Length, Is.EqualTo(9), "a surface for each side of the hole too");
            Assert.That(System.Array.ConvertAll(generator.Shape.controlPoints, point => point.id)[..3], Is.EqualTo(ids), "the points there were keep their ids");

            serializedObject.Update();
            Curve2DPropertyDrawer.Change(serializedObject.FindProperty("definition.shape"), shape => shape.WithoutOutline(1));
            serializedObject.ApplyModifiedProperties();
            Assert.That(generator.Shape.OutlineCount, Is.EqualTo(1));
            Assert.That(generator.SurfaceDefinition.surfaces.Length, Is.EqualTo(5));
        }

        // what the drawer measures has to be what it draws, or it runs into the field after it
        [Test]
        public void TheInspectorOfAShapeWithOutlines_HasALineForEach([Values] bool showsClosed)
        {
            var generator = Extruded();
            generator.Shape = generator.Shape.WithOutlineInTheMiddle(ShapeLibrary.Square());
            var property = new SerializedObject(generator).FindProperty("definition.shape");
            property.FindPropertyRelative(nameof(Curve2D.controlPoints)).isExpanded = true;
            for (int p = 0; p < 7; p++)
                property.FindPropertyRelative(nameof(Curve2D.controlPoints)).GetArrayElementAtIndex(p).isExpanded = false;

            // the label, two outlines, seven points and the button
            var lines = 1 + 2 + 7 + 1 + (showsClosed ? 1 : 0);
            var expected = lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing;
            Assert.That(Curve2DPropertyDrawer.Height(property, new GUIContent("Shape"), showsClosed), Is.EqualTo(expected).Within(0.01f));
        }

        // a shape's first point, unfolded, drawn over the window's width as an inspector of that width would
        sealed class PointWindow : EditorWindow
        {
            [System.NonSerialized] public SerializedObject serialized;
            public Vector2 origin;
            public bool    wideMode;
            public float   labelWidth;
            public float   height;

            void OnGUI()
            {
                origin = -Event.current.mousePosition;
                if (serialized == null)
                    return;
                serialized.Update();
                var point = serialized.FindProperty("definition.shape.controlPoints").GetArrayElementAtIndex(0);
                point.isExpanded = true;
                var wasWide  = EditorGUIUtility.wideMode;
                var wasLabel = EditorGUIUtility.labelWidth;
                EditorGUIUtility.wideMode   = wideMode;
                EditorGUIUtility.labelWidth = labelWidth;
                height = EditorGUI.GetPropertyHeight(point, true);
                EditorGUI.PropertyField(new Rect(0, 0, position.width, height), point, true);
                EditorGUIUtility.wideMode   = wasWide;
                EditorGUIUtility.labelWidth = wasLabel;
            }
        }

        // the point's rows: its heading, then each of its fields on a line of its own
        static Rect PointRow(PointWindow window, int row) =>
            new(0, row * (EditorGUIUtility.singleLineHeight + EditorGUIUtility.standardVerticalSpacing), window.position.width, EditorGUIUtility.singleLineHeight);

        const int kPositionRow = 1, kTangent1Row = 2, kTangent2Row = 3;

        // a press on a number edits it, or starts dragging it; a press on a label only gives the row focus
        static bool NumberAt(PointWindow window, Rect row, float x)
        {
            GUIUtility.hotControl      = 0;
            GUIUtility.keyboardControl = 0;
            EditorGUIUtility.editingTextField = false;
            var mouse = new Vector2(x, row.center.y) + window.origin;
            window.SendEvent(new Event { type = EventType.Layout, mousePosition = mouse });
            window.SendEvent(new Event { type = EventType.MouseDown, button = 0, clickCount = 1, mousePosition = mouse });
            var number = EditorGUIUtility.editingTextField || GUIUtility.hotControl != 0;
            // the press is ended, so the next starts on its own
            window.SendEvent(new Event { type = EventType.MouseUp, button = 0, clickCount = 1, mousePosition = mouse });
            window.SendEvent(new Event { type = EventType.KeyDown, keyCode = KeyCode.Escape });
            return number;
        }

        void WithPointWindow(float width, bool wideMode, float labelWidth, System.Action<PointWindow> test)
        {
            var focused = EditorWindow.focusedWindow;
            var window  = EditorWindow.CreateWindow<PointWindow>();
            using var serialized = new SerializedObject(Extruded());
            var point = serialized.FindProperty("definition.shape.controlPoints").GetArrayElementAtIndex(0);
            var wasExpanded = point.isExpanded;
            try
            {
                window.position   = new Rect(100, 100, width, 300);
                window.wideMode   = wideMode;
                window.labelWidth = labelWidth;
                window.serialized = serialized;
                window.SendEvent(new Event { type = EventType.Layout });
                test(window);
            }
            finally
            {
                GUIUtility.hotControl      = 0;
                GUIUtility.keyboardControl = 0;
                EditorGUIUtility.editingTextField = false;
                window.Close();
                point.isExpanded = wasExpanded;
                if (focused)
                    focused.Focus();
            }
        }

        // A point has no vectors of three numbers to line up with: its position's and tangents' two fill the row
        [Test]
        public void APointsPositionAndTangents_FillTheRow()
        {
            WithPointWindow(400, wideMode: true, labelWidth: 150, window =>
            {
                foreach (var row in new[] { kPositionRow, kTangent1Row, kTangent2Row })
                {
                    var line = PointRow(window, row);
                    Assert.That(NumberAt(window, line, line.xMax - 200), Is.True, $"row {row}: its numbers are where they were looked for");
                    Assert.That(NumberAt(window, line, line.xMax - 20),  Is.True, $"row {row}: its numbers reach the end of the row");
                }
            });
        }

        // Narrow, a point's fields get narrower: each stays on one line, its label whole beside it
        [Test]
        public void ANarrowPoint_KeepsEachFieldOnOneLine_WithItsLabelWhole()
        {
            WithPointWindow(260, wideMode: false, labelWidth: 60, window =>
            {
                // its heading and position, two tangents, two types and smooth side
                const int lines = 7;
                Assert.That(window.height, Is.EqualTo(lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing).Within(0.01f));

                // the fields are a level in from the point's heading
                var widest   = 0f;
                foreach (var label in new[] { "Position", "Tangent 1", "Tangent 2", "Type 1", "Type 2", "Smooth Side" })
                    widest = Mathf.Max(widest, EditorStyles.label.CalcSize(new GUIContent(label)).x);
                var labelEnd = 15 + widest;
                var line     = PointRow(window, kTangent1Row);
                Assert.That(NumberAt(window, line, labelEnd - 4), Is.False, "the widest label is whole, with no number over it");
                Assert.That(NumberAt(window, line, line.xMax - 20), Is.True, "its numbers are on its own line, to the end of it");
            });
        }

        // a folded outline is only its heading
        [Test]
        public void AFoldedOutline_IsOnlyItsHeading()
        {
            var generator = Extruded();
            generator.Shape = generator.Shape.WithOutlineInTheMiddle(ShapeLibrary.Square());
            var property = new SerializedObject(generator).FindProperty("definition.shape");
            var points   = property.FindPropertyRelative(nameof(Curve2D.controlPoints));
            points.isExpanded = true;
            for (int p = 0; p < points.arraySize; p++)
                points.GetArrayElementAtIndex(p).isExpanded = false;
            Curve2DPropertyDrawer.SetExpanded(property, 0, false);
            try
            {
                // Closed Loop, the label, the two outlines, the second's four points and Add Outline
                var lines    = 1 + 1 + 2 + 4 + 1;
                var expected = lines * EditorGUIUtility.singleLineHeight + (lines - 1) * EditorGUIUtility.standardVerticalSpacing;
                Assert.That(Curve2DPropertyDrawer.IsExpanded(property, 0), Is.False);
                Assert.That(Curve2DPropertyDrawer.IsExpanded(property, 1), Is.True);
                Assert.That(Curve2DPropertyDrawer.Height(property, new GUIContent("Shape"), showsClosed: true), Is.EqualTo(expected).Within(0.01f));
            }
            finally { Curve2DPropertyDrawer.SetExpanded(property, 0, true); }
        }

        sealed class ExtrudedShapeInspector : ChiselGeneratorDefinitionEditor<ChiselExtrudedShapeComponent, ChiselExtrudedShapeDefinition>
        {
            protected override void OnInspector() { }

            public int IndentUnder(string definitionField)
            {
                using (UnderSharedField(definitionField))
                    return EditorGUI.indentLevel;
            }
        }

        // named for what the user edited, not after the object
        [Test]
        public void AnEditInTheInspector_IsNamedForWhatWasEdited()
        {
            var shape = ScriptableObject.CreateInstance<ChiselShapeAsset>();
            var path  = ScriptableObject.CreateInstance<ChiselPathAsset>();
            try
            {
                Assert.That(ChiselSharedDataEditor.EditName(shape), Is.EqualTo("Edit 2D Shape"));
                Assert.That(ChiselSharedDataEditor.EditName(path),  Is.EqualTo("Edit Path"));
            }
            finally
            {
                Object.DestroyImmediate(shape);
                Object.DestroyImmediate(path);
            }
        }

        // the shape and the path are drawn one level in from the shared field above them, as what it holds; the rest of
        // the definition isn't
        [Test]
        public void AShapeOrPath_IsIndentedUnderItsSharedField([Values] bool path)
        {
            var editor = (ExtrudedShapeInspector)Editor.CreateEditor(Extruded(), typeof(ExtrudedShapeInspector));
            var indent = EditorGUI.indentLevel;
            try
            {
                EditorGUI.indentLevel = 0;
                Assert.That(editor.IndentUnder(path ? nameof(ChiselExtrudedShapeDefinition.path) : nameof(ChiselExtrudedShapeDefinition.shape)), Is.EqualTo(1));
                Assert.That(editor.IndentUnder(nameof(ChiselExtrudedShapeDefinition.settings)), Is.EqualTo(0));
                Assert.That(EditorGUI.indentLevel, Is.EqualTo(0), "and back after it");
            }
            finally
            {
                EditorGUI.indentLevel = indent;
                Object.DestroyImmediate(editor);
            }
        }
    }
}
