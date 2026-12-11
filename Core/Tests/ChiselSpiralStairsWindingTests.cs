using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Spiral stairs wind either way. Winding counterclockwise they are the mirror image of the same stairs winding
    // clockwise: every brush mirrored, each face with the same surface, still facing out, and with a texture that isn't
    // mirrored seen from the side the face faces
    [TestFixture]
    public class ChiselSpiralStairsWindingTests
    {
        const float kEpsilon = 1e-3f;

        // starting at angle 0 with an even number of sides, the clockwise stairs mirrored across x = 0 are the
        // counterclockwise ones, cylinders included
        static ChiselSpiralStairs Stairs(SpiralStairsWinding winding, StairsRiserType riser, StairsSideType side, bool raised, SpiralStairsCenterType center, float rotation)
        {
            var settings = ChiselSpiralStairs.DefaultSettings;
            settings.outerDiameter   = 3;
            settings.innerDiameter   = 1;
            settings.startAngle      = 0;
            settings.rotation        = rotation;
            settings.height          = 2;
            settings.riserType       = riser;
            settings.outerSide       = side;
            settings.innerSide       = side;
            settings.sideFrontOffset = side == StairsSideType.None ? 0 : 0.2f;
            settings.centerType      = center;
            settings.origin          = new float3(0, raised ? 0.5f : 0, 0);
            settings.winding         = winding;
            return settings;
        }

        static float3 Mirrored(float3 point) => new float3(-point.x, point.y, point.z);

        // every corner of one is a corner of the other
        static bool SameCorners(List<GeneratedBrushes.Face> brush, List<GeneratedBrushes.Face> mirrored)
        {
            bool AllIn(List<GeneratedBrushes.Face> from, List<GeneratedBrushes.Face> to, bool mirror)
            {
                foreach (var face in from)
                    foreach (var corner in face.corners)
                    {
                        var point = mirror ? Mirrored(corner) : corner;
                        var found = false;
                        foreach (var other in to)
                            foreach (var otherCorner in other.corners)
                                found |= math.distance(point, otherCorner) < kEpsilon;
                        if (!found)
                            return false;
                    }
                return true;
            }
            return brush.Count == mirrored.Count && AllIn(brush, mirrored, true) && AllIn(mirrored, brush, true);
        }

        // +1 when the texture reads as it should seen from the side the face faces, -1 when it is mirrored, 0 when it
        // has no direction across the face
        static int TextureHandedness(GeneratedBrushes.Face face)
        {
            var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(face.plane);
            float2 UV(float3 corner)
            {
                var inPlane = math.mul(toPlane, new float4(corner, 1));
                return new float2(math.dot((float4)face.uv.U, inPlane), math.dot((float4)face.uv.V, inPlane));
            }
            // the corners furthest apart give the most reliable direction
            var best = 0.0f;
            var sign = 0;
            for (int i = 1; i + 1 < face.corners.Length; i++)
            {
                var a = face.corners[0];
                var b = face.corners[i];
                var c = face.corners[i + 1];
                var area   = math.dot(face.plane.xyz, math.cross(b - a, c - a));
                var uvA    = UV(a);
                var uvB    = UV(b) - uvA;
                var uvC    = UV(c) - uvA;
                var uvArea = uvB.x * uvC.y - uvB.y * uvC.x;
                var size   = math.abs(area * uvArea);
                if (size <= best)
                    continue;
                best = size;
                sign = (int)math.sign(area * uvArea);
            }
            return best > 1e-8f ? sign : 0;
        }

        [Test]
        public void CounterclockwiseStairs_AreTheMirrorImageOfClockwiseOnes([Values(StairsRiserType.None, StairsRiserType.ThinRiser, StairsRiserType.ThickRiser, StairsRiserType.Smooth, StairsRiserType.FillDown)] StairsRiserType riser,
                                                                           [Values(StairsSideType.None, StairsSideType.DownAndUp)] StairsSideType side,
                                                                           [Values(false, true)] bool raised,
                                                                           [Values(SpiralStairsCenterType.Open, SpiralStairsCenterType.Hollow)] SpiralStairsCenterType center,
                                                                           [Values(180f, 400f)] float rotation)
        {
            var clockwise        = GeneratedBrushes.Of(Stairs(SpiralStairsWinding.Clockwise,        riser, side, raised, center, rotation));
            var counterclockwise = GeneratedBrushes.Of(Stairs(SpiralStairsWinding.Counterclockwise, riser, side, raised, center, rotation));
            Assert.That(counterclockwise.Count, Is.EqualTo(clockwise.Count), "brushes");

            // still convex and facing out
            GeneratedBrushes.AssertConvexAndPlanar(counterclockwise);

            var matched = new bool[clockwise.Count];
            for (int b = 0; b < counterclockwise.Count; b++)
            {
                var brush = counterclockwise[b];
                var match = -1;
                for (int other = 0; other < clockwise.Count && match < 0; other++)
                    if (!matched[other] && SameCorners(clockwise[other], brush))
                        match = other;
                Assert.That(match, Is.GreaterThanOrEqualTo(0), $"brush {b} is the mirror image of none of the clockwise ones");
                matched[match] = true;

                foreach (var face in brush)
                {
                    // the face of the clockwise brush on the mirrored plane
                    var mirroredPlane = new float4(-face.plane.x, face.plane.y, face.plane.z, face.plane.w);
                    var found = false;
                    foreach (var original in clockwise[match])
                    {
                        if (math.distance(original.plane, mirroredPlane) > kEpsilon)
                            continue;
                        found = true;
                        Assert.That(face.surface, Is.EqualTo(original.surface), $"brush {b}: a face with another surface than its mirror image");
                        var handedness = TextureHandedness(face);
                        if (handedness != 0 && TextureHandedness(original) != 0)
                            Assert.That(handedness, Is.EqualTo(TextureHandedness(original)), $"brush {b}: a face with a mirrored texture, surface {(StairsSurface)face.surface}");
                    }
                    Assert.That(found, Is.True, $"brush {b}: a face with no mirror image");
                }
            }

            // seen from above, every top reads the same way, both ways round: the rails' tops as the steps' do
            var readings = new HashSet<int>();
            foreach (var brushes in new[] { clockwise, counterclockwise })
                foreach (var brush in brushes)
                    foreach (var face in brush)
                        if (face.plane.y > 0.9f && TextureHandedness(face) != 0)
                            readings.Add(TextureHandedness(face));
            Assert.That(readings.Count, Is.EqualTo(1), "tops with a mirrored texture");
        }

        // the winding of stairs saved before it could be set: clockwise, as they were built
        [Test]
        public void StairsWithoutAWinding_WindClockwise()
        {
            Assert.That(default(SpiralStairsWinding), Is.EqualTo(SpiralStairsWinding.Clockwise));
            Assert.That(ChiselSpiralStairs.DefaultSettings.winding, Is.EqualTo(SpiralStairsWinding.Clockwise));
        }

        // the scene view's button winds the stairs the other way and changes nothing else
        [Test]
        public void TheSceneButton_WindsTheOtherWay([Values] SpiralStairsWinding winding)
        {
            var definition = new ChiselSpiralStairsDefinition { settings = Stairs(winding, StairsRiserType.ThickRiser, StairsSideType.None, false, SpiralStairsCenterType.Open, 180) };
            definition.settings.startAngle = 30;
            var before  = definition.settings;
            var handles = new FakeChiselHandles { labelButtonToClick = ChiselSpiralStairsDefinition.WindingButtonText(winding) };
            definition.OnEdit(handles);

            Assert.That(handles.modified, Is.True);
            var other = winding == SpiralStairsWinding.Clockwise ? SpiralStairsWinding.Counterclockwise : SpiralStairsWinding.Clockwise;
            Assert.That(definition.settings.winding, Is.EqualTo(other));
            var after = definition.settings;
            after.winding = winding;
            Assert.That(after, Is.EqualTo(before), "something else changed");
        }

        // clicked, it stays where it is, to click again; outside the stairs, half way up
        [Test]
        public void TheSceneButton_StaysWhereItIs([Values(0, 30, 200)] float startAngle)
        {
            var definition = new ChiselSpiralStairsDefinition { settings = Stairs(SpiralStairsWinding.Clockwise, StairsRiserType.ThickRiser, StairsSideType.None, false, SpiralStairsCenterType.Open, 180) };
            definition.settings.startAngle = startAngle;
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(3, 4, -10);
                camera.transform.LookAt(Vector3.zero);
                Camera.SetupCurrent(camera);
                var handles = new FakeChiselHandles();
                definition.OnEdit(handles);
                definition.settings.winding = SpiralStairsWinding.Counterclockwise;
                definition.OnEdit(handles);

                Assert.That(handles.labelButtons, Has.Count.EqualTo(2));
                var (position, direction, _) = handles.labelButtons[0];
                Assert.That(handles.labelButtons[1].position,  Is.EqualTo(position));
                Assert.That(handles.labelButtons[1].direction, Is.EqualTo(direction));
                Assert.That(position.y, Is.EqualTo(definition.settings.height * 0.5f).Within(1e-4f));
                // on the outer cylinder's side and out of it
                var outer = definition.settings.outerDiameter * 0.5f;
                Assert.That(new Vector2(position.x, position.z).magnitude, Is.EqualTo(outer).Within(1e-3f));
                Assert.That(Vector3.Dot(direction, position), Is.GreaterThan(0));
            }
            finally
            {
                Camera.SetupCurrent(previous);
                Object.DestroyImmediate(cameraObject);
            }
        }

        // the facets of the cylinders' ends, inside their circles
        [Test]
        public void TheCylindersEnds_AreDashed()
        {
            var definition = new ChiselSpiralStairsDefinition { settings = Stairs(SpiralStairsWinding.Clockwise, StairsRiserType.ThickRiser, StairsSideType.None, false, SpiralStairsCenterType.Open, 180) };
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);

            bool OnAnEnd((Vector3 from, Vector3 to) line, float diameter)
            {
                bool Corner(Vector3 point) => Mathf.Abs(new Vector2(point.x, point.z).magnitude - diameter * 0.5f) < 1e-3f;
                return Corner(line.from) && Corner(line.to) && Mathf.Abs(line.from.y - line.to.y) < 1e-4f &&
                       (Mathf.Abs(line.from.y) < 1e-4f || Mathf.Abs(line.from.y - definition.settings.height) < 1e-4f);
            }
            foreach (var diameter in new[] { definition.settings.outerDiameter, definition.settings.innerDiameter })
            {
                Assert.That(handles.lines.Exists(line => OnAnEnd(line, diameter)), Is.True, "no facets drawn");
                Assert.That(handles.wholeLines.Exists(line => OnAnEnd(line, diameter)), Is.False, "a facet not dashed");
            }
        }

        // the angle each step turns has the winding's sign; the turn itself stays as set
        [Test]
        public void TheAnglePerStep_HasTheWindingsSign()
        {
            var settings = Stairs(SpiralStairsWinding.Counterclockwise, StairsRiserType.ThickRiser, StairsSideType.None, false, SpiralStairsCenterType.Open, 180);
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.rotation, Is.EqualTo(180));
            Assert.That(settings.AnglePerStep, Is.EqualTo(-180f / settings.StepCount).Within(1e-4f));
            settings.winding = SpiralStairsWinding.Clockwise;
            Assert.That(settings.AnglePerStep, Is.EqualTo(180f / settings.StepCount).Within(1e-4f));
        }
    }
}
