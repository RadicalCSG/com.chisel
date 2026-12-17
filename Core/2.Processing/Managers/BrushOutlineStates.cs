using Unity.Burst;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    // What drawing a brush's outline needs of it (CompactHierarchyManager.GetBrushOutlineStates)
    internal struct BrushOutlineState
    {
        public float4x4 nodeToTree;     // as CSGTreeBrush.NodeToTreeSpaceMatrix
        public uint     outlineHash;    // the hash of its outline, when it has one
        public bool     valid;          // the brush exists (CSGTreeBrush.Valid)
        public bool     hasMesh;        // it has a mesh (CSGTreeBrush.BrushMesh isn't BrushMeshInstance.InvalidInstance)
        public bool     hasOutline;     // its outline was made; when not, CSGTreeBrush.Outline makes it
        public BlobAssetReference<NativeWireframeBlob> outline;    // that outline, until the brush changes
    }

    public static partial class CompactHierarchyManager
    {
        // The states of many brushes at once, as asking each brush would give them; an invalid brush is given as not valid.
        // Asking each brush walks its parents with every container access checked, which adds up with thousands of brushes
        internal static unsafe void GetBrushOutlineStates(NativeArray<NodeID> brushes, NativeArray<BrushOutlineState> states)
        {
            fixed (CompactHierarchyManagerInstance* manager = &instance)
                BrushOutlineStates.Get(manager, (NodeID*)brushes.GetUnsafeReadOnlyPtr(), (BrushOutlineState*)states.GetUnsafePtr(), brushes.Length);
        }
    }

    [BurstCompile]
    static class BrushOutlineStates
    {
        [BurstCompile]
        public static unsafe void Get(CompactHierarchyManagerInstance* manager, NodeID* brushes, BrushOutlineState* states, int count)
        {
            for (int i = 0; i < count; i++)
                states[i] = Get(manager, brushes[i]);
        }

        static unsafe BrushOutlineState Get(CompactHierarchyManagerInstance* manager, NodeID nodeID)
        {
            var state = new BrushOutlineState { nodeToTree = float4x4.identity };
            if (!TryFind(manager, nodeID, out var hierarchy, out var compactNodeID))
                return state;

            state.valid      = true;
            state.nodeToTree = NodeToTree(hierarchy, compactNodeID);
            state.hasMesh    = hierarchy->GetChildRef(compactNodeID).brushMeshHash != BrushMeshInstance.InvalidEntityID;

            var outline = manager->brushOutlineManager.GetOutline(compactNodeID);
            if (outline.IsCreated)
            {
                state.hasOutline  = true;
                state.outlineHash = outline.Value.hash;
                state.outline     = outline;
            }
            return state;
        }

        // A node's hierarchy and its id in it; false for one that doesn't exist (any more)
        internal static unsafe bool TryFind(CompactHierarchyManagerInstance* manager, NodeID nodeID, out CompactHierarchy* hierarchy, out CompactNodeID compactNodeID)
        {
            hierarchy     = null;
            compactNodeID = CompactNodeID.Invalid;
            if (nodeID == NodeID.Invalid ||
                !manager->nodeIDLookup.IsCreated ||
                !manager->nodeIDLookup.IsValidSlotIndex(nodeID.slotIndex, out var index) ||
                index < 0 || index >= manager->nodes.Length)
                return false;

            var found = manager->nodes[index];
            if (!CompactHierarchyManagerInstance.IsValidCompactNodeID(ref manager->hierarchyIDLookup, manager->hierarchies, found))
                return false;

            compactNodeID = found;
            hierarchy     = manager->hierarchies.GetUnsafePtr() + manager->hierarchyIDLookup.GetIndex(found.hierarchyID.slotIndex);
            return true;
        }

        // As CompactHierarchyManagerInstance.GetNodeTransformation, top down, with the same multiplications in the same
        // order so the result is the same to the bit: the root is the identity, a node without a parent is its own
        internal static unsafe float4x4 NodeToTree(CompactHierarchy* hierarchy, CompactNodeID compactNodeID)
        {
            var root = hierarchy->RootID;
            int depth = 0;
            var top = compactNodeID;
            while (top != root)
            {
                var parent = hierarchy->ParentOf(top);
                if (parent == CompactNodeID.Invalid)
                    break;
                top = parent;
                depth++;
            }

            // top is the root (depth nodes below it to multiply) or a node without a parent (it and depth nodes below it)
            var result = float4x4.identity;
            if (top != root)
                result = hierarchy->GetChildRef(top).transformation;
            for (int level = depth - 1; level >= 0; level--)
            {
                var node = compactNodeID;
                for (int up = 0; up < level; up++)
                    node = hierarchy->ParentOf(node);
                result = math.mul(result, hierarchy->GetChildRef(node).transformation);
            }
            return result;
        }
    }
}
