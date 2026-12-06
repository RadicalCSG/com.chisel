using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The inspector's picture of spiral stairs turns the way they wind
    public sealed class ChiselSpiralStairsWindingEditorTests
    {
        // counterclockwise, the picture from above is the clockwise one mirrored left to right
        [Test]
        public void Diagram_IsMirroredWhenWindingCounterclockwise()
        {
            var clockwise        = ChiselSpiralStairsDiagram.Picture(counterclockwise: false).GetPixels();
            var counterclockwise = ChiselSpiralStairsDiagram.Picture(counterclockwise: true).GetPixels();
            var size = ChiselSpiralStairsDiagram.kSize;
            Assert.That(counterclockwise.Length, Is.EqualTo(clockwise.Length));
            var differs = 0;
            for (int y = 0; y < size; y++)
                for (int x = 0; x < size; x++)
                {
                    Assert.That(counterclockwise[y * size + x], Is.EqualTo(clockwise[y * size + (size - 1 - x)]), $"pixel {x}, {y}");
                    differs += counterclockwise[y * size + x] != clockwise[y * size + x] ? 1 : 0;
                }
            Assert.That(differs, Is.GreaterThan(0), "the picture looks the same both ways");
        }
    }
}
