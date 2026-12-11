using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselHemisphereDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselHemispherePlacementTool : ChiselBoundsPlacementTool<ChiselHemisphereDefinition>
    {
        public SphereShape shape          = ChiselHemisphere.DefaultSettings.shape;
        public int horizontalSegments   = ChiselHemisphere.DefaultSettings.horizontalSegments;
        public int verticalSegments     = ChiselHemisphere.DefaultSettings.verticalSegments;
        public int  cubeSegments        = ChiselHemisphere.DefaultSettings.cubeSegments;


        // drawn as the box is: its base as it's dragged, Shift squaring it, then its height, Shift making it round; saved
        // before with a square base that set its height
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.HeightEqualsHalfXZ | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(2)]
        public PlacementFlags placement = PlacementFlags.GenerateFromCenterXZ;
        public override PlacementFlags PlacementFlags => placement;
        // round, its height is its radius
        public override float HeightOfLongestSide => 0.5f;

        [NonSerialized] Vector3[] previewVertices;
        [NonSerialized] readonly System.Collections.Generic.List<Vector3> previewLines = new();

        public override void OnCreate(ref ChiselHemisphereDefinition definition)
        {
            definition.settings.shape                = shape;
            definition.settings.cubeSegments         = cubeSegments;
            definition.settings.verticalSegments     = verticalSegments;
            definition.settings.horizontalSegments   = horizontalSegments;
        }

        public override void OnUpdate(ref ChiselHemisphereDefinition definition, Bounds bounds)
        {
            definition.settings.diameterXYZ = bounds.size;
        }

        // the hemisphere that fills the box, in its base's outline, as the cylinder is; its vertices are made where it
        // stands and put in the box by the matrix (they don't take a move)
        public override void OnPaint(IChiselHandleRenderer renderer, Bounds bounds)
        {
            var cube  = new CubeSphere(CubeSphere.ValidSegments(cubeSegments, dome: true), dome: true);
            var sides = shape == SphereShape.CubeSphere ? cube.segments * 4 : math.max(horizontalSegments, 3);
            if (PaintRoundBase(renderer, bounds, sides))
                return;
            if (shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GetCubeSphereLines(in cube, new float3(bounds.center.x, bounds.min.y, bounds.center.z), (float3)bounds.size * new float3(0.5f, 1, 0.5f), 0, previewLines);
                CubeSphereOutline.DrawDotted(renderer, previewLines);
                renderer.RenderBaseOutline(bounds);
                renderer.RenderBoxMeasurements(bounds);
                return;
            }
            var segments = math.max(verticalSegments, 1);
            BrushMeshFactory.GenerateHemisphereVertices(bounds.size, Matrix4x4.identity, sides, segments, ref previewVertices);
            var matrix = renderer.matrix;
            renderer.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
            ChiselHemisphereDefinition.DrawOutline(renderer, sides, segments, previewVertices, LineMode.NoZTest, dotted: true);
            renderer.matrix = matrix;
            renderer.RenderBaseOutline(bounds);
            renderer.RenderBoxMeasurements(bounds);
        }
    }
}
