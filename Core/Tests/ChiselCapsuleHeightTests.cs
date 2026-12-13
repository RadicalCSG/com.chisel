using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A capsule with a negative height is the same capsule, going down from its offset
    [TestFixture]
    public class ChiselCapsuleHeightTests
    {
        static ChiselCapsule Capsule(float height, float ends, bool elliptical = false)
        {
            var settings = ChiselCapsule.DefaultSettings;
            settings.height       = height;
            settings.topHeight    = ends;
            settings.bottomHeight = ends;
            settings.isElliptical = elliptical;
            Assert.That(settings.Validate(), Is.True);
            return settings;
        }

        [Test]
        public void ANegativeHeight_IsBuiltDownwards([Values(1f, 2f)] float height, [Values(0f, 0.25f, 0.5f)] float ends)
        {
            var up    = GeneratedBrushes.OfBrush(Capsule(height, ends));
            var down  = GeneratedBrushes.OfBrush(Capsule(-height, ends));
            Assert.That(down.Count, Is.EqualTo(up.Count), "as many faces");
            float lowest = float.PositiveInfinity, highest = float.NegativeInfinity;
            foreach (var face in down)
            {
                foreach (var corner in face.corners)
                {
                    lowest  = math.min(lowest,  corner.y);
                    highest = math.max(highest, corner.y);
                }
            }
            Assert.That(lowest,  Is.EqualTo(-height).Within(1e-4f));
            Assert.That(highest, Is.EqualTo(0).Within(1e-4f));
        }

        // An elliptical capsule's box: a side dragged past the one across from it leaves that one where it is, as the
        // capsule's top and bottom handles do. The box handle gives back its sides where they were dragged to: the lowest
        // side as it was drawn is still its min, also when it is now the highest
        [TestCase( 2f, 0f,   -1f, -1f,   0f)]   // its top dragged below its bottom
        [TestCase(-2f, 1f,    0f,  1f,   0f)]   // drawn down, its top dragged above its bottom
        [TestCase( 2f, 0.5f,  2f,  1.5f, 0.5f)] // its bottom raised, not past its top
        [TestCase( 2f, 3f,    2f, -1f,   3f)]   // its bottom dragged above its top
        public void DraggingABoxSide_LeavesTheOtherSide(float height, float minY, float maxY, float expectedHeight, float expectedOffset)
        {
            var definition = new ChiselCapsuleDefinition();
            definition.Reset();
            definition.settings = Capsule(height, 0.25f, elliptical: true);
            var handles = new FakeChiselHandles();
            var min = new Vector3(-0.5f, minY, -0.5f);
            var max = new Vector3( 0.5f, maxY,  0.5f);
            handles.boundsDraggedTo = new Bounds((min + max) * 0.5f, max - min);
            definition.OnEdit(handles);
            Assert.That(definition.settings.height,  Is.EqualTo(expectedHeight).Within(1e-4f), "height");
            Assert.That(definition.settings.offsetY, Is.EqualTo(expectedOffset).Within(1e-4f), "where it starts");
        }
    }
}
