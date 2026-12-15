using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus's handles: its top and bottom, its sides, its outside and its hole, and where it starts and how far it goes
    // round, each dragged without moving the others
    [TestFixture]
    public class ChiselTorusHandlesTests
    {
        static ChiselTorusDefinition Torus(float startAngle = 0, float totalAngle = 360)
        {
            var definition = new ChiselTorusDefinition { settings = ChiselTorus.DefaultSettings };
            definition.settings.outerDiameter = 4;
            definition.settings.tubeWidth     = 1;
            definition.settings.tubeHeight    = 1;
            definition.settings.offsetY       = 2;
            TorusEnds.Set(ref definition.settings, startAngle, totalAngle);
            return definition;
        }

        // where it starts, in degrees from 0 to 360, and how far round it goes from there
        static void AssertEnds(ChiselTorusDefinition definition, float startAngle, float totalAngle)
        {
            BrushMeshFactory.TorusRing.Ends(in definition.settings, out var from, out var to, out _);
            Assert.That(Mathf.Repeat(RingOutline.Angle(from), 360), Is.EqualTo(Mathf.Repeat(startAngle, 360)).Within(kEpsilon), "start");
            Assert.That(RingOutline.Angle(to) - RingOutline.Angle(from), Is.EqualTo(totalAngle).Within(kEpsilon), "total");
        }

        // its bottom is at 1.5 and its top at 2.5
        [TestCase(+1,  0.5f, 1.5f, 3.0f)]
        [TestCase(+1, -0.5f, 1.5f, 2.0f)]
        [TestCase(-1,  0.5f, 2.0f, 2.5f)]
        [TestCase(-1, -0.5f, 1.0f, 2.5f)]
        // dragged past the other side, it stops just before it
        [TestCase(+1, -5.0f, 1.5f, 1.6f)]
        [TestCase(-1,  5.0f, 2.4f, 2.5f)]
        public void ItsTopAndBottom_AreDraggedAlone(int side, float amount, float bottom, float top)
        {
            var definition = Torus();
            definition.OnEdit(new FakeChiselHandles { dragAxis = Vector3.up, dragFacing = Vector3.up * side, dragAmount = amount });
            definition.Validate();

            var (min, max) = Extents(Of(definition.settings));
            Assert.That(min.y, Is.EqualTo(bottom).Within(kEpsilon), "bottom");
            Assert.That(max.y, Is.EqualTo(top).Within(kEpsilon), "top");
        }

        // its outside is 4 wide, its hole 2 and its tube 1: its outside takes the hole with it, as long as there is one
        [TestCase(4, 6,    6,    4)]
        [TestCase(4, 3,    3,    1)]
        [TestCase(4, 1.5f, 1.5f, 0)]
        [TestCase(4, 0,    0.2f, 0)]
        [TestCase(2, 3,    4,    3)]
        [TestCase(2, 1,    4,    1)]
        public void ItsOutside_IsDraggedWithItsHole_AndItsHoleAlone(float from, float to, float outer, float inner)
        {
            var definition = Torus();
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (from, to) });
            definition.Validate();

            Assert.That(definition.settings.outerDiameter, Is.EqualTo(outer).Within(kEpsilon), "outside");
            Assert.That(definition.settings.InnerDiameter, Is.EqualTo(inner).Within(kEpsilon), "hole");
        }

        // its outside is 4 wide and its hole 2, both longer by its straight sides: 1 along x and 0.5 along z
        [Test]
        public void ThePointsOnItsSides_FaceOut_AndThoseInItsHole_FaceItsMiddle([Values] bool elliptical, [Values] bool straight)
        {
            var definition = Torus();
            definition.settings.isElliptical    = elliptical;
            definition.settings.outerDiameterZ  = 4;
            definition.settings.tubeWidthZ      = 1;
            definition.settings.straightLengthX = straight ? 1 : 0;
            definition.settings.straightLengthZ = straight ? 0.5f : 0;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var side = new Vector2(2 + definition.settings.straightLengthX * 0.5f, 2 + definition.settings.straightLengthZ * 0.5f);
            var hole = new Vector2(1 + definition.settings.straightLengthX * 0.5f, 1 + definition.settings.straightLengthZ * 0.5f);
            int outside = 0, inside = 0;
            foreach (var (position, direction) in handles.directionHandles)
            {
                var outwards = new Vector3(position.x, 0, position.z);
                var alongX   = Mathf.Abs(position.x) > kEpsilon;
                if (Mathf.Abs(outwards.magnitude - (alongX ? side.x : side.y)) < kEpsilon && Vector3.Distance(direction, outwards.normalized) < kEpsilon) outside++;
                if (Mathf.Abs(outwards.magnitude - (alongX ? hole.x : hole.y)) < kEpsilon && Vector3.Distance(direction, -outwards.normalized) < kEpsilon) inside++;
            }
            Assert.That(outside, Is.EqualTo(4), "on its sides");
            Assert.That(inside,  Is.EqualTo(4), "in its hole");
        }

        // A round torus 4 wide, with straight sides along x as long as given: the point on a side dragged out makes them
        // longer, the side across from it moving with it. Dragged in past them, its round part is made smaller, its tube as
        // wide, and it stays 4 deep by straight sides along z
        [TestCase(0,  1,     2,    4,  1)]
        [TestCase(1, -0.25f, 0.5f, 4,  1)]
        [TestCase(1, -1,     0,    3,  1)]
        [TestCase(0,  1,     2,    4, -1)]
        [TestCase(1, -1,     0,    3, -1)]
        public void ASide_IsDragged_ItsStraightSidesFirst_ThenItsRoundPart(float straight, float amount, float straightAfter, float diameter, int side)
        {
            var definition = Torus();
            definition.settings.straightLengthX = straight;
            definition.OnEdit(new FakeChiselHandles { dragAxis = Vector3.right * side, dragFacing = Vector3.right * side, dragAmount = amount });
            definition.Validate();

            Assert.That(definition.settings.straightLengthX, Is.EqualTo(straightAfter).Within(kEpsilon), "straight sides");
            Assert.That(definition.settings.outerDiameter,   Is.EqualTo(diameter).Within(kEpsilon),      "round part");
            Assert.That(definition.settings.tubeWidth,       Is.EqualTo(1).Within(kEpsilon),             "tube");
            Assert.That(definition.settings.straightLengthZ, Is.EqualTo(4 - diameter).Within(kEpsilon),  "the other way");
            var (min, max) = Extents(Of(definition.settings));
            Assert.That(max.x, Is.EqualTo((diameter + straightAfter) * 0.5f).Within(kEpsilon), "where its side is");
            Assert.That(min.x, Is.EqualTo(-max.x).Within(kEpsilon), "around its middle");
            Assert.That(max.z - min.z, Is.EqualTo(4).Within(kEpsilon), "as deep");
        }

        // A round torus 5 wide, 1 of that straight, and 4 deep: its side dragged in to 2 wide and back out to 5 in one drag
        // leaves it as it was
        [Test]
        public void ASide_DraggedInAndBackOut_LeavesItAsItWas([Values] bool elliptical)
        {
            var definition = Torus();
            definition.settings.isElliptical    = elliptical;
            definition.settings.outerDiameterZ  = 4;
            definition.settings.straightLengthX = 1;
            definition.Validate();
            var before = definition.settings;

            var inwards = new FakeChiselHandles { dragAxis = Vector3.right, dragFacing = Vector3.right, dragAmount = -1.5f, holding = true };
            definition.OnEdit(inwards);
            definition.Validate();
            Assert.That(definition.settings.outerDiameter, Is.EqualTo(2).Within(kEpsilon), "dragged in");
            var outwards = new FakeChiselHandles { dragAxis = Vector3.right, dragFacing = Vector3.right, dragAmount = 1.5f, holding = true, generatorState = inwards.generatorState };
            definition.OnEdit(outwards);
            definition.Validate();

            Assert.That(definition.settings.outerDiameter,   Is.EqualTo(before.outerDiameter).Within(kEpsilon),   "its round part");
            Assert.That(definition.settings.outerDiameterZ,  Is.EqualTo(before.outerDiameterZ).Within(kEpsilon),  "its depth");
            Assert.That(definition.settings.tubeWidth,       Is.EqualTo(before.tubeWidth).Within(kEpsilon),       "its tube");
            Assert.That(definition.settings.straightLengthX, Is.EqualTo(before.straightLengthX).Within(kEpsilon), "its straight sides");
            Assert.That(definition.settings.straightLengthZ, Is.EqualTo(before.straightLengthZ).Within(kEpsilon), "none the other way");
        }

        // its front, along z, as elliptical: 4 deep
        [Test]
        public void ItsFront_IsDraggedToItsStraightSidesAlongZ()
        {
            var definition = Torus();
            definition.settings.isElliptical   = true;
            definition.settings.outerDiameterZ = 4;
            definition.OnEdit(new FakeChiselHandles { dragAxis = Vector3.forward, dragFacing = Vector3.forward, dragAmount = 0.75f });
            definition.Validate();

            Assert.That(definition.settings.straightLengthZ, Is.EqualTo(1.5f).Within(kEpsilon));
            Assert.That(definition.settings.straightLengthX, Is.EqualTo(0));
            Assert.That(definition.settings.outerDiameterZ,  Is.EqualTo(4).Within(kEpsilon));
        }

        // the curved pieces change its round part, and leave its straight sides
        [Test]
        public void ItsCurvedPieces_AreDraggedToItsDiameter_WithStraightSides()
        {
            var definition = Torus();
            definition.settings.straightLengthX = 1;
            definition.settings.straightLengthZ = 2;
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (4, 6) });
            definition.Validate();

            Assert.That(definition.settings.outerDiameter,   Is.EqualTo(6).Within(kEpsilon));
            Assert.That(definition.settings.straightLengthX, Is.EqualTo(1).Within(kEpsilon));
            Assert.That(definition.settings.straightLengthZ, Is.EqualTo(2).Within(kEpsilon));
        }

        [Test]
        public void Elliptical_ItsCurvedPieces_AreDraggedEachWayAlone_WithStraightSides()
        {
            var definition = Torus();
            definition.settings.isElliptical    = true;
            definition.settings.outerDiameter   = 6;
            definition.settings.outerDiameterZ  = 4;
            definition.settings.straightLengthX = 1;
            definition.settings.straightLengthZ = 2;
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (6, 8), dragAxis = Vector3.right });
            definition.Validate();

            Assert.That(definition.settings.outerDiameter,   Is.EqualTo(8).Within(kEpsilon));
            Assert.That(definition.settings.outerDiameterZ,  Is.EqualTo(4).Within(kEpsilon));
            Assert.That(definition.settings.straightLengthX, Is.EqualTo(1).Within(kEpsilon));
            Assert.That(definition.settings.straightLengthZ, Is.EqualTo(2).Within(kEpsilon));
        }

        // made too small for its tube and then larger again, the tube is as wide as it was
        [Test]
        public void ItsTube_IsItsOwnWidthAgain_WhenThereIsRoom()
        {
            var definition = Torus();
            var first = new FakeChiselHandles { circleToDrag = (4, 1) };
            definition.OnEdit(first);
            definition.Validate();
            Assert.That(definition.settings.tubeWidth, Is.EqualTo(0.5f).Within(kEpsilon), "no room");
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (1, 5), generatorState = first.generatorState });
            definition.Validate();
            Assert.That(definition.settings.tubeWidth, Is.EqualTo(1).Within(kEpsilon));
        }

        // the same in a later drag, where each step starts from the torus as it was when that drag began
        [Test]
        public void ItsTube_IsItsOwnWidthAgain_InALaterDrag()
        {
            var definition = Torus();
            var first = new FakeChiselHandles { circleToDrag = (4, 1) };
            definition.OnEdit(first);
            definition.Validate();
            var start = definition.settings;

            definition.OnEdit(new FakeChiselHandles { circleToDrag = (1, 1.5f), generatorState = first.generatorState });
            definition.Validate();
            Assert.That(definition.settings.tubeWidth, Is.EqualTo(0.75f).Within(kEpsilon), "some room");
            definition.settings = start;
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (1, 5), generatorState = first.generatorState });
            definition.Validate();
            Assert.That(definition.settings.tubeWidth, Is.EqualTo(1).Within(kEpsilon), "room");
        }

        // its outside is 6 by 4, its tube 1 wide along x and 0.5 along z: a hole of 4 by 3
        [TestCase(6, 8, 'x', 8, 4, 1,    0.5f)]
        [TestCase(6, 1, 'x', 1, 4, 0.5f, 0.5f)]
        [TestCase(4, 6, 'z', 6, 6, 1,    0.5f)]
        [TestCase(4, 2, 'x', 6, 4, 2,    0.5f)]
        [TestCase(3, 2, 'z', 6, 4, 1,    1)]
        public void Elliptical_ItsOutsideAndItsHole_AreDraggedEachWayAlone(float from, float to, char axis, float outerX, float outerZ, float tubeX, float tubeZ)
        {
            var definition = Torus();
            definition.settings.isElliptical   = true;
            definition.settings.outerDiameter  = 6;
            definition.settings.outerDiameterZ = 4;
            definition.settings.tubeWidthZ     = 0.5f;
            definition.OnEdit(new FakeChiselHandles { circleToDrag = (from, to), dragAxis = axis == 'x' ? Vector3.right : Vector3.forward });
            definition.Validate();

            Assert.That(definition.settings.outerDiameter,  Is.EqualTo(outerX).Within(kEpsilon), "width");
            Assert.That(definition.settings.outerDiameterZ, Is.EqualTo(outerZ).Within(kEpsilon), "depth");
            Assert.That(definition.settings.tubeWidth,      Is.EqualTo(tubeX).Within(kEpsilon), "tube along x");
            Assert.That(definition.settings.tubeWidthZ,     Is.EqualTo(tubeZ).Within(kEpsilon), "tube along z");
        }

        // it goes from 30 degrees to 120
        [TestCase("Start",   20,  50,  70)]
        [TestCase("Start",  -20,  10, 110)]
        [TestCase("End",   20,  30, 110)]
        [TestCase("End",  -20,  30,  70)]
        // dragged past the other, it goes round the other way from there
        [TestCase("Start",  100, 130, 350)]
        [TestCase("Start", -300,  90,  30)]
        [TestCase("End",   -100,  30, 350)]
        [TestCase("End",    300,  30,  30)]
        // dragged round more than a turn, it goes on round
        [TestCase("Start",  400,  70,  50)]
        [TestCase("End",   -400,  30,  50)]
        public void ItsStartAndItsEnd_AreTurnedAlone(string ring, float by, float startAngle, float totalAngle)
        {
            var definition = Torus(startAngle: 30, totalAngle: 90);
            definition.OnEdit(new FakeChiselHandles { ringToTurn = (ring, by) });
            AssertEnds(definition, startAngle, totalAngle);
        }

        // it goes from 30 degrees to 120: dragged near the other end, a knob catches on it, all the way round; near where
        // the other end is across from, on that, half way round
        [TestCase("Start",  88, 120, 360)]
        [TestCase("Start",  92, 120, 360)]
        [TestCase("End",   -88,  30, 360)]
        [TestCase("Start", -88, 300, 180)]
        [TestCase("End",    88,  30, 180)]
        [TestCase("End",    92,  30, 180)]
        public void ItsStartAndItsEnd_CatchOnTheOtherEnd_AndAcrossFromIt(string ring, float by, float startAngle, float totalAngle)
        {
            var definition = Torus(startAngle: 30, totalAngle: 90);
            definition.OnEdit(new FakeChiselHandles { ringToTurn = (ring, by) });
            AssertEnds(definition, startAngle, totalAngle);
        }

        // across from where the other end is on a straight side is straight across from it, on the side across
        [Test]
        public void AcrossFromAnEndOnAStraightSide_IsAsFarAlongTheSideAcross()
        {
            var definition = Torus();
            definition.settings.straightLengthX = 2;
            definition.settings.start = 2.25f;
            definition.settings.end   = 6.5f;
            definition.OnEdit(new FakeChiselHandles { ringToSlide = ("End", 0.73f) });
            Assert.That(definition.settings.end, Is.EqualTo(6.75f).Within(kEpsilon));
        }

        // all the way round, a knob dragged a little stays where it is
        [TestCase("Start",  2)]
        [TestCase("End",   -2)]
        public void AllTheWayRound_AKnobDraggedALittle_StaysCaught(string ring, float by)
        {
            var definition = Torus(startAngle: 30, totalAngle: 360);
            definition.OnEdit(new FakeChiselHandles { ringToTurn = (ring, by) });
            AssertEnds(definition, 30, 360);
        }

        // Starting at 0 degrees, on its straight side along z at -x: its start knob dragged along that side is where it
        // starts on it, in line with where its first brush starts
        [TestCase(0.3f)]
        [TestCase(1.0f)]
        public void ItsStartKnob_DraggedAlongAStraightSide_IsWhereItStartsOnIt(float along)
        {
            var definition = Torus();
            definition.settings.straightLengthX = 2;
            definition.settings.straightLengthZ = 1;
            TorusEnds.Set(ref definition.settings, 0, 270);
            definition.OnEdit(new FakeChiselHandles { ringToSlide = ("Start", along) });
            Assert.That(definition.settings.start, Is.EqualTo(along).Within(kEpsilon), "where it starts on the side at 0 degrees");

            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);
            var start = EndMiddle(Of(definition.settings)[0], 0);
            Assert.That(handles.ringKnobs["Start"].z, Is.EqualTo(start.z).Within(kEpsilon), "in line with its start");
        }

        // All the way round from its straight side along z, starting and ending halfway along it: one knob dragged along it
        // opens it on the side it is dragged to, the knob dragged being its start forwards and its end backwards
        [TestCase("Start", 0.7f, 0.7f, 0.5f)]
        [TestCase("Start", 0.3f, 0.5f, 0.3f)]
        [TestCase("End",   0.7f, 0.7f, 0.5f)]
        [TestCase("End",   0.3f, 0.5f, 0.3f)]
        public void AllTheWayRound_AKnobDraggedAlongTheStraightSideItStartsOn_OpensIt(string ring, float along, float startStraight, float endStraight)
        {
            var definition = Torus();
            definition.settings.straightLengthZ = 1;
            definition.settings.start           = 0.5f;
            definition.settings.end             = 0.5f;
            definition.OnEdit(new FakeChiselHandles { ringToSlide = (ring, along) });

            // on the side at 0 degrees
            Assert.That(definition.settings.start, Is.EqualTo(startStraight).Within(kEpsilon), "where it starts on it");
            Assert.That(definition.settings.end,   Is.EqualTo(endStraight).Within(kEpsilon),   "where it ends on it");
        }

        // all the way round from 30 degrees, either knob dragged either way opens it on that side: forwards it starts there,
        // backwards it ends there
        [TestCase("Start",  20, 50, 340)]
        [TestCase("Start", -20, 30, 340)]
        [TestCase("End",   -20, 30, 340)]
        [TestCase("End",    20, 50, 340)]
        public void AllTheWayRound_EitherKnob_OpensItOnTheSideItIsDraggedTo(string ring, float by, float startAngle, float totalAngle)
        {
            var definition = Torus(startAngle: 30, totalAngle: 360);
            definition.OnEdit(new FakeChiselHandles { ringToTurn = (ring, by) });
            AssertEnds(definition, startAngle, totalAngle);
        }

        // both knobs are on rings around its middle, the end's further out than the start's
        [Test]
        public void TheAngleKnobs_AreOnRingsAroundItsMiddle_TheEndFurtherOut()
        {
            var definition = Torus(startAngle: 30, totalAngle: 90);
            definition.settings.offsetY    = 0.5f;
            definition.settings.tubeHeight = 1.0f;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var middle = new Vector3(0, definition.settings.offsetY, 0);
            Assert.That(Vector3.Distance(handles.rings["Start"].center, middle), Is.LessThan(kEpsilon), "the start's");
            Assert.That(Vector3.Distance(handles.rings["End"].center,   middle), Is.LessThan(kEpsilon), "the end's");
            Assert.That(handles.rings["End"].ring, Is.GreaterThan(handles.rings["Start"].ring), "the end's further out");
        }

        // each knob is in line with the end it moves, also stretched to an ellipse, and with straight sides from the middle of
        // its quarter; also on a straight side, where the torus starts after it and ends before it
        [Test]
        public void TheAngleKnobs_AreInLineWithItsEnds([Values(4, 2)] float depth, [Values(0, 1.5f)] float straight, [Values(30, 90)] float startAngle)
        {
            var definition = Torus();
            definition.settings.isElliptical    = depth != definition.settings.outerDiameter;
            definition.settings.outerDiameterZ  = depth;
            definition.settings.straightLengthX = straight;
            definition.settings.straightLengthZ = straight * 0.5f;
            TorusEnds.Set(ref definition.settings, startAngle, startAngle == 90 ? 180 : 100);
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var brushes = Of(definition.settings);
            var lengths = new Vector2(definition.settings.straightLengthX, definition.settings.straightLengthZ);
            AssertInLine(handles.ringKnobs["Start"], EndMiddle(brushes[0], 0), lengths, "start");
            AssertInLine(handles.ringKnobs["End"], EndMiddle(brushes[brushes.Count - 1], 1), lengths, "end");
        }

        // going all the way round from a straight side, it ends where it starts: after that side
        [Test]
        public void TheAngleKnobs_OfAFullRingStartingOnAStraightSide_AreWhereItStartsAndEnds()
        {
            var definition = Torus();
            definition.settings.straightLengthZ = 2;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var brushes = Of(definition.settings);
            var lengths = new Vector2(0, 2);
            AssertInLine(handles.ringKnobs["Start"], EndMiddle(brushes[0], 0), lengths, "start");
            AssertInLine(handles.ringKnobs["End"], EndMiddle(brushes[brushes.Count - 1], 1), lengths, "end");
        }

        // Starting a tenth of the way along its straight side at -z, from +x, and going round to 1 degree: it starts there,
        // with its knob, and has pieces as long as a full ring's
        [Test]
        public void ItsStartKnob_PartwayAlongAStraightSide_IsWhereItStarts()
        {
            var definition = Torus();
            definition.settings.straightLengthX    = 1.5f;
            definition.settings.straightLengthZ    = 2;
            definition.settings.horizontalSegments = 16;
            TorusEnds.Set(ref definition.settings, -90, 91, startStraight: 0.1f, endStraight: 1);
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var brushes = Of(definition.settings);
            var start   = EndMiddle(brushes[0], 0);
            Assert.That(start.x, Is.EqualTo(0.75f - 1.5f * 0.1f).Within(kEpsilon), "where it starts along the side");
            Assert.That(start.z, Is.LessThan(-2), "on the side at -z");
            Assert.That(handles.ringKnobs["Start"].x, Is.EqualTo(start.x).Within(kEpsilon), "its knob");
            // the rest of that side, four segments of 22.5 degrees, the side at -x and a degree round from it
            Assert.That(brushes.Count, Is.EqualTo(7));
        }

        // the middle of the face with the surface of the start (0) or the end (1)
        static Vector3 EndMiddle(System.Collections.Generic.List<Face> brush, int surface)
        {
            var face   = brush.Find(f => f.surface == surface);
            var middle = float3.zero;
            foreach (var corner in face.corners)
                middle += corner;
            return middle / face.corners.Length;
        }

        // seen from the middle of the quarter both are in: how far each is past the straight sides
        static void AssertInLine(Vector3 knob, Vector3 end, Vector2 straight, string message)
        {
            Vector3 Rounded(Vector3 point) => new(Mathf.Sign(point.x) * (Mathf.Abs(point.x) - straight.x * 0.5f), 0,
                                                  Mathf.Sign(point.z) * (Mathf.Abs(point.z) - straight.y * 0.5f));
            Assert.That(Mathf.Sign(knob.x) == Mathf.Sign(end.x) || Mathf.Abs(end.x) < kEpsilon, Is.True, $"{message}: the same side along x");
            Assert.That(Mathf.Sign(knob.z) == Mathf.Sign(end.z) || Mathf.Abs(end.z) < kEpsilon, Is.True, $"{message}: the same side along z");
            Assert.That(Vector3.Angle(Rounded(knob), Rounded(end)), Is.LessThan(0.1f), message);
        }

        // Along its straight sides, the outlines of its outside and of its hole go on from the curved pieces' ends, at the
        // middle of its height as they are; a side that isn't straight has none
        // outerZ and innerZ: the radii along z of its outside and of its hole
        [TestCase(false, 2.0f, 1.0f)]
        [TestCase(true,  1.5f, 1.0f)]
        public void ItsStraightSides_HaveTheOutlinesOfItsCurvedPieces(bool elliptical, float outerZ, float innerZ)
        {
            var definition = Torus();
            definition.settings.straightLengthX = 2;
            definition.settings.straightLengthZ = 1;
            if (elliptical)
            {
                definition.settings.isElliptical   = true;
                definition.settings.outerDiameterZ = 3;
                definition.settings.tubeWidthZ     = 0.5f;
            }
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            const float y = 2;
            // its outside and its hole: along x at its front and back, along z at its sides
            var expected = new (Vector3 from, Vector3 to)[]
            {
                (new(-1, y,  outerZ + 0.5f), new(1, y,  outerZ + 0.5f)), (new(-1, y, -outerZ - 0.5f), new(1, y, -outerZ - 0.5f)),
                (new(-1, y,  innerZ + 0.5f), new(1, y,  innerZ + 0.5f)), (new(-1, y, -innerZ - 0.5f), new(1, y, -innerZ - 0.5f)),
                (new( 3, y, -0.5f),          new( 3, y, 0.5f)),          (new(-3, y, -0.5f),          new(-3, y, 0.5f)),
                (new( 2, y, -0.5f),          new( 2, y, 0.5f)),          (new(-2, y, -0.5f),          new(-2, y, 0.5f)),
            };
            foreach (var (from, to) in expected)
            {
                var drawn = handles.lines.Exists(line => (Near(line.from, from) && Near(line.to, to)) || (Near(line.from, to) && Near(line.to, from)));
                Assert.That(drawn, Is.True, $"from {from} to {to}");
            }

            // without straight sides along z, none along z
            definition.settings.straightLengthZ = 0;
            handles = new FakeChiselHandles();
            definition.OnEdit(handles);
            Assert.That(handles.lines.Exists(line => Near(line.from, line.to)), Is.False, "nothing of no length");
            Assert.That(handles.lines.Exists(line => Near(line.from, new Vector3(3, y, 0)) || Near(line.to, new Vector3(3, y, 0))), Is.False, "none at the side along z");
        }

        static bool Near(Vector3 a, Vector3 b) => (a - b).sqrMagnitude < kEpsilon * kEpsilon;

        // a quarter from 90 degrees: from +z to +x
        [Test]
        public void ItsStartAngle_IsInDegrees()
        {
            var (min, max) = Extents(Of(Torus(startAngle: 90, totalAngle: 90).settings));
            Assert.That(min.x, Is.EqualTo(0).Within(kEpsilon));
            Assert.That(min.z, Is.EqualTo(0).Within(kEpsilon));
            Assert.That(max.x, Is.EqualTo(2).Within(kEpsilon));
            Assert.That(max.z, Is.EqualTo(2).Within(kEpsilon));
        }
    }
}
