using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A polygon decal's shape in the 2D Shape window
    public sealed partial class ChiselShapeWindowTests
    {
        // a square of 4 by 4 on a box's top, somewhere on it, turned
        ChiselPolygonDecalComponent Decal()
        {
            var model = new GameObject("__ChiselShapeWindowTests").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.definition.settings.bounds = new Unity.Mathematics.MinMaxAABB { Min = new Vector3(-20, -1, -20), Max = new Vector3(20, 0, 20) };
            box.OnValidate();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            var decal = ChiselPolygonDecalComponent.CreateOnSurface(box, 0, null, Vector3.up, new Vector3[] { new(3, 0, 1), new(5, 0, 1), new(5, 0, 3) });
            Assume.That(decal, Is.Not.Null);
            decal.transform.Rotate(0, 0, 30, Space.Self);
            decal.Shape = Square();
            return decal;
        }

        // A decal that is destroyed while the window shows it: the window has no shape, and draws without an error. A
        // destroyed decal can't say what its shape is, as it lies on a surface
        [Test]
        public void ADecalDestroyedWhileItIsShown_LeavesTheWindowWithoutAShape()
        {
            var decal = Decal();
            window.Edit(decal);
            Show();
            window.IsLocked = true;
            Object.DestroyImmediate(decal.gameObject);
            Assert.That(window.Shape, Is.Null);
            Send(EventType.Repaint, mouse);
            Send(EventType.MouseMove, mouse);
            Assert.That(window.Shape, Is.Null);
            UnityEngine.TestTools.LogAssert.NoUnexpectedReceived();
        }

        [Test]
        public void APolygonDecal_IsEditedInTheWindow()
        {
            var decal = Decal();
            Assert.That(ChiselShapeWindow.ShapeOf(decal.gameObject), Is.SameAs(decal));
            Assert.That(ChiselShapeWindow.ShapeOf(decal), Is.SameAs(decal));
            window.Edit(decal);
            AreAt(Positions(window.Shape), Positions(Square()));
        }

        [Test]
        public void APointOfAPolygonDecal_Dragged_MovesOnTheGrid_AndOneUndoTakesItBack()
        {
            var decal = Decal();
            window.Edit(decal);
            Show();
            Undo.IncrementCurrentGroup();
            Drag(new Vector2(4, 4), new Vector2(3.02f, 2.97f));
            AreAt(Positions(decal.Shape), new Vector2[] { new(0, 0), new(4, 0), new(3, 3), new(0, 4) });
            Undo.PerformUndo();
            AreAt(Positions(decal.Shape), Positions(Square()));
        }

        [Test]
        public void AnOutlineDrawnInAPolygonDecal_IsAHoleInIt_AndUndoTakesItOut()
        {
            var decal = Decal();
            window.Edit(decal);
            window.SetTool(ChiselShapeWindow.Tool.Draw);
            foreach (var corner in new Vector2[] { new(1, 1), new(2, 1), new(2, 2) })
                window.AddCorner(corner);
            Undo.IncrementCurrentGroup();
            Assert.That(window.FinishDrawing(), Is.True);
            Assert.That(decal.Shape.OutlineCount, Is.EqualTo(2));
            Assert.That(decal.Shape.GetOperation(1), Is.EqualTo(ShapeOperation.Subtractive));
            Undo.PerformUndo();
            Assert.That(decal.Shape.OutlineCount, Is.EqualTo(1));
        }

        [Test]
        public void ALockedPolygonDecal_IsNotChanged()
        {
            var decal = Decal();
            window.Edit(decal);
            decal.gameObject.hideFlags |= HideFlags.NotEditable;
            try
            {
                window.Change("Hole", _ => SquareWithHole());
                Assert.That(decal.Shape.OutlineCount, Is.EqualTo(1));
            }
            finally
            {
                decal.gameObject.hideFlags &= ~HideFlags.NotEditable;
            }
        }
    }
}
