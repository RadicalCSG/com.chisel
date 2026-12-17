using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public class FindDecalAffectedBrushesJobTests
    {
        static MinMaxAABB RandomBounds(ref Random random, float space, float size)
        {
            var min = random.NextFloat3(0, space);
            return new MinMaxAABB { Min = min, Max = min + random.NextFloat3(0.1f, size) };
        }

        // Every brush some changed decal reaches, once, and no other; without the ones already listed
        [Test]
        public void FindsTheBrushes_ChangedDecalsReach([Values(1, 2, 50, 400)] int decals, [Values(1u, 2u, 3u)] uint seed)
        {
            const int kBrushes = 200;
            var random = new Random(seed * 31 + (uint)decals);
            using var changed  = new NativeArray<MinMaxAABB>(decals, Allocator.TempJob);
            using var bounds   = new NativeList<MinMaxAABB>(Allocator.TempJob);
            using var all      = new NativeList<IndexOrder>(Allocator.TempJob);
            using var rebuild  = new NativeList<IndexOrder>(Allocator.TempJob);
            using var surfaces = new NativeList<IndexOrder>(Allocator.TempJob);
            var changedBounds = changed;
            for (int d = 0; d < decals; d++)
                // a few large ones among the small
                changedBounds[d] = RandomBounds(ref random, 40, d % 25 == 7 ? 20 : 2);
            var expected = new List<int>();
            for (int b = 0; b < kBrushes; b++)
            {
                var brush = b % 20 == 3 ? MinMaxAABB.Empty : RandomBounds(ref random, 40, 3);
                bounds.Add(brush);
                all.Add(new IndexOrder { nodeOrder = b });
                if (b % 10 == 1) rebuild.Add(all[b]);
                if (b % 10 == 2) surfaces.Add(all[b]);
                var reached = b % 10 == 2;
                for (int d = 0; d < decals && b % 10 != 1 && b % 20 != 3; d++)
                    reached |= math.all(brush.Max >= changed[d].Min) && math.all(brush.Min <= changed[d].Max);
                if (reached)
                    expected.Add(b);
            }
            new FindDecalAffectedBrushesJob
            {
                changedDecalBounds          = changed,
                brushTreeSpaceBoundCache    = bounds,
                allTreeBrushIndexOrders     = all,
                rebuildTreeBrushIndexOrders = rebuild,
                brushCount                  = kBrushes,
                surfaceOnlyBrushIndexOrders = surfaces
            }.Run();
            var found = new List<int>();
            foreach (var brush in surfaces)
                found.Add(brush.nodeOrder);
            found.Sort();
            Assert.That(found, Is.EqualTo(expected));
        }
    }
}
