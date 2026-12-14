using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    [TestFixture]
    public sealed class GeneratedNodeMatchingTests
    {
        static List<int2> Match(int[] before, int[] after)
        {
            using var beforeKeys = new NativeArray<int>(before, Allocator.Temp);
            using var afterKeys  = new NativeArray<int>(after, Allocator.Temp);
            using var matches    = new NativeList<int2>(Allocator.Temp);
            GeneratedNodeMatching.Match(in beforeKeys, in afterKeys, matches);
            var result = new List<int2>(matches.Length);
            for (int m = 0; m < matches.Length; m++)
                result.Add(matches[m]);

            // pairs of equal keys, in the order of both
            for (int m = 0; m < result.Count; m++)
            {
                Assert.That(before[result[m].x], Is.EqualTo(after[result[m].y]), $"keys of pair {m}");
                if (m > 0)
                    Assert.That(result[m] > result[m - 1], Is.EqualTo(new bool2(true, true)), $"pair {m} after the one before it");
            }
            return result;
        }

        // the most pairs there can be
        static int LongestInBoth(int[] before, int[] after)
        {
            var lengths = new int[before.Length + 1, after.Length + 1];
            for (int b = 1; b <= before.Length; b++)
                for (int a = 1; a <= after.Length; a++)
                    lengths[b, a] = before[b - 1] == after[a - 1] ? lengths[b - 1, a - 1] + 1 : math.max(lengths[b - 1, a], lengths[b, a - 1]);
            return lengths[before.Length, after.Length];
        }

        [Test]
        public void TheSameKeys_AreAllPaired()
        {
            Assert.That(Match(new[] { 5, 3, 3, 9 }, new[] { 5, 3, 3, 9 }), Is.EqualTo(new[] { new int2(0, 0), new int2(1, 1), new int2(2, 2), new int2(3, 3) }));
        }

        [Test]
        public void KeysPutInOrTakenOut_InTheMiddle_LeaveTheOthersPaired()
        {
            Assert.That(Match(new[] { 1, 2, 3, 4 }, new[] { 1, 2, 7, 8, 3, 4 }), Is.EqualTo(new[] { new int2(0, 0), new int2(1, 1), new int2(2, 4), new int2(3, 5) }));
            Assert.That(Match(new[] { 1, 2, 7, 8, 3, 4 }, new[] { 1, 2, 3, 4 }), Is.EqualTo(new[] { new int2(0, 0), new int2(1, 1), new int2(4, 2), new int2(5, 3) }));
        }

        // keys changed in two places, with keys that are there more than once next to the unchanged ones between them
        [Test]
        public void KeysChangedInTwoPlaces_LeaveTheKeysBetweenPaired()
        {
            var before = new[] { 1, 2, 3, 6, 6, 4, 5, 6, 7, 8 };
            var after  = new[] { 1, 9, 3, 6, 6, 4, 5, 10, 11, 7, 8 };
            Assert.That(Match(before, after), Is.EqualTo(new[] { new int2(0, 0), new int2(2, 2), new int2(3, 3), new int2(4, 4), new int2(5, 5), new int2(6, 6), new int2(8, 9), new int2(9, 10) }));
        }

        [Test]
        public void NothingTheSame_OrNothing_PairsNothing()
        {
            Assert.That(Match(new[] { 1, 2, 3 }, new[] { 4, 5 }), Is.Empty);
            Assert.That(Match(new int[0], new[] { 4, 5 }), Is.Empty);
            Assert.That(Match(new[] { 1, 2 }, new int[0]), Is.Empty);
            Assert.That(Match(new[] { 1, 2, 3 }, new[] { 3, 2, 1 }), Has.Count.EqualTo(1), "only one in the order of both");
        }

        // with each key there once, as many pairs as there can be, wherever the keys are put in, taken out or moved
        [Test]
        public void UniqueKeys_AreAllPairedThatCanBe([Values(1, 2, 3, 4, 5, 6, 7, 8)] int seed)
        {
            var random = new Unity.Mathematics.Random((uint)seed);
            for (int round = 0; round < 50; round++)
            {
                var before = new List<int>();
                for (int k = 0; k < 40; k++)
                    before.Add(k);
                var after = new List<int>(before);
                var next = 100;
                for (int change = random.NextInt(1, 8); change > 0; change--)
                {
                    var at = random.NextInt(0, after.Count + 1);
                    switch (random.NextInt(3))
                    {
                        case 0: after.Insert(at, next++); break;
                        case 1: if (at < after.Count) after.RemoveAt(at); break;
                        case 2: if (at < after.Count) { var key = after[at]; after.RemoveAt(at); after.Insert(random.NextInt(0, after.Count + 1), key); } break;
                    }
                }
                Assert.That(Match(before.ToArray(), after.ToArray()), Has.Count.EqualTo(LongestInBoth(before.ToArray(), after.ToArray())), $"round {round}");
            }
        }
    }
}
