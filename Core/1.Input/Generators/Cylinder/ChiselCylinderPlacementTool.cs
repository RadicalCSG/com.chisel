using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselCylinderDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselCylinderPlacementTool : ChiselBoundsPlacementTool<ChiselCylinderDefinition>
    {
        public CylinderShapeType    cylinderType		 = CylinderShapeType.Cylinder;
        public int				    sides			     = 16;
        

        // its base drawn as it's dragged, Shift squaring it, as the box's; saved before with a square base
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.GenerateFromCenterXZ;
        public override PlacementFlags PlacementFlags => placement;

        public override void OnCreate(ref ChiselCylinderDefinition definition)
        {
            definition.settings.type			= cylinderType;
            definition.settings.sides			= sides;
        }

        // elliptical when its base isn't square
        public override void OnUpdate(ref ChiselCylinderDefinition definition, Bounds bounds)
        {
            var height = bounds.size[(int)Axis.Y];
            definition.settings.isElliptical     = Mathf.Abs(bounds.size[(int)Axis.X]) != Mathf.Abs(bounds.size[(int)Axis.Z]);
            definition.settings.BottomDiameterX  = bounds.size[(int)Axis.X];
            definition.settings.height           = height;
            definition.settings.BottomDiameterZ  = bounds.size[(int)Axis.Z];
        }

        public override void OnPaint(IChiselHandleRenderer renderer, Bounds bounds)
        {
            renderer.RenderCylinder(bounds, sides);
            renderer.RenderBoxMeasurements(bounds);
        }
    }
}
