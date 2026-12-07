using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus's handles: its top and bottom, its outside and its hole, and where it starts and how far it goes round, each
    // dragged without moving the others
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
            definition.settings.startAngle    = startAngle;
            definition.settings.totalAngle    = totalAngle;
            return definition;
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

        // its outside is 4 wide and its hole 2
        [Test]
        public void ThePointsOnItsOutside_FaceOut_AndThoseInItsHole_FaceItsMiddle([Values] bool elliptical)
        {
            var definition = Torus();
            definition.settings.isElliptical = elliptical;
            definition.settings.outerDiameterZ = 4;
            definition.settings.tubeWidthZ     = 1;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            int outside = 0, inside = 0;
            foreach (var (position, direction) in handles.directionHandles)
            {
                var outwards = new Vector3(position.x, 0, position.z);
                if (Mathf.Abs(outwards.magnitude - 2) < kEpsilon && Vector3.Distance(direction, outwards.normalized) < kEpsilon) outside++;
                if (Mathf.Abs(outwards.magnitude - 1) < kEpsilon && Vector3.Distance(direction, -outwards.normalized) < kEpsilon) inside++;
            }
            Assert.That(outside, Is.EqualTo(4), "outside");
            Assert.That(inside,  Is.EqualTo(4), "in its hole");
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
        [TestCase("Start Angle",   20,  50,  70)]
        [TestCase("Start Angle",  -20,  10, 110)]
        [TestCase("End Angle",   20,  30, 110)]
        [TestCase("End Angle",  -20,  30,  70)]
        // neither goes past the other, either way round
        [TestCase("Start Angle",  100, 119,   1)]
        [TestCase("Start Angle", -300, -240, 360)]
        [TestCase("End Angle", -100,  30,   1)]
        [TestCase("End Angle",  300,  30, 360)]
        public void ItsStartAndItsEnd_AreTurnedAlone(string ring, float by, float startAngle, float totalAngle)
        {
            var definition = Torus(startAngle: 30, totalAngle: 90);
            definition.OnEdit(new FakeChiselHandles { ringToTurn = (ring, by) });

            Assert.That(definition.settings.startAngle, Is.EqualTo(startAngle).Within(kEpsilon), "start");
            Assert.That(definition.settings.totalAngle, Is.EqualTo(totalAngle).Within(kEpsilon), "total");
        }

        // each knob is in line with the end it moves, also stretched to an ellipse
        [Test]
        public void TheAngleKnobs_AreInLineWithItsEnds([Values(4, 2)] float depth)
        {
            var definition = Torus(startAngle: 30, totalAngle: 100);
            definition.settings.isElliptical   = depth != definition.settings.outerDiameter;
            definition.settings.outerDiameterZ = depth;
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            var brushes = Of(definition.settings);
            AssertInLine(handles.ringKnobs["Start Angle"], EndDirection(brushes[0], 0), "start");
            AssertInLine(handles.ringKnobs["End Angle"], EndDirection(brushes[brushes.Count - 1], 1), "end");
        }

        // the middle of the face with the surface of the start (0) or the end (1), from the axis
        static Vector3 EndDirection(System.Collections.Generic.List<Face> brush, int surface)
        {
            var face   = brush.Find(f => f.surface == surface);
            var middle = float3.zero;
            foreach (var corner in face.corners)
                middle += corner;
            return new Vector3(middle.x, 0, middle.z).normalized;
        }

        static void AssertInLine(Vector3 knob, Vector3 end, string message)
        {
            knob.y = 0;
            Assert.That(Vector3.Angle(knob, end), Is.LessThan(0.1f), message);
        }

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
