using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselSphereDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselSpherePlacementTool : ChiselBoundsPlacementTool<ChiselSphereDefinition>
    {
        public SphereShape shape          = ChiselSphere.DefaultSettings.shape;
        public int  horizontalSegments  = ChiselSphere.DefaultSettings.horizontalSegments;
        public int  verticalSegments    = ChiselSphere.DefaultSettings.verticalSegments;
        public int  cubeSegments        = ChiselSphere.DefaultSettings.cubeSegments;

        // drawn as the box is: its base as it's dragged, Shift squaring it, then its height, Shift making it the base's
        // longest side; saved before with a square base that set its height
        [ToggleFlags]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.GenerateFromCenterXZ |
                                            (ChiselSphere.DefaultSettings.generateFromCenter ? PlacementFlags.GenerateFromCenterY : (PlacementFlags)0);
        public override PlacementFlags PlacementFlags => placement;

        [NonSerialized] Vector3[] previewVertices;
        [NonSerialized] readonly System.Collections.Generic.List<Vector3> previewLines = new();

        public override void OnCreate(ref ChiselSphereDefinition definition)
        {
            definition.settings.shape                = shape;
            definition.settings.cubeSegments         = cubeSegments;
            definition.settings.verticalSegments     = verticalSegments;
            definition.settings.horizontalSegments   = horizontalSegments;
            definition.settings.generateFromCenter   = false;
        }

        public override void OnUpdate(ref ChiselSphereDefinition definition, Bounds bounds)
        {
            definition.settings.diameterXYZ = bounds.size;
        }

        // the sphere that fills the box, in its base's outline, as the cylinder is
        public override void OnPaint(IChiselHandles handles, Bounds bounds)
        {
            var cube  = new CubeSphere(CubeSphere.ValidSegments(cubeSegments, dome: false), dome: false);
            var sides = shape == SphereShape.CubeSphere ? cube.segments * 4 : math.max(horizontalSegments, 3);
            if (PaintRoundBase(handles, bounds, sides))
                return;
            if (shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GetCubeSphereLines(in cube, bounds.center, bounds.extents, previewLines);
                CubeSphereOutline.Draw(handles, previewLines);
                handles.DoRoundMeasurements(ref bounds, isSphere: true);
                return;
            }
            BrushMeshFactory.CreateSphereVertices(bounds.size, 0, false, sides, math.max(verticalSegments, 2), ref previewVertices);
            var matrix = handles.matrix;
            handles.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
            ChiselSphereDefinition.DrawOutline(handles, sides, previewVertices);
            handles.matrix = matrix;
            handles.DoRoundMeasurements(ref bounds, isSphere: true);
        }
    }
}
