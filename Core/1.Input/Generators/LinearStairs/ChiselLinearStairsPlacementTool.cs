using Unity.Mathematics;

using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselLinearStairsDefinition.kNodeTypeName, group: ChiselToolGroups.kStairs)]
    public sealed class ChiselLinearStairsPlacementTool : ChiselBoundsPlacementTool<ChiselLinearStairsDefinition>
    {
        [ToggleFlags(includeFlags: (int)PlacementFlags.SameLengthXZ)]
        public PlacementFlags placement = PlacementFlags.AlwaysFaceUp | PlacementFlags.AlwaysFaceCameraXZ;
        public override PlacementFlags PlacementFlags => placement;
        public override bool AlongLongSide => true;
        public override bool TheWayDrawn => true;

        public override void OnUpdate(ref ChiselLinearStairsDefinition definition, Bounds bounds)
        {
            definition.Reset();
            definition.settings.bounds = bounds.ToAABB();
        }

        // the box, and an arrow on its base up the stairs: they climb from its front to its back
        public override void OnPaint(IChiselHandleRenderer renderer, Bounds bounds)
        {
            renderer.RenderBox(bounds);
            var min   = bounds.min;
            var max   = bounds.max;
            var depth = max.z - min.z;
            var size  = Mathf.Min(Mathf.Abs(max.x - min.x), Mathf.Abs(depth));
            if (size > 0)
            {
                var margin = depth * kArrowMargin;
                renderer.RenderArrow(new Vector3(bounds.center.x, min.y, max.z - margin),
                                     new Vector3(bounds.center.x, min.y, min.z + margin), Vector3.right, size * kArrowHead);
            }
            renderer.RenderBoxMeasurements(bounds);
        }

        // how far from the ends of the box the arrow stays, and how long its head is, as parts of the box
        const float kArrowMargin = 0.15f;
        const float kArrowHead   = 0.25f;
    }
}
