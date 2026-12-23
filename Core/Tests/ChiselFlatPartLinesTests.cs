using System.Collections.Generic;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Where segments make one flat part together, the lines between them are no edges: those are dashed, also where nothing
    // is in front of them, and only drawn on parts that face the camera. The edges are whole
    [TestFixture]
    public class ChiselFlatPartLinesTests
    {
        const float kEpsilon = 1e-4f;

        // without a place to see it from, every part faces the camera
        static FakeChiselHandles Edited(IChiselNodeGenerator definition, Vector3? seenFrom = null, bool orthographic = false)
        {
            definition.Validate();
            var handles      = new FakeChiselHandles();
            var previous     = Camera.current;
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            try
            {
                Camera camera = null;
                if (seenFrom.HasValue)
                {
                    camera = cameraObject.AddComponent<Camera>();
                    camera.orthographic = orthographic;
                    camera.transform.position = seenFrom.Value;
                    camera.transform.LookAt(Vector3.zero);
                }
                Camera.SetupCurrent(camera);
                definition.OnEdit(handles);
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
            return handles;
        }

        static FakeChiselHandles Revolved(int totalAngle, params Vector2[] points) { return Edited(RevolvedShape(totalAngle, points)); }

        static ChiselRevolvedShapeDefinition RevolvedShape(int totalAngle, params Vector2[] points)
        {
            var definition = new ChiselRevolvedShapeDefinition();
            definition.Reset();
            definition.settings.startAngle      = 0;
            definition.settings.totalAngle      = totalAngle;
            definition.settings.revolveSegments = 8;
            definition.shape = new Curve2D { closed = true, controlPoints = System.Array.ConvertAll(points, point => new CurveControlPoint2D(point.x, point.y)) };
            return definition;
        }

        static bool IsFlat((Vector3 from, Vector3 to) line) => Mathf.Abs(line.from.y - line.to.y) < kEpsilon;
        static float Radius(Vector3 point) => new Vector2(point.x, point.z).magnitude;
        // from near the axis outwards, not round it
        static bool IsSpoke((Vector3 from, Vector3 to) line) => IsFlat(line) && Mathf.Abs(Radius(line.from) - Radius(line.to)) > kEpsilon;

        [Test]
        public void ARevolvedShapesFlatTopAndBottom()
        {
            var handles = Revolved(360, new Vector2(0, 0), new Vector2(0, 2), new Vector2(1, 2), new Vector2(1, 0));
            Assert.That(handles.flatLines, Has.Count.EqualTo(16), "eight on its top and eight on its bottom");
            Assert.That(handles.flatLines.TrueForAll(IsSpoke), Is.True);
            Assert.That(handles.outlines.Exists(IsSpoke), Is.False, "none of them whole");
        }

        // not all the way round, it starts and ends with a side: the lines there are edges
        [Test]
        public void ARevolvedShapeThatIsOpen_HasEdgesWhereItStartsAndEnds()
        {
            var handles = Revolved(180, new Vector2(0, 0), new Vector2(0, 2), new Vector2(1, 2), new Vector2(1, 0));
            Assert.That(handles.flatLines, Has.Count.EqualTo(14));
            Assert.That(handles.outlines.FindAll(IsSpoke), Has.Count.EqualTo(4), "where it starts and where it ends");
        }

        // the whole outline of its shape, as an edge, at both its ends
        [Test]
        public void ARevolvedShapeThatIsOpen_HasItsShapeAtBothEnds([Values(90, 200, 359)] int totalAngle, [Values(0, 30)] int startAngle)
        {
            var points     = new Vector2[] { new(1, 0), new(1, 2), new(2, 3), new(3, 0) };
            var definition = RevolvedShape(totalAngle, points);
            definition.settings.startAngle = startAngle;
            var handles = Edited(definition);
            foreach (var angle in new[] { startAngle, startAngle + totalAngle })
            {
                var turn = Quaternion.AngleAxis(angle, Vector3.up);
                for (int i = 0; i < points.Length; i++)
                {
                    Vector3 from = turn * points[i], to = turn * points[(i + 1) % points.Length];
                    var drawn = handles.strokes.FindAll(stroke => stroke.mode == LineMode.ZTest &&
                                                                  ((Vector3.Distance(stroke.from, from) < 1e-3f && Vector3.Distance(stroke.to, to)   < 1e-3f) ||
                                                                   (Vector3.Distance(stroke.from, to)   < 1e-3f && Vector3.Distance(stroke.to, from) < 1e-3f)));
                    Assert.That(drawn, Has.Count.EqualTo(1), $"{from} - {to} at {angle}");
                    Assert.That(drawn[0].dashSize, Is.Zero);
                    Assert.That(drawn[0].color, Is.EqualTo(Color.white), "an edge");
                }
            }
        }

        [Test]
        public void ARevolvedShapesSlopes_HaveEdges()
        {
            var handles = Revolved(360, new Vector2(0, 0), new Vector2(0, 2), new Vector2(1, 1));
            Assert.That(handles.flatLines, Is.Empty);
        }

        // a point halfway a straight side of its shape: what goes round there is inside flat parts, on the top and up the sides
        [TestCase(0.5f, 2)]
        [TestCase(1, 1)]
        public void APointOnAStraightSide(float x, float y)
        {
            var points = new List<Vector2> { new(0, 0), new(0, 2), new(1, 2), new(1, 0) };
            points.Insert(x < 1 ? 2 : 3, new Vector2(x, y));
            var handles = Revolved(360, points.ToArray());
            bool AtThePoint((Vector3 from, Vector3 to) line) => Mathf.Abs(Radius(line.from) - x) < kEpsilon && Mathf.Abs(Radius(line.to) - x) < kEpsilon &&
                                                                Mathf.Abs(line.from.y - y) < kEpsilon && Mathf.Abs(line.to.y - y) < kEpsilon;
            Assert.That(handles.flatLines.FindAll(AtThePoint), Has.Count.EqualTo(8));
            Assert.That(handles.outlines.Exists(AtThePoint), Is.False);
        }

        // whichever way round its points go, and on either side of the axis
        [Test]
        public void OnlyTheFlatPartFacingTheCamera_HasItsLines([Values(20, -20)] float y, [Values] bool orthographic, [Values] bool reversed, [Values(1, -1)] float side)
        {
            var points = new Vector2[] { new(0, -1), new(0, 1), new(side, 1), new(side, -1) };
            if (reversed)
                System.Array.Reverse(points);
            var handles = Edited(RevolvedShape(360, points), new Vector3(3, y, -5), orthographic);
            Assert.That(handles.flatLines, Has.Count.EqualTo(8));
            Assert.That(handles.flatLines.TrueForAll(line => Mathf.Abs(line.from.y - Mathf.Sign(y)) < kEpsilon), Is.True);
        }

        // a groove above and one below, mirror images: drawn as two outlines of their own are
        [Test]
        public void MirrorImages_HaveTheLinesOutlinesOfTheirOwnHave([Values(20, -20)] float y)
        {
            static CurveControlPoint2D[] Box(float left, float right, float bottom, float top) =>
                new[] { new CurveControlPoint2D(left, bottom), new CurveControlPoint2D(left, top), new CurveControlPoint2D(right, top), new CurveControlPoint2D(right, bottom) };
            static List<string> Lines(FakeChiselHandles handles)
            {
                var lines = handles.strokes.ConvertAll(stroke => stroke.ToString());
                lines.Sort();
                return lines;
            }
            var definition   = RevolvedShape(270);
            definition.shape = new Curve2D(Box(0, 2, -3, 3)).WithOutline(Box(1, 2.5f, 1, 2), ShapeOperation.Subtractive, ShapeSymmetry.Vertical);
            var symmetric    = Lines(Edited(definition, new Vector3(3, y, -5)));
            definition.shape = definition.shape.WithSymmetryApplied(new[] { 1 });
            Assert.That(symmetric, Is.Not.Empty);
            Assert.That(symmetric, Is.EqualTo(Lines(Edited(definition, new Vector3(3, y, -5)))));
        }

        // a groove made by an outline that fills, in a group that is cut out: its sides face as a hole's do
        [Test]
        public void AnOutlineCutOutByItsGroup_HasTheLinesOfAHole([Values(20, -20)] float y)
        {
            static CurveControlPoint2D[] Box(float left, float right, float bottom, float top) =>
                new[] { new CurveControlPoint2D(left, bottom), new CurveControlPoint2D(left, top), new CurveControlPoint2D(right, top), new CurveControlPoint2D(right, bottom) };
            static List<string> Lines(FakeChiselHandles handles)
            {
                var lines = handles.strokes.ConvertAll(stroke => stroke.ToString());
                lines.Sort();
                return lines;
            }
            var definition   = RevolvedShape(270);
            definition.shape = new Curve2D(Box(0, 2, -3, 3)).WithOutline(Box(1, 2.5f, 1, 2), ShapeOperation.Subtractive);
            var hole         = Lines(Edited(definition, new Vector3(3, y, -5)));
            definition.shape = new Curve2D(Box(0, 2, -3, 3)).WithOutline(Box(1, 2.5f, 1, 2), ShapeOperation.Additive);
            definition.shape.groups = new[] { new ShapeGroup { parent = -1, firstOutline = 1, outlineCount = 1, operation = ShapeOperation.Subtractive } };
            Assert.That(hole, Is.Not.Empty);
            Assert.That(Lines(Edited(definition, new Vector3(3, y, -5))), Is.EqualTo(hole));
        }

        // made higher, its bottom stays; mirrored up and down it grows both ways, its mirror image still fitting it
        [Test]
        public void ARevolvedShapeScaled_StaysWhereItsBottomOrItsMiddleIs()
        {
            var shape  = new Curve2D(new[] { new CurveControlPoint2D(0, 1), new CurveControlPoint2D(0, 3), new CurveControlPoint2D(2, 1) });
            static Vector2[] Positions(Curve2D shape) => System.Array.ConvertAll(shape.controlPoints, point => point.position);
            Assert.That(Positions(ChiselRevolvedShapeDefinition.Scaled(shape, new Vector2(0.5f, 2), 1)), Is.EqualTo(new Vector2[] { new(0, 1), new(0, 5), new(1, 1) }));
            shape = shape.WithSymmetry(0, ShapeSymmetry.Vertical);
            // from -3 to 3, twice as high
            Assert.That(Positions(ChiselRevolvedShapeDefinition.Scaled(shape, new Vector2(0.5f, 2), -3)), Is.EqualTo(new Vector2[] { new(0, 2), new(0, 6), new(1, 2) }));
        }

        // a hole's side faces in: those on the far side are seen
        [TestCase(2, -1)]
        [TestCase(1, 1)]
        public void UpASide_OnlyTheSidesFacingTheCameraHaveThem(float radius, float sign)
        {
            var points  = new List<Vector2> { new(1, -1), new(1, 1), new(2, 1), new(2, -1) };
            points.Insert(radius == 1 ? 1 : 3, new Vector2(radius, 0));
            var handles = Edited(RevolvedShape(360, points.ToArray()), new Vector3(0, 0, -20));
            var around  = handles.flatLines.FindAll(line => !IsSpoke(line));
            Assert.That(around, Is.Not.Empty);
            Assert.That(around, Has.Count.LessThan(8));
            foreach (var (from, to) in around)
                Assert.That(Mathf.Sign(from.z + to.z), Is.EqualTo(sign), $"{from} - {to}");
        }

        [Test]
        public void ATorus_OnlyWhereItFacesTheCamera([Values(20, -20)] float y, [Values(0, 3)] float offsetY)
        {
            var definition = new ChiselTorusDefinition();
            definition.Reset();
            definition.settings.verticalSegments = 4;
            definition.settings.offsetY          = offsetY;
            var all  = Edited(definition).flatLines;
            var seen = Edited(definition, new Vector3(3, y, -5)).flatLines;
            Assert.That(seen, Has.Count.EqualTo(all.Count / 2));
            foreach (var (from, _) in seen)
                Assert.That(Mathf.Sign(from.y - offsetY), Is.EqualTo(Mathf.Sign(y)));
        }

        // a tube's top and bottom are flat when a segment of it is level
        [Test]
        public void ATorus([Values(4, 8)] int tubeSegments)
        {
            var definition = new ChiselTorusDefinition();
            definition.Reset();
            definition.settings.verticalSegments = tubeSegments;
            var handles = Edited(definition);
            Assert.That(handles.flatLines, Is.Not.Empty);
            Assert.That(handles.flatLines.TrueForAll(IsSpoke), Is.True);
            Assert.That(handles.outlines.Exists(IsSpoke), Is.False);
            Assert.That(handles.outlines, Is.Not.Empty);
        }
    }
}
