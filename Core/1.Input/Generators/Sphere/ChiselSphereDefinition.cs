using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselSphere : IBrushGenerator, IChiselSurfaceNames
    {
        readonly static ChiselSphere kDefaultSettings = new()
		{
            diameterXYZ		    = new float3(1),
            offsetY             = 0,
            rotation		    = 0.0f,
            shape               = SphereShape.UVSphere,
            cubeSegments        = 4,
            horizontalSegments  = 12,
            verticalSegments    = 12,
            generateFromCenter  = false,
            fitTexture          = true,
            repeatsAcross       = 1,
            repeatsUp           = 1
        };
		public static ref readonly ChiselSphere DefaultSettings => ref kDefaultSettings;

		[DistanceValue] public float3	diameterXYZ;
        public float    offsetY;
        public bool     generateFromCenter;
        public float    rotation;
        [Tooltip("What it is made of: rings that come together at a pole, or a cube's sides rounded into it, each a surface of its own")]
        public SphereShape shape;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere)]
        public int	    horizontalSegments;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere)]
        public int	    verticalSegments;
        [ConditionalHide(nameof(shape), SphereShape.UVSphere), Tooltip("How many squares each side of the cube is wide")]
        public int      cubeSegments;
        [Tooltip("Whether the texture repeats a whole number of times, whatever its size, so it has no seam; otherwise it keeps its own size")]
        public bool     fitTexture;
        [ConditionalHide(nameof(fitTexture)), Tooltip("How many times the texture repeats round it, or across each side of a cube sphere")]
        public int      repeatsAcross;
        [ConditionalHide(nameof(fitTexture)), Tooltip("How many times the texture repeats from its bottom to its top, or up each side of a cube sphere")]
        public int      repeatsUp;


        internal readonly CubeSphere Cube => new(cubeSegments, dome: false);
        internal readonly float3 CubeRadius => math.abs(diameterXYZ) * 0.5f;
        internal readonly float3 CubeCentre => new(0, offsetY + (generateFromCenter ? 0 : diameterXYZ.y * 0.5f), 0);

        #region Generate
        public readonly BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                                                       Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GenerateCubeSphere(Cube, CubeCentre, CubeRadius, math.radians(rotation), fitTexture, new int2(repeatsAcross, repeatsUp),
                                                    ref surfaceDefinitionBlob.Value, out var cubeMesh, allocator);// Indirect
                return cubeMesh;
            }
            if (!BrushMeshFactory.GenerateSphere(diameterXYZ,
                                                 offsetY,
                                                 rotation,
                                                 generateFromCenter,
                                                 horizontalSegments,
                                                 verticalSegments,
                                                 fitTexture,
                                                 new int2(repeatsAcross, repeatsUp),
                                                 in surfaceDefinitionBlob,
                                                 out var newBrushMesh,
                                                 allocator))// Indirect
				return default;
            return newBrushMesh;
        }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return SurfaceCount; } }

        readonly int SurfaceCount => shape == SphereShape.CubeSphere ? CubeSphere.kSides : 2;

        // its bottom half and its top half, or a cube sphere's sides
        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return shape == SphereShape.CubeSphere ? CubeSphere.NameOf(index) : index == 0 ? ChiselSurfaceNames.Bottom : index == 1 ? ChiselSurfaceNames.Top : null; }

        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return true; }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { SphereSmoothing.Start(ref surfaceDefinition, 0); }

        // where its faces meet, of all of its surfaces
        [BurstDiscard]
        public readonly Smoothing Round(ChiselSurface[] surfaces) { return SphereSmoothing.Read(surfaces, 0, SurfaceCount, shape); }

        [BurstDiscard]
        public readonly void SetRound(ChiselSurface[] surfaces, Smoothing value) { SphereSmoothing.Write(surfaces, 0, SurfaceCount, value); }
        #endregion

        #region Validation
        public const float kMinSphereDiameter = 0.01f;

        public bool Validate()
        {
            diameterXYZ.x       = math.max(kMinSphereDiameter, math.abs(diameterXYZ.x));
            diameterXYZ.y       = ChiselGeneratorLimits.NotZero(diameterXYZ.y);   // a negative height stays, 0 is never kept
            diameterXYZ.z       = math.max(kMinSphereDiameter, math.abs(diameterXYZ.z));

            horizontalSegments  = math.max(horizontalSegments, 3);
            verticalSegments	= math.max(verticalSegments, 2);
            cubeSegments        = CubeSphere.ValidSegments(cubeSegments, dome: false);
            repeatsAcross       = math.max(repeatsAcross, 1);
            repeatsUp           = math.max(repeatsUp, 1);
            return true;
        }

        [BurstDiscard]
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
    public class ChiselSphereDefinition : SerializedBrushGenerator<ChiselSphere>
    {
        public const string kNodeTypeName = "Sphere";

        //[NamedItems(overflow = "Side {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //


        const float kLineDash					= 2.0f;
        const float kVertLineThickness			= 0.75f;
        const float kHorzLineThickness			= 1.0f;

        // its rings and the lines from pole to pole through them, of vertices from BrushMeshFactory.CreateSphereVertices
        // dotted, as a placement preview: drawn as the cylinder's is
        internal static void DrawOutline(IChiselHandleRenderer renderer, int sides, Vector3[] vertices, LineMode lineMode, bool dotted = false)
        {

            var extraVertices	= 2;
            var bottomVertex	= 1;
            var topVertex		= 0;
            
            var rings			= (vertices.Length - extraVertices) / sides;

            var prevColor = renderer.color;
            var color = prevColor;
            color.a *= 0.6f;

            renderer.color = color;
            for (int i = 0, j = extraVertices; i < rings; i++, j += sides)
            {
                if (dotted)
                    renderer.RenderOutline(vertices, j, sides);
                else
                    renderer.DrawLineLoop(vertices, j, sides, lineMode: lineMode, thickness: kHorzLineThickness, dashSize: kLineDash);
            }

            for (int k = 0; k < sides; k++)
            {
                Line(renderer, vertices[topVertex], vertices[extraVertices + k], lineMode, dotted);
                for (int i = 0, j = extraVertices; i < rings - 1; i++, j += sides)
                    Line(renderer, vertices[j + k], vertices[j + k + sides], lineMode, dotted);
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
        readonly static System.Collections.Generic.List<Vector3> cubeLines = new();

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;
            var normal			= Vector3.up;

            if (settings.shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GetCubeSphereLines(settings.Cube, settings.CubeCentre, settings.CubeRadius, math.radians(settings.rotation), cubeLines);
                CubeSphereOutline.Draw(handles, cubeLines, baseColor);
            } else
            if (BrushMeshFactory.GenerateSphereVertices(this, ref vertices))
            {
                handles.color = handles.GetStateColor(baseColor, false, false);
                DrawOutline(handles, settings.horizontalSegments, vertices, lineMode: LineMode.ZTest);

                handles.color = handles.GetStateColor(baseColor, false, true);
                DrawOutline(handles, settings.horizontalSegments, vertices, lineMode: LineMode.NoZTest);
                handles.color = baseColor;
            }

            Vector3 center, topPoint, bottomPoint;
            if (!settings.generateFromCenter)
            {
                center      = normal * (settings.offsetY + (settings.diameterXYZ.y * 0.5f));
                topPoint    = normal * (settings.offsetY + settings.diameterXYZ.y);
                bottomPoint = normal * (settings.offsetY);
            } else
            {
                center      = normal * (settings.offsetY);
                topPoint    = normal * (settings.offsetY + (settings.diameterXYZ.y *  0.5f));
                bottomPoint = normal * (settings.offsetY + (settings.diameterXYZ.y * -0.5f));
            }

            if (settings.diameterXYZ.y < 0)
                normal = -normal;

            // the quarters of its equator, each dragging its x or its z diameter alone
            var quarters = handles.generatorState as IChiselEllipsoidHandle[];
            if (quarters == null)
                handles.generatorState = quarters = handles.CreateEllipseQuarters(normal);
            var diameterX = settings.diameterXYZ.x;
            var diameterZ = settings.diameterXYZ.z;
            var rotate    = quaternion.AxisAngle(new float3(0, 1, 0), math.radians(settings.rotation));
            var xVector   = (Vector3)math.mul(rotate, new float3(1, 0, 0));
            var zVector   = (Vector3)math.mul(rotate, new float3(0, 0, 1));
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters, center, normal, Vector3.zero, diameterX, diameterZ, settings.rotation);

            {
                handles.DoDraggableEllipse(ref diameterX, ref diameterZ, center, xVector, zVector, quarters);

                {
                    var isBottomBackfaced	= false;
                    
                    handles.backfaced = isBottomBackfaced;
                    handles.DoDirectionHandle(ref bottomPoint, -normal);
                    handles.backfaced = false;
                }

                {
                    var isTopBackfaced		= false;
                    
                    handles.backfaced = isTopBackfaced;
                    handles.DoDirectionHandle(ref topPoint, normal);
                    handles.backfaced = false;
                }
            }
            if (handles.modified)
            {
                var diameter = settings.diameterXYZ;
                diameter.x = diameterX;
                diameter.z = diameterZ;
                // a drag that would make it flat isn't taken
                if (math.abs(topPoint.y - bottomPoint.y) >= ChiselGeneratorLimits.kMinSize)
                {
                    diameter.y       = topPoint.y - bottomPoint.y;
                    settings.offsetY = bottomPoint.y;
                }
                settings.diameterXYZ = diameter;
            }

            // the sizes of the box around it, as when it was placed
            var boxCenterY = settings.generateFromCenter ? settings.offsetY : settings.offsetY + settings.diameterXYZ.y * 0.5f;
            var box        = new Bounds(new Vector3(0, boxCenterY, 0), math.abs(settings.diameterXYZ));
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