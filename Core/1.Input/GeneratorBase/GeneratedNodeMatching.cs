using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    /// <summary>
    /// Which brushes of a generator built again are the same as brushes it had, by key (the hash of each brush's mesh):
    /// pairs in the order of both, so the brushes kept stay in build order with the ones put in or taken out between them
    /// </summary>
    internal static class GeneratedNodeMatching
    {
        /// <summary>
        /// The pairs (index in before, index in after) of equal keys, both increasing: the equal keys both start and end
        /// with, and between those the keys that are there once in each, as many as keep their order, each with the
        /// equal keys next to it. Not the most pairs there can be (a longest common subsequence), but in linearithmic time
        /// and linear memory, and the most when the keys are unique.
        /// </summary>
        public static void Match(in NativeArray<int> before, in NativeArray<int> after, NativeList<int2> matches)
        {
            matches.Clear();
            int beforeCount = before.Length, afterCount = after.Length;
            var start = 0;
            while (start < beforeCount && start < afterCount && before[start] == after[start])
            {
                matches.Add(new int2(start, start));
                start++;
            }
            var end = 0;
            while (end < beforeCount - start && end < afterCount - start &&
                   before[beforeCount - 1 - end] == after[afterCount - 1 - end])
                end++;

            int beforeEnd = beforeCount - end, afterEnd = afterCount - end;
            if (start < beforeEnd && start < afterEnd)
                MatchBetween(in before, in after, start, beforeEnd, afterEnd, matches);

            for (int e = end; e > 0; e--)
                matches.Add(new int2(beforeCount - e, afterCount - e));
        }

        // the pairs from start up to beforeEnd and afterEnd
        static void MatchBetween(in NativeArray<int> before, in NativeArray<int> after, int start, int beforeEnd, int afterEnd, NativeList<int2> matches)
        {
            // for each key, where it is, or -1 when it is there more than once
            NativeHashMap<int, int> beforeOnce;
            using var _beforeOnce = beforeOnce = new NativeHashMap<int, int>(beforeEnd - start, Allocator.Temp);
            NativeHashMap<int, int> afterOnce;
            using var _afterOnce = afterOnce = new NativeHashMap<int, int>(afterEnd - start, Allocator.Temp);
            for (int b = start; b < beforeEnd; b++)
            {
                if (!beforeOnce.TryAdd(before[b], b))
                    beforeOnce[before[b]] = -1;
            }
            for (int a = start; a < afterEnd; a++)
            {
                if (!afterOnce.TryAdd(after[a], a))
                    afterOnce[after[a]] = -1;
            }

            // the keys there once in each, in the order of after
            NativeList<int2> pairs;
            using var _pairs = pairs = new NativeList<int2>(math.min(beforeEnd, afterEnd) - start, Allocator.Temp);
            for (int a = start; a < afterEnd; a++)
            {
                if (afterOnce[after[a]] == a && beforeOnce.TryGetValue(after[a], out var b) && b >= 0)
                    pairs.Add(new int2(b, a));
            }

            // the most of them in the order of before too (patience sorting): for each length, the pair ending the
            // pairs of that length in order that ends lowest in before, and for each pair the one before it
            NativeList<int> ends;
            using var _ends = ends = new NativeList<int>(pairs.Length, Allocator.Temp);
            NativeArray<int> previous;
            using var _previous = previous = new NativeArray<int>(pairs.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int p = 0; p < pairs.Length; p++)
            {
                int low = 0, high = ends.Length;
                while (low < high)
                {
                    var middle = (low + high) >> 1;
                    if (pairs[ends[middle]].x < pairs[p].x) low = middle + 1;
                    else                                    high = middle;
                }
                previous[p] = low > 0 ? ends[low - 1] : -1;
                if (low == ends.Length) ends.Add(p);
                else                    ends[low] = p;
            }
            NativeArray<int2> chain;
            using var _chain = chain = new NativeArray<int2>(ends.Length, Allocator.Temp, NativeArrayOptions.UninitializedMemory);
            for (int p = ends.Length > 0 ? ends[ends.Length - 1] : -1, k = ends.Length - 1; p >= 0; p = previous[p], k--)
                chain[k] = pairs[p];

            // each with the equal keys after the one before it and before itself
            var last = new int2(start - 1, start - 1);
            for (int k = 0; k <= chain.Length; k++)
            {
                var next = k < chain.Length ? chain[k] : new int2(beforeEnd, afterEnd);
                while (last.x + 1 < next.x && last.y + 1 < next.y && before[last.x + 1] == after[last.y + 1])
                {
                    last += 1;
                    matches.Add(last);
                }
                var back = 0;
                while (next.x - back - 1 > last.x && next.y - back - 1 > last.y && before[next.x - back - 1] == after[next.y - back - 1])
                    back++;
                for (int e = back; e > 0; e--)
                    matches.Add(next - e);
                if (k < chain.Length)
                    matches.Add(next);
                last = next;
            }
        }
    }
}
