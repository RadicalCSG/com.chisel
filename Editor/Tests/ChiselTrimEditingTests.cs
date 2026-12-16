using System.Collections;
using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using UnityEngine.TestTools;

namespace Chisel.Editors.Tests
{
    // A placed trim decal's edge picked again, and a trim decal dragged along its edge and onto others
    [TestFixture]
    public sealed class ChiselTrimEditingTests
    {
        readonly List<Object> created = new();
        ChiselModelComponent model;
        ChiselBoxComponent   box;

        // a box from -1 to 1, seen from the front (+Z), above and to the right
        static readonly Vector3 kView = new Vector3(-0.5f, -1, -1).normalized;

        [SetUp]
        public void SetUp()
        {
            Undo.IncrementCurrentGroup();
            model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            box = Box("Box", new Vector3(-1, -1, -1), new Vector3(1, 1, 1));
            UpdateModels();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselDecalSlide.Cancel();
            ChiselDecalEditor.StopPickingEdge();
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        ChiselBoxComponent Box(string name, Vector3 min, Vector3 max)
        {
            var node = new GameObject(name).AddComponent<ChiselBoxComponent>();
            node.transform.SetParent(model.transform, false);
            node.Max = new Vector3(1e4f, 1e4f, 1e4f);
            node.Min = min;
            node.Max = max;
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

        // the edge nearest to a point on a surface that is seen
        static ChiselDecalEditor.EdgeCandidate EdgeAt(Vector3 point)
        {
            var edge = ChiselDecalEditor.FindEdge(new Ray(point - kView * 10, kView));
            Assert.That(edge.valid, Is.True, $"an edge near {point}");
            return edge;
        }

        // on the top: near its front edge, and near its right edge
        static ChiselDecalEditor.EdgeCandidate TopFront(float x) => EdgeAt(new Vector3(x, 1, 0.9f));
        static ChiselDecalEditor.EdgeCandidate TopRight(float z) => EdgeAt(new Vector3(0.9f, 1, z));

        ChiselDecalComponent EmptyTrim(Transform parent)
        {
            var trim = new GameObject("Trim").AddComponent<ChiselDecalComponent>();
            created.Add(trim.gameObject);
            trim.transform.SetParent(parent, false);
            trim.Shape = ChiselDecalShape.Trim;
            trim.Size  = new Vector3(0.5f, 0.2f, 1);
            return trim;
        }

        ChiselDecalComponent Trim(ChiselDecalEditor.EdgeCandidate edge, ChiselTrimFill fill)
        {
            var trim = EmptyTrim(box.transform);
            trim.TrimFill = fill;
            ChiselDecalEditor.SetEdge(trim, edge);
            return trim;
        }

        static void AssertLiesOn(ChiselDecalComponent trim, Vector3 from, Vector3 to, string message)
        {
            Assert.That(ChiselTrimDecals.TryFindEdge(trim, out var model, out var edgeFrom, out var edgeTo), Is.True, message);
            var a = model.transform.TransformPoint(edgeFrom);
            var b = model.transform.TransformPoint(edgeTo);
            var ends = Mathf.Min(Vector3.Distance(a, from) + Vector3.Distance(b, to), Vector3.Distance(a, to) + Vector3.Distance(b, from));
            Assert.That(ends, Is.LessThan(1e-3f), $"{message}: it lies from {a} to {b}");
        }

        static void AssertOnTopFront(ChiselDecalComponent trim, string message) => AssertLiesOn(trim, new Vector3(-1, 1, 1), new Vector3(1, 1, 1), message);
        static void AssertOnTopRight(ChiselDecalComponent trim, string message) => AssertLiesOn(trim, new Vector3(1, 1, -1), new Vector3(1, 1, 1), message);

        static void AssertAt(ChiselDecalComponent trim, Vector3 expected, string message)
        {
            Assert.That(Vector3.Distance(trim.transform.position, expected), Is.LessThan(1e-3f), $"{message}: {trim.transform.position}, not {expected}");
        }

        [Test]
        public void APlacedTrim_PickedAgain_GoesToTheClickedEdge_InOneUndoStep()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            Undo.IncrementCurrentGroup();

            ChiselDecalEditor.StartPickingEdge(trim, removeIfCancelled: false);
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.True);
            ChiselDecalEditor.ClickEdge(trim, TopRight(0.25f), shift: false);

            AssertOnTopRight(trim, "the clicked edge");
            AssertAt(trim, new Vector3(1, 1, 0.25f), "where it was clicked");
            Assert.That(trim.Targets.Count, Is.EqualTo(2));
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.False, "one click");

            Undo.PerformUndo();
            AssertOnTopFront(trim, "back on its edge");
        }

