using System;
using System.Runtime.InteropServices;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    /// <summary>Where the rings of a shape turned around an axis are in its vertices, as BrushMeshFactory lays them out:
    /// count rings of sides vertices each, one after another from first, with a pole at either end or none</summary>
    public readonly struct VertexRings
    {
        public readonly int first;
        public readonly int sides;
        public readonly int count;
        // the vertices of the poles before the first ring and after the last one, -1 for none
        public readonly int firstPole;
        public readonly int lastPole;

        public VertexRings(int first, int sides, int count, int firstPole = -1, int lastPole = -1)
        {
            this.first     = first;
            this.sides     = sides;
            this.count     = count;
            this.firstPole = firstPole;
            this.lastPole  = lastPole;
        }

        /// <summary>The first vertex of a ring</summary>
        public int Start(int ring) => first + ring * sides;
    }

    public static class VertexRingsRendererExtensions
    {
        /// <summary>The loop of one ring of an outline</summary>
        public static void RenderRing(this IChiselHandleRenderer renderer, Vector3[] vertices, in VertexRings rings, int ring)
        {
            renderer.RenderOutline(vertices, rings.Start(ring), rings.sides);
        }

        /// <summary>The lines of an outline through its rings: for each side, from the first pole to the first ring, from
        /// each ring to the next and from the last ring to the last pole</summary>
        public static void RenderLinesThroughRings(this IChiselHandleRenderer renderer, ReadOnlySpan<Vector3> vertices, in VertexRings rings)
        {
            var lastRing = rings.Start(rings.count - 1);
            for (int side = 0; side < rings.sides; side++)
            {
                if (rings.firstPole >= 0)
                    renderer.RenderLine(vertices[rings.firstPole], vertices[rings.first + side]);
                for (int ring = 0, vertex = rings.first + side; ring < rings.count - 1; ring++, vertex += rings.sides)
                    renderer.RenderLine(vertices[vertex], vertices[vertex + rings.sides]);
                if (rings.lastPole >= 0)
                    renderer.RenderLine(vertices[rings.lastPole], vertices[lastRing + side]);
            }
        }

        public static void RenderLinesThroughRings(this IChiselHandleRenderer renderer, Vector3[] vertices, in VertexRings rings)
        {
            renderer.RenderLinesThroughRings(new ReadOnlySpan<Vector3>(vertices), rings);
        }

        // float3 and Vector3 are both three floats in a row
        public static void RenderLinesThroughRings(this IChiselHandleRenderer renderer, float3[] vertices, in VertexRings rings)
        {
            renderer.RenderLinesThroughRings(MemoryMarshal.Cast<float3, Vector3>(new ReadOnlySpan<float3>(vertices)), rings);
        }
    }
}
