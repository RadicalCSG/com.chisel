using System;
using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // A part's smoothing, read from and written into its surfaces' smoothing groups: faces next to each other are smoothed
    // together where they share a bit
    [TestFixture]
    public class SurfaceSmoothingTests
    {
        static ChiselSurface[] Surfaces(int count)
        {
            var surfaces = new ChiselSurface[count];
            for (int i = 0; i < count; i++)
                surfaces[i] = ChiselSurface.Create(null);
            return surfaces;
        }

        // pieces along A, sides along B, after two surfaces that aren't in it
        static SurfaceGrid Grid(int countA, bool closedA, int countB, bool closedB)
        {
            return new SurfaceGrid { first = 2, countA = countA, closedA = closedA, countB = countB, closedB = closedB, bit = 1 };
        }

        static uint Group(ChiselSurface[] surfaces, in SurfaceGrid grid, int a, int b) => surfaces[grid[a, b]].surfaceDetails.smoothingGroup;

        [TestCase(true,  true)]
        [TestCase(true,  false)]
        [TestCase(false, true)]
        [TestCase(false, false)]
        public void Written_IsReadBack(bool alongA, bool alongB)
        {
            foreach (var (countA, closedA) in new[] { (4, true), (5, true), (5, false), (2, true) })
            {
                var grid     = Grid(countA, closedA, 3, closedB: true);
                var surfaces = Surfaces(2 + grid.Count);
                SurfaceSmoothing.Write(surfaces, grid, alongA, alongB);
                var expectedA = alongA ? Smoothing.Smoothed : Smoothing.Unsmoothed;
                var expectedB = alongB ? Smoothing.Smoothed : Smoothing.Unsmoothed;
                Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(expectedA), $"along A, {countA} closed {closedA}");
                Assert.That(SurfaceSmoothing.AlongB(surfaces, grid), Is.EqualTo(expectedB), $"along B, {countA} closed {closedA}");
                Assert.That((uint)surfaces[0].surfaceDetails.smoothingGroup, Is.Zero, "a surface before it isn't touched");
                Assert.That((uint)surfaces[1].surfaceDetails.smoothingGroup, Is.Zero, "a surface before it isn't touched");
            }
        }

        // smoothed one way only, all the faces still have a smoothing group, and no two that aren't next to each other the
        // smoothed way share one: not even the last and the first of an odd ring
        [Test]
        public void SmoothedOneWay_OnAnOddRing_TheLastSharesNothingWithTheFirst()
        {
            var grid     = Grid(5, closedA: true, 3, closedB: true);
            var surfaces = Surfaces(2 + grid.Count);
            SurfaceSmoothing.Write(surfaces, grid, alongA: false, alongB: true);
            for (int a = 0; a < 5; a++)
            {
                var next = (a + 1) % 5;
                for (int b = 0; b < 3; b++)
                {
                    Assert.That(Group(surfaces, grid, a, b), Is.Not.Zero);
                    Assert.That(Group(surfaces, grid, a, b) & Group(surfaces, grid, next, b), Is.Zero, $"{a} and {next}, side {b}");
                    // the faces that only meet at a corner
                    Assert.That(Group(surfaces, grid, a, b) & Group(surfaces, grid, next, (b + 1) % 3), Is.Zero, $"{a} and {next}, at a corner");
                }
            }
        }

        // rows that all meet at one point (as the pieces of a torus without a hole do) are each next to all the others:
        // unsmoothed, no two share a smoothing group, and alternating ones that smooth some of them there are mixed
        [TestCase(5)]
        [TestCase(8)]
        [TestCase(40)]
        public void RowsThatAllMeet_Unsmoothed_ShareNoSmoothingGroup(int rows)
        {
            var grid     = Grid(rows, closedA: true, 3, closedB: true);
            grid.meetA   = true;
            var surfaces = Surfaces(2 + grid.Count);
            SurfaceSmoothing.Write(surfaces, grid, alongA: false, alongB: true);
            Assert.That(SurfaceSmoothing.AlongB(surfaces, grid), Is.EqualTo(Smoothing.Smoothed));
            for (int a = 0; a < rows; a++)
            {
                var next = (a + 1) % rows;
                for (int b = 0; b < 3; b++)
                    Assert.That(Group(surfaces, grid, a, b) & Group(surfaces, grid, next, b), Is.Zero, $"{a} and {next}, next to each other");
            }
            // more than the 32 bits can keep apart: next to each other they still share none, the others some
            if (rows > 31)
                return;
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Unsmoothed));
            for (int a = 0; a < rows; a++)
                for (int o = a + 1; o < rows; o++)
                    Assert.That(Group(surfaces, grid, a, 0) & Group(surfaces, grid, o, 0), Is.Zero, $"{a} and {o}");

            var alternating = grid;
            alternating.meetA = false;
            SurfaceSmoothing.Write(surfaces, alternating, alongA: false, alongB: true);
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Mixed), "rows two apart share one where they all meet");
        }

        // one surface along a way is smoothed that way when it has a smoothing group
        [Test]
        public void OneSurfaceAlongAWay_IsSmoothedThatWay_ByHavingASmoothingGroup()
        {
            var grid     = Grid(1, closedA: true, 4, closedB: true);
            var surfaces = Surfaces(2 + grid.Count);
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Unsmoothed));
            SurfaceSmoothing.Write(surfaces, grid, alongA: true, alongB: false);
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Smoothed));
            Assert.That(SurfaceSmoothing.AlongB(surfaces, grid), Is.EqualTo(Smoothing.Unsmoothed));
        }

        // smoothing groups set by hand that smooth some faces next to each other, and not others, are mixed
        [Test]
        public void SetByHand_SomeSmoothedSomeNot_IsMixed()
        {
            var grid     = Grid(4, closedA: true, 3, closedB: true);
            var surfaces = Surfaces(2 + grid.Count);
            SurfaceSmoothing.Write(surfaces, grid, alongA: true, alongB: true);
            surfaces[grid[2, 1]].surfaceDetails.smoothingGroup = 1 << 5;
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Mixed));
            Assert.That(SurfaceSmoothing.AlongB(surfaces, grid), Is.EqualTo(Smoothing.Mixed));

            // sharing another bit as well is still smoothed
            SurfaceSmoothing.Write(surfaces, grid, alongA: true, alongB: true);
            surfaces[grid[2, 1]].surfaceDetails.smoothingGroup |= 1 << 5;
            Assert.That(SurfaceSmoothing.AlongA(surfaces, grid), Is.EqualTo(Smoothing.Smoothed));
        }

        [Test]
        public void Combined_IsMixedWhereTheyDiffer()
        {
            Assert.That(SurfaceSmoothing.Combine(Smoothing.Smoothed,   Smoothing.Smoothed),   Is.EqualTo(Smoothing.Smoothed));
            Assert.That(SurfaceSmoothing.Combine(Smoothing.Unsmoothed, Smoothing.Unsmoothed), Is.EqualTo(Smoothing.Unsmoothed));
            Assert.That(SurfaceSmoothing.Combine(Smoothing.Smoothed,   Smoothing.Unsmoothed), Is.EqualTo(Smoothing.Mixed));
        }

        // mixed is what is read, it can't be set; nor can surfaces that aren't all there be written
        [Test]
        public void MixedOrMissingSurfaces_AreNotWritten()
        {
            Assert.Throws<ArgumentException>(() => SurfaceSmoothing.IsSmoothed(Smoothing.Mixed));
            var grid = Grid(4, closedA: true, 3, closedB: true);
            Assert.Throws<ArgumentException>(() => SurfaceSmoothing.Write(Surfaces(5), grid, true, true));
            Assert.That(SurfaceSmoothing.AlongA(Surfaces(5), grid), Is.EqualTo(Smoothing.Mixed));
        }
    }
}
