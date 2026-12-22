using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselSphereDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselSpherePlacementTool : ChiselBoundsPlacementTool<ChiselSphereDefinition>
    {
        // drawn as the box is: its base as it's dragged, Shift squaring it, then its height, Shift making it the base's
        // longest side; saved before with a square base that set its height, or drawn from its center
        [ToggleFlags]
        [SettingVersion(2)]
        public PlacementFlags placement = ChiselSphere.DefaultSettings.generateFromCenter ? PlacementFlags.GenerateFromCenterY : PlacementFlags.None;
        public override PlacementFlags PlacementFlags => placement;

        // placed by its box, not from its center: the placement flags say where it is drawn from
        public override void OnCreate(ref ChiselSphereDefinition definition)
        {
            definition.settings.generateFromCenter = false;
        }

        public override void OnUpdate(ref ChiselSphereDefinition definition, Bounds bounds)
        {
            definition.settings.diameterXYZ = bounds.size;
        }

        // the sphere that fills the box, in its base's outline, as the cylinder is; it stands on the middle of the box's
        // bottom
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselSphereDefinition definition)
        {
            ref readonly var settings = ref options.settings;
            var cube  = new CubeSphere(CubeSphere.ValidSegments(settings.cubeSegments, dome: false), dome: false);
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
            handles.DoRoundMeasurements(ref bounds, isSphere: true);
        }
    }
}
