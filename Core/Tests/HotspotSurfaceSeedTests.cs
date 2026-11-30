using NUnit.Framework;

namespace Chisel.Core.Tests
{
    // Tile matching is seeded with a surface's seed hashed with its number: a surface whose number changes gets a seed
    // that matches the same
    [TestFixture]
    public class HotspotSurfaceSeedTests
    {
        [Test]
        public void AMovedSeed_MatchesAsItDidUnderItsOldNumber()
        {
            var random = new System.Random(7);
            for (int i = 0; i < 1000; i++)
            {
                var seed = (uint)random.Next() ^ ((uint)random.Next() << 16);
                var from = random.Next(0, 64);
                var to   = random.Next(0, 64);

                var moved = HotspotSurface.SeedMovedTo(seed, from, to);

                Assert.That(HotspotSurface.MatchSeed(moved, to), Is.EqualTo(HotspotSurface.MatchSeed(seed, from)), $"seed {seed} from {from} to {to}");
            }
        }

        [Test]
        public void ASeedNotMoved_StaysTheSame()
        {
            Assert.That(HotspotSurface.SeedMovedTo(12345u, 3, 3), Is.EqualTo(12345u));
        }
    }
}
