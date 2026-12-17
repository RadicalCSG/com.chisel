using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselCylinderDefinition.kNodeTypeName, group: ChiselToolGroups.kBasePrimitives)]
    public sealed class ChiselCylinderPlacementTool : ChiselBoundsPlacementTool<ChiselCylinderDefinition>
    {
        [EnumToggleButtons] public CylinderShapeType    cylinderType		 = CylinderShapeType.Cylinder;
        public int				    sides			     = 16;
        

        // its base drawn as it's dragged, Shift squaring it, as the box's; saved before with a square base, or drawn from its center
        [ToggleFlags(includeFlags: (int)(PlacementFlags.SameLengthXZ | PlacementFlags.GenerateFromCenterY | PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(2)]
        public PlacementFlags placement = PlacementFlags.None;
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

        // the cylinder that is made in the box, its edges subtle; around its axis, put in the box by the matrix
        public override void OnPaint(IChiselHandles handles, Bounds bounds)
        {
            previewDefinition ??= new ChiselCylinderDefinition();
            previewDefinition.settings = ChiselCylinder.DefaultSettings;
            OnCreate(ref previewDefinition);
            OnUpdate(ref previewDefinition, bounds);
            ref var settings = ref previewDefinition.settings;

            var matrix = handles.matrix;
            var color  = handles.color;
            handles.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
            if (Mathf.Abs(settings.height) >= MinimumSize)
            {
                settings.Validate();
                settings.GetVertices(ref previewVertices);
                handles.color = ChiselHandleColors.Subtle(color);
                ChiselCylinderDefinition.DrawOutline(handles, settings, previewVertices);
                handles.color = color;
                ChiselCylinderDefinition.DrawSmoothOutline(handles, settings);
            } else
                handles.RenderEllipse(Vector3.zero, new float2(bounds.extents.x, bounds.extents.z));
            handles.matrix = matrix;
            handles.DoRoundMeasurements(ref bounds);
        }

        [NonSerialized] ChiselCylinderDefinition previewDefinition;
        [NonSerialized] Vector3[] previewVertices;
    }
}
