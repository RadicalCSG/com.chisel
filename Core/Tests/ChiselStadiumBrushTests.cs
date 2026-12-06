using NUnit.Framework;
using Unity.Collections;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The stadium's brush: built downwards when its height is negative, and with flat ends when they have no length,
    // the right way out and in its box either way
    [TestFixture]
    public class ChiselStadiumBrushTests
    {
        const float kEpsilon = 1e-4f;

        static BlobAssetReference<BrushMeshBlob> Generate(ChiselStadium settings)
        {
            settings.Validate();
            var surfaces = GeneratedBrushes.Surfaces(settings.RequiredSurfaceCount);
            try
            {
                return settings.GenerateMesh(surfaces, Allocator.Temp);
            }
            finally
            {
                surfaces.Dispose();
            }
        }

        // every face faces out: no corner of the brush is in front of any of its planes, and it fills its box
        static void AssertRightWayOutIn(BlobAssetReference<BrushMeshBlob> brushMesh, float3 min, float3 max)
        {
            Assert.That(brushMesh.IsCreated, Is.True, "built");
            try
            {
                ref var mesh = ref brushMesh.Value;
                for (int p = 0; p < mesh.localPlanes.Length; p++)
                    for (int v = 0; v < mesh.localVertices.Length; v++)
                        Assert.That(math.dot(mesh.localPlanes[p].xyz, mesh.localVertices[v]) + mesh.localPlanes[p].w, Is.LessThan(kEpsilon), "faces out");

                var lo = new float3(float.MaxValue);
                var hi = new float3(float.MinValue);
                for (int v = 0; v < mesh.localVertices.Length; v++)
                {
                    lo = math.min(lo, mesh.localVertices[v]);
                    hi = math.max(hi, mesh.localVertices[v]);
                }
                Assert.That(math.distance(lo, min), Is.LessThan(kEpsilon), "its lowest corner");
                Assert.That(math.distance(hi, max), Is.LessThan(kEpsilon), "its highest corner");
            }
            finally
            {
                brushMesh.Dispose();
            }
        }

        [Test]
        public void WithANegativeHeight_ItIsBuiltDownwards()
        {
            var settings = ChiselStadium.DefaultSettings;
            settings.width  = 2;
            settings.length = 6;
            settings.height = -3;
            settings.topLength = settings.bottomLength = 1;
            AssertRightWayOutIn(Generate(settings), new float3(-1, -3, -3), new float3(1, 0, 3));
        }

        [Test]
        public void WithEndsWithoutLength_ItIsABox()
        {
            var settings = ChiselStadium.DefaultSettings;
            settings.width  = 2;
            settings.length = 6;
            settings.height = 1;
            settings.topLength = settings.bottomLength = 0;
            Assert.That(settings.Sides, Is.EqualTo(4), "its four sides");
            var brushMesh = Generate(settings);
            Assert.That(brushMesh.IsCreated && brushMesh.Value.localVertices.Length == 8, Is.True, "its eight corners");
            AssertRightWayOutIn(brushMesh, new float3(-1, 0, -3), new float3(1, 1, 3));
        }

        // a 2 x 3 x 6 stadium with ends of 1, one of its sides dragged outwards (inwards when negative), twice: the
        // second drag starts from what the first one made
        static ChiselStadiumDefinition Dragged(Vector3 side, float outwards, float height)
        {
            var definition = new ChiselStadiumDefinition { settings = ChiselStadium.DefaultSettings };
            definition.settings.width  = 2;
            definition.settings.length = 6;
            definition.settings.height = height;
            definition.settings.topLength = definition.settings.bottomLength = 1;
            for (int i = 0; i < 2; i++)
            {
                var handles = new FakeChiselHandles { dragAxis = side, dragFacing = side, dragAmount = outwards * 0.5f };
                definition.OnEdit(handles);
                Assert.That(handles.modified, Is.True, "a handle takes the drag");
                definition.settings.Validate();
            }
            return definition;
        }

        // dragged through the one opposite it, a side stops next to it, and the other stays
        [TestCase(-1)]
        [TestCase( 1)]
        public void DraggingAStraightSideThroughTheOther_StopsNextToIt(int sign)
        {
            AssertBrushAndOutlineIn(Dragged(new Vector3(sign, 0, 0), -20, height: 3),
                                    new float3(sign > 0 ? -1 : 1 - ChiselStadium.kMinDiameter, 0, -3), new float3(sign > 0 ? -1 + ChiselStadium.kMinDiameter : 1, 3, 3));
        }

        // wherever it stands, and with an end reaching past its middle, its ends have the front's and the back's surface
        [TestCase( 10, 1, 1)]
        [TestCase(-10, 1, 1)]
        [TestCase(  0, 5, 1)]
        [TestCase(  0, 1, 5)]
        public void ItsEnds_HaveTheSurfaceOfTheWayTheyFace(float originZ, float topLength, float bottomLength)
        {
            var settings = ChiselStadium.DefaultSettings;
            settings.width        = 8;
            settings.length       = 6;
            settings.topLength    = topLength;
            settings.bottomLength = bottomLength;
            settings.origin.z     = originZ;
            var brushMesh = Generate(settings);
            Assert.That(brushMesh.IsCreated, Is.True, "built");
            try
            {
                ref var mesh = ref brushMesh.Value;
                for (int p = 0; p < mesh.polygons.Length; p++)
                {
                    var normal = mesh.localPlanes[p].xyz;
                    if (math.abs(normal.y) > 0.5f || math.abs(normal.x) > 0.9999f)
                        continue;
                    var side = normal.z > 0 ? BrushMeshFactory.BoxSides.Front : BrushMeshFactory.BoxSides.Back;
                    Assert.That(mesh.polygons[p].descriptionIndex, Is.EqualTo((int)side), $"the face facing {normal}");
                }
            }
            finally
            {
                brushMesh.Dispose();
            }
        }

        // where its straight part ends: back (its top end) or front
        static float InnerEdgeZ(in ChiselStadium settings, bool front)
        {
            return settings.origin.z + (front ? settings.length * 0.5f - settings.bottomLength : settings.topLength - settings.length * 0.5f);
        }

        // x and y from -1 to 1, across its width and up its height
        static void DragInnerEdge(ChiselStadiumDefinition definition, bool front, float x, float y, float amount)
        {
            ref var settings = ref definition.settings;
            var middle  = new Vector3(settings.origin.x + x * settings.width * 0.5f, settings.origin.y + (y + 1) * settings.height * 0.5f, InnerEdgeZ(settings, front));
            var handles = new FakeChiselHandles { dragAxis = Vector3.forward, dragAmount = amount, edgeToDrag = middle };
            definition.OnEdit(handles);
            Assert.That(handles.modified, Is.True, $"an edge at {middle} takes the drag");
            settings.Validate();
        }

        static ChiselStadiumDefinition WithDifferentEnds(float height = 3)
        {
            var definition = new ChiselStadiumDefinition { settings = ChiselStadium.DefaultSettings };
            definition.settings.width        = 2;
            definition.settings.length       = 6;
            definition.settings.height       = height;
            definition.settings.topLength    = 1.5f;
            definition.settings.bottomLength = 1;
            definition.settings.origin       = new float3(10, 20, 30);
            return definition;
        }

        // the edges of the straight part between its rounded ends, across its top and base and up its sides: dragged
        // along it, they change how long that end is and nothing else
        [Test]
        public void DraggingAnInnerEdge_ChangesThatEndsLengthAlone([Values] bool front, [Values(-0.5f, 0.5f)] float amount, [Values(3, -3)] float height,
                                                                   [Values(0, 1, 2, 3)] int edge)
        {
            var definition = WithDifferentEnds(height);
            var expected   = definition.settings;
            if (front) expected.bottomLength -= amount;
            else       expected.topLength    += amount;
            DragInnerEdge(definition, front, x: edge == 0 ? -1 : edge == 1 ? 1 : 0, y: edge == 2 ? -1 : edge == 3 ? 1 : 0, amount);
            Assert.That(definition.settings.topLength,    Is.EqualTo(expected.topLength).Within(kEpsilon),    "its back end");
            Assert.That(definition.settings.bottomLength, Is.EqualTo(expected.bottomLength).Within(kEpsilon), "its front end");
            definition.settings.topLength    = expected.topLength;
            definition.settings.bottomLength = expected.bottomLength;
            Assert.That(definition.settings, Is.EqualTo(expected), "something else changed");
        }

        // dragged too far, an end is flat; dragged into the other end, it takes that end's edge along, up to all of the
        // length. However the ends meet, the edge they share can be dragged on
        [Test]
        public void DraggingAnInnerEdge_FlattensItsEnd_OrTakesTheOtherEndAlong([Values] bool front)
        {
            var definition = WithDifferentEnds();
            var min        = new float3( 9, 20, 27);
            var max        = new float3(11, 23, 33);
            var outwards   = front ? 1 : -1;
            float End()   => front ? definition.settings.bottomLength : definition.settings.topLength;
            float Other() => front ? definition.settings.topLength    : definition.settings.bottomLength;

            DragInnerEdge(definition, front, 0, 1, 20 * outwards);
            Assert.That(End(), Is.Zero, "flat");
            Assert.That(Other(), Is.EqualTo(front ? 1.5f : 1), "the other end is left as it is");
            AssertBrushAndOutlineIn(definition, min, max);

            DragInnerEdge(definition, front, 0, 1, -5.5f * outwards);
            Assert.That(End(),   Is.EqualTo(5.5f).Within(kEpsilon), "round again, as far as it is dragged");
            Assert.That(Other(), Is.EqualTo(0.5f).Within(kEpsilon), "the other end is taken along");
            AssertBrushAndOutlineIn(definition, min, max);

            definition = WithDifferentEnds();
            DragInnerEdge(definition, front, 0, 1, -20 * outwards);
            Assert.That(End(),   Is.EqualTo(6), "all of its length");
            Assert.That(Other(), Is.Zero, "flat");
            AssertBrushAndOutlineIn(definition, min, max);

            DragInnerEdge(definition, front, 0, 1, 2 * outwards);
            Assert.That(End(), Is.EqualTo(4).Within(kEpsilon), "dragged back");
            AssertBrushAndOutlineIn(definition, min, max);
        }

        // an end too short to see would have faces as good as in one plane
        [Test]
        public void AnEndDraggedAlmostFlat_IsFlat([Values] bool front)
        {
            var definition = WithDifferentEnds();
            DragInnerEdge(definition, front, 0, 1, front ? 1 - 1e-5f : -1.5f + 1e-5f);
            Assert.That(front ? definition.settings.bottomLength : definition.settings.topLength, Is.Zero);
        }

        static void AssertBrushAndOutlineIn(ChiselStadiumDefinition definition, float3 min, float3 max)
        {
            AssertRightWayOutIn(Generate(definition.settings), min, max);

            Vector3[] vertices = null;
            BrushMeshFactory.GenerateStadiumVertices(definition, ref vertices);
            var outline = new Bounds(vertices[0], Vector3.zero);
            foreach (var vertex in vertices)
                outline.Encapsulate(vertex);
            Assert.That(math.distance(outline.min, min), Is.LessThan(kEpsilon), "the outline's lowest corner");
            Assert.That(math.distance(outline.max, max), Is.LessThan(kEpsilon), "the outline's highest corner");
        }

        // as a box's: the dragged side goes where it is dragged, the others stay where they are
        [Test]
        public void DraggingASide_MovesThatSideAlone([Values(0, 1, 2)] int axis, [Values(-1, 1)] int sign, [Values(-0.5f, 0.5f)] float outwards)
        {
            var side = Vector3.zero;
            side[axis] = sign;
            var min = new float3(-1, 0, -3);
            var max = new float3( 1, 3,  3);
            if (sign < 0) min[axis] -= outwards;
            else          max[axis] += outwards;
            AssertBrushAndOutlineIn(Dragged(side, outwards, height: 3), min, max);
        }

        // built downwards, the handle facing down is on its upper face
        [Test]
        public void DraggingTheBaseOfOneBuiltDownwards_KeepsItsOtherEnd()
        {
            AssertBrushAndOutlineIn(Dragged(Vector3.down, 0.5f, height: -3), new float3(-1, -3, -3), new float3(1, -0.5f, 3));
        }

        // an end dragged into the other one stops where the two rounded ends meet
        [TestCase(-1)]
        [TestCase( 1)]
        public void DraggingAnEndIntoTheOther_StopsAtTheRoundedEnds(int sign)
        {
            AssertBrushAndOutlineIn(Dragged(new Vector3(0, 0, sign), -20, height: 3),
                                    new float3(-1, 0, sign > 0 ? -3 : 1), new float3(1, 3, sign > 0 ? -1 : 3));
        }
    }
}
