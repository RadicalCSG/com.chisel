using System;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselStadiumDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselStadiumPlacementTool : ChiselBoundsPlacementTool<ChiselStadiumDefinition>
    {
        [SettingVersion(1)] public int topSides     = ChiselStadium.DefaultSettings.topSides;
        [SettingVersion(1)] public int bottomSides  = ChiselStadium.DefaultSettings.bottomSides;

        // drawn from corner to corner, as the box
        [ToggleFlags(includeFlags: (int)(PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.None;
        public override PlacementFlags PlacementFlags => placement;
        public override bool AlongLongSide => true;

        public override void OnCreate(ref ChiselStadiumDefinition definition)
        {
            definition.settings.topSides    = topSides;
            definition.settings.bottomSides = bottomSides;
        }

        // its rounded ends are as long as half its width, so they are half circles
        public override void OnUpdate(ref ChiselStadiumDefinition definition, Bounds bounds)
        {
            var width  = Mathf.Abs(bounds.size[(int)Axis.X]);
            var length = Mathf.Abs(bounds.size[(int)Axis.Z]);
            var ends   = Mathf.Min(width * 0.5f, length * 0.5f);
            definition.settings.width        = width;
            definition.settings.height       = bounds.size[(int)Axis.Y];
            definition.settings.length       = length;
            definition.settings.topLength    = ends;
            definition.settings.bottomLength = ends;
        }

        // the stadium that is made in the box, in its base's outline as the cylinder is; its vertices are where it stands,
        // put in the box by the matrix
        public override void OnPaint(IChiselHandleRenderer renderer, Bounds bounds)
        {
            renderer.RenderBaseOutline(bounds);
            // as drawn, not as validated: a base drawn as a line is a line, not the smallest stadium
            previewDefinition ??= new ChiselStadiumDefinition();
            previewDefinition.settings = ChiselStadium.DefaultSettings;
            OnCreate(ref previewDefinition);
            OnUpdate(ref previewDefinition, bounds);
            if (BrushMeshFactory.GenerateStadiumVertices(previewDefinition, ref previewVertices))
            {
                var sides  = previewDefinition.settings.Sides;
                var matrix = renderer.matrix;
                renderer.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                renderer.RenderOutline(previewVertices, 0, sides);
                if (Mathf.Abs(bounds.size[(int)Axis.Y]) >= MinimumSize)
                {
                    renderer.RenderOutline(previewVertices, sides, sides);
                    ChiselStadiumDefinition.DrawOutline(renderer, previewDefinition, previewVertices, LineMode.NoZTest, dotted: true);
                }
                renderer.matrix = matrix;
            }
            renderer.RenderBoxMeasurements(bounds);
        }

        [NonSerialized] ChiselStadiumDefinition previewDefinition;
        [NonSerialized] Vector3[] previewVertices;
    }
}
