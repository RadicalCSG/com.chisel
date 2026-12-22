using System;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselStadiumDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselStadiumPlacementTool : ChiselBoundsPlacementTool<ChiselStadiumDefinition>
    {
        // drawn from corner to corner, as the box
        [ToggleFlags(includeFlags: (int)(PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.None;
        public override PlacementFlags PlacementFlags => placement;
        public override bool AlongLongSide => true;

        // its rounded ends are as long as half its width, so they are half circles
        public override void OnUpdate(ref ChiselStadiumDefinition definition, Bounds bounds)
        {
            var width  = Mathf.Abs(bounds.size[(int)Axis.X]);
            var length = Mathf.Abs(bounds.size[(int)Axis.Z]);
            var ends   = Mathf.Min(width * 0.5f, length * 0.5f);
            definition.settings.width        = width;
            definition.settings.height       = bounds.size[(int)Axis.Y];
            definition.settings.length       = length;
            definition.settings.backLength   = ends;
            definition.settings.frontLength  = ends;
        }

        // the stadium that is made in the box, in its base's outline as the cylinder is; its vertices are where it stands,
        // put in the box by the matrix
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselStadiumDefinition definition)
        {
            if (definition != null)
            {
                var matrix = handles.matrix;
                handles.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                if (Mathf.Abs(bounds.size[(int)Axis.Y]) >= MinimumSize)
                    handles.DrawGeneratorOutline(definition);
                // its base as drawn, not as validated (it isn't while flat): a base drawn as a line is a line, not the
                // smallest stadium
                else if (BrushMeshFactory.GenerateStadiumVertices(definition, ref baseVertices))
                    handles.RenderOutline(baseVertices, 0, definition.settings.Sides);
                handles.matrix = matrix;
            }
            handles.RenderBoxMeasurements(bounds);
        }

        // the corners of its base as it was last drawn
        [NonSerialized] Vector3[] baseVertices;
    }
}