        [Test]
        public void ShiftClickedEdges_AreAdded_UntilShiftIsReleased()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCancelled: false);

            ChiselDecalEditor.PickingWithShift(false);
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.True, "nothing was clicked yet");
            ChiselDecalEditor.ClickEdge(trim, TopRight(0), shift: true);
            ChiselDecalEditor.PickingWithShift(true);

            Assert.That(trim.Targets.Count, Is.EqualTo(4), "its edge and the clicked one");
            AssertOnTopFront(trim, "its first edge stays");
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.True, "goes on while shift is held");

            ChiselDecalEditor.PickingWithShift(false);
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.False);
            Assert.That(trim.Targets.Count, Is.EqualTo(4), "both edges stay");
        }

        [Test]
        public void ANewTrim_ShiftClicked_LiesOnTheEdge_AndTakesMore()
        {
            var trim = EmptyTrim(null);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCancelled: true);

            ChiselDecalEditor.ClickEdge(trim, TopFront(0), shift: true);
            Assert.That(trim.Targets.Count, Is.EqualTo(2));
            Assert.That(trim.transform.parent, Is.EqualTo(box.transform));
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.True);
            ChiselDecalEditor.ClickEdge(trim, TopRight(0), shift: true);
            Assert.That(trim.Targets.Count, Is.EqualTo(4));
        }

        [Test]
        public void AClickBesideAnyEdge_LeavesTheTrim_AndGoesOnPicking()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCancelled: false);
            ChiselDecalEditor.ClickEdge(trim, default, shift: false);
            AssertOnTopFront(trim, "its edge");
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.True);
        }

        [Test]
        public void SelectingSomethingElse_StopsPicking()
        {
            var trim   = Trim(TopFront(0), ChiselTrimFill.Repeat);
            var editor = Editor.CreateEditor(trim);
            created.Add(editor);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCancelled: false);
            Selection.activeGameObject = box.gameObject;
            Object.DestroyImmediate(editor);
            Assert.That(ChiselDecalEditor.IsPickingEdgeOf(trim), Is.False);
            Selection.activeGameObject = null;
        }

        // Its own edge's brush keeps it; a brush elsewhere takes it, as if it was dropped there
        [Test]
        public void PickedOnAnotherBrush_ItBecomesItsChild_AndUndoPutsItBack()
        {
            var other = Box("Other", new Vector3(4, -1, -1), new Vector3(6, 1, 1));
            UpdateModels();
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            var at   = trim.transform.position;
            Undo.IncrementCurrentGroup();

            ChiselDecalEditor.ClickEdge(trim, EdgeAt(new Vector3(5, 1, 0.9f)), shift: false);
            Assert.That(trim.transform.parent, Is.EqualTo(other.transform));
            AssertLiesOn(trim, new Vector3(4, 1, 1), new Vector3(6, 1, 1), "the other box's edge");

            Undo.PerformUndo();
            Assert.That(trim.transform.parent, Is.EqualTo(box.transform));
            AssertAt(trim, at, "where it was");
        }

        [Test]
        public void ATrimDirectlyInTheModel_StaysThere()
        {
            var trim = EmptyTrim(model.transform);
            ChiselDecalEditor.SetEdge(trim, TopFront(0));
            ChiselDecalEditor.ClickEdge(trim, TopRight(0), shift: false);
            Assert.That(trim.transform.parent, Is.EqualTo(model.transform));
        }

        [Test]
        public void OneImage_SlidAlongItsEdge_MovesAsFarAsTheMouse_AndStaysOnIt()
        {
            var trim    = Trim(TopFront(0), ChiselTrimFill.Single);
            var targets = new List<ChiselDecalSurfaceTarget>(trim.Targets);

            Assert.That(ChiselDecalSlide.Begin(trim, box), Is.True);
            ChiselDecalSlide.GrabOnEdge(trim, TopFront(0.2f));
            ChiselDecalSlide.ToEdge(TopFront(0.2f));
            AssertAt(trim, new Vector3(0, 1, 1), "grabbed beside its middle, it doesn't jump");
            ChiselDecalSlide.ToEdge(TopFront(0.5f));
            AssertAt(trim, new Vector3(0.3f, 1, 1), "as far as the mouse");
            // seen on the front instead of the top: the same edge
            ChiselDecalSlide.ToEdge(EdgeAt(new Vector3(-0.1f, 0.9f, 1)));
            AssertAt(trim, new Vector3(-0.3f, 1, 1), "over the surface on the other side");
            Assert.That(trim.Targets, Is.EqualTo(targets), "its surfaces don't swap");
            ChiselDecalSlide.ToEdge(TopFront(-0.85f));
            AssertAt(trim, new Vector3(-0.75f, 1, 1), "the whole image on the edge");
            ChiselDecalSlide.End();
        }

        [Test]
        public void SlidOntoAnotherEdge_ItLiesThere_AndUndoPutsItBack()
        {
            var trim = Trim(TopFront(0.1f), ChiselTrimFill.Single);
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.GrabOnEdge(trim, TopFront(0.2f));
            ChiselDecalSlide.ToEdge(TopFront(0.4f));
            ChiselDecalSlide.ToEdge(TopRight(0.25f));
            ChiselDecalSlide.End();

            AssertOnTopRight(trim, "the edge under the mouse");
            AssertAt(trim, new Vector3(1, 1, 0.25f), "at the mouse");
            Assert.That(trim.transform.parent, Is.EqualTo(box.transform));

            Undo.PerformUndo();
            AssertOnTopFront(trim, "back on its edge");
            AssertAt(trim, new Vector3(0.1f, 1, 1), "where it was");
        }

        [Test]
        public void SlidOntoAnotherBrushAndBack_ItHasItsOwnParentAgain()
        {
            var other = Box("Other", new Vector3(4, -1, -1), new Vector3(6, 1, 1));
            UpdateModels();
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.ToEdge(EdgeAt(new Vector3(5, 1, 0.9f)));
            Assert.That(trim.transform.parent, Is.EqualTo(other.transform));
            ChiselDecalSlide.ToEdge(TopRight(0));
            Assert.That(trim.transform.parent, Is.EqualTo(box.transform));
            ChiselDecalSlide.Cancel();
            AssertOnTopFront(trim, "cancelled, it is back on its edge");
        }

        // Until what was put off until after the event so far has run, however many frames that takes
        static IEnumerator AfterEvent()
        {
            var ran      = false;
            var deadline = EditorApplication.timeSinceStartup + 10;
            EditorApplication.delayCall += () => ran = true;
            while (!ran && EditorApplication.timeSinceStartup < deadline)
                yield return null;
            Assert.That(ran, Is.True, "what was put off never ran");
        }

        // Escape is pressed inside the scene view's event, where nothing may be undone yet
        [UnityTest]
        public IEnumerator CancelledInAnEvent_ItGoesBackAfterIt_AndLeavesANewSlideAlone()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.ToEdge(TopRight(0));
            ChiselDecalSlide.CancelAfterEvent();
            AssertOnTopRight(trim, "not yet");
            yield return AfterEvent();
            Assert.That(ChiselDecalSlide.Sliding, Is.Null);
            AssertOnTopFront(trim, "back on its edge");

            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.CancelAfterEvent();
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.ToEdge(TopRight(0));
            yield return AfterEvent();
            AssertOnTopRight(trim, "the slide started since goes on");
        }

        [Test]
        public void ACopySlid_TakesTheEdge_AndTheTrimStays()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            Assert.That(ChiselDecalSlide.Begin(trim, box, copy: true), Is.True);
            var copy = (ChiselDecalComponent)ChiselDecalSlide.Sliding;
            created.Add(copy.gameObject);
            ChiselDecalSlide.ToEdge(TopRight(0));
            ChiselDecalSlide.End();
            AssertOnTopFront(trim, "the trim itself");
            AssertOnTopRight(copy, "its copy");
        }

        [Test]
        public void WithAGrid_ItsImageIsWhereTheEdgeCrossesTheGrid()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Single);
            var grid = new Grid(Matrix4x4.identity, new Vector3(0.25f, 0.25f, 0.25f));
            ChiselDecalSlide.Begin(trim, box);
            Assert.That(ChiselDecalSlide.ToEdge(TopFront(0.3f), grid), Is.Not.Null);
            AssertAt(trim, new Vector3(0.25f, 1, 1), "the nearest line of the grid");
            ChiselDecalSlide.ToEdge(TopRight(-0.45f), grid);
            AssertAt(trim, new Vector3(1, 1, -0.5f), "on an edge running the other way");
            ChiselDecalSlide.End();
        }

        // An edge at a slant to the grid: evenly spaced, on the lines it crosses
        [Test]
        public void OnASlantedEdge_ItSnapsToTheLinesTheEdgeCrosses()
        {
            model.transform.rotation = Quaternion.Euler(0, 20, 0);
            var onTop = box.transform.TransformPoint(new Vector3(0.3f, 1, 0.9f));
            var edge  = EdgeAt(onTop);
            var trim  = Trim(edge, ChiselTrimFill.Single);
            var grid  = new Grid(Matrix4x4.identity, new Vector3(0.25f, 0.25f, 0.25f));
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.ToEdge(edge, grid);
            ChiselDecalSlide.End();
            var at = trim.transform.position;
            Assert.That(at.x / 0.25f, Is.EqualTo(Mathf.Round(at.x / 0.25f)).Within(1e-3f), "on a line of the grid");
            Assert.That(box.transform.InverseTransformPoint(at).z, Is.EqualTo(1).Within(1e-3f), "still on the edge");
            Assert.That(Mathf.Abs(at.x - edge.at.x), Is.LessThanOrEqualTo(0.126f), "the nearest one");
        }

        // A drag would throw the other edges away
        [Test]
        public void ATrimOnSeveralEdges_KeepsThem()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Repeat);
            var right = TopRight(0);
            trim.AddTrimEdge(right.a, right.b, false, right.edgeIndex);
            Assert.That(ChiselDecalSlide.CanSlide(trim), Is.False, "its image covers all of them");

            trim.TrimFill = ChiselTrimFill.Single;
            Assert.That(ChiselDecalSlide.CanSlide(trim), Is.True, "one image goes along its first edge");
            ChiselDecalSlide.Begin(trim, box);
            ChiselDecalSlide.ToEdge(TopFront(0.4f));
            AssertAt(trim, new Vector3(0.4f, 1, 1), "along its edge");
            ChiselDecalSlide.ToEdge(TopRight(0));
            ChiselDecalSlide.End();
            AssertAt(trim, new Vector3(0.4f, 1, 1), "not onto another");
            Assert.That(trim.Targets.Count, Is.EqualTo(4));
        }

        [Test]
        public void ATrimOnEveryStep_StaysOnEveryStep()
        {
            box.gameObject.SetActive(false);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();
            var steps = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(stairs, steps);
            var first  = new ChiselDecalEditor.EdgeCandidate { valid = true, edgeIndex = 0,
                                                               a = ChiselGeneratorParts.TargetOfPolygon(stairs, steps[1], 0),
                                                               b = ChiselGeneratorParts.TargetOfPolygon(stairs, steps[1], 1) };
            var second = first;
            second.a = ChiselGeneratorParts.TargetOfPolygon(stairs, steps[2], 0);
            second.b = ChiselGeneratorParts.TargetOfPolygon(stairs, steps[2], 1);
            var trim = EmptyTrim(stairs.transform);
            ChiselDecalEditor.SetEdge(trim, first);
            Assert.That(trim.OnEveryPart, Is.False);
            trim.OnEveryPart = true;
            ChiselDecalEditor.SetEdge(trim, second);
            Assert.That(trim.OnEveryPart, Is.True);
        }

        [Test]
        public void ATrim_IsUnderARayThroughItsHalves_NotBesideThem()
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Single);
            Ray At(Vector3 point) => new Ray(point - kView * 10, kView);
            Assert.That(ChiselDecalSlide.IsUnder(trim, At(new Vector3(0.2f, 1, 0.95f))), Is.True, "on the top");
            Assert.That(ChiselDecalSlide.IsUnder(trim, At(new Vector3(-0.2f, 0.95f, 1))), Is.True, "on the front");
            Assert.That(ChiselDecalSlide.IsUnder(trim, At(new Vector3(0.7f, 1, 0.95f))), Is.False, "further along the edge");
            Assert.That(ChiselDecalSlide.IsUnder(trim, At(new Vector3(0, 1, 0.5f))), Is.False, "further from it");
        }

        // One image placed on an edge goes where the edge crosses the grid, and stays whole on it
        [Test]
        public void ATrimPlacedWithAGrid_GoesOntoItsLines([Values] bool picked)
        {
            var trim = Trim(TopFront(0), ChiselTrimFill.Single);
            void Place(float x, Grid grid)
            {
                if (picked)
                    ChiselDecalEditor.ClickEdge(trim, TopFront(x), shift: false, grid);
                else
                    Assert.That(ChiselDecalEditor.PlaceTrim(trim, TopFront(x), grid, out _), Is.True);
            }
            var quarter = new Grid(Matrix4x4.identity, Vector3.one * 0.25f);
            Place(0.31f, quarter);
            Assert.That(trim.transform.position.x, Is.EqualTo(0.25f).Within(1e-4f), "on the nearest line");
            Place(0.31f, null);
            Assert.That(trim.transform.position.x, Is.EqualTo(0.31f).Within(1e-3f), "without a grid where it was put");
            Place(0.85f, quarter);
            Assert.That(trim.transform.position.x, Is.EqualTo(1 - trim.Size.x * 0.5f).Within(1e-3f), "whole on its edge");
        }
    }
}
