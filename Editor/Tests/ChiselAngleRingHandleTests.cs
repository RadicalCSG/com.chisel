using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The ring handle that sets an angle around an axis, such as where spiral stairs start
    public sealed class ChiselAngleRingHandleTests
    {
        const float kEpsilon = 1e-4f;

        [TestCase(0.0f)]
        [TestCase(90.0f)]
        [TestCase(135.0f)]
        [TestCase(-60.0f)]
        public void Knob_IsInTheDirectionSpiralStairsStartTheirLowestStep(float angle)
        {
            var center = new Vector3(1, 2, 3);
            var knob   = AngleRingHandle.PointAt(center, Vector3.up, Vector3.forward, 2.0f, angle);

            var radians = angle * Mathf.Deg2Rad;
            var stairs  = center + new Vector3(Mathf.Sin(radians), 0, Mathf.Cos(radians)) * 2.0f;
            Assert.That(Vector3.Distance(knob, stairs), Is.LessThan(kEpsilon));
        }

        [TestCase(30.0f, 90.0f)]
        [TestCase(-45.0f, 270.0f)]
        [TestCase(120.0f, 400.0f)]
        public void Knob_CountedFromTheLowestStep_IsWhereTheTopStepIs(float startAngle, float turn)
        {
            var center         = new Vector3(1, 3, -2);
            var startDirection = Quaternion.AngleAxis(startAngle, Vector3.up) * Vector3.forward;
            var knob           = AngleRingHandle.PointAt(center, Vector3.up, startDirection, 2.0f, turn);

            var radians = (startAngle + turn) * Mathf.Deg2Rad;
            var top     = center + new Vector3(Mathf.Sin(radians), 0, Mathf.Cos(radians)) * 2.0f;
            Assert.That(Vector3.Distance(knob, top), Is.LessThan(kEpsilon));
        }

        [TestCase(0.0f)]
        [TestCase(45.0f)]
        [TestCase(170.0f)]
        [TestCase(-100.0f)]
        public void AngleOf_APointOnTheRing_IsItsAngle(float angle)
        {
            var center = new Vector3(-2, 0.5f, 4);
            var point  = AngleRingHandle.PointAt(center, Vector3.up, Vector3.forward, 3.0f, angle);
            // above or below the ring it is the same angle
            point.y += 1.5f;

            Assert.That(AngleRingHandle.AngleOf(center, Vector3.up, Vector3.forward, point), Is.EqualTo(angle).Within(kEpsilon));
        }

        [TestCase(0.0f)]
        [TestCase(45.0f)]
        [TestCase(170.0f)]
        [TestCase(-100.0f)]
        public void AngleOf_APointOnAnEllipse_IsItsAngle(float angle)
        {
            var center = new Vector3(-2, 0.5f, 4);
            var radius = new Vector2(0.4f, 3);
            var point  = AngleRingHandle.PointAt(center, Vector3.up, Vector3.forward, radius, angle);

            Assert.That(AngleRingHandle.AngleOf(center, Vector3.up, Vector3.forward, radius, point), Is.EqualTo(angle).Within(1e-3f));
        }

        [TestCase(90.0f)]
        [TestCase(-30.0f)]
        [TestCase(160.0f)]
        public void Mouse_OverTheRingOfAGeneratorAwayFromTheOrigin_IsAtTheAngleUnderIt(float angle)
        {
            // the ring is in the generator's space, the mouse ray in world space
            var toWorld = Matrix4x4.TRS(new Vector3(8, 0, -98), Quaternion.Euler(0, 25, 0), Vector3.one);
            var center  = new Vector3(0, 1, 0);
            var onRing  = toWorld.MultiplyPoint(AngleRingHandle.PointAt(center, Vector3.up, Vector3.forward, 2.0f, angle));
            var ray     = new Ray(onRing + new Vector3(0, 10, 0), Vector3.down);

            Assert.That(AngleRingHandle.TryGetRayAngle(toWorld.inverse, ray, center, Vector3.up, Vector3.forward, out var mouseAngle), Is.True);
            Assert.That(mouseAngle, Is.EqualTo(angle).Within(1e-3f));
        }

        [Test]
        public void Dragging_PastTheBackOfTheRing_KeepsTurningTheSameWay()
        {
            var turned = AngleRingHandle.AddTurn(0, 170, -170);

            Assert.That(turned, Is.EqualTo(20).Within(kEpsilon));
        }

        [Test]
        public void Dragging_AllTheWayAround_TurnsAFullTurn()
        {
            var turned = 0.0f;
            var mouse  = 0.0f;
            for (int i = 1; i <= 12; i++)
            {
                var next = Mathf.DeltaAngle(0, i * 30.0f);
                turned = AngleRingHandle.AddTurn(turned, mouse, next);
                mouse  = next;
            }

            Assert.That(turned, Is.EqualTo(360).Within(kEpsilon));
        }

        [Test]
        public void Snapping_RoundsToTheRotateStep_OnlyWhenOn()
        {
            Assert.That(AngleRingHandle.Snap(37, snapping: true,  snapStep: 15), Is.EqualTo(30));
            Assert.That(AngleRingHandle.Snap(38, snapping: true,  snapStep: 15), Is.EqualTo(45));
            Assert.That(AngleRingHandle.Snap(37, snapping: false, snapStep: 15), Is.EqualTo(37));
            Assert.That(AngleRingHandle.Snap(37, snapping: true,  snapStep: 0),  Is.EqualTo(37));
        }

        [Test]
        public void Readout_IsTheAngleRounded_WithoutPadding()
        {
            var text = AngleRingHandle.AngleText(120.04f);

            Assert.That(text, Does.StartWith("120"));
            Assert.That(text, Does.Not.Contain("."));
            Assert.That(text, Is.EqualTo(text.Trim()));
        }

        [Test]
        public void Readout_WithAName_SaysWhatTheAngleIs()
        {
            var text = AngleRingHandle.AngleText(45, "Start Angle");

            Assert.That(text, Does.StartWith("45"));
            Assert.That(text, Does.EndWith(" (Start Angle)"));
        }

        [TestCase(0.0f)]
        [TestCase(100.0f)]
        [TestCase(-150.0f)]
        public void Label_GoesAwayFromTheMiddle_FlatOnTheRing(float angle)
        {
            var center = new Vector3(3, 2, 1);
            var knob   = AngleRingHandle.PointAt(center, Vector3.up, Vector3.forward, 2.5f, angle);
            var away   = AngleRingHandle.LabelDirection(center, Vector3.up, knob);
            // past the knob along it, the label is further from the axis than the ring, so outside the stairs
            var label  = knob + away * 0.2f;

            Assert.That(away.y, Is.EqualTo(0).Within(kEpsilon));
            Assert.That(away.magnitude, Is.EqualTo(1).Within(kEpsilon));
            var flat = label - center; flat.y = 0;
            Assert.That(flat.magnitude, Is.EqualTo(2.7f).Within(kEpsilon));
        }

        // a ring 2 by 1.5 with straight sides 3 long along zero and 2 square to it, around a point away from the origin
        static readonly RingOutline kOutline = new(new float2(2, 1.5f), new float2(3, 2));
        static readonly Vector3 kCenter = new(1, 2, 3);

        // a place on the ring, its position, is where on its plane it is: zero along forward, a quarter turn to the right
        [TestCase(0.0f)]
        [TestCase(0.5f)]
        [TestCase(1.0f)]
        [TestCase(1.5f)]
        [TestCase(2.75f)]
        [TestCase(6.2f)]
        public void APlaceOnTheRing_IsThePositionItIsAt(float position)
        {
            var point = AngleRingHandle.PointAt(kCenter, Vector3.up, Vector3.forward, kOutline, position);
            var flat  = kOutline.Point(position);
            Assert.That(Vector3.Distance(point, kCenter + Vector3.forward * flat.x + Vector3.right * flat.y), Is.LessThan(kEpsilon), "where it is");
            Assert.That(AngleRingHandle.PositionOf(kCenter, Vector3.up, Vector3.forward, kOutline, point), Is.EqualTo(position).Within(kEpsilon), "its position");
        }

        // the mouse over the ring of a generator away from the origin is at the place under it
        [TestCase(0.25f)]
        [TestCase(3.5f)]
        public void Mouse_OverTheRingOfAGeneratorAwayFromTheOrigin_IsAtThePlaceUnderIt(float position)
        {
            var toWorld = Matrix4x4.TRS(new Vector3(5, 1, -3), Quaternion.Euler(0, 40, 0), Vector3.one);
            var onRing  = toWorld.MultiplyPoint(AngleRingHandle.PointAt(kCenter, Vector3.up, Vector3.forward, kOutline, position));
            var ray     = new Ray(onRing + Vector3.up * 10, Vector3.down);
            Assert.That(AngleRingHandle.TryGetRayPosition(toWorld.inverse, ray, kCenter, Vector3.up, Vector3.forward, kOutline, out var mousePosition), Is.True);
            Assert.That(mousePosition, Is.EqualTo(position).Within(1e-3f));
        }

        // Its arrows are beside its knob, a gap from it along the ring and as long, going the way they point: also at the
        // ends of a straight side, across it or round the curve
        [Test]
        public void ItsArrows_AreBesideItsKnob_AlongTheRing([Values(0f, 1f, 1.4f, 2.5f, 3f)] float position, [Values(-1, 1)] int side)
        {
            const float handleSize = 1.0f;
            var points = new Vector3[16];
            AngleRingHandle.GetArrowArc(kCenter, Vector3.up, Vector3.forward, kOutline, position, handleSize, side, points);

            var knob   = AngleRingHandle.PointAt(kCenter, Vector3.up, Vector3.forward, kOutline, position);
            var way    = AngleRingHandle.PointAt(kCenter, Vector3.up, Vector3.forward, kOutline, position + side * 0.01f) - knob;
            var length = 0.0f;
            for (int i = 1; i < points.Length; i++)
                length += Vector3.Distance(points[i - 1], points[i]);
            Assert.That(Vector3.Distance(knob, points[0]), Is.EqualTo(0.12f * handleSize).Within(1e-3f), "its gap");
            Assert.That(length, Is.EqualTo(0.3f * handleSize).Within(1e-3f), "its length");
            Assert.That(Vector3.Dot(points[0] - knob, way), Is.GreaterThan(0), "the way it points");
            foreach (var point in points)
                Assert.That(OnTheRing(point - kCenter), Is.EqualTo(1).Within(1e-3f), "on the ring");
        }

        // 1 on the ring: its curved quarters are an ellipse's, moved out by half the straight sides
        static float OnTheRing(Vector3 offset)
        {
            var along  = Mathf.Max(0, Mathf.Abs(offset.z) - kOutline.straight.x * 0.5f) / kOutline.radius.x;
            var square = Mathf.Max(0, Mathf.Abs(offset.x) - kOutline.straight.y * 0.5f) / kOutline.radius.y;
            return along * along + square * square;
        }

        // with rotation snapping, round a quarter it is at the angle snapped; along a straight side, where it is
        [TestCase(1.3f, 1 + 30 / 90.0f)]
        [TestCase(1.95f, 2)]
        [TestCase(3.04f, 3)]
        [TestCase(2.4f, 2.4f)]
        public void Snapping_RoundsTheAngleOnACurve_NotAlongAStraightSide(float position, float snapped)
        {
            Assert.That(AngleRingHandle.Snap(kOutline, position, snapping: true, snapStep: 15), Is.EqualTo(snapped).Within(kEpsilon));
            Assert.That(AngleRingHandle.Snap(kOutline, position, snapping: false, snapStep: 15), Is.EqualTo(position));
        }

        // Grabbed beside the knob, on either side of it, a drag turns it as far as the mouse does: past every quarter turn,
        // either way, past a full turn, and snapped to the rotate step
        [Test]
        public void ADrag_TurnsAsFarAsTheMouse([Values(0, 90, 180, 270, 45)] int start, [Values(-10, 0, 10)] int grabbedBeside, [Values(-1, 1)] int way, [Values] bool ellipse)
        {
            var outline  = new RingOutline(ellipse ? new float2(2, 3) : new float2(2, 2), float2.zero);
            var from     = outline.Position(start, 0);
            float MousePosition(float angle) => outline.Position(angle - 360 * math.floor(angle / 360), 0);
            var previous = MousePosition(start + grabbedBeside);
            var turned   = 0.0f;
            for (int degrees = 1; degrees <= 400; degrees++)
            {
                var mouse = MousePosition(start + grabbedBeside + way * degrees);
                turned   = AngleRingHandle.AddTurn(in outline, turned, previous, mouse);
                previous = mouse;
                var angle = RingOutline.Angle(AngleRingHandle.Dragged(in outline, from, turned));
                Assert.That(angle, Is.EqualTo(start + way * degrees).Within(0.01f), $"{degrees} degrees dragged");
            }
        }

        // an outline without straight sides is snapped all the way round, at a quarter turn too
        [Test]
        public void Snapping_WithoutStraightSides_RoundsAtAQuarterTurnToo()
        {
            var outline = new RingOutline(new float2(2, 2), float2.zero);
            Assert.That(RingOutline.Angle(AngleRingHandle.Snap(in outline, outline.Position(90, 0), snapping: true, snapStep: 7)), Is.EqualTo(91).Within(1e-3f));
        }

        // along a straight side a drag goes as far as the mouse does too
        [Test]
        public void ADrag_GoesAlongAStraightSide()
        {
            var turned = AngleRingHandle.AddTurn(kOutline, 0, 2.2f, 2.5f);
            Assert.That(AngleRingHandle.Dragged(kOutline, 2.3f, turned), Is.EqualTo(2.6f).Within(1e-4f));
        }

        // The dark edge around the ring's dashes is half transparent; its arrows and knob keep theirs
        [Test]
        public void TheDashesEdge_IsHalfTransparent()
        {
            Assert.That(AngleRingHandle.kDashOutlineColor.a, Is.EqualTo(0.5f));
            Assert.That(AngleRingHandle.kOutlineColor.a, Is.EqualTo(0.7f));
        }
    }
}
