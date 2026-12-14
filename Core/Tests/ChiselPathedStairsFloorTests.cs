using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Pathed stairs stand on the bottom of their box, as linear stairs do, and their bottom can be dragged down or up
    // with the top staying where it is. The base's line is in front of the path, not on it
    [TestFixture]
    public class ChiselPathedStairsFloorTests
    {
        const float kStepHeight = 0.2f;

        static ChiselPathedStairsDefinition Stairs(float bottom, float top)
        {
            var definition = new ChiselPathedStairsDefinition();
            definition.Reset();
            ref var stairs = ref definition.settings.stairs;
            stairs.bounds        = new MinMaxAABB { Min = new float3(-1, bottom, 0), Max = new float3(1, top, 2) };
            stairs.stepHeight    = kStepHeight;
            stairs.plateauHeight = 0;
            stairs.leftSide      = StairsSideType.None;
            stairs.rightSide     = StairsSideType.None;
            definition.settings.cornerSide = StairsSideType.None;
            Assert.That(definition.Validate(), Is.True);
            return definition;
        }

        // the lowest and highest of all the corners of the brushes, where they are put
        static float2 HeightRange(ChiselPathedStairsDefinition definition)
        {
            var settings = definition.GetBranchGenerator();
            Assert.That(settings.Validate(), Is.True);
            var surfaces = GeneratedBrushes.Surfaces(settings.RequiredSurfaceCount);
            var count    = settings.PrepareAndCountRequiredBrushMeshes();
            var nodes    = new NativeList<GeneratedNode>(count, Allocator.Temp);
            var range    = new float2(float.PositiveInfinity, float.NegativeInfinity);
            try
            {
                nodes.Resize(count, NativeArrayOptions.ClearMemory);
                Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True, "generated");
                foreach (var node in nodes)
                {
                    ref var vertices = ref node.brushMesh.Value.localVertices;
                    for (int v = 0; v < vertices.Length; v++)
                    {
                        var y = math.transform(node.transformation, vertices[v]).y;
                        range = new float2(math.min(range.x, y), math.max(range.y, y));
                    }
                    node.brushMesh.Dispose();
                }
            }
            finally
            {
                nodes.Dispose();
                surfaces.Dispose();
                settings.Dispose();
            }
            return range;
        }

        [TestCase(0f, 2f)]
        [TestCase(-1f, 1f)]
        [TestCase(0.5f, 1.5f)]
        public void TheyStand_OnTheBottomOfTheirBox(float bottom, float top)
        {
            var range = HeightRange(Stairs(bottom, top));
            Assert.That(range.x, Is.EqualTo(bottom).Within(1e-4f), "the floor");
            Assert.That(range.y, Is.EqualTo(top).Within(1e-4f), "the top");
        }

        static ChiselPathedStairsDefinition FloorDragged(float by)
        {
            var definition = Stairs(0, 2);
            var handles = new FakeChiselHandles { dragAxis = Vector3.up, dragFacing = Vector3.down, dragAmount = by };
            definition.OnEdit(handles);
            Assert.That(handles.modified, Is.True, "a handle at the floor");
            return definition;
        }

        [Test]
        public void TheFloorDraggedDown_LowersTheBottom_AndLeavesTheTop()
        {
            var bounds = FloorDragged(-0.6f).settings.stairs.bounds;
            Assert.That(bounds.Min.y, Is.EqualTo(-0.6f).Within(1e-4f), "the bottom");
            Assert.That(bounds.Max.y, Is.EqualTo(2).Within(1e-4f), "the top");
        }

        [Test]
        public void TheBaseLine_IsInFrontOfThePath()
        {
            var definition = Stairs(0, 2);
            var handles = new FakeChiselHandles { handleSize = 2 };
            definition.OnEdit(handles);
            var points = definition.shape.controlPoints;
            var p0     = new Vector3(points[0].position.x, 0, points[0].position.y);
            var p1     = new Vector3(points[1].position.x, 0, points[1].position.y);
            var along  = (p1 - p0).normalized;
            var inward = new Vector3(-along.z, 0, along.x);
            var line   = handles.edgeLines.Find(edge => edge.undoMessage == "Change Base Height");
            Assert.That(line.undoMessage, Is.Not.Null, "a base line");
            Assert.That(line.from.y, Is.EqualTo(0).Within(1e-5f), "at the base");
            Assert.That(Vector3.Dot(line.from - p0, inward), Is.LessThan(-1e-3f), "its start in front of the path");
            Assert.That(Vector3.Dot(line.to   - p1, inward), Is.LessThan(-1e-3f), "its end in front of the path");
        }

        // dragged past the top, a step's height is left
        [Test]
        public void TheFloorDraggedAboveTheTop_LeavesAStep()
        {
            var bounds = FloorDragged(5).settings.stairs.bounds;
            Assert.That(bounds.Min.y, Is.EqualTo(2 - kStepHeight).Within(1e-4f), "the bottom");
            Assert.That(bounds.Max.y, Is.EqualTo(2).Within(1e-4f), "the top");
        }
    }
}
