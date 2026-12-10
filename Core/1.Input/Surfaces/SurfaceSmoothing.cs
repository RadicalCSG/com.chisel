using System;
using Unity.Mathematics;

namespace Chisel.Core
{
    // Whether the faces of a part of a generator are smoothed where they meet: all of them, none, or some (its surfaces'
    // smoothing groups set by hand)
    public enum Smoothing : byte
    {
        Unsmoothed,
        Smoothed,
        Mixed
    }

    // A part of a generator's surfaces, laid out in rows (along A) and columns (along B): surface (a, b) is
    // first + a * countB + b. Along a direction with one surface, its faces are all of that surface.
    public struct SurfaceGrid
    {
        public int  first;
        public int  countA;
        public int  countB;
        public bool closedA;    // the last row is next to the first
        public bool closedB;    // the last column is next to the first
        public bool meetA;      // all the rows meet at one point (the pieces of a torus without a hole): each is next to all
        public bool meetB;      // all the columns meet at one point
        public uint bit;        // the smoothing group it is smoothed with; next to each other, as the next one(s) up

        public readonly int Count => countA * countB;
        public readonly int this[int a, int b] => first + a * countB + b;
    }

    // Reads and writes a part's smoothing from and into its surfaces' smoothing groups, which are the only place it is
    // stored. As in 3ds Max, two faces are smoothed together where they share a smoothing group (a bit)
    public static class SurfaceSmoothing
    {
        // Faces next to each other along A are smoothed together
        public static Smoothing AlongA(ChiselSurface[] surfaces, in SurfaceGrid grid) { return Along(surfaces, in grid, alongA: true); }

        // Faces next to each other along B are smoothed together
        public static Smoothing AlongB(ChiselSurface[] surfaces, in SurfaceGrid grid) { return Along(surfaces, in grid, alongA: false); }

        // Both one way: what all the parts are, Mixed where they differ
        public static Smoothing Combine(Smoothing a, Smoothing b) { return a == b ? a : Smoothing.Mixed; }

        static Smoothing Along(ChiselSurface[] surfaces, in SurfaceGrid grid, bool alongA)
        {
            if (!Fits(surfaces, in grid))
                return Smoothing.Mixed;
            var count  = alongA ? grid.countA : grid.countB;
            var other  = alongA ? grid.countB : grid.countA;
            var closed = alongA ? grid.closedA : grid.closedB;
            var meet   = alongA ? grid.meetA : grid.meetB;
            int smoothed = 0, unsmoothed = 0;
            if (count == 1)
            {
                // one surface along it: its faces share all of its smoothing groups, or have none
                for (int o = 0; o < other; o++)
                {
                    var group = surfaces[alongA ? grid[0, o] : grid[o, 0]].surfaceDetails.smoothingGroup;
                    if (group != 0) smoothed++; else unsmoothed++;
                }
            } else
            {
                // next to each other; where they all meet, every two of them are
                var pairs = closed && count > 2 ? count : count - 1;
                for (int o = 0; o < other; o++)
                {
                    for (int i = 0; i < (meet ? count : pairs); i++)
                    {
                        for (int j = i + 1; j < (meet ? count : i + 2); j++)
                        {
                            var next   = j % count;
                            var group0 = (uint)surfaces[alongA ? grid[i, o]    : grid[o, i]].surfaceDetails.smoothingGroup;
                            var group1 = (uint)surfaces[alongA ? grid[next, o] : grid[o, next]].surfaceDetails.smoothingGroup;
                            if ((group0 & group1) != 0) smoothed++; else unsmoothed++;
                        }
                    }
                }
            }
            if (unsmoothed == 0) return Smoothing.Smoothed;
            if (smoothed == 0)   return Smoothing.Unsmoothed;
            return Smoothing.Mixed;
        }

        // Smoothed along A or not, and along B or not. Smoothed one way only, the surfaces next to each other the other way
        // get different smoothing groups: the bit and the next one up, and on a ring of an odd number one more
        public static void Write(ChiselSurface[] surfaces, in SurfaceGrid grid, bool alongA, bool alongB)
        {
            if (!Fits(surfaces, in grid))
                throw new ArgumentException("The surfaces are not all there", nameof(surfaces));
            for (int a = 0; a < grid.countA; a++)
            {
                for (int b = 0; b < grid.countB; b++)
                {
                    uint group;
                    if (alongA && alongB)   group = grid.bit;
                    else if (alongA)        group = grid.bit << Apart(b, grid.countB, grid.closedB, grid.meetB, grid.bit);
                    else if (alongB)        group = grid.bit << Apart(a, grid.countA, grid.closedA, grid.meetA, grid.bit);
                    else                    group = 0;
                    surfaces[grid[a, b]].surfaceDetails.smoothingGroup = group;
                }
            }
        }

        // Which smoothing group, counted up from the bit, the i-th of a row has, so it shares none with the ones next to it:
        // alternating, or where they all meet one of its own. More than the bits left can keep apart, only the ones next
        // to each other are kept apart
        static int Apart(int i, int count, bool closed, bool meet, uint bit)
        {
            if (!meet)
            {
                if (closed && count > 1 && (count & 1) == 1 && i == count - 1)
                    return 2;
                return i & 1;
            }
            var left = 32 - math.tzcnt(bit);
            if (count <= left)
                return i;
            var apart = i % left;
            if (closed && i == count - 1 && apart == 0)
                apart = 1;
            return apart;
        }

        static bool Fits(ChiselSurface[] surfaces, in SurfaceGrid grid)
        {
            if (surfaces == null || grid.first < 0 || grid.countA < 1 || grid.countB < 1 || grid.bit == 0)
                return false;
            if (grid.first + grid.Count > surfaces.Length)
                return false;
            for (int i = grid.first; i < grid.first + grid.Count; i++)
            {
                if (surfaces[i] == null)
                    return false;
            }
            return true;
        }

        // The setter's value as smoothed or not; Mixed can't be set, it is what hand-set smoothing groups are read as
        public static bool IsSmoothed(Smoothing value)
        {
            if (value == Smoothing.Mixed)
                throw new ArgumentException("Mixed is read, not set: set Smoothed or Unsmoothed", nameof(value));
            return value == Smoothing.Smoothed;
        }
    }
}
