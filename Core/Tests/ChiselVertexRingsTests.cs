using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // Rings of vertices one after another, as the round generators lay out theirs: each ring is outlined on its own, and
    // lines go through them, from each vertex of a ring to the same one of the next, and from a pole to the ring next to it
    [TestFixture]
    public class ChiselVertexRingsTests
    {
        const int kSides = 4;
        const int kRings = 3;

        // two poles, then three rings of four, each a square one higher than the one before it
        static Vector3[] Vertices()
        {
            var vertices = new List<Vector3> { new(0, -1, 0), new(0, kRings, 0) };
            for (int ring = 0; ring < kRings; ring++)
            {
                for (int side = 0; side < kSides; side++)
                {
                    var angle = side * math.PI * 0.5f;
                    vertices.Add(new Vector3(math.cos(angle), ring, math.sin(angle)));
                }
            }
            return vertices.ToArray();
        }

        static List<(Vector3 from, Vector3 to)> Expected(Vector3[] vertices, bool poles)
        {
            var lines = new List<(Vector3, Vector3)>();
            for (int side = 0; side < kSides; side++)
            {
                if (poles)
                    lines.Add((vertices[0], vertices[2 + side]));
                for (int ring = 0; ring < kRings - 1; ring++)
                    lines.Add((vertices[2 + ring * kSides + side], vertices[2 + (ring + 1) * kSides + side]));
                if (poles)
                    lines.Add((vertices[1], vertices[2 + (kRings - 1) * kSides + side]));
            }
            return lines;
        }

        [Test]
        public void ThroughRings_GoesFromEachVertexToTheSameOneOfTheNextRing([Values] bool poles)
        {
            var vertices = Vertices();
            var rings    = new VertexRings(first: 2, kSides, kRings, firstPole: poles ? 0 : -1, lastPole: poles ? 1 : -1);
            var handles  = new FakeChiselHandles();
            handles.RenderLinesThroughRings(vertices, rings);
            Assert.That(handles.wholeLines, Is.EqualTo(Expected(vertices, poles)));
        }

        [Test]
        public void ThroughRings_OfFloat3_IsTheSame()
        {
            var vertices = Vertices();
            var rings    = new VertexRings(first: 2, kSides, kRings, firstPole: 0, lastPole: 1);
            var handles  = new FakeChiselHandles();
            handles.RenderLinesThroughRings(vertices.Select(vertex => (float3)vertex).ToArray(), rings);
            Assert.That(handles.wholeLines, Is.EqualTo(Expected(vertices, poles: true)));
        }

        [Test]
        public void ARing_IsALoopThroughItsOwnVertices([Values(0, 1, 2)] int ring)
        {
            var vertices = Vertices();
            var rings    = new VertexRings(first: 2, kSides, kRings);
            var handles  = new FakeChiselHandles();
            handles.RenderRing(vertices, rings, ring);
            var expected = Enumerable.Range(0, kSides).Select(side => (vertices[rings.Start(ring) + side], vertices[rings.Start(ring) + (side + 1) % kSides]));
            Assert.That(handles.wholeLines, Is.EqualTo(expected));
        }
    }
}
