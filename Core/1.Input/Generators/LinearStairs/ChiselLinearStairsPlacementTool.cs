using System;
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
        public override bool UpwardsOnly => true;

        public override void OnUpdate(ref ChiselLinearStairsDefinition definition, Bounds bounds)
        {
            definition.Reset();
            definition.settings.bounds = bounds.ToAABB();
        }

        // the box with the stairs' sides, and an arrow on its base to their lowest step, at its front
        public override void OnPaint(IChiselHandles handles, Bounds bounds)
        {
            handles.RenderBox(bounds);
            if (Mathf.Abs(bounds.size[(int)Axis.Y]) >= MinimumSize)
            {
                previewDefinition ??= new ChiselLinearStairsDefinition();
                OnUpdate(ref previewDefinition, bounds);
                previewDefinition.DrawOutline(handles);
            }
            var min   = bounds.min;
            var max   = bounds.max;
            var depth = max.z - min.z;
            var size  = Mathf.Min(Mathf.Abs(max.x - min.x), Mathf.Abs(depth));
            if (size > 0)
            {
                var margin = depth * kArrowMargin;
                handles.RenderArrow(new Vector3(bounds.center.x, min.y, min.z + margin),
                                     new Vector3(bounds.center.x, min.y, max.z - margin), Vector3.right, size * kArrowHead);
            }
            handles.RenderBoxMeasurements(bounds);
        }

        [NonSerialized] ChiselLinearStairsDefinition previewDefinition;

        // how far from the ends of the box the arrow stays, and how long its head is, as parts of the box
        const float kArrowMargin = 0.15f;
        const float kArrowHead   = 0.25f;
    }
}
