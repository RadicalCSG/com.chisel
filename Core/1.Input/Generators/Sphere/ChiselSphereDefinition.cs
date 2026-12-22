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
            shape               = SphereShape.UVSphere,
            cubeSegments        = 4,
            horizontalSegments  = 12,
            verticalSegments    = 12,
            generateFromCenter  = false,
            fitTexture          = true
        };
		public static ref readonly ChiselSphere DefaultSettings => ref kDefaultSettings;

		[DistanceValue, SceneHandle] public float3	diameterXYZ;
        [DistanceValue, SceneHandle] public float    offsetY;
        [BoolToggleIcons("Origin", "size_from_bottom", "Bottom: it stands on its origin", "size_from_center", "Center: its origin is in its middle")]
        public bool     generateFromCenter;
        [Tooltip("What it is made of: rings that come together at a pole, or a cube's sides rounded into it, each a surface of its own")]
        [EnumToggleButtons, PlacementOption] public SphereShape shape;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere), PlacementOption]
        public int	    horizontalSegments;
        [ConditionalHide(nameof(shape), SphereShape.CubeSphere), PlacementOption]
        public int	    verticalSegments;
        [ConditionalHide(nameof(shape), SphereShape.UVSphere), Tooltip("How many squares each side of the cube is wide"), PlacementOption]
        public int      cubeSegments;
        [Tooltip("On, the texture goes round it exactly once, stretched to its size, without a seam. Off, the texture keeps its own size, with a seam where its ends meet")]
        public bool     fitTexture;


        internal readonly CubeSphere Cube => new(cubeSegments, dome: false);
        internal readonly float3 CubeRadius => math.abs(diameterXYZ) * 0.5f;
        internal readonly float3 CubeCenter => new(0, offsetY + (generateFromCenter ? 0 : diameterXYZ.y * 0.5f), 0);

        #region Generate
        public readonly BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                                                       Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (shape == SphereShape.CubeSphere)
            {
                BrushMeshFactory.GenerateCubeSphere(Cube, CubeCenter, CubeRadius, fitTexture,
                                                    ref surfaceDefinitionBlob.Value, out var cubeMesh, allocator);// Indirect
                return cubeMesh;
            }
            if (!BrushMeshFactory.GenerateSphere(diameterXYZ,
                                                 offsetY,
                                                 generateFromCenter,
                                                 horizontalSegments,
                                                 verticalSegments,
                                                 fitTexture,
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
    public class ChiselSphereDefinition : SerializedBrushGenerator<ChiselSphere>
    {
        public const string kNodeTypeName = "Sphere";

        #region OnEdit
        //
        //


        // its rings and the lines from pole to pole through them, of vertices from BrushMeshFactory.CreateSphereVertices
        internal static void DrawOutline(IChiselHandleRenderer renderer, int sides, Vector3[] vertices)
        {
            // its top and bottom poles first
            const int kTopVertex    = 0;
            const int kBottomVertex = 1;
            const int kPoles        = 2;
            var rings = new VertexRings(kPoles, sides, (vertices.Length - kPoles) / sides, kTopVertex, kBottomVertex);

            var prevColor = renderer.color;
            renderer.color = ChiselHandleColors.Segment(prevColor);
            for (int i = 0; i < rings.count; i++)
                renderer.RenderRing(vertices, rings, i);
            renderer.RenderLinesThroughRings(vertices, rings);
            renderer.color = prevColor;
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            if (settings.shape == SphereShape.CubeSphere)
            {
                var cubeLines = new System.Collections.Generic.List<Vector3>();
                BrushMeshFactory.GetCubeSphereLines(settings.Cube, settings.CubeCenter, settings.CubeRadius, cubeLines);
                CubeSphereOutline.Draw(renderer, cubeLines);
                return;
            }
            Vector3[] vertices = null;
            if (BrushMeshFactory.GenerateSphereVertices(this, ref vertices))
                DrawOutline(renderer, settings.horizontalSegments, vertices);
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;
            var normal			= Vector3.up;

            handles.color = handles.GetStateColor(baseColor, false, false);
            handles.DrawGeneratorOutline(this);
            handles.color = baseColor;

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
            IChiselHandleRendererExtensions.PlaceEllipseQuarters(quarters, center, normal, Vector3.zero, diameterX, diameterZ);

            var heightDragged = false;
            {
                handles.DoDraggableEllipse(ref diameterX, ref diameterZ, center, Vector3.right, Vector3.forward, quarters);

                {
                    var isBottomBackfaced	= false;
                    
                    handles.backfaced = isBottomBackfaced;
                    heightDragged |= handles.DoDirectionHandle(ref bottomPoint, -normal);
                    handles.backfaced = false;
                }

                {
                    var isTopBackfaced		= false;
                    
                    handles.backfaced = isTopBackfaced;
                    heightDragged |= handles.DoDirectionHandle(ref topPoint, normal);
                    handles.backfaced = false;
                }
            }
            if (handles.modified)
            {
                var diameter = settings.diameterXYZ;
                diameter.x = diameterX;
                diameter.z = diameterZ;
                // a drag that would make it flat isn't taken
                if (handles.TryGetHeight(bottomPoint.y, topPoint.y, heightDragged, out var height))
                {
                    diameter.y       = height;
                    settings.offsetY = bottomPoint.y;
                }
                settings.diameterXYZ = diameter;
            }

            // its sizes, as when it was placed
            var boxCenterY = settings.generateFromCenter ? settings.offsetY : settings.offsetY + settings.diameterXYZ.y * 0.5f;
            var box        = new Bounds(new Vector3(0, boxCenterY, 0), math.abs(settings.diameterXYZ));
            var sizeBefore = box.size;
            if (handles.DoRoundMeasurements(ref box, isSphere: true))
                settings.diameterXYZ = ChiselGeneratorLimits.TypedSize(settings.diameterXYZ, sizeBefore, box.size);
        }
        #endregion
    }
}