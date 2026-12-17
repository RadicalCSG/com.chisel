using Chisel.Core;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Components
{
    // A hotspot surface's repeats as its last build laid them
    public static class ChiselHotspotRepeats
    {
        // What the last build of the surface's brush drew; false when it drew nothing yet or the surface isn't in it
        internal static bool TryGetBuilt(SurfaceReference surface, out BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            return TryGetBuilt(surface, asMapped: false, out buffer);
        }

        // The same, with its hotspot surfaces as they are mapped and cut. A connected surface's tile, repeats and material
        // are its group's, and those are only there: in what a brush's build made they are what it would take by itself
        internal static bool TryGetMapped(SurfaceReference surface, out BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            return TryGetBuilt(surface, asMapped: true, out buffer);
        }

        static bool TryGetBuilt(SurfaceReference surface, bool asMapped, out BlobAssetReference<ChiselBrushRenderBuffer> buffer)
        {
            buffer = default;
            if (surface == null || !surface.node || !surface.brush.Valid)
                return false;
            var model = surface.node.hierarchyItem.Model;
            if (!model || !model.Node.Valid)
                return false;
            var lookups = ChiselTreeLookup.Value;
            if (!lookups.HasTree(model.Node))
                return false;
            var data = lookups[model.Node];
            data.lastJobHandle.Complete();
            var nodeID = CompactHierarchyManager.GetCompactNodeID(surface.brush);
            if ((!asMapped || !data.TryGetMappedBuffer(nodeID, out buffer)) &&
                (!data.brushRenderBufferLookup.IsCreated || !data.brushRenderBufferLookup.TryGetValue(nodeID, out buffer) || !buffer.IsCreated))
                return false;
            return surface.surfaceIndex >= 0 && surface.surfaceIndex < buffer.Value.surfaces.Length;
        }

        // The tile a surface was last mapped with, its group's when it is connected, and the material it is drawn with;
        // false when it isn't hotspot mapped
        public static bool TryGetMapping(SurfaceReference surface, out HotspotSurfaceInfo info, out UnityEngine.EntityId material)
        {
            info = default; material = default;
            if (!TryGetMapped(surface, out var buffer))
                return false;
            ref var mapped = ref buffer.Value.surfaces[surface.surfaceIndex];
            info     = mapped.hotspot;
            material = UnityEngine.EntityId.FromULong(mapped.destinationParameters.parameter1);
            return info.IsMapped;
        }

        // The section input a surface was last mapped with, its group's when it is connected; false when it has none
        public static bool TryGetSectionInput(SurfaceReference surface, out HotspotSectionInput input)
        {
            input = default;
            if (!TryGetMapped(surface, out var buffer))
                return false;
            input = buffer.Value.surfaces[surface.surfaceIndex].sectionInput;
            return input.count > 0;
        }

        // Where the surface's repeats that keep their size start, over their size, along the axes they may repeat along (0
        // along the others): its interior's repeats (interior), or a tile's own exact size repeats; false when it has
        // none
        public static bool TryGetOrigin(SurfaceReference surface, out bool interior, out float2 origin, out float2 size)
        {
            interior = false; origin = 0; size = 1;
            if (!TryGetSectionInput(surface, out var input))
                return false;
            if (HotspotSections.InteriorRepeatStart(input, out var corner, out var period))
            {
                interior = true;
                origin = (float2)corner;
                size   = (float2)period;
                return true;
            }
            if (HotspotSections.PartialRepeatStart(input, out var start, out var length))
            {
                origin = math.select(0, (float2)start, input.repeats);
                size   = (float2)length;
                return true;
            }
            return false;
        }
    }
}
