using System;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Jobs;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;

namespace Chisel.Core
{
    [BurstCompile(CompileSynchronously = true)]
    struct GatherBrushIntersectionPairsJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<UnsafeList<BrushIntersectWith>> brushBrushIntersections;

        // Write
        [NoAlias, WriteOnly] public NativeArray<int2>       brushIntersectionsWithRange;

        // Read / Write
        [NoAlias] public NativeList<BrushIntersectWith>     brushIntersectionsWith;


        struct BrusPairListComparer : System.Collections.Generic.IComparer<BrushPair>
        {
            public readonly int Compare(BrushPair x, BrushPair y)
            {
                var orderX = x.brushNodeOrder0;
                var orderY = y.brushNodeOrder0;
                var diff = orderX.CompareTo(orderY);
                if (diff != 0)
                    return diff;

                orderX = x.brushNodeOrder1;
                orderY = y.brushNodeOrder1;
                diff = orderX.CompareTo(orderY);
                if (diff != 0)
                    return diff;

                return ((int)x.type).CompareTo((int)y.type);
            }
        }


        public void Execute()
        {
            var minCount = brushBrushIntersections.Length * 16;

            NativeList<BrushPair> intersections;
			using var _intersections = intersections = new NativeList<BrushPair> (minCount, Allocator.Temp);
			//NativeCollectionHelpers.EnsureCapacityAndClear(ref intersections, minCount);
            for (int i = 0; i < brushBrushIntersections.Length; i++)
            {
                if (!brushBrushIntersections[i].IsCreated)
                    continue;
                var subArray = brushBrushIntersections[i];
                for (int j = 0; j < subArray.Length; j++)
                {
                    var intersectWith = subArray[j];
                    var pair = new BrushPair
                    {
                        brushNodeOrder0 = i,
                        brushNodeOrder1 = intersectWith.brushNodeOrder1,
                        type = intersectWith.type
                    };
                    intersections.Add(pair);
                    pair.Flip();
                    intersections.Add(pair);
                }
            }
            brushIntersectionsWith.Clear();
            if (intersections.Length == 0)
                return;

            if (brushIntersectionsWith.Capacity < intersections.Length)
                brushIntersectionsWith.Capacity = intersections.Length;

            intersections.Sort(new BrusPairListComparer());

            // a pair is found from each brush that searched it (a brush that changed and the brush it touches that
            // didn't, or two brushes that didn't): it is kept once, as building every brush gives it
            int previousOrder = -1;
            int2 range = default;
            for (int i = 0; i < intersections.Length; i++)
            {
                var currentPair = intersections[i];
                if (i > 0)
                {
                    var previousPair = intersections[i - 1];
                    if (previousPair.brushNodeOrder0 == currentPair.brushNodeOrder0 &&
                        previousPair.brushNodeOrder1 == currentPair.brushNodeOrder1 &&
                        previousPair.type            == currentPair.type)
                        continue;
                }
                if (currentPair.brushNodeOrder0 != previousOrder)
                {
                    if (previousOrder >= 0)
                        brushIntersectionsWithRange[previousOrder] = range;
                    previousOrder = currentPair.brushNodeOrder0;
                    range = new int2(brushIntersectionsWith.Length, 0);
                }
                brushIntersectionsWith.AddNoResize(new BrushIntersectWith
                {
                    brushNodeOrder1 = currentPair.brushNodeOrder1,
                    type            = currentPair.type,
                });
                range.y++;
            }
            brushIntersectionsWithRange[previousOrder] = range;
        }
    }
}
