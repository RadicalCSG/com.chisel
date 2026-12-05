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
            tubeRotation        = 0,
            startAngle          = 0.0f,
            totalAngle          = 360.0f,
            horizontalSegments  = 8,
            verticalSegments    = 8,
            fitCircle           = true,
            smoothingGroup      = 1
        };
		public static ref readonly ChiselTorus DefaultSettings => ref kDefaultSettings;

        // elliptical: a round torus as wide as outerDiameter, stretched along z to outerDiameterZ (its tube with it), so
        // each segment stays a convex brush with flat faces; not elliptical, outerDiameterZ is outerDiameter
        [MarshalAs(UnmanagedType.U1)]
		public bool     isElliptical;

        // Shown as "Outer Diameter X" when elliptical, else "Outer Diameter"
        [ConditionalNamePart("{ellipsoid}", " X", "", nameof(isElliptical)), ConditionalName("Outer Diameter{ellipsoid}")]
		public float    outerDiameter;

        // Only shown when elliptical
        [ConditionalHide(nameof(isElliptical))]
		public float    outerDiameterZ;
        public float    tubeWidth;
        public float    tubeHeight;
        public float    tubeRotation;
        public float    startAngle;
        public float    totalAngle;
        public int      verticalSegments;
        public int      horizontalSegments;

        [MarshalAs(UnmanagedType.U1)]
        public bool     fitCircle;

        // the smoothing group of its tube, all its brushes' (0 for none)
        public uint     smoothingGroup;


        #region Properties

        const float kMinTubeDiameter = 0.1f;

        // the inner diameter along x; along z it is stretched by DepthScale
        public float InnerDiameter { get { return math.max(0, outerDiameter - (tubeWidth * 2)); } set { tubeWidth = math.max(kMinTubeDiameter, (outerDiameter - value) * 0.5f); } }

        // how much the round torus is stretched along z
        public readonly float DepthScale => (isElliptical && outerDiameter > 0) ? outerDiameterZ / outerDiameter : 1.0f;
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
            using var vertices = BrushMeshFactory.GenerateTorusVertices(outerDiameter,
                                                                    DepthScale,
                                                                    tubeWidth,
                                                                    tubeHeight,
                                                                    tubeRotation,
                                                                    startAngle,
                                                                    totalAngle,
                                                                    verticalSegments,
                                                                    horizontalSegments,
                                                                    fitCircle,
                                                                    Allocator.Temp);

            if (!BrushMeshFactory.GenerateTorus(generatedBrushMeshes,
                                                in vertices,
                                                verticalSegments,
                                                horizontalSegments,
                                                smoothingGroup,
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
            outerDiameterZ      = isElliptical ? math.max(outerDiameterZ, kMinTubeDiameter) : outerDiameter;

            horizontalSegments	= math.max(horizontalSegments, 3);
            verticalSegments	= math.max(verticalSegments, 3);

            totalAngle			= math.clamp(totalAngle, 1, 360);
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

            var topPoint	= normal * (settings.tubeHeight * 0.5f);
            var bottomPoint	= normal * (-settings.tubeHeight * 0.5f);

            if (settings.isElliptical)
                EllipseHandles(handles, normal);
            else
            {
                var outerRadius = settings.outerDiameter * 0.5f;
                var innerRadius = settings.InnerDiameter * 0.5f;
                handles.DoRadiusHandle(ref outerRadius, normal, float3.zero);
                handles.DoRadiusHandle(ref innerRadius, normal, float3.zero);
                if (handles.modified)
                {
                    settings.outerDiameter = outerRadius * 2.0f;
                    settings.InnerDiameter = innerRadius * 2.0f;
                }
            }
            var previousModified = handles.modified;
            handles.DoDirectionHandle(ref bottomPoint, -normal);
            handles.DoDirectionHandle(ref topPoint, normal);
            if (previousModified != handles.modified)
                settings.tubeHeight = (topPoint.y - bottomPoint.y);

            // the sizes of the box around it; a typed width or depth sets the outer diameter along it (both when round),
            // keeping the tube as wide
            var box        = new Bounds(Vector3.zero, new Vector3(settings.outerDiameter, settings.tubeHeight, settings.isElliptical ? settings.outerDiameterZ : settings.outerDiameter));
            var sizeBefore = box.size;
            if (handles.DoBoxMeasurements(ref box))
            {
                var size = box.size;
                if (size.x != sizeBefore.x) settings.outerDiameter = size.x;
                if (size.z != sizeBefore.z)
                {
                    if (settings.isElliptical) settings.outerDiameterZ = size.z;
                    else                       settings.outerDiameter  = size.z;
                }
                if (size.y != sizeBefore.y) settings.tubeHeight    = size.y;
            }
        }

        // The quarters of its outside and of its hole, each dragging its x or z diameter alone
        sealed class EllipseQuarters
        {
            public IChiselEllipsoidHandle[] outer;
            public IChiselEllipsoidHandle[] inner;
        }

        // Elliptical: its outside and its hole, each an ellipse whose x or z diameter is dragged. The hole is the outside
        // less the tube, stretched along z as the torus is: its z diameter dragged sets the tube's width through its x
        void EllipseHandles(IChiselHandles handles, Vector3 normal)
        {
            var quarters = handles.generatorState as EllipseQuarters;
            if (quarters == null)
                handles.generatorState = quarters = new EllipseQuarters { outer = handles.CreateEllipseQuarters(normal), inner = handles.CreateEllipseQuarters(normal) };

            var scale  = settings.DepthScale;
            var outerX = settings.outerDiameter;
            var outerZ = settings.outerDiameterZ;
            var innerX = settings.InnerDiameter;
            var innerZ = innerX * scale;
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters.outer, Vector3.zero, normal, Vector3.zero, outerX, outerZ, 0);
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters.inner, Vector3.zero, normal, Vector3.zero, innerX, innerZ, 0);

            var previousModified = handles.modified;
            var innerZBefore     = innerZ;
            handles.DoDraggableEllipse(ref outerX, ref outerZ, Vector3.zero, Vector3.right, Vector3.forward, quarters.outer);
            handles.DoDraggableEllipse(ref innerX, ref innerZ, Vector3.zero, Vector3.right, Vector3.forward, quarters.inner);
            if (previousModified == handles.modified)
                return;
            if (innerZ != innerZBefore && scale > 0)
                innerX = innerZ / scale;
            settings.outerDiameter  = outerX;
            settings.outerDiameterZ = outerZ;
            settings.InnerDiameter  = innerX;
        }
        #endregion
    }
}