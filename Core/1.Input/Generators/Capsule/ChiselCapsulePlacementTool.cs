using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselCapsuleDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselCapsulePlacementTool : ChiselBoundsPlacementTool<ChiselCapsuleDefinition>
    {
        // saved before drawn from its center
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.SameLengthXZ;
        public override PlacementFlags PlacementFlags => placement;


        public override void OnUpdate(ref ChiselCapsuleDefinition definition, Bounds bounds)
        {
            ref var settings = ref definition.settings;
            var height              = bounds.size[(int)Axis.Y];
            var hemisphereHeight    = Mathf.Min(bounds.size[(int)Axis.X], bounds.size[(int)Axis.Z]) * ChiselCapsule.kDefaultHemisphereRatio;

            settings.topHeight    = Mathf.Min(hemisphereHeight, Mathf.Abs(height) * 0.5f);
            settings.bottomHeight = Mathf.Min(hemisphereHeight, Mathf.Abs(height) * 0.5f);

            // placed with the same width both ways it's round, otherwise elliptical
            settings.isElliptical = (placement & PlacementFlags.SameLengthXZ) != PlacementFlags.SameLengthXZ;
            settings.diameterX    = bounds.size[(int)Axis.X];
            settings.height       = height;
            settings.diameterZ    = bounds.size[(int)Axis.Z];
        }

        // the capsule that is made in the box, its rings and end loops in its base's outline, as the cylinder is; it
        // stands on the middle of the box's bottom
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselCapsuleDefinition definition)
        {
            if (PaintRoundBase(handles, bounds, options.settings.sides))
                return;
            if (definition != null)
            {
                var matrix = handles.matrix;
                handles.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                handles.DrawGeneratorOutline(definition);
                handles.matrix = matrix;
            }
            handles.DoRoundMeasurements(ref bounds);
        }
    }
}
