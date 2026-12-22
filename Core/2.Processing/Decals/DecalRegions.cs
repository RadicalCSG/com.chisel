using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    // A part of a surface that one or more decals cut out and kept (DecalVolume.IsTransparentCut): what is drawn there, and the
    // decals over it. Where decals overlap each combination of them is a part of its own, so every decal is drawn with the
    // same triangles as what is below it. A region is one decal over another region (parent), or over the surface.
    internal struct DecalRegion
    {
        public int    parent;       // the region below its decal; -1 for the first decal
        public int    owner;        // what is below all of them: an opaque decal (by candidate), or -1 for the surface
        public int    candidate;    // the topmost decal, by its place among the surface's candidates
        public float3 min, max;
    }

    internal static class DecalRegions
    {
        // a decal that would make more regions of a surface is lifted off it instead
        public const int kMaxPerSurface = 64;

        static bool Overlap(ref float3 min, ref float3 max, in DecalVolume volume)
        {
            min = math.max(min, volume.boundsMin);
            max = math.min(max, volume.boundsMax);
            return math.all(min <= max);
        }

        static bool TryAdd(ref NativeList<DecalRegion> regions, int first, DecalRegion region, in DecalVolume volume)
        {
            if (!Overlap(ref region.min, ref region.max, volume))
                return true;
            if (regions.Length - first >= kMaxPerSurface)
                return false;
            regions.Add(region);
            return true;
        }

        // Adds every region a surface's candidates (lowest first) may make, by their bounds: some can turn out empty. Their
        // parents count from the first one added.
        public static void Find(NativeArray<DecalVolume> volumes, NativeSlice<int> candidates, NativeSlice<byte> targeted, NativeList<DecalRegion> regions)
        {
            var first = regions.Length;
            for (int c = 0; c < candidates.Length; c++)
            {
                var volume = volumes[candidates[c]];
                if (!volume.IsTransparentCut || targeted[c] == 0)
                    continue;
                var before = regions.Length;
                var fits   = TryAdd(ref regions, first, new DecalRegion { parent = -1, owner = -1, candidate = c, min = volume.boundsMin, max = volume.boundsMax }, volume);
                // over the opaque decals below it
                for (int o = 0; o < c && fits; o++)
                {
                    var below = volumes[candidates[o]];
                    if (!below.IsTransparent && targeted[o] != 0)
                        fits = TryAdd(ref regions, first, new DecalRegion { parent = -1, owner = o, candidate = c, min = below.boundsMin, max = below.boundsMax }, volume);
                }
                for (int r = first; r < before && fits; r++)
                    fits = TryAdd(ref regions, first, new DecalRegion { parent = r - first, owner = regions[r].owner, candidate = c, min = regions[r].min, max = regions[r].max }, volume);
                if (!fits)
                    regions.ResizeUninitialized(before);
            }
        }
    }

    // Where a decal's image is on a surface, as one matrix: uv = (row u, row v) / row w of a position from origin, kept
    // near the decal so floats are precise enough
    internal struct DecalImage
    {
        public float3 origin;
        public float4 u, v, w;

        public static DecalImage Of(in DecalVolume volume)
        {
            var rows   = math.transpose(volume.treeToDecal);
            var w      = new double4(0, 0, 0, 1);
            if (volume.IsPerspective)
                w = (rows.c2 - new double4(0, 0, 0, volume.center.z - volume.focal)) / volume.focal;
            // the image from 0 to 1 (DecalVolume.ProjectImage), times w
            var x = (rows.c0 - new double4(0, 0, 0, volume.center.x)) / volume.size.x + w * 0.5;
            var y = (rows.c1 - new double4(0, 0, 0, volume.center.y)) / volume.size.y + w * 0.5;
            // ChiselDecalSettings.TurnImage
            switch (volume.imageTurns & 3)
            {
                case 1: (x, y) = (y, w - x);     break;
                case 2: (x, y) = (w - x, w - y); break;
                case 3: (x, y) = (w - y, x);     break;
            }
            var origin = (float3)volume.facingPoint;
            return new DecalImage
            {
                origin = origin,
                u      = From(x * (double)volume.uvScale.x + w * (double)volume.uvOffset.x, origin),
                v      = From(y * (double)volume.uvScale.y + w * (double)volume.uvOffset.y, origin),
                w      = From(w, origin)
            };
        }

        static float4 From(double4 row, float3 origin) => (float4)new double4(row.xyz, row.w + math.dot(row.xyz, (double3)origin));

        public readonly float2 UV(float3 position)
        {
            var p = new float4(position - origin, 1);
            return new float2(math.dot(u, p), math.dot(v, p)) / math.dot(w, p);
        }
    }
}
