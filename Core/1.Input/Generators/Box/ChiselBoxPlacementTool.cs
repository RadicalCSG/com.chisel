using Unity.Mathematics;

using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselBoxDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselBoxPlacementTool : ChiselBoundsPlacementTool<ChiselBoxDefinition>
    {
        [BoolToggleIcons("Create As Brush",
                         "create_as_brush", "Off: what is drawn stays a box, with its settings. Click to make it a brush as soon as it is drawn",
                         "create_as_brush", "On: what is drawn is made a brush, to edit its faces, edges and points. Click to keep it a box", singleButton: true)]
        [SerializeField] bool createAsBrush = false;

        public override bool CreateAsBrush { get { return createAsBrush; } set { createAsBrush = value; } }
        public override float MinimumSize => ChiselBox.kMinSize;

        [ToggleFlags]
        public PlacementFlags placement = PlacementFlags.None;
        public override PlacementFlags PlacementFlags => placement;

        public override void OnUpdate(ref ChiselBoxDefinition definition, Bounds bounds) 
        {
            definition.settings.bounds = bounds.ToAABB(); 
        }
         
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselBoxDefinition definition)
        {
            handles.RenderBox(bounds);
            handles.RenderBoxMeasurements(bounds);
        }
    }
}
