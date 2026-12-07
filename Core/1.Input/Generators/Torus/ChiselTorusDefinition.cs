using System;
using System.Runtime.InteropServices;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselTorus : IBranchGenerator, IChiselSurfaceNames
    {
        readonly static ChiselTorus kDefaultSettings = new()
        {
            tubeWidth           = 0.5f,
            tubeHeight          = 0.5f,
            outerDiameter       = 1.0f,
            offsetY             = 0,
            tubeRotation        = 0,
            startAngle          = 0.0f,
            totalAngle          = 360.0f,
            horizontalSegments  = 8,
            verticalSegments    = 8,
            fitCircle           = true,
            smoothingGroup      = 1
        };
		public static ref readonly ChiselTorus DefaultSettings => ref kDefaultSettings;

        // elliptical: its outside and its tube each have a width along x and one along z (TorusRing); not elliptical, those
        // along z are those along x
        [Tooltip("Whether it can be wider one way than the other; otherwise its diameter is the same all round")]
        [MarshalAs(UnmanagedType.U1)]
		public bool     isElliptical;

        [Tooltip("Whether the tube's sides are fitted to its width and height; otherwise only its corners are on the oval that wide and high, and it can be smaller")]
        [MarshalAs(UnmanagedType.U1)]
        public bool     fitCircle;

        [Tooltip("How many sides the tube has")]
        public int      verticalSegments;
        [Tooltip("How many pieces the ring is made of, each a brush")]
        public int      horizontalSegments;

        // the height of its middle, so its top or bottom can be moved without the other
        [Tooltip("How far above the object's position the middle of the tube is; dragging the top or bottom handle changes it")]
        public float    offsetY;

        // Shown as "Outer Diameter X" when elliptical, else "Outer Diameter"
        [ConditionalNamePart("{ellipsoid}", " X", "", nameof(isElliptical)), ConditionalName("Outer Diameter{ellipsoid}"), Tooltip("How wide the whole torus is, across its outside")]
		public float    outerDiameter;

        // Only shown when elliptical
        [ConditionalHide(nameof(isElliptical)), Tooltip("How deep the whole torus is, across its outside")]
		public float    outerDiameterZ;
        // Shown as "Tube Width X" when elliptical, else "Tube Width"
        [ConditionalNamePart("{ellipsoid}", " X", "", nameof(isElliptical)), ConditionalName("Tube Width{ellipsoid}"), Tooltip("How wide the tube is, from the hole to the outside")]
        public float    tubeWidth;
        // Only shown when elliptical; 0 when saved before there was one
        [ConditionalHide(nameof(isElliptical)), Tooltip("How wide the tube is at the front and back, from the hole to the outside")]
        public float    tubeWidthZ;
        [Tooltip("How high the tube is")]
        public float    tubeHeight;
        [Tooltip("How far the tube's sides are turned around it, in degrees")]
        public float    tubeRotation;
        // in degrees: where it starts, and how far it goes round from there
        [Tooltip("Where the torus starts, in degrees around its middle")]
        public float    startAngle;
        [Tooltip("How far the torus goes round from its start, in degrees; 360 for a closed ring")]
        public float    totalAngle;
        // the smoothing group of its tube, all its brushes' (0 for none)
        [Tooltip("The smoothing group of the tube's sides, which shades them as one round surface; 0 for flat sides")]
        public uint     smoothingGroup;


        #region Properties

        internal const float kMinTubeDiameter = 0.1f;
        internal const float kMinTotalAngle   = 1.0f;
        internal const float kMaxTotalAngle   = 360.0f;

        // the inner diameter along x
        public float InnerDiameter { get { return math.max(0, outerDiameter - (tubeWidth * 2)); } set { tubeWidth = math.max(kMinTubeDiameter, (outerDiameter - value) * 0.5f); } }

        // how deep it is for its width
        public readonly float DepthScale => (isElliptical && outerDiameter > 0) ? outerDiameterZ / outerDiameter : 1.0f;

        // along x and along z; without a tube width along z, the tube is stretched as the outside is
        internal readonly float2 OuterDiameters => new(outerDiameter, isElliptical ? outerDiameterZ : outerDiameter);
        internal readonly float2 TubeWidths     => new(tubeWidth, (isElliptical && tubeWidthZ > 0) ? tubeWidthZ : tubeWidth * DepthScale);
        #endregion

        #region Generate
        public int PrepareAndCountRequiredBrushMeshes()
        {
            return horizontalSegments;
        }

        public readonly bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent)// Indirect
        {
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
            
            generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
            using var vertices = BrushMeshFactory.GenerateTorusVertices(in this, Allocator.Temp);

            if (!BrushMeshFactory.GenerateTorus(generatedBrushMeshes,
                                                in vertices,
                                                in this,
                                                in surfaceDefinitionBlob,
                                                allocator))// Indirect
			{
                for (int i = 0; i < generatedBrushMeshes.Length; i++)
                {
                    if (generatedBrushMeshes[i].IsCreated)
                        generatedBrushMeshes[i].Dispose();
                    generatedBrushMeshes[i] = default;
                }
                return false;
            }

            for (int i = 0; i < generatedBrushMeshes.Length; i++)
                nodes[i] = GeneratedNode.GenerateBrush(generatedBrushMeshes[i]); // Confirmed to dispose
			return true;
        }

        public void Dispose() { }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return 6; } }

        static readonly string[] kSurfaceNames = { "Start", "End", ChiselSurfaceNames.Top, ChiselSurfaceNames.Bottom, "Outside", "Inside" };

        // where it starts and ends going round, and the tube's top, bottom, outside and inside
        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return (index >= 0 && index < kSurfaceNames.Length) ? kSurfaceNames[index] : null; }

        // going all the way round, it has no start or end
        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return index >= 2 || totalAngle < 360.0f; }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { }
        #endregion

        #region Validation
        public bool Validate()
        {
            tubeWidth			= math.max(tubeWidth,  kMinTubeDiameter);
            tubeHeight			= math.max(tubeHeight, kMinTubeDiameter);
            outerDiameter		= math.max(outerDiameter, tubeWidth * 2);
            tubeWidthZ          = isElliptical ? math.max(TubeWidths.y, kMinTubeDiameter) : tubeWidth;
            outerDiameterZ      = isElliptical ? math.max(outerDiameterZ, tubeWidthZ * 2) : outerDiameter;

            horizontalSegments	= math.max(horizontalSegments, 3);
            verticalSegments	= math.max(verticalSegments, 3);

            totalAngle			= math.clamp(totalAngle, kMinTotalAngle, kMaxTotalAngle);
            return true;
        }

        [BurstDiscard]
        public void GetWarningMessages(IChiselMessageHandler messages) { }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    [Serializable]
    public class ChiselTorusDefinition : SerializedBranchGenerator<ChiselTorus>
    {
        public const string kNodeTypeName = "Torus";

        //[NamedItems(overflow = "Surface {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //


        const float kVertLineThickness			= 0.75f;
        const float kHorzLineThickness			= 1.0f;

        // dotted, as a placement preview: drawn as the cylinder's is
        internal static void DrawOutline(IChiselHandleRenderer renderer, ChiselTorusDefinition definition, float3[] vertices, LineMode lineMode, bool dotted = false)
        {
            var horzSegments	= definition.settings.horizontalSegments;
            var vertSegments	= definition.settings.verticalSegments;
            
            if (definition.settings.totalAngle != 360)
                horzSegments++;
            
            var prevColor		= renderer.color;
            prevColor.a *= 0.8f;
            var color			= prevColor;
            color.a *= 0.6f;

            renderer.color = color;
            for (int i = 0, j = 0; i < horzSegments; i++, j += vertSegments)
            {
                if (dotted)
                    renderer.RenderOutline(vertices, j, vertSegments);
                else
                    renderer.DrawLineLoop(vertices, j, vertSegments, lineMode: lineMode, thickness: kVertLineThickness);
            }

            for (int k = 0; k < vertSegments; k++)
            {
                for (int i = 0, j = 0; i < horzSegments - 1; i++, j += vertSegments)
                    Line(renderer, vertices[j + k], vertices[j + k + vertSegments], lineMode, dotted);
            }
            if (definition.settings.totalAngle == 360)
            {
                for (int k = 0; k < vertSegments; k++)
                {
                    Line(renderer, vertices[k], vertices[k + ((horzSegments - 1) * vertSegments)], lineMode, dotted);
                }
            }
            renderer.color = prevColor;
        }

        static void Line(IChiselHandleRenderer renderer, float3 from, float3 to, LineMode lineMode, bool dotted)
        {
            if (dotted)
                renderer.RenderLine(from, to);
            else
                renderer.DrawLine(from, to, lineMode: lineMode, thickness: kHorzLineThickness);
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var normal			= Vector3.up;

            float3[] vertices = null;
            if (BrushMeshFactory.GenerateTorusVertices(this, ref vertices))
            {
                var baseColor = handles.color;
                handles.color = handles.GetStateColor(baseColor, false, false);
                DrawOutline(handles, this, vertices, lineMode: LineMode.ZTest);
                handles.color = handles.GetStateColor(baseColor, false, true);
                DrawOutline(handles, this, vertices, lineMode: LineMode.NoZTest);
                handles.color = baseColor;
            }

            var center      = normal * settings.offsetY;
            var topPoint    = normal * (settings.offsetY + settings.tubeHeight * 0.5f);
            var bottomPoint = normal * (settings.offsetY - settings.tubeHeight * 0.5f);

            if (handles.generatorState is not SizeHandles size)
                handles.generatorState = size = new SizeHandles(handles, center, normal);

            // while an angle or a circle is hovered or dragged, only it is measured
            var focus = AngleHandles(handles, normal, topPoint, bottomPoint);
            focus |= settings.isElliptical ? EllipseHandles(handles, size, normal, center) : CircleHandles(handles, size, center);

            // between the top and bottom points, as the stairs have it
            handles.DrawLine(topPoint, bottomPoint, lineMode: LineMode.NoZTest, thickness: 1.0f, dashSize: 2.0f);

            // the side opposite the dragged one stays where it is
            var bottomDragged = handles.DoDirectionHandle(ref bottomPoint, -normal);
            var topDragged    = handles.DoDirectionHandle(ref topPoint, normal);
            if (bottomDragged || topDragged)
                (settings.tubeHeight, settings.offsetY) = ChiselGeneratorLimits.SizeAndMiddle(bottomPoint.y, topPoint.y, ChiselTorus.kMinTubeDiameter, highDragged: topDragged);

            // one being typed in stays
            if (focus && !handles.isEditingMeasurement)
                return;

            var bottom = settings.offsetY - settings.tubeHeight * 0.5f;
            var height = settings.tubeHeight;
            if (!settings.isElliptical)
            {
                // round: one diameter, and its height, as the cylinder has them
                var diameter = settings.outerDiameter;
                handles.DoDiameterMeasurement(ref diameter, normal * (bottom + height), normal * bottom, name: "Outer Diameter");
                size.ResizeX(ref settings, diameter);
                handles.DoHeightMeasurement(ref height, normal * bottom, normal * (bottom + height), settings.outerDiameter * 0.5f);
            } else
            {
                // the sizes of the box around it
                var box = new Bounds(normal * settings.offsetY, new Vector3(settings.outerDiameter, height, settings.outerDiameterZ));
                if (handles.DoBoxMeasurements(ref box))
                {
                    size.ResizeX(ref settings, box.size.x);
                    size.ResizeZ(ref settings, box.size.z);
                    height = box.size.y;
                }
            }
            // a typed height keeps its bottom where it is
            if (height != settings.tubeHeight)
                (settings.tubeHeight, settings.offsetY) = ChiselGeneratorLimits.SizeAndMiddle(bottom, bottom + height, ChiselTorus.kMinTubeDiameter, highDragged: true);
        }

        // Where it starts, a knob on a ring around its bottom, and where it ends, one around its top, both counted from the
        // same zero and with a line to it from the hole.
        // Where it ends stays when its start is dragged; neither can be dragged past the other. Returns whether one has focus
        bool AngleHandles(IChiselHandles handles, Vector3 normal, Vector3 topPoint, Vector3 bottomPoint)
        {
            // the rings are as wide and deep as the torus, so each knob is at the end it moves
            var radius      = settings.OuterDiameters * 0.5f;
            var ring        = new BrushMeshFactory.TorusRing(in settings);
            var innerStart  = InnerCorner(ring.Inner(0), bottomPoint);
            var innerEnd    = InnerCorner(ring.Inner(settings.horizontalSegments), topPoint);
            Vector3 InnerCorner(float2 corner, Vector3 height) => new(corner.x, height.y, corner.y);
            var startAngle  = settings.startAngle;
            var end         = settings.startAngle + settings.totalAngle;
            var endAngle    = end;
            var startDragged = handles.DoAngleRingHandle(ref startAngle, bottomPoint, normal, Vector3.left, radius.x, "Change Start Angle", name: "Start Angle", lineFrom: innerStart, sideRadius: radius.y);
            var focus        = handles.lastHandleHadFocus | handles.lastHandleIsDragged;
            var endDragged   = handles.DoAngleRingHandle(ref endAngle, topPoint, normal, Vector3.left, radius.x, "Change End Angle", name: "End Angle", lineFrom: innerEnd, sideRadius: radius.y);
            focus |= handles.lastHandleHadFocus | handles.lastHandleIsDragged;

            if (startDragged)
            {
                settings.totalAngle = math.clamp(end - startAngle, ChiselTorus.kMinTotalAngle, ChiselTorus.kMaxTotalAngle);
                settings.startAngle = end - settings.totalAngle;
            }
            if (endDragged)
                settings.totalAngle = math.clamp(endAngle - settings.startAngle, ChiselTorus.kMinTotalAngle, ChiselTorus.kMaxTotalAngle);
            return focus;
        }

        // The circles round its outside and its hole, dragged anywhere along them; elliptical, their quarters, each dragging
        // its x or z diameter alone
        sealed class SizeHandles
        {
            public readonly IChiselEllipsoidHandle   outer, inner;
            public readonly IChiselEllipsoidHandle[] outerQuarters, innerQuarters;
            KeptWidth keptX, keptZ;

            public SizeHandles(IChiselHandleAllocation handles, Vector3 center, Vector3 normal)
            {
                outer         = handles.CreateEllipsoidHandle(center, normal, 0, 0);
                inner         = handles.CreateEllipsoidHandle(center, normal, 0, 0);
                outerQuarters = handles.CreateEllipseQuarters(normal);
                innerQuarters = handles.CreateEllipseQuarters(normal);
            }

            public void ResizeX(ref ChiselTorus settings, float diameter) { keptX.Resize(ref settings.outerDiameter,  ref settings.tubeWidth,  diameter); }
            public void ResizeZ(ref ChiselTorus settings, float diameter) { keptZ.Resize(ref settings.outerDiameterZ, ref settings.tubeWidthZ, diameter); }
        }

        // Resizes the outside around a tube that stays as wide, or as wide as fits without a hole. One made narrower for that
        // gets its width back when there is room again, unless something else changed it or the outside
        struct KeptWidth
        {
            float outer, tube, wanted;

            public void Resize(ref float outerDiameter, ref float tubeWidth, float diameter)
            {
                if (diameter == outerDiameter)
                    return;
                if (outerDiameter != outer || tubeWidth != tube)
                    wanted = tubeWidth;
                outerDiameter = outer = math.max(diameter, ChiselTorus.kMinTubeDiameter * 2);
                tubeWidth     = tube  = math.clamp(wanted, ChiselTorus.kMinTubeDiameter, outer * 0.5f);
            }
        }

        static float TubeWidth(float outerDiameter, float innerDiameter)
        {
            return math.clamp((outerDiameter - innerDiameter) * 0.5f, ChiselTorus.kMinTubeDiameter, outerDiameter * 0.5f);
        }

        // Round: its outside and its hole, each a circle to drag, with points on it: without a hole there is no circle, and
        // the points in its middle are dragged out
        bool CircleHandles(IChiselHandles handles, SizeHandles size, Vector3 center)
        {
            var outerDiameter = settings.outerDiameter;
            var innerDiameter = settings.InnerDiameter;
            var innerBefore   = innerDiameter;
            handles.DoDraggableCircle(ref outerDiameter, center, size.outer, "Outer Radius");
            var focus = handles.lastHandleHadFocus;
            handles.DoDraggableCircle(ref innerDiameter, center, size.inner, "Inner Radius");
            focus |= handles.lastHandleHadFocus;

            PointHandles(handles, ref outerDiameter, ref outerDiameter, center, facing: 1);
            PointHandles(handles, ref innerDiameter, ref innerDiameter, center, facing: -1);
            if (innerDiameter != innerBefore)
                settings.tubeWidth = TubeWidth(settings.outerDiameter, innerDiameter);
            size.ResizeX(ref settings, outerDiameter);
            return focus;
        }

        // Elliptical: its outside and its hole, each an ellipse whose x and z diameters are dragged alone, with a point at
        // either end of both
        bool EllipseHandles(IChiselHandles handles, SizeHandles size, Vector3 normal, Vector3 center)
        {
            var outer       = settings.OuterDiameters;
            var inner       = math.max(0, outer - (settings.TubeWidths * 2));
            var innerBefore = inner;
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(size.outerQuarters, center, normal, Vector3.zero, outer.x, outer.y, 0);
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(size.innerQuarters, center, normal, Vector3.zero, inner.x, inner.y, 0);

            var focus = handles.DoDraggableEllipse(ref outer.x, ref outer.y, center, Vector3.right, Vector3.forward, size.outerQuarters);
            focus |= handles.DoDraggableEllipse(ref inner.x, ref inner.y, center, Vector3.right, Vector3.forward, size.innerQuarters);
            PointHandles(handles, ref outer.x, ref outer.y, center, facing: 1);
            PointHandles(handles, ref inner.x, ref inner.y, center, facing: -1);

            if (inner.x != innerBefore.x) settings.tubeWidth  = TubeWidth(settings.outerDiameter,  inner.x);
            if (inner.y != innerBefore.y) settings.tubeWidthZ = TubeWidth(settings.outerDiameterZ, inner.y);
            size.ResizeX(ref settings, outer.x);
            size.ResizeZ(ref settings, outer.y);
            return focus;
        }

        // The points at the ends of a circle's or ellipse's diameters, facing out of the torus: away from its middle (1) on its
        // outside, towards it (-1) in its hole. Round, both diameters are the same one
        static void PointHandles(IChiselHandles handles, ref float diameterX, ref float diameterZ, Vector3 center, float facing)
        {
            var snapping = handles.moveSnappingSteps;
            PointHandle(handles, ref diameterX, center, Vector3.right,   facing, snapping.x);
            PointHandle(handles, ref diameterX, center, Vector3.left,    facing, snapping.x);
            PointHandle(handles, ref diameterZ, center, Vector3.forward, facing, snapping.z);
            PointHandle(handles, ref diameterZ, center, Vector3.back,    facing, snapping.z);
        }

        // dragged past the middle it grows again, so without a hole it's dragged open either way
        static void PointHandle(IChiselHandles handles, ref float diameter, Vector3 center, Vector3 side, float facing, float snappingStep)
        {
            var point = center + side * (diameter * 0.5f);
            if (handles.DoDirectionHandle(ref point, side * facing, snappingStep))
                diameter = math.abs(Vector3.Dot(point - center, side)) * 2;
        }
        #endregion
    }
}