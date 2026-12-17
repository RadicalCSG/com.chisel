using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    // What decides where a brush's surfaces are: its mesh, and its place in its tree (CompactHierarchyManager.FindChangedBrushes)
    internal struct BrushShapeState
    {
        public float4x4      nodeToTree;       // as CSGTreeBrush.NodeToTreeSpaceMatrix
        public CompactNodeID compactNodeID;    // another one in another tree, invalid for a brush that doesn't exist
        public int           brushMeshHash;
    }

    public static partial class CompactHierarchyManager
    {
        // Compares brushes with their states before, which become what they are now. The indices of those that differ are
        // written to changed, which is as long as brushes; returns how many there are
        internal static unsafe int FindChangedBrushes(NativeArray<NodeID> brushes, NativeArray<BrushShapeState> states, NativeArray<int> changed)
        {
            if (brushes.Length == 0)
                return 0;
            fixed (CompactHierarchyManagerInstance* manager = &instance)
                return BrushShapeStates.FindChanged(manager, (NodeID*)brushes.GetUnsafeReadOnlyPtr(), (BrushShapeState*)states.GetUnsafePtr(),
                                                    (int*)changed.GetUnsafePtr(), brushes.Length);
        }
    }

    [BurstCompile]
    static class BrushShapeStates
    {
        [BurstCompile]
        public static unsafe int FindChanged(CompactHierarchyManagerInstance* manager, NodeID* brushes, BrushShapeState* states, int* changed, int count)
        {
            var changedCount = 0;
            for (int i = 0; i < count; i++)
            {
                var state = new BrushShapeState { compactNodeID = CompactNodeID.Invalid };
                if (BrushOutlineStates.TryFind(manager, brushes[i], out var hierarchy, out var compactNodeID))
                {
                    state.compactNodeID = compactNodeID;
                    state.brushMeshHash = hierarchy->GetChildRef(compactNodeID).brushMeshHash;
                    state.nodeToTree    = BrushOutlineStates.NodeToTree(hierarchy, compactNodeID);
                }
                // the matrix by its bits: one that isn't a number is the same as itself
                if (state.compactNodeID == states[i].compactNodeID && state.brushMeshHash == states[i].brushMeshHash &&
                    UnsafeUtility.MemCmp(&state.nodeToTree, &states[i].nodeToTree, sizeof(float4x4)) == 0)
                    continue;
                states[i] = state;
                changed[changedCount++] = i;
            }
            return changedCount;
        }
    }
}
