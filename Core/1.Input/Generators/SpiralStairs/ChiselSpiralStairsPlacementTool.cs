using System;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core
{
    [ChiselPlacementTool(name: ChiselSpiralStairsDefinition.kNodeTypeName, group: ChiselToolGroups.kStairs)]
    public sealed class ChiselSpiralStairsPlacementTool : ChiselBoundsPlacementTool<ChiselSpiralStairsDefinition>
    {
        // saved before drawn from its center
        [ToggleFlags(includeFlags: (int)(PlacementFlags.GenerateFromCenterXZ))]
        [SettingVersion(1)]
        public PlacementFlags placement = PlacementFlags.AlwaysFaceUp | PlacementFlags.SameLengthXZ;
        public override PlacementFlags PlacementFlags => placement;
        public override bool UpwardsOnly => true;

        // the stairs are built around the frame's middle, up from it (the box drawn is around it): a box drawn out of a
        // wall, turned to stand up, can be drawn out either way; drawn down, they go up from its bottom
        public override void OnUpdate(ref ChiselSpiralStairsDefinition definition, Bounds bounds)
        {
            definition.settings.height			= bounds.size[(int)Axis.Y];
            definition.settings.outerDiameter	= Mathf.Abs(bounds.size[(int)Axis.X]);
        }

        // its round base, then the stairs that are made in the box; on it, a line from its middle to where its lowest step is, and an arrow round the way it winds
        public override void OnPaint(IChiselHandles handles, Bounds bounds, ChiselSpiralStairsDefinition definition)
        {
            if (!PaintRoundBase(handles, bounds, options.settings.outerSegments, "Outer Diameter"))
            {
                if (definition != null)
                {
                    var matrix = handles.matrix;
                    handles.matrix = matrix * Matrix4x4.Translate(new Vector3(bounds.center.x, bounds.min.y, bounds.center.z));
                    definition.DrawOutlineWithHorizon(handles, ref innerVertices, ref outerVertices);
                    definition.DrawCircles(handles);
                    handles.matrix = matrix;
                }
                handles.DoRoundMeasurements(ref bounds, diameterName: "Outer Diameter");
            }
            var radius = Mathf.Abs(bounds.size[(int)Axis.X]) * 0.5f;
            if (radius > 0)
            {
                ref readonly var defaults = ref ChiselSpiralStairs.DefaultSettings;
                var center = new Vector3(bounds.center.x, bounds.min.y, bounds.center.z);
                var start  = math.radians(defaults.startAngle);
                handles.RenderLine(center, center + Around(start) * radius);

                // as far round as the stairs turn, at most a quarter, so it can't be taken for winding the other way
                var turn      = math.radians(math.min(defaults.rotation, kArrowTurn)) * (options.settings.winding == SpiralStairsWinding.Counterclockwise ? -1 : 1);
                var arcRadius = radius * kArrowRadius;
                var pieces    = math.max(1, (int)math.ceil(math.abs(math.degrees(turn)) / kDegreesPerPiece));
                var previous  = center + Around(start) * arcRadius;
                for (int i = 1; i <= pieces; i++)
                {
                    var angle = start + turn * i / pieces;
                    var point = center + Around(angle) * arcRadius;
                    if (i < pieces)
                        handles.RenderLine(previous, point);
                    else
                        handles.RenderArrow(previous, point, Around(angle), radius * kArrowHead);
                    previous = point;
                }
            }
        }

        // the corners of its cylinders as they were last drawn
        [NonSerialized] Vector3[] innerVertices, outerVertices;

        // where a step at this angle is from the middle, as the stairs are built
        static Vector3 Around(float angle) => new Vector3(math.sin(angle), 0, math.cos(angle));

        // how far round the arrow goes, in degrees, how far out it is and how long its head is, as parts of the radius,
        // and how many degrees each straight piece of it covers
        const float kArrowTurn       = 90.0f;
        const float kArrowRadius     = 0.6f;
        const float kArrowHead       = 0.2f;
        const float kDegreesPerPiece = 10.0f;
    }
}
