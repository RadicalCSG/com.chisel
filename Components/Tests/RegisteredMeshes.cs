using Chisel.Core;
using Unity.Collections;

namespace Chisel.Components.Tests
{
    // The brush meshes that are registered, for tests of what is left behind
    static class RegisteredMeshes
    {
        // Every brush holds one reference to its mesh; brushes with the same mesh share it
        internal static int References()
        {
            using var meshes = ChiselMeshLookup.Value.brushMeshBlobCache.GetValueArray(Allocator.Temp);
            var references = 0;
            foreach (var mesh in meshes)
                references += mesh.refCount;
            return references;
        }
    }
}
