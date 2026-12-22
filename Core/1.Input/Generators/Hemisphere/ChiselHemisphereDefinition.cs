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
            shape               = SphereShape.UVSphere,
            cubeSegments        = 4,
            horizontalSegments	= 8,
            verticalSegments	= 8,
            textureLayout       = DomeLayout.Around,
            fitTexture          = true
        };
		public static ref readonly ChiselHemisphere DefaultSettings => ref kDefaultSettings;


		[DistanceValue, SceneHandle] public float3   diameterXYZ;
        [Tooltip("What it is made of: rings that come together at a pole, or a cube's sides rounded into it, each a surface of its own")]
        [EnumToggleButtons, PlacementOption] public SphereShape shape;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere), PlacementOption]
        public int                      horizontalSegments;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere), PlacementOption]
        public int                      verticalSegments;
        [ConditionalHide(nameof(shape), SphereShape.UVSphere), Tooltip("How many squares each side of the cube is wide, an even number"), PlacementOption]
        public int                      cubeSegments;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere), Tooltip("How the texture lies on its rounded top")]
        [EnumToggleButtons] public DomeLayout               textureLayout;
        [Tooltip("On, the texture is stretched to fit it exactly once, without a seam. Off, the texture keeps its own size, with a seam where its ends meet")]
        public bool                     fitTexture;


        internal readonly CubeSphere Cube => new(cubeSegments, dome: true);
        internal readonly float3 CubeRadius => diameterXYZ * new float3(0.5f, 1, 0.5f);

        #region Generate
        public readonly BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                                                       Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GenerateCubeSphere(Cube, 0, CubeRadius, fitTexture,
                                                    ref surfaceDefinitionBlob.Value, out var cubeMesh, allocator);// Indirect
                return cubeMesh;
            }
            if (!BrushMeshFactory.GenerateHemisphere(diameterXYZ,
                                                     horizontalSegments,
                                                     verticalSegments,
                                                     textureLayout,
                                                     fitTexture,
                                                     in surfaceDefinitionBlob,
                                                     out var newBrushMesh,
                                                     allocator))// Indirect
				return default;
            return newBrushMesh;
        }
        #endregion

        #region Surfaces
        public int RequiredSurfaceCount { get { return SurfaceCount; } }

        readonly int SurfaceCount => shape == SphereShape.CubeSphere ? CubeSphere.kSides : 2;

        // its flat base and its rounded top, or of a cube sphere, the top's middle, then its sides
        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return shape == SphereShape.CubeSphere ? CubeSphere.NameOf(index) : index == 0 ? ChiselSurfaceNames.Bottom : index == 1 ? ChiselSurfaceNames.Top : null; }

        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return true; }

        // its flat base never is smoothed
        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { SphereSmoothing.Start(ref surfaceDefinition, 1); }

        // where its faces meet, of all of its surfaces but its base
        [BurstDiscard]
        public readonly Smoothing Round(ChiselSurface[] surfaces) { return SphereSmoothing.Read(surfaces, 1, SurfaceCount, shape); }

        [BurstDiscard]
        public readonly void SetRound(ChiselSurface[] surfaces, Smoothing value) { SphereSmoothing.Write(surfaces, 1, SurfaceCount, value); }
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
            cubeSegments        = CubeSphere.ValidSegments(cubeSegments, dome: true);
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
    public class ChiselHemisphereDefinition : SerializedBrushGenerator<ChiselHemisphere>
    {
        public const string kNodeTypeName = "Hemisphere";

        #region OnEdit
        //
        //


        // its base, its rings and the lines from its base to its top through them, of vertices from
        // BrushMeshFactory.GenerateHemisphereVertices
        internal static void DrawOutline(IChiselHandleRenderer renderer, int sides, int verticalSegments, Vector3[] vertices)
        {
            // its top, when it has segments, is the first vertex, the pole its last ring goes to
            var topCap			= verticalSegments > 0;
            var extraVertices	= topCap ? 1 : 0;
            var rings			= new VertexRings(extraVertices, sides, (vertices.Length - extraVertices) / sides, lastPole: topCap ? 0 : -1);
            var bottomRing		= 0;

            var edgeColor    = renderer.color;
            var segmentColor = ChiselHandleColors.Segment(edgeColor);

            for (int i = 0; i < rings.count; i++)
            {
                renderer.color = (i == bottomRing) ? edgeColor : segmentColor;
                renderer.RenderRing(vertices, rings, i);
            }

            renderer.color = segmentColor;
            renderer.RenderLinesThroughRings(vertices, rings);
            renderer.color = edgeColor;
        }


        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            if (settings.shape == SphereShape.CubeSphere)
            {
                var cubeLines = new System.Collections.Generic.List<Vector3>();
                BrushMeshFactory.GetCubeSphereLines(settings.Cube, 0, settings.CubeRadius, cubeLines);
                CubeSphereOutline.Draw(renderer, cubeLines);
                return;
            }
            Vector3[] vertices = null;
            if (BrushMeshFactory.GenerateHemisphereVertices(ref settings, ref vertices))
                DrawOutline(renderer, settings.horizontalSegments, settings.verticalSegments, vertices);
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;
            var normal			= Vector3.up;

            handles.color = handles.GetStateColor(baseColor, false, false);
            handles.DrawGeneratorOutline(this);
            handles.color = baseColor;
            

            var topPoint	= normal * settings.diameterXYZ.y;

            if (settings.diameterXYZ.y < 0)
                normal = -normal;

            // the quarters of its base, each dragging its x or its z diameter alone
            var quarters = handles.generatorState as IChiselEllipsoidHandle[];
            if (quarters == null)
                handles.generatorState = quarters = handles.CreateEllipseQuarters(normal);
            var diameterX = settings.diameterXYZ.x;
            var diameterZ = settings.diameterXYZ.z;
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters, Vector3.zero, normal, -normal, diameterX, diameterZ);

            var heightDragged = false;
            bool previousModified;
            previousModified = handles.modified;
            {
                handles.color = baseColor;
                handles.DoDraggableEllipse(ref diameterX, ref diameterZ, Vector3.zero, Vector3.right, Vector3.forward, quarters);

                {
                    var isTopBackfaced		= false;
                    
                    handles.backfaced = isTopBackfaced;
                    heightDragged |= handles.DoDirectionHandle(ref topPoint, normal);
                    handles.backfaced = false;
                }
            }
            if (previousModified != handles.modified)
            {
                var diameter = settings.diameterXYZ;
                // a drag that would make it flat isn't taken; its base stays where it is
                if (handles.TryGetHeight(0, topPoint.y, heightDragged, out var height))
                    diameter.y = height;
                diameter.x = diameterX;
                diameter.z = diameterZ;
                settings.diameterXYZ = diameter;
            }

            // its sizes, as when it was placed
            var box        = new Bounds(new Vector3(0, settings.diameterXYZ.y * 0.5f, 0), math.abs(settings.diameterXYZ));
            var sizeBefore = box.size;
            if (handles.DoRoundMeasurements(ref box))
                settings.diameterXYZ = ChiselGeneratorLimits.TypedSize(settings.diameterXYZ, sizeBefore, box.size);
        }
        #endregion
    }
}