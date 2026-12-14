using System;
using System.Runtime.CompilerServices;
using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Jobs;
using Unity.Mathematics;
using Debug = UnityEngine.Debug;
using ReadOnlyAttribute = Unity.Collections.ReadOnlyAttribute;
using WriteOnlyAttribute = Unity.Collections.WriteOnlyAttribute;

namespace Chisel.Core
{
    [BurstCompile(CompileSynchronously = true)]
    struct FindAllBrushIntersectionPairsJob : IJobParallelForDefer
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                       allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<MinMaxAABB>                       brushTreeSpaceBounds;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                       rebuildTreeBrushIndexOrders;
        // Broad-phase over every brush in the tree (BuildBrushBoundsSweepJob): only brushes whose
        // bounds can overlap this brush's are tested, instead of all of them.
        [NoAlias, ReadOnly] public NativeList<BrushBoundsSweepEntry>            brushBoundsSweep;
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<ExactBrush>>   exactBrushCache;

        // Read (Re-alloc) / Write
        public Allocator allocator;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeArray<UnsafeList<BrushIntersectWith>>            brushBrushIntersections;

        // Write
        [NoAlias, WriteOnly] public NativeParallelHashSet<IndexOrder>.ParallelWriter brushesThatNeedIndirectUpdateHashMap;

        IntersectionType Intersect(int brush0NodeOrder, int brush1NodeOrder)
        {
            return IntersectionUtility.FindIntersectionExact(exactBrushCache[brush0NodeOrder], exactBrushCache[brush1NodeOrder]);
        }

        // Bounds contain the exact corners, so they are tested without a margin
        const double BoundsMargin = 0;

        // Per thread scratch memory
        //[NativeDisableContainerSafetyRestriction] NativeArray<float4>   transformedPlanes0;
        //[NativeDisableContainerSafetyRestriction] NativeArray<float4>   transformedPlanes1;
        //[NativeDisableContainerSafetyRestriction] NativeBitArray        foundBrushes;

