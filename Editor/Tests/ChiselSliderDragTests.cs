using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Handles that slide along a line stay under the mouse, however the view foreshortens that line
    [TestFixture]
    public sealed class ChiselSliderDragTests
    {
        readonly List<Object> created = new();
        SceneViewMouse view;

        [TearDown]
        public void TearDown()
        {
            view?.Dispose();
            view = null;
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        static readonly Quaternion kFromAbove = Quaternion.Euler(50, 20, 0);

        // away from the view, towards it, beside it and up
        [TestCase(0, 0, 1,    1.5f, false)]
        [TestCase(0, 0, -1,   1.5f, false)]
        [TestCase(0, 0, 1,    -1,   false)]
        [TestCase(1, 0, 0,    1.5f, false)]
        [TestCase(0, 1, 0,    1.5f, false)]
        [TestCase(1, 0.5f, 1, 1.5f, false)]
        [TestCase(0, 0, 1,    1.5f, true)]
        [TestCase(0, 1, 0,    1.5f, true)]
        public void ASlider_StaysUnderTheMouse(float x, float y, float z, float distance, bool orthographic)
        {
            var position  = new Vector3(0.3f, 0, 0.2f);
            var start     = position;
            var direction = new Vector3(x, y, z).normalized;
            view = new SceneViewMouse(() => position = SceneHandles.Slider1DHandle(1234, Axis.X, position, direction, 1, 0.2f, null), Vector3.zero, kFromAbove, 2);
            view.LookAt(Vector3.zero, kFromAbove, 2, orthographic);
            view.DragTo(start, start + direction * distance);
            Assert.That(Vector3.Distance(position, start + direction * distance), Is.LessThan(0.005f), $"{position}, not {start + direction * distance}");
        }

        // a line away from the view ends at the horizon
        [Test]
        public void ASliderDraggedPastTheHorizon_StaysWhereItWas()
        {
            var position = Vector3.zero;
            view = new SceneViewMouse(() => position = SceneHandles.Slider1DHandle(1234, Axis.Z, position, Vector3.forward, 1, 0.2f, null),
                                      Vector3.zero, Quaternion.Euler(15, 0, 0), 2);
            view.DragTo(Vector3.zero, new Vector3(0, 0, 2));
            view.Send(EventType.MouseDrag, new Vector2(400, 1), new Vector2(0, -2000));
            Assert.That(position.z, Is.EqualTo(2).Within(0.005f));
        }

        static bool Translate(Vector2 start, Vector2 end, Vector3 origin, Vector3 direction, out float distance)
        {
            return SceneHandleUtility.TryCalcLineTranslation(start, end, origin, direction, out distance);
        }

        // what is beside the line on the screen doesn't count: moved square to it, the mouse goes nowhere along it
        [Test]
        public void TheMouseMovedSquareToALine_GoesNowhereAlongIt()
        {
            view = new SceneViewMouse(() => { }, Vector3.zero, kFromAbove, 2);
            view.Measure(() =>
            {
                var from   = HandleUtility.WorldToGUIPoint(Vector3.zero);
                var along  = (HandleUtility.WorldToGUIPoint(Vector3.forward) - from).normalized;
                var square = new Vector2(-along.y, along.x) * 80;
                Assert.That(Translate(from, from + square, Vector3.zero, Vector3.forward, out var distance), Is.True);
                Assert.That(distance, Is.EqualTo(0).Within(1e-3f));
                Assert.That(Translate(from + square, HandleUtility.WorldToGUIPoint(Vector3.forward) + square, Vector3.zero, Vector3.forward, out distance), Is.True);
                Assert.That(distance, Is.EqualTo(1).Within(1e-3f));
            });
        }

        // looking down, a height's line goes towards the middle of the view and ends there: one dragged by a point across
        // the middle has no place on the line to begin at
        [Test]
        public void DraggedByAPointBesideTheLinesEnd_ItGoesAsFarAsFromItsStart()
        {
            view = new SceneViewMouse(() => { }, Vector3.zero, Quaternion.Euler(90, 0, 0), 2);
            view.Measure(() =>
            {
                var origin = new Vector3(1, 0, 0);
                var from   = HandleUtility.WorldToGUIPoint(origin);
                var moved  = HandleUtility.WorldToGUIPoint(new Vector3(1, 1, 0)) - from;
                var other  = HandleUtility.WorldToGUIPoint(new Vector3(-1, 0, 0));
                Assert.That(Translate(other, other + moved, origin, Vector3.up, out var distance), Is.True);
                Assert.That(distance, Is.EqualTo(1).Within(0.005f));
            });
        }

        [Test]
        public void SeenFromItsEnd_ALineGoesNowhere()
        {
            view = new SceneViewMouse(() => { }, Vector3.zero, Quaternion.Euler(90, 0, 0), 2);
            view.Measure(() => Assert.That(Translate(new Vector2(100, 100), new Vector2(200, 100), Vector3.zero, Vector3.up, out _), Is.False));
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // one image 0.5 long and 0.2 high, on the front edge of the top of a box from -1 to 1
        ChiselDecalComponent Trim()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(model.transform, false);
            box.Max = Vector3.one;
            box.Min = -Vector3.one;
            UpdateModels();
            var trim = new GameObject("Trim").AddComponent<ChiselDecalComponent>();
            trim.transform.SetParent(box.transform, false);
            trim.Shape    = ChiselDecalShape.Trim;
            trim.Size     = new Vector3(0.5f, 0.2f, 1);
            trim.TrimFill = ChiselTrimFill.Single;
            var towards = new Vector3(-0.5f, -1, -1).normalized;
            var edge    = ChiselDecalEditor.FindEdge(new Ray(new Vector3(0, 1, 0.9f) - towards * 10, towards));
            Assert.That(edge.valid, Is.True);
            ChiselDecalEditor.SetEdge(trim, edge);
            trim.transform.position = new Vector3(0, 1, 1);
            UpdateModels();
            view = new SceneViewMouse(() => ChiselTrimHandles.Handle(trim), new Vector3(0, 1, 1), Quaternion.LookRotation(towards), 1.5f);
            return trim;
        }

        // taken hold of beside its middle, and dragged along as well as away from the edge
        [TestCase(0.2f, 0.2f)]
        [TestCase(0.2f, -0.3f)]
        [TestCase(-0.2f, 0.4f)]
        public void ATrimsBorder_StaysUnderTheMouse(float fromX, float toX)
        {
            var trim = Trim();
            view.DragTo(new Vector3(fromX, 1, 0.9f), new Vector3(toX, 1, 0.5f));
            Assert.That(trim.Size.y, Is.EqualTo(1).Within(0.005f), "twice from the edge to the mouse");
            Assert.That(trim.Size.x, Is.EqualTo(0.5f).Within(1e-4f));
        }

        [TestCase(0.25f, 0.7f, 0.95f)]
        [TestCase(0.25f, 0.7f, 0.7f)]
        [TestCase(-0.25f, -0.7f, 0.95f)]
        public void ATrimsEnd_StaysUnderTheMouse(float fromX, float toX, float toZ)
        {
            var trim = Trim();
            view.DragTo(new Vector3(fromX, 1, 0.95f), new Vector3(toX, 1, toZ));
            Assert.That(trim.Size.x, Is.EqualTo(0.95f).Within(0.005f), "from its other end to the mouse");
            Assert.That(trim.Size.y, Is.EqualTo(0.2f).Within(1e-4f));
        }
    }
}
