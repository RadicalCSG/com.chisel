using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A box decal dragged in the scene view slides over the surfaces under the mouse
    [TestFixture]
    public sealed class ChiselDecalSlideTests
    {
        readonly List<Object> created = new();

        [TearDown]
        public void TearDown()
        {
            ChiselDecalSlide.Cancel();
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        ChiselModelComponent Model()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            return model;
        }

        static T Node<T>(ChiselModelComponent model, string name) where T : ChiselNodeComponent
        {
            var node = new GameObject(name).AddComponent<T>();
            node.transform.SetParent(model.transform, false);
            return node;
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // A decal on a surface facing up, turned about that surface
        ChiselDecalComponent DecalOn(Transform parent, Vector3 position, float turn)
        {
            var decal = new GameObject("Decal").AddComponent<ChiselDecalComponent>();
            created.Add(decal.gameObject);
            decal.transform.SetParent(parent, false);
            decal.transform.SetPositionAndRotation(position, Quaternion.AngleAxis(turn, Vector3.up) * Quaternion.LookRotation(Vector3.up, Vector3.forward));
            return decal;
        }

        static ChiselIntersection Hit(ChiselNodeComponent node, Vector3 point, Vector3 normal, CSGTreeBrush brush = default, int surfaceIndex = 0)
        {
            var hit = new ChiselIntersection
            {
                treeNode               = node,
                worldPlane             = new Plane(normal, point),
                worldPlaneIntersection = point
            };
            hit.brushIntersection.brush        = brush;
            hit.brushIntersection.surfaceIndex = surfaceIndex;
            return hit;
        }

        static void AssertRotation(Quaternion actual, Quaternion expected, string message)
        {
            Assert.That(Quaternion.Angle(actual, expected), Is.LessThan(0.01f), message);
        }

        [Test]
        public void SlidOverItsSurface_ItGoesThere_AndKeepsItsTurn()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 30);
            var turned = decal.transform.rotation;

            Assert.That(ChiselDecalSlide.Begin(decal, box), Is.True);
            ChiselDecalSlide.To(Hit(box, new Vector3(0.5f, 1, -0.25f), Vector3.up));
            ChiselDecalSlide.End();

            Assert.That(Vector3.Distance(decal.transform.position, new Vector3(0.5f, 1, -0.25f)), Is.LessThan(1e-5f));
            AssertRotation(decal.transform.rotation, turned, "the same turn on the same surface");
            Assert.That(decal.transform.parent, Is.EqualTo(box.transform));
        }

        [Test]
        public void SlidOntoASideFacingElsewhere_ItFacesThatSide_TurnedTheLeast()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 30);
            var before = decal.transform.rotation;

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(box, new Vector3(0, 0.5f, 1), Vector3.forward));
            ChiselDecalSlide.End();

            Assert.That(Vector3.Dot(decal.transform.forward, Vector3.forward), Is.GreaterThan(0.99999f), "out of the side, as when it was placed");
            AssertRotation(decal.transform.rotation, Quaternion.FromToRotation(Vector3.up, Vector3.forward) * before,
                           "tipped over the edge between the two, not spun round");
        }

        [Test]
        public void SlidOntoAnotherBrush_ItBecomesItsChild_OnThePartItIsOn()
        {
            var model  = Model();
            var box    = Node<ChiselBoxComponent>(model, "Box");
            var stairs = Node<ChiselLinearStairsComponent>(model, "Stairs");
            UpdateModels();
            var steps = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(stairs, steps);
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(stairs, new Vector3(0, 0.2f, 0), Vector3.up, steps[1], 0));
            ChiselDecalSlide.End();

            Assert.That(decal.transform.parent, Is.EqualTo(stairs.transform), "as if dropped there");
            Assert.That(decal.Targets.Count, Is.EqualTo(1));
            Assert.That(ChiselGeneratorParts.TryResolve(stairs, decal.Targets[0].part, out var step) && step == steps[1], Is.True,
                        "the step it is on");
        }

        [Test]
        public void SlidOverTheBrushItStartedOn_ItKeepsItsOwnParent()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var group = new GameObject("Group");
            group.transform.SetParent(box.transform, false);
            var decal = DecalOn(group.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(box, new Vector3(0.5f, 1, 0), Vector3.up));
            ChiselDecalSlide.End();

            Assert.That(decal.transform.parent, Is.EqualTo(group.transform));
        }

        [Test]
        public void ASlide_IsOneUndoStep_BackToWhereItWas()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var other = Node<ChiselBoxComponent>(model, "Other");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 30);
            var position = decal.transform.position;
            var rotation = decal.transform.rotation;

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(box,   new Vector3(0.5f, 1, 0), Vector3.up));
            ChiselDecalSlide.To(Hit(other, new Vector3(0, 0.5f, 1), Vector3.forward));
            ChiselDecalSlide.End();
            Assert.That(decal.transform.parent, Is.EqualTo(other.transform));

            Undo.PerformUndo();
            Assert.That(decal.transform.parent, Is.EqualTo(box.transform));
            Assert.That(Vector3.Distance(decal.transform.position, position), Is.LessThan(1e-5f));
            AssertRotation(decal.transform.rotation, rotation, "turned back");
        }

        [Test]
        public void ACancelledSlide_PutsItBack()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var other = Node<ChiselBoxComponent>(model, "Other");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 30);
            var position = decal.transform.position;

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(other, new Vector3(0, 0.5f, 1), Vector3.forward));
            ChiselDecalSlide.Cancel();

            Assert.That(decal.transform.parent, Is.EqualTo(box.transform));
            Assert.That(Vector3.Distance(decal.transform.position, position), Is.LessThan(1e-5f));
        }

        [Test]
        public void ACopySlide_LeavesTheOriginal_AndSlidesACopyStackedOnIt()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 30);
            var other = DecalOn(box.transform, new Vector3(0, 1, 0), 0);
            decal.Size = new Vector3(2, 3, 0.5f);
            var position = decal.transform.position;

            Assert.That(ChiselDecalSlide.Begin(decal, box, copy: true), Is.True);
            var copy = ChiselDecalSlide.Sliding;
            ChiselDecalSlide.To(Hit(box, new Vector3(0.5f, 1, 0), Vector3.up));
            ChiselDecalSlide.End();
            created.Add(copy != null ? copy.gameObject : null);

            Assert.That(copy, Is.Not.Null.And.Not.EqualTo(decal));
            Assert.That(Vector3.Distance(decal.transform.position, position), Is.LessThan(1e-5f), "the original stays");
            Assert.That(Vector3.Distance(copy.transform.position, new Vector3(0.5f, 1, 0)), Is.LessThan(1e-5f), "the copy slid");
            Assert.That((Vector3)copy.Settings.size, Is.EqualTo(new Vector3(2, 3, 0.5f)), "the same decal");
            Assert.That(copy.transform.parent, Is.EqualTo(box.transform));
            Assert.That(copy.transform.GetSiblingIndex(), Is.EqualTo(decal.transform.GetSiblingIndex() + 1), "right after it: stacked on it");
            Assert.That(other.transform.GetSiblingIndex(), Is.EqualTo(copy.transform.GetSiblingIndex() + 1));
        }

        [Test]
        public void ACopySlide_IsOneUndoStep_ThatTakesTheCopyAway()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box, copy: true);
            var copy = ChiselDecalSlide.Sliding;
            ChiselDecalSlide.To(Hit(box, new Vector3(0.5f, 1, 0), Vector3.up));
            ChiselDecalSlide.End();
            Assert.That(copy != null, Is.True);

            Undo.PerformUndo();
            Assert.That(copy == null, Is.True, "the copy is gone");
            Assert.That(decal != null, Is.True, "the original isn't");
            Assert.That(box.transform.childCount, Is.EqualTo(1));
        }

        [Test]
        public void ACancelledCopySlide_LeavesNoCopy()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box, copy: true);
            var copy = ChiselDecalSlide.Sliding;
            ChiselDecalSlide.To(Hit(box, new Vector3(0.5f, 1, 0), Vector3.up));
            ChiselDecalSlide.Cancel();

            Assert.That(copy == null, Is.True);
            Assert.That(box.transform.childCount, Is.EqualTo(1));
        }

        // A grid of quarter units, as the grid's own spacing; on a surface its lines are those of the grid turned onto it
        static Grid QuarterGrid() => new(Matrix4x4.identity, new Vector3(0.25f, 0.25f, 0.25f));

        static void AssertOnQuarter(float value, string message)
        {
            Assert.That(Mathf.Abs(value * 4 - Mathf.Round(value * 4)), Is.LessThan(1e-4f), message);
        }

        [Test]
        public void SnappedOnATop_ItsPositionIsOnTheGrid_OnTheSurface()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(box, new Vector3(0.37f, 1, -0.61f), Vector3.up), QuarterGrid());
            ChiselDecalSlide.End();

            var position = decal.transform.position;
            AssertOnQuarter(position.x, "x on a grid line");
            AssertOnQuarter(position.z, "z on a grid line");
            Assert.That(position.x, Is.EqualTo(0.25f).Within(1e-4f), "the nearest one");
            Assert.That(position.z, Is.EqualTo(-0.5f).Within(1e-4f), "the nearest one");
            Assert.That(position.y, Is.EqualTo(1).Within(1e-5f), "on the surface");
        }

        [Test]
        public void SnappedOnASide_ItsPositionIsOnTheGridTurnedOntoIt()
        {
            var model = Model();
            var box   = Node<ChiselBoxComponent>(model, "Box");
            var decal = DecalOn(box.transform, new Vector3(0, 1, 0), 0);

            ChiselDecalSlide.Begin(decal, box);
            ChiselDecalSlide.To(Hit(box, new Vector3(0.37f, 0.61f, 1.1f), Vector3.forward), QuarterGrid());
            ChiselDecalSlide.End();

            var position = decal.transform.position;
            Assert.That(position.x, Is.EqualTo(0.25f).Within(1e-4f), "x on the nearest grid line");
            Assert.That(position.y, Is.EqualTo(0.5f).Within(1e-4f),  "y on the nearest grid line");
            Assert.That(position.z, Is.EqualTo(1.1f).Within(1e-5f), "on the surface, between grid lines");
        }

        // The surface a slide goes to is the nearest the mouse's ray meets, facing it, found from the brushes
        [Test]
        public void TheSurfaceUnderTheMouse_IsTheNearestFacingTheRay()
        {
            var model = Model();
            var near  = Node<ChiselBoxComponent>(model, "Near");
            var far   = Node<ChiselBoxComponent>(model, "Far");
            near.transform.localPosition = new Vector3(0, 0, 0);
            far.transform.localPosition  = new Vector3(0, -3, 0);
            UpdateModels();

            Assert.That(ChiselDecalSlide.SurfaceAlong(new Ray(new Vector3(0.1f, 5, 0.2f), Vector3.down), out var hit), Is.True);
            Assert.That(hit.treeNode, Is.EqualTo(near), "the nearer box");
            Assert.That(Vector3.Distance(hit.worldPlaneIntersection, new Vector3(0.1f, 1, 0.2f)), Is.LessThan(1e-4f), "on its top");
            Assert.That(Vector3.Dot(hit.worldPlane.normal, Vector3.up), Is.GreaterThan(0.9999f), "facing the ray");

            Assert.That(ChiselDecalSlide.SurfaceAlong(new Ray(new Vector3(5, 5, 5), Vector3.up), out _), Is.False, "nothing there");
        }

        [Test]
        public void ADecal_IsUnderARayThroughItsBox_NotBesideIt()
        {
            var model = Model();
            var decal = DecalOn(model.transform, Vector3.zero, 0);
            decal.Size = new Vector3(1, 1, 0.25f);

            Assert.That(ChiselDecalSlide.IsUnder(decal, new Ray(new Vector3(0.4f, 5, 0.4f), Vector3.down)), Is.True);
            Assert.That(ChiselDecalSlide.IsUnder(decal, new Ray(new Vector3(0.6f, 5, 0),    Vector3.down)), Is.False);
        }

        // With shift held a drag copies the decal, so its control points are hidden and can't be grabbed instead; control
        // with it still hides them, and control alone does not
        [Test]
        public void WithShiftHeld_ADecalShowsNoControlPoints()
        {
            Assert.That(ChiselDecalSlide.ShowsControlPoints(new Event()), Is.True);
            Assert.That(ChiselDecalSlide.ShowsControlPoints(new Event { modifiers = EventModifiers.Shift }), Is.False);
            Assert.That(ChiselDecalSlide.ShowsControlPoints(new Event { modifiers = EventModifiers.Shift | EventModifiers.Control }), Is.False);
            Assert.That(ChiselDecalSlide.ShowsControlPoints(new Event { modifiers = EventModifiers.Control }), Is.True);
        }
    }
}
