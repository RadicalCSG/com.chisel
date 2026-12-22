using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;
using LineKind = Chisel.Editors.ChiselTrimHandles.LineKind;

namespace Chisel.Editors.Tests
{
    // A decal's bounds cut where they meet the geometry, a trim's outline and the lines that size it, and turning a decal
    // on its surface
    [TestFixture]
    public sealed class ChiselDecalHandlesTests
    {
        readonly List<Object> created = new();
        ChiselModelComponent model;
        ChiselBoxComponent   box;

        // a box from -1 to 1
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
            ChiselDecalRotateHandle.End();
            ChiselDecalResizeHandle.End();
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
        }

        ChiselBoxComponent Box(string name, Vector3 min, Vector3 max, CSGOperationType operation = CSGOperationType.Additive)
        {
            var node = new GameObject(name).AddComponent<ChiselBoxComponent>();
            node.transform.SetParent(model.transform, false);
            node.Operation = operation;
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

        static void AssertNear(Vector3 actual, Vector3 expected, string message)
        {
            Assert.That(Vector3.Distance(actual, expected), Is.LessThan(1e-3f), $"{message}: {actual}, not {expected}");
        }

        static void AssertCut(Vector3 from, Vector3 to, Vector3[] outside, Vector3[] inside)
        {
            List<Vector3> outsideIs = new(), insideIs = new();
            ChiselDecalBoundsLines.Cut(from, to, outsideIs, insideIs);
            AssertPoints(outsideIs, outside, "outside");
            AssertPoints(insideIs, inside, "inside");
        }

        static void AssertPoints(List<Vector3> actual, Vector3[] expected, string message)
        {
            var points = string.Join(" ", actual);
            Assert.That(actual.Count, Is.EqualTo(expected.Length), $"{message}: {points}");
            for (int i = 0; i < expected.Length; i++)
                AssertNear(actual[i], expected[i], $"{message}, of {points}");
        }

        static readonly Vector3[] kNone = new Vector3[0];

        [Test]
        public void ALineIntoTheGeometry_IsCutAtTheSurface()
        {
            Vector3 above = new(0.3f, 1.5f, 0.2f), on = new(0.3f, 1, 0.2f), below = new(0.3f, 0.5f, 0.2f);
            AssertCut(above, below, new[] { above, on }, new[] { on, below });
            AssertCut(below, above, new[] { on, above }, new[] { below, on });
        }

        [Test]
        public void ALineThroughTheGeometry_IsCutOnBothSides()
        {
            Vector3 from = new(0.3f, 2, 0.2f), to = new(0.3f, -3, 0.2f), enters = new(0.3f, 1, 0.2f), leaves = new(0.3f, -1, 0.2f);
            AssertCut(from, to, new[] { from, enters, leaves, to }, new[] { enters, leaves });
        }

        [Test]
        public void ALineThatMeetsNoSurface_IsInsideOrOutsideAsAWhole()
        {
            Vector3 a = new(-0.5f, 0.1f, 0.2f), b = new(0.5f, 0.1f, 0.2f);
            AssertCut(a, b, kNone, new[] { a, b });
            var away = Vector3.up * 3;
            AssertCut(a + away, b + away, new[] { a + away, b + away }, kNone);
        }

        [Test]
        public void ALineAlongASurface_IsOutside()
        {
            Vector3 a = new(-0.5f, 1, 0.2f), b = new(0.5f, 1, 0.2f);
            AssertCut(a, b, new[] { a, b }, kNone);
            a.y = b.y = -1;
            AssertCut(a, b, new[] { a, b }, kNone);
        }

        [Test]
        public void InsideAHole_ALineIsOutside()
        {
            Box("Hole", new Vector3(-0.5f, 0, -0.5f), new Vector3(0.5f, 2, 0.5f), CSGOperationType.Subtractive);
            UpdateModels();
            Vector3 from = new(0.3f, 1.5f, 0.2f), bottom = new(0.3f, 0, 0.2f), to = new(0.3f, -0.5f, 0.2f);
            AssertCut(from, to, new[] { from, bottom }, new[] { bottom, to });
        }

        [Test]
        public void WhereTwoBrushesTouch_ALineIsNotCut()
        {
            Box("Beside", new Vector3(1, -1, -1), new Vector3(3, 1, 1));
            UpdateModels();
            Vector3 a = new(0, 0.1f, 0.2f), b = new(2, 0.1f, 0.2f);
            AssertCut(a, b, kNone, new[] { a, b });
        }

        [Test]
        public void AMovedModel_CutsWhereItIsNow()
        {
            model.transform.position = new Vector3(0, 10, 0);
            UpdateModels();
            Vector3 above = new(0.3f, 11.5f, 0.2f), on = new(0.3f, 11, 0.2f), below = new(0.3f, 10.5f, 0.2f);
            AssertCut(above, below, new[] { above, on }, new[] { on, below });
        }

        [Test]
        public void AnOmniDecal_ShowsHowFarItReaches()
        {
            var decal = DecalOnFront();
            var settings = decal.Settings;
            settings.projection = ChiselDecalProjection.Omni;
            settings.reach      = ChiselDecalReach.Sphere;
            settings.size       = new Vector3(0.2f, 0.4f, 3);
            decal.Settings      = settings;
            var lines = new List<Vector3>();
            ChiselDecalBoundsLines.GetSegments(decal, lines);
            var reach = lines.Skip(24).Select(point => Vector3.Distance(point, decal.transform.position)).ToList();
            Assert.That(reach, Is.Not.Empty);
            Assert.That(reach.Min(), Is.EqualTo(1.5f).Within(1e-3f));
            Assert.That(reach.Max(), Is.EqualTo(1.5f).Within(1e-3f));
        }

        static readonly Vector3 kView = new Vector3(-0.5f, -1, -1).normalized;

        static ChiselDecalEditor.EdgeCandidate EdgeAt(Vector3 point)
        {
            var edge = ChiselDecalEditor.FindEdge(new Ray(point - kView * 10, kView));
            Assert.That(edge.valid, Is.True, $"an edge near {point}");
            return edge;
        }

        // on the top's front edge, from (-1, 1, 1) to (1, 1, 1)
        ChiselDecalComponent TrimOnTopFront(ChiselTrimFill fill)
        {
            var trim = new GameObject("Trim").AddComponent<ChiselDecalComponent>();
            created.Add(trim.gameObject);
            trim.transform.SetParent(box.transform, false);
            trim.Shape    = ChiselDecalShape.Trim;
            trim.Size     = new Vector3(0.5f, 0.2f, 1);
            trim.TrimFill = fill;
            ChiselDecalEditor.SetEdge(trim, EdgeAt(new Vector3(0, 1, 0.9f)));
            Undo.IncrementCurrentGroup();
            return trim;
        }

        static List<ChiselTrimHandles.Line> OutlineOf(ChiselDecalComponent trim)
        {
            var lines = new List<ChiselTrimHandles.Line>();
            Assert.That(ChiselTrimHandles.TryGetOutline(trim, out _, lines), Is.True);
            return lines;
        }

        static int Count(List<ChiselTrimHandles.Line> lines, LineKind kind) => lines.Count(line => line.kind == kind);

        static ChiselTrimHandles.Line LineNear(List<ChiselTrimHandles.Line> lines, LineKind kind, Vector3 middle)
        {
            foreach (var line in lines)
            {
                if (line.kind == kind && Vector3.Distance(line.Middle, middle) < 1e-3f)
                    return line;
            }
            Assert.Fail($"no {kind} at {middle}, of {string.Join(" ", lines.Select(line => $"{line.kind} {line.Middle}"))}");
            return default;
        }

        [Test]
        public void ATrimsOutline_LiesOnItsTwoSurfaces()
        {
            var lines = OutlineOf(TrimOnTopFront(ChiselTrimFill.Repeat));
            LineNear(lines, LineKind.Fold,   new Vector3(0, 1, 1));
            LineNear(lines, LineKind.Border, new Vector3(0, 1, 0.9f));
            LineNear(lines, LineKind.Border, new Vector3(0, 0.9f, 1));
            foreach (var x in new[] { -1, 1 })
            {
                LineNear(lines, LineKind.End, new Vector3(x, 1, 0.95f));
                LineNear(lines, LineKind.End, new Vector3(x, 0.95f, 1));
            }
            Assert.That(lines.Count, Is.EqualTo(7));
        }

        [Test]
        public void ATrimRoundACorner_HasOneOutline()
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Repeat);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCanceled: false);
            ChiselDecalEditor.ClickEdge(trim, EdgeAt(new Vector3(0.9f, 1, 0)), shift: true);
            ChiselDecalEditor.StopPickingEdge();
            var lines = OutlineOf(trim);
            Assert.That(Count(lines, LineKind.Fold),   Is.EqualTo(2));
            Assert.That(Count(lines, LineKind.Border), Is.EqualTo(4));
            Assert.That(Count(lines, LineKind.End),    Is.EqualTo(4), "none at the corner they share");
            Assert.That(lines.Where(line => line.kind == LineKind.End).All(line => line.Middle.x < -0.9f || line.Middle.z < -0.9f), Is.True);
        }

        static List<Vector3> BoundsOf(ChiselDecalComponent trim)
        {
            var halves = new List<ChiselTrimDecals.Half>();
            Assert.That(ChiselTrimDecals.TryDescribe(trim, 0, 0, SurfaceDestinationFlags.None, out _, halves, out _, out _), Is.True);
            var lines = new List<Vector3>();
            ChiselTrimHandles.GetBounds(halves, lines);
            return lines;
        }

        static void AssertLine(List<Vector3> lines, Vector3 from, Vector3 to)
        {
            for (int i = 0; i < lines.Count; i += 2)
            {
                if ((Vector3.Distance(lines[i], from) < 1e-3f && Vector3.Distance(lines[i + 1], to) < 1e-3f) ||
                    (Vector3.Distance(lines[i], to) < 1e-3f && Vector3.Distance(lines[i + 1], from) < 1e-3f))
                    return;
            }
            Assert.Fail($"no line from {from} to {to}, of {string.Join(" ", lines)}");
        }

        static float LengthOf(List<Vector3> lines)
        {
            float length = 0;
            for (int i = 0; i < lines.Count; i += 2)
                length += Vector3.Distance(lines[i], lines[i + 1]);
            return length;
        }

        // 0.1 into its surfaces, and 0.1 above and below them
        [Test]
        public void ATrimsBounds_AreOneClosedShape_RoundItsEdge()
        {
            var lines = BoundsOf(TrimOnTopFront(ChiselTrimFill.Repeat));
            foreach (var corner in new[] { new Vector2(0.9f, 0.9f), new Vector2(0.9f, 1.1f), new Vector2(1.1f, 1.1f), new Vector2(1.1f, 0.9f) })
                AssertLine(lines, new Vector3(-1, corner.y, corner.x), new Vector3(1, corner.y, corner.x));
            foreach (var x in new[] { -1, 1 })
            {
                AssertLine(lines, new Vector3(x, 1.1f, 0.9f), new Vector3(x, 1.1f, 1.1f));
                AssertLine(lines, new Vector3(x, 1.1f, 1.1f), new Vector3(x, 0.9f, 1.1f));
            }
            Assert.That(LengthOf(lines), Is.EqualTo(4 * 2 + 2 * 0.8f).Within(1e-2f), "four lines along the edge, and round both ends");
        }

        // the chain from (-1, 1, 1) over the corner (1, 1, 1) to (1, 1, -1)
        [Test]
        public void ATrimsBounds_MeetAtTheCornerItGoesRound()
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Repeat);
            ChiselDecalEditor.StartPickingEdge(trim, removeIfCanceled: false);
            ChiselDecalEditor.ClickEdge(trim, EdgeAt(new Vector3(0.9f, 1, 0)), shift: true);
            ChiselDecalEditor.StopPickingEdge();
            var lines = BoundsOf(trim);
            foreach (var (out_, y) in new[] { (1.1f, 1.1f), (1.1f, 0.9f), (0.9f, 1.1f), (0.9f, 0.9f) })
            {
                AssertLine(lines, new Vector3(-1, y, out_), new Vector3(out_, y, out_));
                AssertLine(lines, new Vector3(out_, y, out_), new Vector3(out_, y, -1));
            }
            Assert.That(LengthOf(lines), Is.EqualTo(4 * (2.1f + 1.9f) + 2 * 0.8f).Within(1e-2f), "no ends at the corner");
        }

        // Surfaces at an angle to each other, from lying on each other's backs to facing each other. The shape goes round
        // the edge once, without crossing itself
        [Test]
        public void ATrimsSection_IsOneSimpleShape_AtAnyAngle([Values(15, 45, 90, 135, 180, 225, 270, 315, 345)] int solidAngle)
        {
            const float height = 0.5f, reach = 0.5f;
            // the first surface along +X facing up, the second turned from it through the solid below
            var turn    = Quaternion.AngleAxis(solidAngle, Vector3.back);
            var section = new List<Vector3>();
            Vector3 acrossB = turn * Vector3.right, normalB = turn * Vector3.down;
            ChiselTrimHandles.GetSection(Vector3.up, Vector3.right, normalB, acrossB, height, reach, section);
            Assert.That(section.Count, Is.InRange(3, 8));
            float area = 0, round = 0;
            for (int i = 0; i < section.Count; i++)
            {
                var a = section[i];
                var b = section[(i + 1) % section.Count];
                Assert.That(a.magnitude, Is.LessThan(4 * reach), "near the edge");
                area  += (a.x * b.y - a.y * b.x) * 0.5f;
                round += Vector2.SignedAngle(b - a, section[(i + 2) % section.Count] - b);
            }
            Assert.That(Mathf.Abs(round), Is.EqualTo(360).Within(0.1f), string.Join(" ", section));
            Assert.That(Mathf.Abs(area), Is.GreaterThan(height * reach));
        }

        [TestCase(false)]
        [TestCase(true)]
        public void ATrimsBorder_Dragged_SizesBothSides_InOneUndoStep(bool onFront)
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Repeat);
            var line = LineNear(OutlineOf(trim), LineKind.Border, onFront ? new Vector3(0, 0.9f, 1) : new Vector3(0, 1, 0.9f));
            Assert.That(ChiselTrimHandles.CanDrag(trim, line), Is.True);

            ChiselTrimHandles.Resize(trim, model, line, onFront ? new Vector3(0, 0.7f, 1) : new Vector3(0, 1, 0.7f), trim.Size, proportional: false);
            AssertNear(trim.Size, new Vector3(0.5f, 0.6f, 1), "twice as far as the line is from the edge");
            var lines = OutlineOf(trim);
            LineNear(lines, LineKind.Border, new Vector3(0, 1, 0.7f));
            LineNear(lines, LineKind.Border, new Vector3(0, 0.7f, 1));

            Undo.PerformUndo();
            AssertNear(trim.Size, new Vector3(0.5f, 0.2f, 1), "undone");
        }

        [Test]
        public void ATrimsBorder_DraggedPastItsEdge_KeepsASize()
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Repeat);
            var line = LineNear(OutlineOf(trim), LineKind.Border, new Vector3(0, 1, 0.9f));
            ChiselTrimHandles.Resize(trim, model, line, new Vector3(0, 1, 1.5f), trim.Size, proportional: false);
            Assert.That(trim.HasNoSize, Is.False);
            Assert.That(trim.Size.y, Is.GreaterThan(0));
            Assert.That(OutlineOf(trim), Is.Not.Empty);
        }

        [TestCase(-1)]
        [TestCase(1)]
        public void OneImagesEnd_Dragged_LeavesItsOtherEndWhereItIs(int side)
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Single);
            var line = LineNear(OutlineOf(trim), LineKind.End, new Vector3(side * 0.25f, 1, 0.95f));
            Assert.That(ChiselTrimHandles.CanDrag(trim, line), Is.True);

            ChiselTrimHandles.Resize(trim, model, line, new Vector3(side * 0.75f, 1, 0.95f), trim.Size, proportional: false);
            Assert.That(trim.Size.x, Is.EqualTo(1).Within(1e-3f));
            var lines = OutlineOf(trim);
            LineNear(lines, LineKind.End, new Vector3(side * 0.75f, 1, 0.95f));
            LineNear(lines, LineKind.End, new Vector3(side * -0.25f, 1, 0.95f));

            ChiselTrimHandles.Resize(trim, model, line, new Vector3(side * 5, 1, 0.95f), trim.Size, proportional: false);
            lines = OutlineOf(trim);
            LineNear(lines, LineKind.End, new Vector3(side, 1, 0.95f));
            LineNear(lines, LineKind.End, new Vector3(side * -0.25f, 1, 0.95f));
        }

        [Test]
        public void AnImageThatFillsItsEdge_HasNoEndsToDrag()
        {
            var trim = TrimOnTopFront(ChiselTrimFill.Repeat);
            Assert.That(OutlineOf(trim).Where(line => line.kind != LineKind.Border).Any(line => ChiselTrimHandles.CanDrag(trim, line)), Is.False);
        }

        // on the front (+Z), up in it the world's up
        ChiselDecalComponent DecalOnFront()
        {
            var decal = new GameObject("Decal").AddComponent<ChiselDecalComponent>();
            created.Add(decal.gameObject);
            decal.transform.SetParent(box.transform, false);
            decal.transform.SetPositionAndRotation(new Vector3(0.1f, 0.2f, 1), Quaternion.LookRotation(Vector3.back, Vector3.up));
            decal.Size = new Vector3(0.5f, 0.3f, 0.2f);
            Undo.IncrementCurrentGroup();
            return decal;
        }

        static float AngleOf(ChiselDecalBaseComponent decal)
        {
            Assert.That(ChiselDecalRotateHandle.TryGetRing(decal, out var ring), Is.True);
            return ring.Angle;
        }

        [Test]
        public void ABoxDecal_TurnsOnItsSurface_Clockwise_InOneUndoStep()
        {
            var decal = DecalOnFront();
            Assert.That(AngleOf(decal), Is.EqualTo(0).Within(1e-3f));

            Assert.That(ChiselDecalRotateHandle.Begin(decal), Is.True);
            ChiselDecalRotateHandle.To(30);
            ChiselDecalRotateHandle.To(90);
            ChiselDecalRotateHandle.End();
            // looking at the front from outside, +X is on the left
            AssertNear(decal.transform.up, Vector3.left, "its up");
            AssertNear(decal.transform.forward, Vector3.back, "still into its surface");
            AssertNear(decal.transform.position, new Vector3(0.1f, 0.2f, 1), "in its place");
            Assert.That(AngleOf(decal), Is.EqualTo(90).Within(1e-2f));

            Undo.PerformUndo();
            AssertNear(decal.transform.up, Vector3.up, "undone");
        }

        // dragging one side of its box moves its middle away from its position
        [Test]
        public void ABoxDecal_TurnsAboutTheMiddleOfItsBox()
        {
            var decal = DecalOnFront();
            decal.Center = new Vector3(0.2f, 0.1f, 0);
            var middle = decal.transform.TransformPoint(decal.Center);
            ChiselDecalRotateHandle.Begin(decal);
            ChiselDecalRotateHandle.To(70);
            AssertNear(decal.transform.TransformPoint(decal.Center), middle, "its middle");
        }

        [Test]
        public void ADecalOnTheFloor_HasAnAngleToo()
        {
            var decal = DecalOnFront();
            decal.transform.SetPositionAndRotation(Vector3.up, Quaternion.LookRotation(Vector3.down, Vector3.forward));
            Assert.That(AngleOf(decal), Is.EqualTo(0).Within(1e-3f));
            ChiselDecalRotateHandle.Begin(decal);
            ChiselDecalRotateHandle.To(90);
            // from above with the world's forward up, +X is on the right
            AssertNear(decal.transform.up, Vector3.right, "its up");
            AssertNear(decal.transform.forward, Vector3.down, "still into the floor");
            Assert.That(AngleOf(decal), Is.EqualTo(90).Within(1e-2f));
        }

        static List<Vector3> CornersOf(ChiselPolygonDecalComponent decal)
        {
            var shape = new List<Vector2>();
            ChiselDecalSlide.ShapeOf(decal, shape);
            return shape.Select(corner => decal.transform.TransformPoint(corner)).ToList();
        }

        [Test]
        public void APolygonDecal_KeepsItsShape_AsItTurnsRound()
        {
            var decal = new GameObject("Polygon").AddComponent<ChiselPolygonDecalComponent>();
            created.Add(decal.gameObject);
            decal.transform.SetParent(box.transform, false);
            decal.transform.SetPositionAndRotation(new Vector3(0, 0, 1), Quaternion.LookRotation(Vector3.back, Vector3.up));
            var edge = EdgeAt(new Vector3(0, 0.9f, 1));
            decal.SetTargets(new[] { Vector3.Dot(edge.plane.normal, Vector3.forward) > 0.9f ? edge.a : edge.b });
            // one side on the surface's top edge, where its corners are kept
            decal.SetPolygon(new[] { new Vector2(-0.4f, 1), new Vector2(0.4f, 1), new Vector2(0.4f, 0.6f), new Vector2(-0.4f, 0.6f) });
            UpdateModels();
            var start  = CornersOf(decal);
            var middle = (start[0] + start[2]) * 0.5f;

            Assert.That(ChiselDecalRotateHandle.Begin(decal), Is.True);
            for (int angle = 5; angle <= 180; angle += 5)
                ChiselDecalRotateHandle.To(angle);
            var turned = CornersOf(decal);
            for (int i = 0; i < start.Count; i++)
                AssertNear(turned[i], 2 * middle - start[i], "half way round, across its middle");
            ChiselDecalRotateHandle.To(0);
            turned = CornersOf(decal);
            for (int i = 0; i < start.Count; i++)
                AssertNear(turned[i], start[i], "back where it was");
        }

        // How many images (along its u and v) a box decal shows per meter
        static Vector2 ImagesPerMeter(ChiselDecalComponent decal)
        {
            var settings = decal.Settings;
            var right = (Vector2)(ChiselDecalSettings.TurnImage(new Vector2(1, 0), settings.imageTurns) - ChiselDecalSettings.TurnImage(Vector2.zero, settings.imageTurns));
            var up    = (Vector2)(ChiselDecalSettings.TurnImage(new Vector2(0, 1), settings.imageTurns) - ChiselDecalSettings.TurnImage(Vector2.zero, settings.imageTurns));
            var perBox = new Vector2(Mathf.Abs(right.x) / settings.size.x + Mathf.Abs(up.x) / settings.size.y,
                                     Mathf.Abs(right.y) / settings.size.x + Mathf.Abs(up.y) / settings.size.y);
            return perBox * (Vector2)settings.uvScale;
        }

        [TestCase(1)]
        [TestCase(3)]
        public void TurnedAQuarter_ABoxDecalsRepeatedImage_KeepsItsShape(int turn)
        {
            var decal = DecalOnFront();
            decal.UVScale = new Vector2(3, 1);
            var before = ImagesPerMeter(decal);
            using var serialized = new SerializedObject(decal);
            ChiselDecalEditor.TurnImage(serialized, turn, swapSize: true);
            Assert.That(decal.Settings.imageTurns, Is.EqualTo(turn));
            AssertNear(decal.Size, new Vector3(0.3f, 0.5f, 0.2f), "its width and height swapped");
            AssertNear(ImagesPerMeter(decal), before, "images per meter");
        }

        // Which way the image's up points, with x to the right and y up as the surface is seen
        static Vector2 ImageUpAsSeen(ChiselDecalComponent decal)
        {
            var turns  = decal.Settings.imageTurns;
            var origin = ChiselDecalSettings.TurnImage(Vector2.zero, turns).y;
            var up     = decal.transform.right * (ChiselDecalSettings.TurnImage(new Vector2(1, 0), turns).y - origin) +
                         decal.transform.up    * (ChiselDecalSettings.TurnImage(new Vector2(0, 1), turns).y - origin);
            // the box's front faces +z, so seen from outside its right is -x
            return new Vector2(-up.x, up.y);
        }

        [Test]
        public void ThePlusButton_TurnsTheImageClockwise_TheMinusButtonBack()
        {
            var decal = DecalOnFront();
            Assume.That(Vector2.Distance(ImageUpAsSeen(decal), Vector2.up), Is.LessThan(1e-4f), "upright");
            using var serialized = new SerializedObject(decal);
            ChiselDecalEditor.TurnImage(serialized, ChiselDecalEditor.kPlusTurns, swapSize: true);
            Assert.That(Vector2.Distance(ImageUpAsSeen(decal), Vector2.right), Is.LessThan(1e-4f), $"its up points to {ImageUpAsSeen(decal)}");
            ChiselDecalEditor.TurnImage(serialized, ChiselDecalEditor.kMinusTurns, swapSize: true);
            Assert.That(Vector2.Distance(ImageUpAsSeen(decal), Vector2.up), Is.LessThan(1e-4f), "upright again");
        }

        [Test]
        public void ATrim_HasNoRing()
        {
            Assert.That(ChiselDecalRotateHandle.TryGetRing(TrimOnTopFront(ChiselTrimFill.Single), out _), Is.False);
        }

        [Test]
        public void UnitysRotateTool_HasNoSecondHandle()
        {
            Assert.That(ChiselDecalRotateHandle.Shown(Tool.Rotate, editing: false), Is.False);
            Assert.That(ChiselDecalRotateHandle.Shown(Tool.Rotate, editing: true), Is.True);
            Assert.That(ChiselDecalRotateHandle.Shown(Tool.Move, editing: false), Is.True);
        }

        static Grid GridOf(float spacing) => new(Matrix4x4.identity, Vector3.one * spacing);

        // the place of a side or corner of a box decal, in world space
        static Vector3 PartOf(ChiselDecalComponent decal, Vector3Int sides)
        {
            return ChiselDecalResizeHandle.BoxToWorld(decal).MultiplyPoint3x4(decal.Center + Vector3.Scale(sides, decal.Size) * 0.5f);
        }

        [Test]
        public void ABoxDecalsSide_Dragged_LeavesTheOtherSidesWhereTheyAre_InOneUndoStep(
            [Values(-1, 1)] int side, [Values(0, 1, 2)] int axis)
        {
            var decal    = DecalOnFront();
            var sides    = Vector3Int.zero;
            sides[axis]  = side;
            var opposite = PartOf(decal, sides * -1);
            var start    = PartOf(decal, sides);
            var moved    = (Vector3)sides * 0.2f;

            Assert.That(ChiselDecalResizeHandle.Begin(decal, sides), Is.True);
            ChiselDecalResizeHandle.To(moved * 0.5f);
            ChiselDecalResizeHandle.To(moved);
            ChiselDecalResizeHandle.End();
            AssertNear(PartOf(decal, sides), start + decal.transform.TransformVector(moved), "where it was dragged to");
            AssertNear(PartOf(decal, sides * -1), opposite, "the opposite side");
            var expected = new Vector3(0.5f, 0.3f, 0.2f);
            expected[axis] += 0.2f;
            AssertNear(decal.Size, expected, "its size");

            Undo.PerformUndo();
            AssertNear(decal.Size, new Vector3(0.5f, 0.3f, 0.2f), "undone");
            AssertNear(PartOf(decal, sides), start, "undone");
        }

        [Test]
        public void ABoxDecalsCorner_Dragged_LeavesTheOppositeCorner()
        {
            var decal    = DecalOnFront();
            var opposite = PartOf(decal, new Vector3Int(-1, 1, 0));
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(1, -1, 0));
            ChiselDecalResizeHandle.To(new Vector3(0.1f, -0.3f, 0));
            AssertNear(decal.Size, new Vector3(0.6f, 0.6f, 0.2f), "its size");
            AssertNear(PartOf(decal, new Vector3Int(-1, 1, 0)), opposite, "the opposite corner");
        }

        [TestCase(-1, -1)]
        [TestCase(-1, 0)]
        [TestCase(-1, 1)]
        [TestCase(0, -1)]
        [TestCase(0, 1)]
        [TestCase(1, -1)]
        [TestCase(1, 0)]
        [TestCase(1, 1)]
        public void WithProportions_AllOfTheImageIsSized(int x, int y)
        {
            var decal = DecalOnFront();
            var sides = new Vector3Int(x, y, 0);
            var anchored  = PartOf(decal, sides * -1);
            ChiselDecalResizeHandle.Begin(decal, sides);
            ChiselDecalResizeHandle.To(new Vector3(x * 0.5f, y * 0.3f, 0), proportional: true);
            AssertNear(decal.Size, new Vector3(1, 0.6f, 0.2f), "twice as wide and high, as deep");
            AssertNear(PartOf(decal, sides * -1), anchored, "the opposite side or corner");

            // let go of shift: only what is dragged
            ChiselDecalResizeHandle.To(new Vector3(x * 0.5f, 0, 0));
            AssertNear(decal.Size, new Vector3(x != 0 ? 1 : 0.5f, 0.3f, 0.2f), "without proportions");
        }

        [Test]
        public void WithBothSides_ADecalsMiddleStaysWhereItIs()
        {
            var decal = DecalOnFront();
            decal.Center = new Vector3(0.1f, 0, 0);
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(-1, 0, 0));
            ChiselDecalResizeHandle.To(new Vector3(-0.1f, 0, 0), bothSides: true);
            AssertNear(decal.Size, new Vector3(0.7f, 0.3f, 0.2f), "both sides moved");
            AssertNear(decal.Center, new Vector3(0.1f, 0, 0), "its middle");
        }

        [Test]
        public void ASideDraggedPastTheOther_KeepsASize([Values] bool proportional, [Values] bool bothSides)
        {
            var decal = DecalOnFront();
            var anchored  = PartOf(decal, new Vector3Int(-1, 0, 0));
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(1, 0, 0));
            ChiselDecalResizeHandle.To(new Vector3(-3, 0, 0), proportional: proportional, bothSides: bothSides);
            Assert.That(decal.Size.x, Is.InRange(0.005f, 0.05f));
            Assert.That(decal.Size.y, Is.InRange(0.005f, 0.31f));
            if (!bothSides)
                AssertNear(PartOf(decal, new Vector3Int(-1, 0, 0)), anchored, "the other side");
        }

        // On the front the sides are lines of x and of y, in the box's own space mirrored: its right is the world's -x
        [Test]
        public void Snapped_ADraggedSideGoesOntoTheGrid()
        {
            var decal = DecalOnFront();
            // its sides at x = -0.15 and 0.35, and y = 0.05 and 0.35
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(1, 1, 0));
            var grid = ChiselDecalResizeHandle.To(new Vector3(0.12f, 0.12f, 0), GridOf(0.25f));
            Assert.That(grid, Is.Not.Null, "the grid to show");
            var corner = PartOf(decal, new Vector3Int(1, 1, 0));
            Assert.That(corner.x, Is.EqualTo(-0.25f).Within(1e-4f));
            Assert.That(corner.y, Is.EqualTo(0.5f).Within(1e-4f));
            var other = PartOf(decal, new Vector3Int(-1, -1, 0));
            Assert.That(other.x, Is.EqualTo(0.35f).Within(1e-4f), "not dragged");
            Assert.That(other.y, Is.EqualTo(0.05f).Within(1e-4f), "not dragged");

            ChiselDecalResizeHandle.To(new Vector3(0.01f, 0.01f, 0), GridOf(0.25f));
            AssertNear(decal.Size, new Vector3(0.5f, 0.3f, 0.2f), "back where it was, which is nearer than the grid");
        }

        // A size that isn't along the grid's axes still changes in steps of the grid
        [Test]
        public void Snapped_ASlantedOrScaledDecalsSideGoesOntoTheGrid([Values(0f, 30f)] float skew, [Values(1f, 2f)] float scale)
        {
            var decal    = DecalOnFront();
            var settings = decal.Settings;
            settings.skew  = new Unity.Mathematics.float2(skew, 0);
            decal.Settings = settings;
            decal.transform.localScale = Vector3.one * scale;
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(0, 1, 0));
            ChiselDecalResizeHandle.To(new Vector3(0, 0.2f, 0), GridOf(0.25f));
            var top = PartOf(decal, new Vector3Int(0, 1, 0)).y;
            Assert.That(top * 4, Is.EqualTo(Mathf.Round(top * 4)).Within(1e-3f), $"its top at {top}");
            Assert.That(top, Is.GreaterThan(0.4f));
        }

        [Test]
        public void CanceledResize_GivesItsSizeBack()
        {
            var decal = DecalOnFront();
            ChiselDecalResizeHandle.Begin(decal, new Vector3Int(1, 0, 0));
            ChiselDecalResizeHandle.To(new Vector3(1, 0, 0));
            ChiselDecalResizeHandle.Cancel();
            AssertNear(decal.Size, new Vector3(0.5f, 0.3f, 0.2f), "its size");
            AssertNear(decal.Center, Vector3.zero, "its middle");
            ChiselDecalResizeHandle.To(new Vector3(1, 0, 0));
            AssertNear(decal.Size, new Vector3(0.5f, 0.3f, 0.2f), "no longer held");
        }

        [Test]
        public void ATrimsLines_KeepItsProportions()
        {
            var trim   = TrimOnTopFront(ChiselTrimFill.Single);
            var start  = trim.Size;
            var border = LineNear(OutlineOf(trim), LineKind.Border, new Vector3(0, 1, 0.9f));
            var end    = LineNear(OutlineOf(trim), LineKind.End, new Vector3(0.25f, 1, 0.95f));
            ChiselTrimHandles.Resize(trim, model, border, new Vector3(0, 1, 0.8f), start, proportional: true);
            AssertNear(trim.Size, new Vector3(1, 0.4f, 1), "twice as high and long");
            ChiselTrimHandles.Resize(trim, model, border, new Vector3(0, 1, 0), start, proportional: true);
            AssertNear(trim.Size, new Vector3(2, 0.8f, 1), "no longer than its edge");
            ChiselTrimHandles.Resize(trim, model, border, new Vector3(0, 1, 0.8f), start, proportional: false);
            AssertNear(trim.Size, new Vector3(0.5f, 0.4f, 1), "without proportions only its height");

            ChiselTrimHandles.Resize(trim, model, end, new Vector3(0.75f, 1, 0.95f), start, proportional: true);
            AssertNear(trim.Size, new Vector3(1, 0.4f, 1), "by its end");
            LineNear(OutlineOf(trim), LineKind.End, new Vector3(-0.25f, 1, 0.9f));
        }
    }
}
