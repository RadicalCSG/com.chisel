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
    struct FindModifiedBrushesJob : IJob
    {
		// Read
		[NoAlias, ReadOnly] public CompactHierarchy.ReadOnly    compactHierarchy;
        [NoAlias, ReadOnly] public NativeList<CompactNodeID>    brushes;
        [NoAlias, ReadOnly] public int                          brushCount;
        [NoAlias, ReadOnly] public NativeList<IndexOrder>       allTreeBrushIndexOrders;

        // Read/Write
        [NoAlias] public NativeList<IndexOrder>                 rebuildTreeBrushIndexOrders;
        // the brushes given a mesh that only maps their surfaces another way, and that nothing else changed
        // (NodeStatusFlags.SurfaceModified): only their surfaces are made again
        [NoAlias] public NativeList<IndexOrder>                 surfaceOnlyBrushIndexOrders;

        // Write
        [NoAlias, WriteOnly] public NativeList<NodeOrderNodeID>.ParallelWriter transformTreeBrushIndicesList;
        //[NoAlias, WriteOnly] public NativeList<NodeOrderNodeID>.ParallelWriter brushBoundsUpdateList;

        public void Execute()
        {
            if (rebuildTreeBrushIndexOrders.Capacity < brushCount)
                rebuildTreeBrushIndexOrders.Capacity = brushCount;
            if (surfaceOnlyBrushIndexOrders.Capacity < brushCount)
                surfaceOnlyBrushIndexOrders.Capacity = brushCount;

			using var usedBrushes = new NativeBitArray(brushes.Length, Allocator.Temp, NativeArrayOptions.ClearMemory);
			for (int nodeOrder = 0; nodeOrder < brushes.Length; nodeOrder++)
			{
				var brushCompactNodeID = brushes[nodeOrder];
				var flags = compactHierarchy.StatusFlagsOf(brushCompactNodeID);
				if (flags == NodeStatusFlags.SurfaceModified)
				{
					var indexOrder = allTreeBrushIndexOrders[nodeOrder];
					Debug.Assert(indexOrder.nodeOrder == nodeOrder);
					surfaceOnlyBrushIndexOrders.AddNoResize(indexOrder);
					continue;
				}
				if (flags != NodeStatusFlags.None)
				{
					var indexOrder = allTreeBrushIndexOrders[nodeOrder];
					Debug.Assert(indexOrder.nodeOrder == nodeOrder);
					if (!usedBrushes.IsSet(nodeOrder))
					{
						usedBrushes.Set(nodeOrder, true);
						rebuildTreeBrushIndexOrders.AddNoResize(indexOrder);
					}

					// Fix up all flags
					/*
					if (compactHierarchy.IsStatusFlagSet(brushCompactNodeID, NodeStatusFlags.ShapeModified) ||
						compactHierarchy.IsStatusFlagSet(brushCompactNodeID, NodeStatusFlags.TransformationModified))
					{
						if (compactHierarchy.IsValidCompactNodeID(brushCompactNodeID))
							brushBoundsUpdateList.AddNoResize(new NodeOrderNodeID { nodeOrder = indexOrder.nodeOrder, compactNodeID = brushCompactNodeID });
					}
					*/
					if (compactHierarchy.IsStatusFlagSet(brushCompactNodeID, NodeStatusFlags.ShapeModified))
					{
						// Need to update the basePolygons for this node
						compactHierarchy.ClearStatusFlag(brushCompactNodeID, NodeStatusFlags.ShapeModified);
						compactHierarchy.SetStatusFlag(brushCompactNodeID, NodeStatusFlags.NeedAllTouchingUpdated);
					}

					if (compactHierarchy.IsStatusFlagSet(brushCompactNodeID, NodeStatusFlags.HierarchyModified))
						compactHierarchy.SetStatusFlag(brushCompactNodeID, NodeStatusFlags.NeedAllTouchingUpdated);

					if (compactHierarchy.IsStatusFlagSet(brushCompactNodeID, NodeStatusFlags.TransformationModified))
					{
						if (compactHierarchy.IsValidCompactNodeID(brushCompactNodeID))
						{
							transformTreeBrushIndicesList.AddNoResize(new NodeOrderNodeID { nodeOrder = indexOrder.nodeOrder, compactNodeID = brushCompactNodeID });
						}
						compactHierarchy.ClearStatusFlag(brushCompactNodeID, NodeStatusFlags.TransformationModified);
						compactHierarchy.SetStatusFlag(brushCompactNodeID, NodeStatusFlags.NeedAllTouchingUpdated);
					}
				}
			}
		}
    }
}
