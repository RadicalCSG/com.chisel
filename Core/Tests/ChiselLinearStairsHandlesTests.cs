using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The handles of linear stairs: their box can be sized from every side, never upside down, and the base's line can
    // be taken where the box's bottom edge is
    [TestFixture]
    public class ChiselLinearStairsHandlesTests
    {
        static ChiselLinearStairsDefinition Stairs()
        {
            var definition = new ChiselLinearStairsDefinition();
            definition.Reset();
            definition.settings.bounds = new MinMaxAABB { Min = new float3(-1.5f, 0, -2), Max = new float3(1.5f, 1, 4) };
            definition.settings.plateauHeight = 0;
            Assert.That(definition.Validate(), Is.True);
            return definition;
        }

        [Test]
        public void TheirBox_IsSizedFromTheBottom()
        {
            var definition = Stairs();
            var handles = new FakeChiselHandles();
            var min = new Vector3(-1.5f, -1, -2);
            var max = new Vector3( 1.5f,  1,  4);
            handles.boundsDraggedTo = new Bounds((min + max) * 0.5f, max - min);
            definition.OnEdit(handles);
            Assert.That(definition.settings.bounds.Min.y, Is.EqualTo(-1).Within(1e-4f), "the bottom");
            Assert.That(definition.settings.bounds.Max.y, Is.EqualTo(1).Within(1e-4f), "the top stays");
        }

        // a side dragged past the one across from it: a box handle gives its size back negative
        [TestCase(2f, 1f)]   // the bottom dragged above the top
        [TestCase(0f, -1f)]  // the top dragged below the bottom
        public void TheirBox_DraggedUpsideDown_IsNotTaken(float bottom, float top)
        {
            var definition = Stairs();
            var before  = definition.settings.bounds;
            var handles = new FakeChiselHandles();
            var min = new Vector3(-1.5f, bottom, -2);
            var max = new Vector3( 1.5f, top,     4);
            handles.boundsDraggedTo = new Bounds((min + max) * 0.5f, max - min);
            definition.OnEdit(handles);
            Assert.That(definition.settings.bounds.Min.y, Is.EqualTo(before.Min.y), "the bottom");
            Assert.That(definition.settings.bounds.Max.y, Is.EqualTo(before.Max.y), "the top");
        }

        [Test]
        public void TheirBox_BottomDragged_IsTaken()
        {
            var definition = Stairs();
            var handles = new FakeChiselHandles();
            var min = new Vector3(-1.5f, -0.5f, -2);
            var max = new Vector3( 1.5f,  1,     4);
            handles.boundsDraggedTo = new Bounds((min + max) * 0.5f, max - min);
            definition.OnEdit(handles);
            Assert.That(definition.settings.bounds.Min.y, Is.EqualTo(-0.5f).Within(1e-5f));
        }

        // without a base its line would be on the box's bottom front edge: it is a little in front of it
        [Test]
        public void TheBaseLine_IsInFrontOfTheBox()
        {
            var definition = Stairs();
            var handles = new FakeChiselHandles { handleSize = 2 };
            definition.OnEdit(handles);
            var baseLine = handles.edgeLines.Find(line => line.axis == Axis.Y);
            Assert.That(baseLine.from.y, Is.EqualTo(0).Within(1e-5f), "at the base");
            Assert.That(baseLine.from.z, Is.GreaterThan(4 + 1e-3f), "in front of the box");
            Assert.That(baseLine.to.z,   Is.EqualTo(baseLine.from.z).Within(1e-5f), "along the front");
        }
    }
}
