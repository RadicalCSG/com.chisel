using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselHemisphereDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselHemispherePlacementTool : ChiselBoundsPlacementTool<ChiselHemisphereDefinition>
    {
        // drawn as the box is: its base as it's dragged, Shift squaring it, then its height, Shift making it round; saved
        // before with a square base that set its height, or drawn from its center
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.HeightEqualsHalfXZ | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(3)]
        public PlacementFlags placement = PlacementFlags.None;
        public override PlacementFlags PlacementFlags => placement;
        // round, its height is its radius
        public override float HeightOfLongestSide => 0.5f;

        public override void OnUpdate(ref ChiselHemisphereDefinition definition, Bounds bounds)
        {
            definition.settings.diameterXYZ = bounds.size;
        }

        // the hemisphere that fills the box, in its base's outline, as the cylinder is; it stands on the middle of the box's
        // bottom
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselHemisphereDefinition definition)
        {
            ref readonly var settings = ref options.settings;
            var cube  = new CubeSphere(CubeSphere.ValidSegments(settings.cubeSegments, dome: true), dome: true);
            var sides = settings.shape == SphereShape.CubeSphere ? cube.segments * 4 : math.max(settings.horizontalSegments, 3);
            if (PaintRoundBase(handles, bounds, sides))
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
