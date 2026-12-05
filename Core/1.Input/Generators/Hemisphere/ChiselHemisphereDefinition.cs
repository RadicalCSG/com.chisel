using System;
using Unity.Collections;
using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselHemisphere : IBrushGenerator, IChiselSurfaceNames
    {
        readonly static ChiselHemisphere kDefaultSettings = new()
		{
            diameterXYZ		    = new float3(1.0f, 0.5f, 1.0f),
            rotation			= 0.0f,
            horizontalSegments	= 8,
            verticalSegments	= 8
        };
		public static ref readonly ChiselHemisphere DefaultSettings => ref kDefaultSettings;


		[DistanceValue] public float3   diameterXYZ;
        public float                    rotation;
        public int                      horizontalSegments;
        public int                      verticalSegments;


        #region Generate
        public readonly BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                                                       Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (!BrushMeshFactory.GenerateHemisphere(diameterXYZ,
                                                     rotation,
                                                     horizontalSegments,
                                                     verticalSegments,
                                                     in surfaceDefinitionBlob,
                                                     out var newBrushMesh,
                                                     allocator))// Indirect
				return default;
            return newBrushMesh;
        }
        #endregion

        #region Surfaces
        public int RequiredSurfaceCount { get { return 2; } }

        // its flat base and its rounded top
        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return index == 0 ? ChiselSurfaceNames.Bottom : index == 1 ? ChiselSurfaceNames.Top : null; }

        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return true; }

        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { }
        #endregion

        #region Validation
        public const float kMinDiameter = 0.01f;

        public bool Validate()
        {
            diameterXYZ.x = math.max(kMinDiameter, math.abs(diameterXYZ.x));
            diameterXYZ.y = ChiselGeneratorLimits.NotZero(diameterXYZ.y);   // a negative height stays (built downwards), 0 is never kept
            diameterXYZ.z = math.max(kMinDiameter, math.abs(diameterXYZ.z));

            horizontalSegments	= math.max(horizontalSegments, 3);
            verticalSegments	= math.max(verticalSegments, 1);
            return true;
        }

        public void GetMessages(IChiselMessageHandler messages)
        {
        }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    [Serializable]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselHemisphereDefinition : SerializedBrushGenerator<ChiselHemisphere>
    {
        public const string kNodeTypeName = "Hemisphere";

        //[NamedItems("Bottom", overflow = "Side {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //


        const float kLineDash					= 2.0f;
        const float kVertLineThickness			= 0.75f;
        const float kHorzLineThickness			= 1.0f;
        const float kCapLineThickness			= 2.0f;

        // its base, its rings and the lines from its base to its top through them, of vertices from
        // BrushMeshFactory.GenerateHemisphereVertices
        // dotted, as a placement preview: drawn as the cylinder's is
        internal static void DrawOutline(IChiselHandleRenderer renderer, int sides, int verticalSegments, Vector3[] vertices, LineMode lineMode, bool dotted = false)
        {
            var topSegments		= math.max(verticalSegments,    0);
            var bottomCap		= false;
            var topCap			= (topSegments    != 0);
            var extraVertices	= ((topCap) ? 1 : 0) + ((bottomCap) ? 1 : 0);
            var bottomVertex	= 0;
            //var topVertex		= (bottomCap) ? 1 : 0;
            
            var rings			= (vertices.Length - extraVertices) / sides;
            var bottomRing		= 0;

            var prevColor = renderer.color;
            var color = prevColor;
            color.a *= 0.6f;

            for (int i = 0, j = extraVertices; i < rings; i++, j += sides)
            {
                renderer.color = ((i == bottomRing) ? prevColor : color);
                if (dotted)
                    renderer.RenderOutline(vertices, j, sides);
                else
                    renderer.DrawLineLoop(vertices, j, sides, lineMode: lineMode, thickness: ((i == bottomRing) ? kCapLineThickness : kHorzLineThickness), dashSize: ((i == bottomRing) ? 0 : kLineDash));
            }

            renderer.color = color;
            for (int k = 0; k < sides; k++)
            {
                for (int i = 0, j = extraVertices; i < rings - 1; i++, j += sides)
                    Line(renderer, vertices[j + k], vertices[j + k + sides], lineMode, dotted);
                if (topCap)
                    Line(renderer, vertices[bottomVertex], vertices[extraVertices + k + ((rings - 1) * sides)], lineMode, dotted);
            }
            renderer.color = prevColor;
        }

        static void Line(IChiselHandleRenderer renderer, Vector3 from, Vector3 to, LineMode lineMode, bool dotted)
        {
            if (dotted)
                renderer.RenderLine(from, to);
            else
                renderer.DrawLine(from, to, lineMode: lineMode, thickness: kVertLineThickness);
        }
        

        static Vector3[] vertices = null;

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;
            var normal			= Vector3.up;

            if (BrushMeshFactory.GenerateHemisphereVertices(ref settings, ref vertices))
            {
                handles.color = handles.GetStateColor(baseColor, false, false);
                DrawOutline(handles, settings.horizontalSegments, settings.verticalSegments, vertices, lineMode: LineMode.ZTest);

                handles.color = handles.GetStateColor(baseColor, false, true);
                DrawOutline(handles, settings.horizontalSegments, settings.verticalSegments, vertices, lineMode: LineMode.NoZTest);
                handles.color = baseColor;
            }
            

            var topPoint	= normal * settings.diameterXYZ.y;

            if (settings.diameterXYZ.y < 0)
                normal = -normal;

            // the quarters of its base, each dragging its x or its z diameter alone
            var quarters = handles.generatorState as IChiselEllipsoidHandle[];
            if (quarters == null)
                handles.generatorState = quarters = handles.CreateEllipseQuarters(normal);
            var diameterX = settings.diameterXYZ.x;
            var diameterZ = settings.diameterXYZ.z;
            var rotate    = quaternion.AxisAngle(new float3(0, 1, 0), math.radians(settings.rotation));
            var xVector   = (Vector3)math.mul(rotate, new float3(1, 0, 0));
            var zVector   = (Vector3)math.mul(rotate, new float3(0, 0, 1));
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters, Vector3.zero, normal, -normal, diameterX, diameterZ, settings.rotation);

            bool previousModified;
            previousModified = handles.modified;
            {
                handles.color = baseColor;
                handles.DoDraggableEllipse(ref diameterX, ref diameterZ, Vector3.zero, xVector, zVector, quarters);

                {
                    var isTopBackfaced		= false;
                    
                    handles.backfaced = isTopBackfaced;
                    handles.DoDirectionHandle(ref topPoint, normal);
                    handles.backfaced = false;
                }
            }
            if (previousModified != handles.modified)
            {
                var diameter = settings.diameterXYZ;
                // a drag that would make it flat isn't taken
                if (math.abs(topPoint.y) >= ChiselGeneratorLimits.kMinSize)
                    diameter.y = topPoint.y;
                diameter.x = diameterX;
                diameter.z = diameterZ;
                settings.diameterXYZ = diameter;
            }

            // the sizes of the box around it, as when it was placed
            var box        = new Bounds(new Vector3(0, settings.diameterXYZ.y * 0.5f, 0), math.abs(settings.diameterXYZ));
            var sizeBefore = box.size;
            if (handles.DoBoxMeasurements(ref box))
            {
                // a typed size changes that size alone
                var size     = box.size;
                var diameter = settings.diameterXYZ;
                if (size.x != sizeBefore.x) diameter.x = size.x;
                if (size.z != sizeBefore.z) diameter.z = size.z;
                if (size.y != sizeBefore.y) diameter.y = (diameter.y < 0 ? -1 : 1) * size.y;
                settings.diameterXYZ = diameter;
            }
        }
        #endregion
    }
}