        public void Execute(int index1)
        {
            var brush1IndexOrder = rebuildTreeBrushIndexOrders[index1];
            int brush1NodeOrder  = brush1IndexOrder.nodeOrder;
            var bounds1          = brushTreeSpaceBounds[brush1NodeOrder];

            var brush1Intersections = brushBrushIntersections[brush1NodeOrder];
            if (!brush1Intersections.IsCreated)
                brush1Intersections = new UnsafeList<BrushIntersectWith>(16, allocator);

            if (!BrushBoundsSweep.FindRange(ref brushBoundsSweep, in bounds1, BoundsMargin, out var first, out var last))
            {
                brushBrushIntersections[brush1NodeOrder] = brush1Intersections;
                return;
            }

            if (allTreeBrushIndexOrders.Length == rebuildTreeBrushIndexOrders.Length)
            {
                // Everything is being rebuilt: each pair is found once, from its lower-ordered brush.
                for (int i = first; i <= last; i++)
                {
                    var entry           = brushBoundsSweep[i];
                    int brush0NodeOrder = entry.nodeOrder;
                    if (brush0NodeOrder <= brush1NodeOrder)
                        continue;
                    if (!entry.bounds.Intersects(bounds1, BoundsMargin))
                        continue;
                    var result = Intersect(brush0NodeOrder, brush1NodeOrder);
                    if (result == IntersectionType.NoIntersection)
                        continue;
                    result = IntersectionUtility.Flip(result);
                    IntersectionUtility.StoreIntersection(ref brush1Intersections, allTreeBrushIndexOrders[brush0NodeOrder], result);
                }
                brushBrushIntersections[brush1NodeOrder] = brush1Intersections;
                return;
            }

            NativeBitArray foundBrushes;
			using var _foundBrushes = foundBrushes = new NativeBitArray(allTreeBrushIndexOrders.Length, Allocator.Temp);
			//NativeCollectionHelpers.EnsureMinimumSizeAndClear(ref foundBrushes, allTreeBrushIndexOrders.Length);

            for (int a = 0; a < rebuildTreeBrushIndexOrders.Length; a++)
                foundBrushes.Set(rebuildTreeBrushIndexOrders[a].nodeOrder, true);

            // Every brush appears exactly once in the sweep, so a candidate cannot be reported twice.
            for (int i = first; i <= last; i++)
            {
                var entry           = brushBoundsSweep[i];
                int brush0NodeOrder = entry.nodeOrder;
                if (brush0NodeOrder == brush1NodeOrder)
                    continue;
                var found = foundBrushes.IsSet(brush0NodeOrder);
                if (brush0NodeOrder < brush1NodeOrder && found)
                    continue;
                if (!entry.bounds.Intersects(bounds1, BoundsMargin))
                    continue;
                var result = Intersect(brush0NodeOrder, brush1NodeOrder);
                if (result == IntersectionType.NoIntersection)
                    continue;
                var brush0IndexOrder = allTreeBrushIndexOrders[brush0NodeOrder];
                if (!found)
                {
                    brushesThatNeedIndirectUpdateHashMap.Add(brush0IndexOrder);
                    result = IntersectionUtility.Flip(result);
                    IntersectionUtility.StoreIntersection(ref brush1Intersections, brush0IndexOrder, result);
                } else
                {
                    if (brush0NodeOrder > brush1NodeOrder)
                    {
                        result = IntersectionUtility.Flip(result);
                        IntersectionUtility.StoreIntersection(ref brush1Intersections, brush0IndexOrder, result);
                    }
                }
            }
            brushBrushIntersections[brush1NodeOrder] = brush1Intersections;
        }
    }


    [BurstCompile(CompileSynchronously = true)]
    struct FindUniqueIndirectBrushIntersectionsJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeParallelHashSet<IndexOrder> brushesThatNeedIndirectUpdateHashMap;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>            allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>            rebuildTreeBrushIndexOrders;

        // Read / Write
        [NoAlias] public NativeList<IndexOrder> brushesThatNeedIndirectUpdate;
        [NoAlias] public NativeArray<int>       stats;

        public void Execute()
        {
            // a brush that changed found its pairs itself (FindAllBrushIntersectionPairsJob), even when it touched or
            // touches another that changed: only the brushes that didn't change are searched again
            int count = allTreeBrushIndexOrders.Length;
            using var rebuilt = new NativeBitArray(math.max(1, count), Allocator.Temp);
            for (int r = 0; r < rebuildTreeBrushIndexOrders.Length; r++)
            {
                int nodeOrder = rebuildTreeBrushIndexOrders[r].nodeOrder;
                if (nodeOrder >= 0 && nodeOrder < count)
                    rebuilt.Set(nodeOrder, true);
            }
            using var keys = brushesThatNeedIndirectUpdateHashMap.ToNativeArray(Allocator.Temp);
            for (int k = 0; k < keys.Length; k++)
            {
                int nodeOrder = keys[k].nodeOrder;
                if (nodeOrder >= 0 && nodeOrder < count && rebuilt.IsSet(nodeOrder))
                    continue;
                brushesThatNeedIndirectUpdate.AddNoResize(keys[k]);
            }
            stats[(int)ExactCSGStat.IndirectBrushes] += brushesThatNeedIndirectUpdate.Length;
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct AddIndirectUpdatedBrushesToListAndSortJob : IJob
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   brushesThatNeedIndirectUpdate;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   rebuildTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   surfaceOnlyBrushIndexOrders;

        // Read/Write
        [NoAlias] public NativeList<BlobAssetReference<BasePolygonsBlob>>         basePolygonCache;
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>  brushRenderBufferCache;

        // Write
        [NoAlias, WriteOnly] public NativeList<IndexOrder>.ParallelWriter   allUpdateBrushIndexOrders;

        // Per thread scratch memory
        //[NativeDisableContainerSafetyRestriction] NativeList<IndexOrder>    requiredTemporaryBullShitByDOTS;
        //[NativeDisableContainerSafetyRestriction] NativeBitArray            foundBrushes;

        public void Execute()
        {
            NativeList<IndexOrder> requiredTemporaryBullShitByDOTS;
			using var _requiredTemporaryBullShitByDOTS = requiredTemporaryBullShitByDOTS = new NativeList<IndexOrder>(allTreeBrushIndexOrders.Length, Allocator.Temp);
			//NativeCollectionHelpers.EnsureCapacityAndClear(ref requiredTemporaryBullShitByDOTS, allTreeBrushIndexOrders.Length);

			NativeBitArray foundBrushes;
			using var _foundBrushes = foundBrushes = new NativeBitArray(allTreeBrushIndexOrders.Length, Allocator.Temp);
			//NativeCollectionHelpers.EnsureMinimumSizeAndClear(ref foundBrushes, allTreeBrushIndexOrders.Length);
            for (int i = 0; i < rebuildTreeBrushIndexOrders.Length; i++)
            {
                foundBrushes.Set(rebuildTreeBrushIndexOrders[i].nodeOrder, true);
                requiredTemporaryBullShitByDOTS.AddNoResize(rebuildTreeBrushIndexOrders[i]);
            }
            for (int i = 0; i < brushesThatNeedIndirectUpdate.Length; i++)
            {
                var indexOrder = brushesThatNeedIndirectUpdate[i];
                if (!foundBrushes.IsSet(indexOrder.nodeOrder))
                {
                    requiredTemporaryBullShitByDOTS.AddNoResize(indexOrder);
                    foundBrushes.Set(indexOrder.nodeOrder, true);
                }
            }
            // A brush that only maps its surfaces another way, and isn't built again for another reason, keeps what the
            // CSG made of it (its exact brush, tree space vertices and touching brushes); its surfaces are made again
            for (int i = 0; i < surfaceOnlyBrushIndexOrders.Length; i++)
            {
                var indexOrder = surfaceOnlyBrushIndexOrders[i];
                int nodeOrder  = indexOrder.nodeOrder;
                if (foundBrushes.IsSet(nodeOrder))
                    continue;
                if (nodeOrder < basePolygonCache.Length)
                {
                    var original = basePolygonCache[nodeOrder];
                    if (original.IsCreated) original.Dispose();
                    basePolygonCache[nodeOrder] = default;
                }
                if (nodeOrder < brushRenderBufferCache.Length)
                {
                    var original = brushRenderBufferCache[nodeOrder];
                    if (original.IsCreated) original.Dispose();
                    brushRenderBufferCache[nodeOrder] = default;
                }
                requiredTemporaryBullShitByDOTS.AddNoResize(indexOrder);
                foundBrushes.Set(nodeOrder, true);
            }
            requiredTemporaryBullShitByDOTS.Sort(new IntersectionUtility.IndexOrderComparer());
            allUpdateBrushIndexOrders.AddRangeNoResize(requiredTemporaryBullShitByDOTS);
        }
    }
    

    [BurstCompile(CompileSynchronously = true)]
    struct FindAllIndirectBrushIntersectionPairsJob : IJobParallelForDefer
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<MinMaxAABB>                   brushTreeSpaceBounds;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                   brushesThatNeedIndirectUpdate;
        [NoAlias, ReadOnly] public NativeList<BrushBoundsSweepEntry>        brushBoundsSweep;
        [NoAlias, ReadOnly] public NativeList<BlobAssetReference<ExactBrush>> exactBrushCache;

        // Read (Re-alloc) / Write
        public Allocator allocator;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeArray<UnsafeList<BrushIntersectWith>>        brushBrushIntersections;

        IntersectionType Intersect(int brush0NodeOrder, int brush1NodeOrder)
        {
            return IntersectionUtility.FindIntersectionExact(exactBrushCache[brush0NodeOrder], exactBrushCache[brush1NodeOrder]);
        }

        // Bounds contain the exact corners, so they are tested without a margin
        const double BoundsMargin = 0;

        // Per thread scratch memory
        //[NativeDisableContainerSafetyRestriction] NativeArray<float4>       transformedPlanes0;
        //[NativeDisableContainerSafetyRestriction] NativeArray<float4>       transformedPlanes1;

        public void Execute(int index1)
        {
            //for (int index1 = 0; index1 < brushesThatNeedIndirectUpdate.Length; index1++)
            {
                var brush1IndexOrder = brushesThatNeedIndirectUpdate[index1];
                int brush1NodeOrder  = brush1IndexOrder.nodeOrder;
                var bounds1          = brushTreeSpaceBounds[brush1NodeOrder];

                var brush1Intersections = brushBrushIntersections[brush1NodeOrder];
                if (!brush1Intersections.IsCreated)
                    brush1Intersections = new UnsafeList<BrushIntersectWith>(16, allocator);
                if (!BrushBoundsSweep.FindRange(ref brushBoundsSweep, in bounds1, BoundsMargin, out var first, out var last))
                {
                    brushBrushIntersections[brush1NodeOrder] = brush1Intersections;
                    return;
                }
                for (int i = first; i <= last; i++)
                {
                    var entry               = brushBoundsSweep[i];
                    int brush0NodeOrder     = entry.nodeOrder;
                    // Also skipping brushes that are being rebuilt themselves (foundBrushes) breaks iterative updates
                    if (brush0NodeOrder == brush1NodeOrder)
                        continue;
                    if (!entry.bounds.Intersects(bounds1, BoundsMargin))
                        continue;
                    var brush0IndexOrder    = allTreeBrushIndexOrders[brush0NodeOrder];
                    if (brush0NodeOrder > brush1NodeOrder)
                    {
                        var result = Intersect(brush0NodeOrder, brush1NodeOrder);
                        if (result == IntersectionType.NoIntersection)
                            continue;
                        result = IntersectionUtility.Flip(result);
                        IntersectionUtility.StoreIntersection(ref brush1Intersections, brush0IndexOrder, result);
                    } else
                    {
                        var result = Intersect(brush1NodeOrder, brush0NodeOrder);
                        if (result == IntersectionType.NoIntersection)
                            continue;
                        IntersectionUtility.StoreIntersection(ref brush1Intersections, brush0IndexOrder, result);
                    }
                }
                brushBrushIntersections[brush1NodeOrder] = brush1Intersections;
            }
            //*/
        }
    }


    [BurstCompile(CompileSynchronously = true)]
    struct InvalidateBrushCacheJob : IJobParallelForDefer
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                                   rebuildTreeBrushIndexOrders;

        // Read/Write
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BasePolygonsBlob>>             basePolygonCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>>   treeSpaceVerticesCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BrushesTouchedByBrush>>        brushesTouchedByBrushCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>      brushRenderBufferCache;

        // Write
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BasePolygonsBlob>>.ParallelWriter             basePolygonDisposeList;
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>>.ParallelWriter   treeSpaceVerticesDisposeList;
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<BrushesTouchedByBrush>>.ParallelWriter        brushesTouchedByBrushDisposeList;
        [NoAlias, WriteOnly] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>.ParallelWriter      brushRenderBufferDisposeList;

        public void Execute(int index)
        {
            var indexOrder = rebuildTreeBrushIndexOrders[index];
            int nodeOrder = indexOrder.nodeOrder;

            if (nodeOrder < 0 ||
                nodeOrder >= basePolygonCache.Length)
            {
                Debug.LogError($"nodeOrder ({nodeOrder}) out of bounds (0..{basePolygonCache.Length})");
                return;
            }

            // try
            {
                { 
                    var original = basePolygonCache[nodeOrder];
                    if (original != default && original.IsCreated)
                        basePolygonDisposeList.AddNoResize(original);
                    basePolygonCache[nodeOrder] = default;
                }
                {
                    var original = treeSpaceVerticesCache[nodeOrder];
                    if (original != default && original.IsCreated)
                        treeSpaceVerticesDisposeList.AddNoResize(original);
                    treeSpaceVerticesCache[nodeOrder] = default;
                }
                {
                    var original = brushesTouchedByBrushCache[nodeOrder];
                    if (original != default && original.IsCreated)
                        brushesTouchedByBrushDisposeList.AddNoResize(original);
                    brushesTouchedByBrushCache[nodeOrder] = default;
                }
                {
                    var original = brushRenderBufferCache[nodeOrder];
                    if (original != default && original.IsCreated)
                        brushRenderBufferDisposeList.AddNoResize(original);
                    brushRenderBufferCache[nodeOrder] = default;
                }

            }
            //catch { Debug.Log($"FAIL {indexOrder.nodeIndex}"); throw; }
        }
    }


    [BurstCompile(CompileSynchronously = true)]
    struct InvalidateIndirectBrushCacheJob : IJobParallelForDefer
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>                             brushesThatNeedIndirectUpdate;

        // Read Write
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BasePolygonsBlob>>             basePolygonCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BrushTreeSpaceVerticesBlob>>   treeSpaceVerticesCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BrushesTouchedByBrush>>        brushesTouchedByBrushCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<ChiselBrushRenderBuffer>>      brushRenderBufferCache;

        public void Execute(int index)
        {
            var indexOrder = brushesThatNeedIndirectUpdate[index];
            int nodeOrder = indexOrder.nodeOrder;

            if (nodeOrder < 0 ||
                nodeOrder >= basePolygonCache.Length)
            {
                UnityEngine.Debug.LogError($"nodeOrder out of bounds {nodeOrder} / {basePolygonCache.Length}");
                return;
            }

            // try
            {
                { 
                    var original = basePolygonCache[nodeOrder];
                    if (original != default && original.IsCreated) original.Dispose();
                    basePolygonCache[nodeOrder] = default;
                }
                {
                    var original = treeSpaceVerticesCache[nodeOrder];
                    if (original != default && original.IsCreated) original.Dispose();
                    treeSpaceVerticesCache[nodeOrder] = default;
                }
                {
                    var original = brushesTouchedByBrushCache[nodeOrder];
                    if (original != default && original.IsCreated) original.Dispose();
                    brushesTouchedByBrushCache[nodeOrder] = default;
                }
                {
                    var original = brushRenderBufferCache[nodeOrder];
                    if (original != default && original.IsCreated) original.Dispose();
                    brushRenderBufferCache[nodeOrder] = default;
                }

            }
            //catch { Debug.Log($"FAIL {indexOrder.nodeIndex}"); throw; }
        }
    }

    [BurstCompile(CompileSynchronously = true)]
    struct FixupBrushCacheIndicesJob : IJobParallelForDefer
    {
        // Read
        [NoAlias, ReadOnly] public NativeList<IndexOrder>   allTreeBrushIndexOrders;
        [NoAlias, ReadOnly] public NativeList<int>          nodeIDValueToNodeOrder;
        [NoAlias, ReadOnly] public NativeReference<int>     nodeIDValueToNodeOrderOffsetRef;

        // Read Write
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BasePolygonsBlob>>        basePolygonCache;
        [NativeDisableParallelForRestriction]
        [NoAlias] public NativeList<BlobAssetReference<BrushesTouchedByBrush>>   brushesTouchedByBrushCache;

        // The brush's current order, or false when it is no longer in the tree. The table only spans the ids of
        // the brushes that are, and is zero-filled in between, so check the range and confirm the slot.
        bool TryGetNodeOrder(CompactNodeID compactNodeID, int nodeIDValueToNodeOrderOffset, out int nodeOrder)
        {
            nodeOrder = -1;
            var offsetIDValue = compactNodeID.slotIndex.index - nodeIDValueToNodeOrderOffset;
            if (offsetIDValue < 0 || offsetIDValue >= nodeIDValueToNodeOrder.Length)
                return false;
            var order = nodeIDValueToNodeOrder[offsetIDValue];
            if (order < 0 || order >= allTreeBrushIndexOrders.Length || allTreeBrushIndexOrders[order].compactNodeID != compactNodeID)
                return false;
            nodeOrder = order;
            return true;
        }

        public void Execute(int index)
        {
            var nodeIDValueToNodeOrderOffset = nodeIDValueToNodeOrderOffsetRef.Value;
            var indexOrder  = allTreeBrushIndexOrders[index];
            int nodeOrder   = indexOrder.nodeOrder;

            if (nodeOrder >= basePolygonCache.Length)
            {
                Debug.LogError("nodeOrder >= basePolygonCache.Length");
            }

            {
                var item = basePolygonCache[nodeOrder];
                if (item.IsCreated)
                {
                    // Fix up node orders
                    ref var polygons = ref item.Value.polygons;
                    for (int p = 0; p < polygons.Length; p++)
                    {
                        ref var nodeIndexOrder = ref polygons[p].nodeIndexOrder;
                        if (TryGetNodeOrder(nodeIndexOrder.compactNodeID, nodeIDValueToNodeOrderOffset, out var polygonNodeOrder))
                            nodeIndexOrder.nodeOrder = polygonNodeOrder;
                    }
                    basePolygonCache[nodeOrder] = item;
                }
            }

			if (nodeOrder >= brushesTouchedByBrushCache.Length)
			{
				Debug.LogError("nodeOrder >= brushesTouchedByBrushCache.Length");
			}

			{
                var item = brushesTouchedByBrushCache[nodeOrder];
                if (item.IsCreated)
                { 
                    ref var brushesTouchedByBrush   = ref item.Value;
                    ref var brushIntersections      = ref brushesTouchedByBrush.brushIntersections;
                    var touchesRemovedBrush = false;
                    for (int b = 0; b < brushIntersections.Length; b++)
                    {
                        ref var brushIntersection = ref brushIntersections[b];
                        ref var nodeIndexOrder = ref brushIntersection.nodeIndexOrder;
                        if (!TryGetNodeOrder(nodeIndexOrder.compactNodeID, nodeIDValueToNodeOrderOffset, out var otherNodeOrder))
                        {
                            touchesRemovedBrush = true;
                            continue;
                        }
                        nodeIndexOrder.nodeOrder = otherNodeOrder;
                    }
                    // A cache that still lists a removed brush isn't sorted: CacheRemappingJob queued its brush for an
                    // indirect rebuild, which replaces this cache later in this update
                    for (int b0 = 0; !touchesRemovedBrush && b0 < brushIntersections.Length; b0++)
                    {
                        ref var brushIntersection0 = ref brushIntersections[b0];
                        ref var nodeIndexOrder0 = ref brushIntersection0.nodeIndexOrder;
                        for (int b1 = b0+1; b1 < brushIntersections.Length; b1++)
                        {
                            ref var brushIntersection1 = ref brushIntersections[b1];
                            ref var nodeIndexOrder1 = ref brushIntersection1.nodeIndexOrder;
                            // Swap whole entries: the type and the bottom-up range belong to the brush they were stored with
                            if (nodeIndexOrder0.nodeOrder > nodeIndexOrder1.nodeOrder)
                            {
								(brushIntersection1, brushIntersection0) = (brushIntersection0, brushIntersection1);
							}
						}
                    }
                    brushesTouchedByBrushCache[nodeOrder] = item;
                }
            }
        }
    }

    sealed class IntersectionUtility
    {
        public struct IndexOrderComparer : System.Collections.Generic.IComparer<IndexOrder>
        {
            public int Compare(IndexOrder x, IndexOrder y)
            {
                return x.nodeOrder.CompareTo(y.nodeOrder);
            }
        }

        // Brushes that only have a corner or a whole edge in common count as not intersecting: neither covers any of the
        // other's faces, and no line across a face gets a point there that the face's own corners don't give it
        public static IntersectionType FindIntersectionExact(BlobAssetReference<ExactBrush> brush0, BlobAssetReference<ExactBrush> brush1)
        {
            if (!brush0.IsCreated || !brush1.IsCreated)
                return IntersectionType.NoIntersection;
            ref var exact0 = ref brush0.Value;
            ref var exact1 = ref brush1.Value;
            if (exact0.cornerCount <= 0 || exact1.cornerCount <= 0)
                return IntersectionType.NoIntersection;
            var bounds0 = exact0.bounds;
            var bounds1 = exact1.bounds;
            if (!(bounds0.Min.x <= bounds1.Max.x && bounds1.Min.x <= bounds0.Max.x &&
                  bounds0.Min.y <= bounds1.Max.y && bounds1.Min.y <= bounds0.Max.y &&
                  bounds0.Min.z <= bounds1.Max.z && bounds1.Min.z <= bounds0.Max.z))
                return IntersectionType.NoIntersection;
            if (Separates(ref exact0, ref exact1) ||
                Separates(ref exact1, ref exact0))
                return IntersectionType.NoIntersection;
            return IntersectionType.Intersection;
        }

        // Whether the brush's planes show that it has nothing in common with the other, or only a corner or an edge of both,
        // decided exactly. What they have in common lies on every plane that has none of the other's corners inside it, so
        // it is the part of the other between the corners that lie on all of those.
        static bool Separates(ref ExactBrush brush, ref ExactBrush other)
        {
            const int kMostCorners = 64;
            ulong common = ~0ul;
            for (int p = 0; p < brush.planes.Length; p++)
            {
                var plane = brush.planes[p];
                // most planes have a corner well inside them, which is quicker to find than which lie exactly on it
                bool outside = true;
                for (int c = 0; c < other.corners.Length && outside; c++)
                    outside = !ExactPredicates.IsClearlyInside(plane, other.corners[c]);
                ulong on = 0;
                for (int c = 0; c < other.corners.Length && outside; c++)
                {
                    int side = ExactPredicates.Side(plane, other.corners[c]);
                    outside = side >= 0;
                    if (side == 0)
                        on |= c < kMostCorners ? 1ul << c : ~0ul;   // past those that fit it isn't known which
                }
                if (!outside)
                    continue;
                common &= on;
                if (common == 0)
                    return true;
            }
            int count = math.countbits(common);
            if (count > 2)
                return false;
            int first = math.tzcnt(common), last = kMostCorners - 1 - math.lzcnt(common);
            return HasCorner(ref brush, other.corners[first]) &&
                   (count == 1 || (HasCorner(ref brush, other.corners[last]) && HasEdge(ref brush, other.corners[first], other.corners[last])));
        }

        static bool HasCorner(ref ExactBrush brush, in ExactVertex point)
        {
            for (int c = 0; c < brush.corners.Length; c++)
            {
                if (ExactPredicates.SamePoint(brush.corners[c], point))
                    return true;
            }
            return false;
        }

        // Whether the line between two of the brush's corners is an edge, not across a face: two of its planes go through both
        static bool HasEdge(ref ExactBrush brush, in ExactVertex from, in ExactVertex to)
        {
            int found = -1;
            for (int p = 0; p < brush.planes.Length; p++)
            {
                if (ExactPredicates.Side(brush.planes[p], from) != 0 || ExactPredicates.Side(brush.planes[p], to) != 0)
                    continue;
                if (found >= 0 && ExactPredicates.SamePlane(brush.planes[p], brush.planes[found]) == 0)
                    return true;
                found = p;
            }
            return false;
        }

        public static IntersectionType Flip(IntersectionType type)
        {
            if (type == IntersectionType.AInsideB) type = IntersectionType.BInsideA;
            else if (type == IntersectionType.BInsideA) type = IntersectionType.AInsideB;
            return type;
        }

        public static void StoreIntersection([NoAlias] ref UnsafeList<BrushIntersectWith> intersections, IndexOrder brush1IndexOrder, IntersectionType result)
        {
            if (intersections.Capacity < intersections.Length + 1)
                intersections.SetCapacity((int)((intersections.Length + 1)*1.5f));
            if (result != IntersectionType.NoIntersection)
            {
                if (result == IntersectionType.Intersection)
                {
                    intersections.AddNoResize(new BrushIntersectWith { brushNodeOrder1 = brush1IndexOrder.nodeOrder, type = IntersectionType.Intersection });
                } else
                if (result == IntersectionType.AInsideB)
                {
                    intersections.AddNoResize(new BrushIntersectWith { brushNodeOrder1 = brush1IndexOrder.nodeOrder, type = IntersectionType.AInsideB });
                } else
                //if (intersectionType == IntersectionType.BInsideA)
                {
                    intersections.AddNoResize(new BrushIntersectWith { brushNodeOrder1 = brush1IndexOrder.nodeOrder, type = IntersectionType.BInsideA });
                }
            }
        }
    }
}
