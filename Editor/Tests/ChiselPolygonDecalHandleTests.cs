using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The shape of a polygon decal edited with the mouse in a Scene view, on the surface it is on
    [TestFixture]
    public sealed class ChiselPolygonDecalHandleTests
    {
        SceneViewMouse              view;
        ChiselModelComponent        model;
        ChiselPolygonDecalComponent decal;
        int                         undoGroup;

        static readonly EventModifiers kActionKey = Application.platform == RuntimePlatform.OSXEditor ? EventModifiers.Command : EventModifiers.Control;

        // a square on a box's top, whose middle is off the box's, seen from above
        static readonly Vector3[] kSquare = { new(-0.4f, 0, -0.4f), new(0.4f, 0, -0.4f), new(0.4f, 0, 0.4f), new(-0.4f, 0, 0.4f) };

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            undoGroup = Undo.GetCurrentGroup();
            model     = new GameObject("Model").AddComponent<ChiselModelComponent>();
            var box   = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.definition.settings.bounds = new Unity.Mathematics.MinMaxAABB { Min = new Vector3(-1, -1, -1), Max = new Vector3(1, 0, 1) };
            box.OnValidate();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            decal = ChiselPolygonDecalComponent.CreateOnSurface(box, 0, null, Vector3.up, kSquare);
            Assume.That(decal, Is.Not.Null);
            view = new SceneViewMouse(() => ChiselPolygonDecalEditor.ShapeHandles(decal, moveGizmo: false), Vector3.zero, Quaternion.Euler(60, 0, 0), 1);
            Undo.IncrementCurrentGroup();
        }

        [TearDown]
        public void TearDown()
        {
            view?.Dispose();
            view = null;
            Undo.RevertAllDownToGroup(undoGroup);
            if (model)
                Object.DestroyImmediate(model.gameObject);
        }

        void AssertPoints(string message, params Vector3[] expected)
        {
            var places = System.Array.ConvertAll(decal.Shape.controlPoints, point => decal.transform.TransformPoint(point.position));
            Assert.That(places.Length, Is.EqualTo(expected.Length), message);
            foreach (var place in expected)
                Assert.That(System.Array.Exists(places, other => Vector3.Distance(place, other) < 0.01f), Is.True, $"{message}: nothing at {place}, but at {string.Join(" ", places)}");
        }

        void Click(Vector3 place, EventModifiers modifiers)
        {
            var at = view.OnScreen(place);
            view.Send(EventType.MouseMove, at, modifiers: modifiers);
            view.Send(EventType.MouseDown, at, modifiers: modifiers);
            view.Send(EventType.MouseUp,   at, modifiers: modifiers);
        }

        void LetGo(Vector3 place) => view.Send(EventType.MouseUp, view.OnScreen(place));

        [Test]
        public void APointDragged_MovesAlongTheSurface_AndOneUndoPutsItBack()
        {
            var to = new Vector3(0.6f, 0, 0.7f);
            view.DragTo(kSquare[2], to);
            LetGo(to);
            AssertPoints("dragged", kSquare[0], kSquare[1], to, kSquare[3]);
            Undo.PerformUndo();
            AssertPoints("undone", kSquare);
        }

        [Test]
        public void ASideDragged_MovesBothItsPoints()
        {
            view.DragTo(new Vector3(0.4f, 0, 0.2f), new Vector3(0.7f, 0, 0.2f));
            LetGo(new Vector3(0.7f, 0, 0.2f));
            AssertPoints("dragged", kSquare[0], new Vector3(0.7f, 0, -0.4f), new Vector3(0.7f, 0, 0.4f), kSquare[3]);
        }

        [Test]
        public void ASideShiftClicked_GetsAPointThere()
        {
            var place = new Vector3(0.4f, 0, 0.2f);
            Click(place, EventModifiers.Shift);
            AssertPoints("added", kSquare[0], kSquare[1], place, kSquare[2], kSquare[3]);
            Undo.PerformUndo();
            AssertPoints("undone", kSquare);
        }

        [Test]
        public void APointControlClicked_IsTakenOut_ButNotOfATriangle()
        {
            Click(kSquare[0], kActionKey);
            AssertPoints("taken out", kSquare[1], kSquare[2], kSquare[3]);
            Click(kSquare[2], kActionKey);
            AssertPoints("three are left", kSquare[1], kSquare[2], kSquare[3]);
            Undo.PerformUndo();
            AssertPoints("undone", kSquare);
        }

        [Test]
        public void APointOfAHole_IsDraggedToo()
        {
            Vector2 In(float x, float z) => decal.transform.InverseTransformPoint(new Vector3(x, 0, z));
            decal.Shape = decal.Shape.WithOutline(new CurveControlPoint2D[] { new(In(-0.3f, -0.3f)), new(In(-0.1f, -0.3f)), new(In(-0.3f, 0.3f)) }, ShapeOperation.Subtractive);
            var to = new Vector3(-0.2f, 0, 0.2f);
            view.DragTo(new Vector3(-0.3f, 0, 0.3f), to);
            LetGo(to);
            AssertPoints("dragged", kSquare[0], kSquare[1], kSquare[2], kSquare[3], new Vector3(-0.3f, 0, -0.3f), new Vector3(-0.1f, 0, -0.3f), to);
            Assert.That(decal.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
        }

        [Test]
        public void OnlyOneMovedPoint_IsFound()
        {
            var before = decal.Shape;
            var points = (CurveControlPoint2D[])before.controlPoints.Clone();
            Assert.That(ChiselPolygonDecalEditor.MovedPoint(before, before), Is.EqualTo(-1));
            points[2].position += Vector2.one;
            Assert.That(ChiselPolygonDecalEditor.MovedPoint(before, before.WithPoints((CurveControlPoint2D[])points.Clone())), Is.EqualTo(2));
            points[3].position += Vector2.one;
            Assert.That(ChiselPolygonDecalEditor.MovedPoint(before, before.WithPoints(points)), Is.EqualTo(-1), "a side");
        }
    }
}
