using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselTorusDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselTorusPlacementTool : ChiselBoundsPlacementTool<ChiselTorusDefinition>
    {
        public int horizontalSegments   = ChiselTorus.DefaultSettings.horizontalSegments;
        public int verticalSegments     = ChiselTorus.DefaultSettings.verticalSegments;

        // its base drawn as it's dragged, Shift squaring it, as the box's; saved before with a square base
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.GenerateFromCenterY))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.GenerateFromCenterXZ;
        public override PlacementFlags PlacementFlags => placement;
        public override bool CenteredOnY => true;

        public override void OnCreate(ref ChiselTorusDefinition definition)
        {
            definition.settings.horizontalSegments = horizontalSegments;
            definition.settings.verticalSegments   = verticalSegments;
        }

        // as wide and deep as its base, elliptical when that isn't square; the height drawn is the tube's, and its tube is
        // as wide as it is high, as far as it fits
        public override void OnUpdate(ref ChiselTorusDefinition definition, Bounds bounds)
        {
            var width  = Mathf.Abs(bounds.size[(int)Axis.X]);
            var depth  = Mathf.Abs(bounds.size[(int)Axis.Z]);
            var height = Mathf.Abs(bounds.size[(int)Axis.Y]);
            definition.settings.isElliptical   = width != depth;
            definition.settings.outerDiameter  = width;
            definition.settings.outerDiameterZ = depth;
            definition.settings.tubeHeight     = height;
            definition.settings.tubeWidth      = Mathf.Min(height, width * 0.5f);
        }

        public override void OnPaint(IChiselHandleRenderer renderer, Bounds bounds)
        {
            renderer.RenderCylinder(bounds, horizontalSegments);
            renderer.RenderBoxMeasurements(bounds);
        }
    }
}
