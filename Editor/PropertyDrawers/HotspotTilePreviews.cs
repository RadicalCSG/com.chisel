using System.Collections.Generic;
using Chisel.Components;

namespace Chisel.Editors
{
    // The tiles the material previews were drawn with. Which tile a surface gets is only known after an update, when nothing
    // else draws the overlay and the inspectors again
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    static class HotspotTilePreviews
    {
        // Surfaces whose preview isn't shown anymore go when this many are remembered: the ones shown are drawn again
        const int kMost = 256;

        static readonly Dictionary<SurfaceReference, ChiselHotspotGroupEdit.DrawnTile> s_Drawn = new();

        // tile: default for a surface drawn without one
        public static void Drawn(SurfaceReference surface, in ChiselHotspotGroupEdit.DrawnTile tile) => s_Drawn[surface] = tile;

        // Whether the surface's preview was drawn, and no update changed its tile since
        internal static bool IsCurrent(SurfaceReference surface) => s_Drawn.ContainsKey(surface);

        public static void OnGeneratedMeshesChanged()
        {
            if (s_Drawn.Count <= kMost && !AnyChanged())
                return;
            s_Drawn.Clear();
            UnityEditorInternal.InternalEditorUtility.RepaintAllViews();
        }

        static bool AnyChanged()
        {
            foreach (var (surface, drawn) in s_Drawn)
            {
                ChiselHotspotGroupEdit.TryGetDrawnTile(surface, out var tile);
                if (!tile.Equals(drawn))
                    return true;
            }
            return false;
        }
    }
}
