using Unity.Burst;
using Unity.Collections;
using Unity.Jobs;
using Unity.Mathematics;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;

namespace Chisel.Core
{
    // The brushes a changed decal reached or reaches, added to the ones that only have their surfaces made again: decals
    // change what is drawn on surfaces, not the CSG
    [BurstCompile(CompileSynchronously = true)]
    struct FindDecalAffectedBrushesJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeArray<MinMaxAABB>  changedDecalBounds;
        [NoAlias, ReadOnly] public NativeList<MinMaxAABB>   brushTreeSpaceBoundCache;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>   allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>   rebuildTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public int                      brushCount;

        // Read/Write
        [NoAlias] public NativeList<IndexOrder>             surfaceOnlyBrushIndexOrders;

        public void Execute()
        {
            if (changedDecalBounds.Length == 0 ||
                rebuildTreeBrushIndexOrders.Length >= brushCount)
                return;

            // the brushes that are made again anyway
            using var listed = new NativeBitArray(brushCount, Allocator.Temp, NativeArrayOptions.ClearMemory);
            SetListed(listed, rebuildTreeBrushIndexOrders);
            SetListed(listed, surfaceOnlyBrushIndexOrders);

            if (surfaceOnlyBrushIndexOrders.Capacity < brushCount)
                surfaceOnlyBrushIndexOrders.Capacity = brushCount;

            // sorted, so a brush is only compared with the changed decals near it: all of a map's decals can change at once
            NativeList<BrushBoundsSweepEntry> changed;
            using var _changed = changed = new NativeList<BrushBoundsSweepEntry>(changedDecalBounds.Length, Allocator.Temp);
            SortChanged(changed);

            var boundsCount = math.min(brushCount, brushTreeSpaceBoundCache.Length);
            for (int nodeOrder = 0; nodeOrder < boundsCount; nodeOrder++)
            {
                if (listed.IsSet(nodeOrder))
                    continue;

                // A brush that has no bounds yet is new, and rebuilt anyway
                var brushBounds = brushTreeSpaceBoundCache[nodeOrder];
                if (math.any(brushBounds.Min > brushBounds.Max))
                    continue;

                if (!BrushBoundsSweep.FindRange(ref changed, in brushBounds, 0, out var first, out var last))
                    continue;
                for (int d = first; d <= last; d++)
                {
                    var decalBounds = changed[d].bounds;
                    if (math.any(brushBounds.Max < decalBounds.Min) ||
                        math.any(brushBounds.Min > decalBounds.Max))
                        continue;

                    surfaceOnlyBrushIndexOrders.AddNoResize(allTreeBrushIndexOrders[nodeOrder]);
                    break;
                }
            }
        }

        void SortChanged(NativeList<BrushBoundsSweepEntry> changed)
        {
            using var order  = new NativeList<IndexOrder>(changedDecalBounds.Length, Allocator.Temp);
            using var bounds = new NativeList<MinMaxAABB>(changedDecalBounds.Length, Allocator.Temp);
            bounds.AddRange(changedDecalBounds);
            for (int d = 0; d < changedDecalBounds.Length; d++)
                order.Add(new IndexOrder { nodeOrder = d });
            BrushBoundsSweep.Build(order, bounds, changed);
        }

        void SetListed(NativeBitArray listed, NativeList<IndexOrder> brushes)
        {
            for (int i = 0; i < brushes.Length; i++)
            {
                var nodeOrder = brushes[i].nodeOrder;
                if (nodeOrder >= 0 && nodeOrder < brushCount)
                    listed.Set(nodeOrder, true);
            }
        }
    }
}
