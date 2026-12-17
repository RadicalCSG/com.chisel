using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselTorusDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselTorusPlacementTool : ChiselBoundsPlacementTool<ChiselTorusDefinition>
    {
        public int horizontalSegments   = ChiselTorus.DefaultSettings.horizontalSegments;
        public int verticalSegments     = ChiselTorus.DefaultSettings.verticalSegments;

        // its base drawn as it's dragged, Shift squaring it, as the box's; saved before with a square base, or drawn from its center
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(2)]
        public PlacementFlags placement = PlacementFlags.None;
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
            definition.settings.tubeWidthZ     = Mathf.Min(height, depth * 0.5f);
        }

        // while its base is drawn, its outer ring; then the torus that is made in the box, in its base's outline, as the
        // cylinder is. Its vertices are around its middle, put in the box by the matrix
        public override void OnPaint(IChiselHandles handles, Bounds bounds)
        {
            if (PaintRoundBase(handles, bounds, horizontalSegments, "Outer Diameter"))
                return;
            previewDefinition ??= new ChiselTorusDefinition();
            previewDefinition.settings = ChiselTorus.DefaultSettings;
            OnCreate(ref previewDefinition);
            OnUpdate(ref previewDefinition, bounds);
            previewDefinition.settings.Validate();
            if (BrushMeshFactory.GenerateTorusVertices(previewDefinition, ref previewVertices))
            {
                var matrix = handles.matrix;
                handles.matrix = matrix * Matrix4x4.Translate(bounds.center);
                ChiselTorusDefinition.DrawOutline(handles, previewDefinition, previewVertices);
                handles.matrix = matrix;
            }
            handles.DoRoundMeasurements(ref bounds, diameterName: "Outer Diameter");
        }

        [NonSerialized] ChiselTorusDefinition previewDefinition;
        [NonSerialized] float3[] previewVertices;
    }
}
