using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A sphere's x and z diameters are its own: its handles change each alone, and its placement preview is a sphere
    [TestFixture]
    public class ChiselSphereHandlesTests
    {
        static ChiselSphereDefinition Sphere(float3 diameter)
        {
            var definition = new ChiselSphereDefinition();
            definition.settings = ChiselSphere.DefaultSettings;
            definition.settings.diameterXYZ = diameter;
            return definition;
        }

        static float3 DraggedAlong(Vector3 axis, float amount, float3 diameter)
        {
            var definition = Sphere(diameter);
            var handles = new FakeChiselHandles { dragAxis = axis, dragAmount = amount };
            definition.OnEdit(handles);
            Assert.That(handles.modified, Is.True, "a handle moves along the drag");
            return definition.settings.diameterXYZ;
        }

        // any handle used left the z diameter as the x diameter
        [Test]
        public void DraggingTheTop_KeepsADifferentZ()
        {
            var diameter = DraggedAlong(Vector3.up, 0.5f, new float3(1, 2, 3));
            Assert.That(diameter.x, Is.EqualTo(1), "x");
            Assert.That(diameter.z, Is.EqualTo(3), "z");
        }

        [Test]
        public void DraggingAlongX_ChangesXAlone()
        {
            var diameter = DraggedAlong(Vector3.right, 0.5f, new float3(1, 2, 3));
            Assert.That(diameter.x, Is.Not.EqualTo(1), "x");
            Assert.That(diameter.y, Is.EqualTo(2), "y");
            Assert.That(diameter.z, Is.EqualTo(3), "z");
        }

        [Test]
        public void DraggingAlongZ_ChangesZAlone()
        {
            var diameter = DraggedAlong(Vector3.forward, 0.5f, new float3(1, 2, 3));
            Assert.That(diameter.x, Is.EqualTo(1), "x");
            Assert.That(diameter.y, Is.EqualTo(2), "y");
            Assert.That(diameter.z, Is.Not.EqualTo(3), "z");
        }

        // not the turn of a whole number of segments, which is the same shape again
        const float kTurn = 20;

        static ChiselSphereDefinition TurnedSphere(SphereShape shape, float height, float rotation)
        {
            var definition = Sphere(new float3(1, height, 3));
            definition.settings.shape    = shape;
            definition.settings.rotation = rotation;
            return definition;
        }

        // the setting turned the handles, as radians, and not the mesh
        [Test]
        public void ItsRotation_TurnsItsMeshInDegrees([Values] SphereShape shape, [Values(2, -2)] float height)
        {
            var straight = OfBrush(TurnedSphere(shape, height, 0).settings);
            var turned   = OfBrush(TurnedSphere(shape, height, kTurn).settings);
            var turn     = quaternion.AxisAngle(math.up(), math.radians(kTurn));
            Assert.That(turned.Count, Is.EqualTo(straight.Count));
            for (int f = 0; f < turned.Count; f++)
            {
                Assert.That(turned[f].surface, Is.EqualTo(straight[f].surface), "its surface");
                for (int c = 0; c < turned[f].corners.Length; c++)
                {
                    Assert.That(math.distance(turned[f].corners[c], math.mul(turn, straight[f].corners[c])), Is.LessThan(kEpsilon), $"face {f} corner {c}");
                    // but for whole repeats of the texture, which aren't seen
                    var jump = turned[f].cornerUVs[c] - straight[f].cornerUVs[c];
                    Assert.That(math.distance(jump, math.round(jump)), Is.LessThan(1e-3f), $"its texture turns along, face {f} corner {c}");
                }
            }
        }

        [Test]
        public void ItsRotation_TurnsItsLinesWithItsMesh([Values] SphereShape shape, [Values(2, -2)] float height)
        {
            var definition = TurnedSphere(shape, height, kTurn);
            var handles    = new FakeChiselHandles();
            definition.OnEdit(handles);
            var faces = OfBrush(definition.settings);
            Assert.That(handles.lines, Is.Not.Empty);
            foreach (var (from, to) in handles.lines)
            {
                foreach (float3 point in new[] { from, to })
                    Assert.That(faces.Exists(face => System.Array.Exists(face.corners, corner => math.distance(corner, point) < kEpsilon)), Is.True, $"{point} is a corner of its mesh");
            }
        }

        [Test]
        public void ItsRotation_TurnsItsHandlesWithItsMesh([Values] SphereShape shape)
        {
            var definition = TurnedSphere(shape, 2, kTurn);
            var handles    = new FakeChiselHandles { dragAxis = Quaternion.AngleAxis(kTurn, Vector3.up) * Vector3.right, dragAmount = 0.5f };
            definition.OnEdit(handles);
            Assert.That(definition.settings.diameterXYZ.x, Is.Not.EqualTo(1), "its turned x is dragged");
            Assert.That(definition.settings.diameterXYZ.z, Is.EqualTo(3), "z");
            foreach (var quarter in (IChiselEllipsoidHandle[])handles.generatorState)
                Assert.That(quarter.Rotation, Is.EqualTo(kTurn));
        }

        // what it draws while placed lies on the sphere that fills the placed box
        [Test]
        public void ThePlacementPreview_IsASphere()
        {
            var tool = ScriptableObject.CreateInstance<ChiselSpherePlacementTool>();
            try
            {
                var bounds = new Bounds(new Vector3(2, 1.5f, -1), new Vector3(2, 3, 4));
                var renderer = new FakeChiselHandles();
                tool.OnPaint(renderer, bounds);

                var lines = renderer.ShapeOutlines(bounds);
                Assert.That(lines, Is.Not.Empty, "a preview is drawn");
                var top = float.NegativeInfinity;
                foreach (var (from, to) in lines)
                {
                    foreach (var point in new[] { from, to })
                    {
                        var onUnitSphere = (point - bounds.center);
                        onUnitSphere = new Vector3(onUnitSphere.x / bounds.extents.x, onUnitSphere.y / bounds.extents.y, onUnitSphere.z / bounds.extents.z);
                        Assert.That(onUnitSphere.magnitude, Is.EqualTo(1).Within(1e-4f), $"{point} is on the sphere");
                        top = math.max(top, point.y);
                    }
                }
                Assert.That(top, Is.EqualTo(bounds.max.y).Within(1e-4f), "it reaches the top of the box");
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }
    }
}
