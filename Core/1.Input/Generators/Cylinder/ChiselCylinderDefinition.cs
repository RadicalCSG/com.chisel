using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public enum CylinderShapeType : byte
    {
        [EnumToggleIcon("cylinder_straight", "Cylinder: as wide at the top as at the bottom")]
        Cylinder,
        [EnumToggleIcon("cylinder_cone", "Cone: comes to a point at the top")]
        Cone,
        [EnumToggleIcon("cylinder_frustum", "Conical Frustum: the top and bottom each as wide as set")]
        ConicalFrustum
    }

    [Serializable]
    public struct ChiselCylinder : IBranchGenerator, IChiselSurfaceNames
    {
        readonly static ChiselCylinder kDefaultSettings = new()
        {
            topDiameterX        = 1.0f,
            topDiameterZ        = 1.0f,
            height              = 1.0f,

            bottomDiameterX     = 1.0f,
            bottomDiameterZ     = 1.0f,
            bottomOffset        = 0.0f,

            isElliptical         = false,
            fitToBounds         = true,
            sides               = 16,
            type                = CylinderShapeType.Cylinder,
            surfaceUVVersion    = kSurfaceUVVersion
        };
		public static ref readonly ChiselCylinder DefaultSettings => ref kDefaultSettings;

		[EnumToggleButtons] public CylinderShapeType type;
        [UnityEngine.Serialization.FormerlySerializedAs("isEllipsoid")]
        [BoolToggleIcons("Outline", "outline_circle", "Round: as wide in every direction", "outline_ellipse", "Elliptical: a width and a depth of its own")]
        public bool     isElliptical;
        [BoolToggleIcons("Fit To Bounds",
                         "corners_on_circle", "Off: its corners are on a circle, or an ellipse, of its size, and its flat sides stay inside that. Click to stretch it to its full width and depth",
                         "fit_to_bounds", "On: stretched to its full width and depth, whatever its number of sides. Click to keep its corners on a circle, or an ellipse", singleButton: true)]
        public bool     fitToBounds;
        public int      sides;

        // a conical frustum's top: its width and, when elliptical, its depth on the same row
        [ConditionalName("Top Diameter"),
            ConditionalHide(nameof(type), CylinderShapeType.Cone, CylinderShapeType.Cylinder),
            ConditionalPair(nameof(topDiameterZ), nameof(isElliptical)), DistanceValue]
        public float    topDiameterX;
        [HideInInspector, DistanceValue]
        public float    topDiameterZ;

        // "Bottom Diameter" for a conical frustum, else "Diameter": its width and, when elliptical, its depth on the same row
        [ConditionalNamePart("{bottom}", "Bottom ", "", nameof(type), CylinderShapeType.Cone, CylinderShapeType.Cylinder),
            ConditionalName("{bottom}Diameter"),
            ConditionalPair(nameof(bottomDiameterZ), nameof(isElliptical)), DistanceValue]
        public float    bottomDiameterX;
        [HideInInspector, DistanceValue]
        public float    bottomDiameterZ;

        [DistanceValue] public float height;
        [DistanceValue] public float bottomOffset;

        // 1: each surface holds its own uvs, and the cylinder lays out its caps and sides on top of them when it is
        // built. 0, saved before: the surfaces hold the layout itself
        public const int kSurfaceUVVersion = 1;
        [UnityEngine.HideInInspector]
        public int surfaceUVVersion;


        #region Properties
        // Not elliptical, x and z are one diameter: turned round, the cylinder keeps the larger of each circle's two
        public bool IsElliptical
        {
            get { return isElliptical; }
            set
            {
                if (value == isElliptical)
                    return;
                isElliptical = value;
                if (!value)
                    KeepLargerDiameters();
            }
        }

        // Each circle's x and z diameters made the larger of the two, so a cylinder turned round doesn't shrink
        public void KeepLargerDiameters()
        {
            topDiameterX    = topDiameterZ    = math.max(math.abs(topDiameterX),    math.abs(topDiameterZ));
            bottomDiameterX = bottomDiameterZ = math.max(math.abs(bottomDiameterX), math.abs(bottomDiameterZ));
        }

        public float TopDiameterX
        {
            get { return topDiameterX; }
            set
            {
                if (value == topDiameterX)
                    return;

                topDiameterX = value;
                if (!isElliptical)
                    topDiameterZ = value;
                if (type == CylinderShapeType.Cylinder)
                {
                    bottomDiameterX = value;
                    if (!isElliptical)
                        bottomDiameterZ = value;
                }
            }
        }

        public float TopDiameterZ
        {
            get { return topDiameterZ; }
            set
            {
                if (value == topDiameterZ)
                    return;

                topDiameterZ = value;
                if (!isElliptical)
                    topDiameterX = value;
                if (type == CylinderShapeType.Cylinder)
                {
                    bottomDiameterZ = value;
                    if (!isElliptical)
                        bottomDiameterX = value;
                }
            }
        }

        public float Diameter
        {
            get { return bottomDiameterX; }
            set
            {
                if (value == bottomDiameterX)
                    return;

                bottomDiameterX = value;
                topDiameterX = value;
                bottomDiameterZ = value;
                topDiameterZ = value;
            }
        }

        public float DiameterX
        {
            get { return bottomDiameterX; }
            set
            {
                if (value == bottomDiameterX)
                    return;

                bottomDiameterX = value;
                topDiameterX = value;
                if (!isElliptical)
                {
                    bottomDiameterZ = value;
                    topDiameterZ = value;
                }
            }
        }

        public float DiameterZ
        {
            get { return bottomDiameterZ; }
            set
            {
                if (value == bottomDiameterZ)
                    return;

                bottomDiameterZ = value;
                topDiameterZ = value;
                if (!isElliptical)
                {
                    bottomDiameterX = value;
                    topDiameterX = value;
                }
            }
        }

        public float BottomDiameterX
        {
            get { return bottomDiameterX; }
            set
            {
                if (value == bottomDiameterX)
                    return;

                bottomDiameterX = value;
                if (!isElliptical)
                    bottomDiameterZ = value;
                if (type == CylinderShapeType.Cylinder)
                {
                    topDiameterX = value;
                    if (!isElliptical)
                        topDiameterZ = value;
                }
            }
        }

        public float BottomDiameterZ
        {
            get { return bottomDiameterZ; }
            set
            {
                if (value == bottomDiameterZ)
                    return;

                bottomDiameterZ = value;
                if (!isElliptical)
                    bottomDiameterX = value;
                if (type == CylinderShapeType.Cylinder)
                {
                    topDiameterZ = value;
                    if (!isElliptical)
                        topDiameterX = value;
                }
            }
        }
        #endregion

        #region Generate
        // The diameters and heights it is built with, for its type
        readonly void GetShape(out float2 topDiameter, out float topHeight, out float2 bottomDiameter, out float bottomHeight)
        {
            topDiameter    = new float2(topDiameterX, topDiameterZ);
            bottomDiameter = new float2(bottomDiameterX, bottomDiameterZ);
            topHeight      = height + bottomOffset;
            bottomHeight   = bottomOffset;
            switch (type)
            {
                case CylinderShapeType.ConicalFrustum:  break;
                case CylinderShapeType.Cylinder:        topDiameter = bottomDiameter; break;
                case CylinderShapeType.Cone:            topDiameter = float2.zero; break;
                default: throw new NotImplementedException();
            }

            if (!isElliptical)
            {
                topDiameter.y = topDiameter.x;
                bottomDiameter.y = bottomDiameter.x;
            }
        }

        // A conical frustum whose top isn't its bottom scaled the same along x and z isn't convex: it is made of a brush
        // for each side and one more (BrushMeshFactory.GenerateWarpedConicalFrustum); otherwise it is one brush
        internal readonly bool IsWarped()
        {
            GetShape(out var topDiameter, out var topHeight, out var bottomDiameter, out var bottomHeight);
            return BrushMeshFactory.IsWarpedConicalFrustum(topDiameter, topHeight, bottomDiameter, bottomHeight, sides, fitToBounds);
        }

        // The corners it is built with: the lower ring's, then the higher ring's. A cone has all of one ring in its tip
        internal readonly void GetVertices(ref Vector3[] vertices)
        {
            GetShape(out var topDiameter, out var topHeight, out var bottomDiameter, out var bottomHeight);
            BrushMeshFactory.GetConicalFrustumVertices(new BrushMeshFactory.ChiselCircleDefinition { diameterX = bottomDiameter.x, diameterZ = bottomDiameter.y, height = bottomHeight },
                                                       new BrushMeshFactory.ChiselCircleDefinition { diameterX = topDiameter.x,    diameterZ = topDiameter.y,    height = topHeight },
                                                       sides, ref vertices, fitToBounds);
        }

        public int PrepareAndCountRequiredBrushMeshes()
        {
            return IsWarped() ? BrushMeshFactory.GetWarpedConicalFrustumBrushCount(sides) : 1;
        }

        // built all at once, by GenerateNodes
        public readonly int PrepareBatches() => 0;
        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;

        public bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes,
                                  Allocator allocator = Allocator.Persistent)// Indirect
        {
            GetShape(out var topDiameter, out var topHeight, out var bottomDiameter, out var bottomHeight);
            if (IsWarped())
            {
                if (nodes.Length != BrushMeshFactory.GetWarpedConicalFrustumBrushCount(sides))
                    return false;
                using var brushMeshes = new NativeArray<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
                if (!BrushMeshFactory.GenerateWarpedConicalFrustum(topDiameter, topHeight, bottomDiameter, bottomHeight,
                                                                   sides, fitToBounds,
                                                                   in surfaceDefinitionBlob, brushMeshes, allocator))// Indirect
                    return false;
                for (int i = 0; i < brushMeshes.Length; i++)
                    nodes[i] = GeneratedNode.GenerateBrush(PutLayoutOn(brushMeshes[i])); // Confirmed to dispose
                return true;
            }

            if (nodes.Length != 1 ||
                !BrushMeshFactory.GenerateConicalFrustumSubMesh(topDiameter,    topHeight,
                                                                bottomDiameter, bottomHeight,
                                                                sides, fitToBounds,
                                                                in surfaceDefinitionBlob,
                                                                out var newBrushMesh,
                                                                allocator))// Indirect
                return false;
            nodes[0] = GeneratedNode.GenerateBrush(PutLayoutOn(newBrushMesh)); // Confirmed to dispose
            return true;
        }

        // Each face's surface with the layout put on it (a surface mapped in world space keeps its own); the mesh is
        // only hashed when it is registered, after this
        readonly BlobAssetReference<BrushMeshBlob> PutLayoutOn(BlobAssetReference<BrushMeshBlob> brushMesh)
        {
            ref var polygons = ref brushMesh.Value.polygons;
            for (int p = 0; p < polygons.Length; p++)
            {
                ref var details = ref polygons[p].surface.details;
                if ((details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) == 0)
                    details.UV0 = OnLayout(details.UV0, Layout(polygons[p].descriptionIndex));
            }
            return brushMesh;
        }

        public void Dispose() { }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return 2 + sides; } }

        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index) { return true; }

        [BurstDiscard]
        public readonly string GetSurfaceName(int index)
        {
            if (index == 0) return ChiselSurfaceNames.Bottom;
            if (index == 1) return ChiselSurfaceNames.Top;
            return (index < 2 + sides) ? ChiselSurfaceNames.Side(index - 1) : null;
        }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition)
        {
            var surfaces = surfaceDefinition.surfaces;

            // Saved before, every surface held the layout (written into it again on every change): they become
            // untouched surfaces, which the layout is put on when the cylinder is built, so it looks the same
            if (surfaceUVVersion < kSurfaceUVVersion)
            {
                for (int i = 0; i < surfaces.Length; i++)
                    surfaces[i].surfaceDetails.UV0 = SurfaceDetails.Default.UV0;
                surfaceUVVersion = kSurfaceUVVersion;
            }

            // new, its sides start smoothed
            for (int i = 2; i < surfaces.Length; i++)
            {
                if (!surfaces[i].HasMaterial)
                    surfaces[i].surfaceDetails.smoothingGroup = kSmoothingGroup;
            }
        }

        internal const uint kSmoothingGroup = 1;

        // its sides, round it along B
        [BurstDiscard]
        public readonly SurfaceGrid SideSurfaces => new() { first = 2, countA = 1, countB = sides, closedB = true, bit = kSmoothingGroup };

        // where its sides meet
        [BurstDiscard]
        public readonly Smoothing Sides(ChiselSurface[] surfaces) { return SurfaceSmoothing.AlongB(surfaces, SideSurfaces); }

        [BurstDiscard]
        public readonly void SetSides(ChiselSurface[] surfaces, Smoothing value)
        {
            SurfaceSmoothing.Write(surfaces, SideSurfaces, alongA: false, SurfaceSmoothing.IsSmoothed(value));
        }

        // Where a surface's texture starts: the caps centered, each side after the one before it round the cylinder, so
        // the texture runs on from side to side
        public readonly UVMatrix Layout(int descriptionIndex)
        {
            if (descriptionIndex < 2)
                return UVMatrix.Centered;
            float radius     = topDiameterX * 0.5f;
            float angle      = 360.0f / sides;
            float sideLength = (2 * math.sin(math.radians(angle / 2.0f))) * radius;
            var uv0 = UVMatrix.Identity;
            uv0.U.w = ((descriptionIndex - 2) + 0.5f) * sideLength;
            return uv0;
        }

        // The surface's own uvs applied to the layout (its u and v are the layout's), as the sphere does with its map. They
        // count from a new surface's uvs, so a surface left as it is gets the layout itself
        public static UVMatrix OnLayout(UVMatrix own, UVMatrix layout)
        {
            var neutral = SurfaceDetails.Default.UV0;
            float4 layoutU = layout.U, layoutV = layout.V, ownU = own.U, ownV = own.V;
            return new UVMatrix(ownU.x * layoutU + ownU.y * layoutV + new float4(0, 0, 0, ownU.w - neutral.U.w),
                                ownV.x * layoutU + ownV.y * layoutV + new float4(0, 0, 0, ownV.w - neutral.V.w));
        }
        #endregion

        #region Validation
        // A negative height stays (the factory builds it the right way out); a height or diameter of 0 becomes the smallest
        // (a frustum's top can be 0: then it is a cone; an elliptical one with only one diameter at 0 would be a line, and
        // that one becomes the smallest)
        public bool Validate()
        {
            height = ChiselGeneratorLimits.NotZero(height);
            topDiameterX = math.abs(topDiameterX);
            topDiameterZ = math.abs(topDiameterZ);
            bottomDiameterX = math.max(math.abs(bottomDiameterX), ChiselGeneratorLimits.kMinSize);
            bottomDiameterZ = math.max(math.abs(bottomDiameterZ), ChiselGeneratorLimits.kMinSize);
            if (type == CylinderShapeType.Cylinder ||
                (isElliptical && (topDiameterX > 0 || topDiameterZ > 0)))
            {
                topDiameterX = math.max(topDiameterX, ChiselGeneratorLimits.kMinSize);
                topDiameterZ = math.max(topDiameterZ, ChiselGeneratorLimits.kMinSize);
            }

            sides = math.max(3, sides);
            return true;
        }

        [BurstDiscard]
        public void GetWarningMessages(IChiselMessageHandler messages)
        {
        }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    [Serializable]
    public class ChiselCylinderDefinition : SerializedBranchGenerator<ChiselCylinder>
    {
        public const string kNodeTypeName = "Cylinder";

        //[NamedItems("Top", "Bottom", overflow = "Side {0}")]
        //public ChiselSurfaceDefinition surfaceDefinition;

        #region OnEdit
        //
        //

        static void DraggableRadius(IChiselHandles handles, ref float diameterX, ref float diameterZ, Vector3 center, Vector3 up, Vector3 xVector, Vector3 zVector, IChiselHandle[] radiusHandles, bool isElliptical)
        {
            if (isElliptical)
            {
                handles.DoDraggableEllipse(ref diameterX, ref diameterZ, center, xVector, zVector, radiusHandles);
            } else
            {
                Debug.Assert(radiusHandles.Length == 1);

                // its size is shown by its diameter measurement
                handles.DoDistanceHandle(ref diameterX, center, up, radiusHandles[0]); // left
                diameterX       = math.abs(diameterX);
            }
        }

        class CylinderHandles
        {
            public Vector3 normal = Vector3.up;
            public IChiselEllipsoidHandle  fullBottomCircleHandle;
            public IChiselEllipsoidHandle fullTopCircleHandle;
            // the lines on its horizon, horizonCount of them
            public readonly IChiselLineHandle[] horizonHandles = new IChiselLineHandle[IChiselHandleRendererExtensions.kMaxHorizonLines];
            public int horizonCount;
            readonly Vector3[] horizonFrom = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            readonly Vector3[] horizonTo   = new Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            public IChiselNormalHandle topHandle;
            public IChiselNormalHandle bottomHandle;

            public IChiselHandle[] topHandles;
            public IChiselHandle[] bottomHandles;
            public IChiselEllipsoidHandle[] topRadiusHandles;
            public IChiselEllipsoidHandle[] bottomRadiusHandles;

            // its corners as it is built
            public Vector3[] vertices;

            public float topY;
            public float bottomY;
            public Vector3 topPoint;
            public Vector3 bottomPoint;
            public Vector3 topXVector;
            public Vector3 topZVector;
            public Vector3 bottomXVector;
            public Vector3 bottomZVector;

            public void Init(IChiselHandleAllocation handles, ChiselCylinderDefinition definition)
            {   
                fullBottomCircleHandle  = handles.CreateEllipsoidHandle(Vector3.zero, Vector3.zero, 0, 0);
                fullTopCircleHandle     = handles.CreateEllipsoidHandle(Vector3.zero, Vector3.zero, 0, 0);

                for (int i = 0; i < horizonHandles.Length; i++)
                    horizonHandles[i]   = handles.CreateLineHandle(Vector3.zero, Vector3.zero);

                topHandle               = handles.CreateNormalHandle(Vector3.zero, Vector3.zero);
                bottomHandle            = handles.CreateNormalHandle(Vector3.zero, Vector3.zero);
            }
        
            public void Update(IChiselHandles handles, ChiselCylinderDefinition definition)
            {
                var tempBottomDiameterX	= definition.settings.BottomDiameterX;
                var tempBottomDiameterZ = definition.settings.isElliptical ? definition.settings.BottomDiameterZ : definition.settings.BottomDiameterX;

                float tempTopDiameterX, tempTopDiameterZ;
                if (definition.settings.type == CylinderShapeType.Cone)
                {
                    tempTopDiameterX     = 0;
                    tempTopDiameterZ     = 0;
                } else
                if (definition.settings.type == CylinderShapeType.Cylinder)
                { 
                    tempTopDiameterX	= tempBottomDiameterX;
                    tempTopDiameterZ	= tempBottomDiameterZ;
                } else
                {
                    tempTopDiameterX	= definition.settings.TopDiameterX;
                    tempTopDiameterZ	= definition.settings.isElliptical ? definition.settings.TopDiameterZ : definition.settings.TopDiameterX;
                }
            
                topY            = (definition.settings.height + definition.settings.bottomOffset);
                bottomY         = definition.settings.bottomOffset;
                topXVector		= Vector3.right * tempTopDiameterX * 0.5f;
                topZVector      = Vector3.forward * tempTopDiameterZ * 0.5f;
                bottomXVector   = Vector3.right * tempBottomDiameterX * 0.5f;
                bottomZVector   = Vector3.forward * tempBottomDiameterZ * 0.5f;
                // the top and bottom are where they are along up; only the way out of them turns over at a negative height
                normal          = (topY < bottomY) ? -Vector3.up : Vector3.up;
                topPoint        = Vector3.up * topY;
                bottomPoint     = Vector3.up * bottomY;

                horizonCount = handles.HorizonLines(bottomPoint, new float2(tempBottomDiameterX, tempBottomDiameterZ) * 0.5f,
                                                    topPoint,    new float2(tempTopDiameterX,    tempTopDiameterZ)    * 0.5f, horizonFrom, horizonTo);
                for (int i = 0; i < horizonCount; i++)
                {
                    horizonHandles[i].From = horizonFrom[i];
                    horizonHandles[i].To   = horizonTo[i];
                }

                fullTopCircleHandle.Center       = topPoint;
                fullBottomCircleHandle.Center    = bottomPoint;
                
                fullTopCircleHandle.DiameterX    = tempTopDiameterX;
                fullTopCircleHandle.DiameterZ    = tempTopDiameterZ;
                fullBottomCircleHandle.DiameterX = tempBottomDiameterX;
                fullBottomCircleHandle.DiameterZ = tempBottomDiameterZ;

                fullTopCircleHandle.Normal = normal;
                fullBottomCircleHandle.Normal = -normal;
                // out of the cylinder at its ends, so from inside the part behind is fainter
                fullTopCircleHandle.Outward = normal;
                fullBottomCircleHandle.Outward = -normal;

                topHandle   .Origin = topPoint;
                bottomHandle.Origin = bottomPoint;


                topHandle.Normal = normal;
                bottomHandle.Normal = -normal;

                
                if (definition.settings.isElliptical)
                {
                    if (bottomRadiusHandles == null || bottomRadiusHandles.Length != 4)
                        bottomRadiusHandles = handles.CreateEllipseQuarters(-normal);
                    if (topRadiusHandles == null || topRadiusHandles.Length != 4)
                        topRadiusHandles = handles.CreateEllipseQuarters(normal);

                    IChiselHandleRendererExtensions.PlaceEllipseQuarters(bottomRadiusHandles, bottomPoint, -normal, -normal, tempBottomDiameterX, tempBottomDiameterZ);
                    IChiselHandleRendererExtensions.PlaceEllipseQuarters(topRadiusHandles,    topPoint,     normal,  normal, tempTopDiameterX,    tempTopDiameterZ);

                    if (bottomHandles == null || bottomHandles.Length != 4)
                        bottomHandles   = new IChiselHandle[] { bottomHandle, bottomRadiusHandles[0], bottomRadiusHandles[1], bottomRadiusHandles[2], bottomRadiusHandles[3] };
                    if (definition.settings.type != CylinderShapeType.Cone)
                    {
                        if (topHandles == null || topHandles.Length != 5)
                            topHandles = new IChiselHandle[] { topHandle, topRadiusHandles[0], topRadiusHandles[1], topRadiusHandles[2], topRadiusHandles[3] };
                    } else
                    {
                        if (topHandles == null || topHandles.Length != 1)
                            topHandles = new IChiselHandle[] { topHandle };
                    }
                } else
                {
                    if (bottomRadiusHandles == null || bottomRadiusHandles.Length != 1) bottomRadiusHandles = new IChiselEllipsoidHandle[] { fullBottomCircleHandle };
                    if (topRadiusHandles == null || topRadiusHandles.Length    != 1) topRadiusHandles = new IChiselEllipsoidHandle[] { fullTopCircleHandle };

                    if (bottomHandles == null || bottomHandles.Length != 2) bottomHandles   = new IChiselHandle[] { bottomHandle, bottomRadiusHandles[0] };
                    if (definition.settings.type != CylinderShapeType.Cone)
                    {
                        if (topHandles == null || topHandles.Length != 2)
                            topHandles = new IChiselHandle[] { topHandle, topRadiusHandles[0] };
                    } else
                    {
                        if (topHandles == null || topHandles.Length != 1)
                            topHandles = new IChiselHandle[] { topHandle };
                    }
                }
            }
        }

        // The smooth ellipses of its ends and the lines on its horizon: what is dragged while it's edited
        internal static void DrawSmoothOutline(IChiselHandleRenderer renderer, in ChiselCylinder settings)
        {
            var bottomRadii = new float2(settings.BottomDiameterX, settings.isElliptical ? settings.BottomDiameterZ : settings.BottomDiameterX) * 0.5f;
            var topRadii    = settings.type switch
            {
                CylinderShapeType.Cone     => float2.zero,
                CylinderShapeType.Cylinder => bottomRadii,
                _                          => new float2(settings.TopDiameterX, settings.isElliptical ? settings.TopDiameterZ : settings.TopDiameterX) * 0.5f
            };
            var bottom = Vector3.up * settings.bottomOffset;
            var top    = Vector3.up * (settings.bottomOffset + settings.height);
            renderer.RenderEllipse(bottom, bottomRadii);
            renderer.RenderEllipse(top, topRadii);

            Span<Vector3> from = stackalloc Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            Span<Vector3> to   = stackalloc Vector3[IChiselHandleRendererExtensions.kMaxHorizonLines];
            var count = renderer.HorizonLines(bottom, bottomRadii, top, topRadii, from, to);
            for (int i = 0; i < count; i++)
                renderer.RenderLine(from[i], to[i]);
        }

        // its edges as it is built, of vertices from ChiselCylinder.GetVertices
        internal static void DrawOutline(IChiselHandleRenderer renderer, in ChiselCylinder settings, Vector3[] vertices)
        {
            var sides = settings.sides;
            for (int ring = 0; ring < 2; ring++)
            {
                // a cone's tip has no edges
                if (vertices[ring * sides] != vertices[ring * sides + 1])
                    renderer.RenderOutline(vertices, ring * sides, sides);
            }
            var isWarped = settings.IsWarped();
            for (int i = 0; i < sides; i++)
            {
                renderer.RenderLine(vertices[i], vertices[sides + i]);
                if (isWarped && BrushMeshFactory.TryGetConicalFrustumFold(vertices, sides, i, out var from, out var to))
                    renderer.RenderLine(from, to);
            }
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            Vector3[] vertices = null;
            settings.GetVertices(ref vertices);
            DrawOutline(renderer, settings, vertices);
        }

        public override void OnEdit(IChiselHandles handles)
        {
            // Store our allocated handles in generatorState to avoid reallocating them every frame
            var cylinderHandles = handles.generatorState as CylinderHandles;
            if (cylinderHandles == null)
            {
                cylinderHandles = new CylinderHandles();
                cylinderHandles.Init(handles, this);
                handles.generatorState = cylinderHandles;
            }
            cylinderHandles.Update(handles, this);


            // Its edges, subtle: its corners are a little outside the smooth ellipses that are dragged, which have its size
            var baseColor = handles.color;
            settings.GetVertices(ref cylinderHandles.vertices);
            handles.color = ChiselHandleColors.Subtle(handles.GetStateColor(baseColor, false, false));
            DrawOutline(handles, settings, cylinderHandles.vertices);
            handles.color = baseColor;

            // Render vertical lines at the horizon of the cylinder
            var horizonLines = new ReadOnlySpan<IChiselLineHandle>(cylinderHandles.horizonHandles, 0, cylinderHandles.horizonCount);
            handles.DoRenderHandles(horizonLines.ToArray());

            // round, they're dragged out or in to resize it: a frustum's two circles by as much
            if (!settings.isElliptical)
            {
                var change = 0.0f;
                foreach (var line in horizonLines)
                    change += handles.DoHorizonLineHandle(line.From, line.To, Vector3.zero, renderLine: false);
                if (change != 0)
                {
                    settings.bottomDiameterX = math.max(0, settings.bottomDiameterX + change);
                    settings.bottomDiameterZ = settings.bottomDiameterX;
                    if (settings.type == CylinderShapeType.ConicalFrustum)
                    {
                        settings.topDiameterX = math.max(0, settings.topDiameterX + change);
                        settings.topDiameterZ = settings.topDiameterX;
                    }
                }
            }


            // Move the cylinder top/bottom up/down; its height is shown by its measurements below
            var prevModified = handles.modified;
            {
                handles.DoSlider1DHandle(ref cylinderHandles.bottomPoint, -cylinderHandles.normal, cylinderHandles.bottomHandles);
                handles.DoSlider1DHandle(ref cylinderHandles.topPoint,     cylinderHandles.normal, cylinderHandles.topHandles);
            }
            if (prevModified != handles.modified)
            {
                var topY    = Vector3.Dot(Vector3.up, cylinderHandles.topPoint);
                var bottomY = Vector3.Dot(Vector3.up, cylinderHandles.bottomPoint);
                // a drag that would make it flat isn't taken
                if (math.abs(topY - bottomY) >= ChiselGeneratorLimits.kMinSize)
                {
                    cylinderHandles.topY    = topY;
                    cylinderHandles.bottomY = bottomY;
                    settings.height         = topY - bottomY;
                    settings.bottomOffset   = bottomY;
                } else
                    handles.RefuseChange();
            }


            // Resize the top/bottom circle by grabbing and dragging it
            prevModified = handles.modified;
            {
                // Make the bottom circle draggable
                DraggableRadius(handles, ref settings.bottomDiameterX, ref settings.bottomDiameterZ, cylinderHandles.bottomPoint, -cylinderHandles.normal, cylinderHandles.bottomXVector, cylinderHandles.bottomZVector, cylinderHandles.bottomRadiusHandles, settings.isElliptical);
                // If we're a Cylinder, the top circle actually changes the bottom circle too
                if (settings.type == CylinderShapeType.Cylinder)
                    DraggableRadius(handles, ref settings.bottomDiameterX, ref settings.bottomDiameterZ, cylinderHandles.topPoint, cylinderHandles.normal, cylinderHandles.topXVector, cylinderHandles.topZVector, cylinderHandles.topRadiusHandles, settings.isElliptical);
                else
                // If we're a Conical Frustum, the top circle can be resized independently from the bottom circle
                if (settings.type == CylinderShapeType.ConicalFrustum)
                    DraggableRadius(handles, ref settings.topDiameterX, ref settings.topDiameterZ, cylinderHandles.topPoint, cylinderHandles.normal, cylinderHandles.topXVector, cylinderHandles.topZVector, cylinderHandles.topRadiusHandles, settings.isElliptical);
                // else; If we're a Cone, we ignore the top circle
            }
            if (prevModified != handles.modified)
            {
                // Ensure that when our shape is circular and we modify it, that when we convert back to an ellipsoid, it'll still be circular
                if (!settings.isElliptical)
                {
                    settings.topDiameterZ    = settings.topDiameterX;
                    settings.bottomDiameterZ = settings.bottomDiameterX;
                }
            }

            // round: its diameters, and its height just outside the horizon line on the right, as spiral stairs have them
            if (!settings.isElliptical)
            {
                // one for the two circles of the same size; a frustum's differ, so it shows both
                // (at a negative height the bottom is the higher one)
                var down    = cylinderHandles.topPoint.y < cylinderHandles.bottomPoint.y;
                var higher  = down ? cylinderHandles.bottomPoint : cylinderHandles.topPoint;
                var lower   = down ? cylinderHandles.topPoint    : cylinderHandles.bottomPoint;
                if (settings.type == CylinderShapeType.Cylinder)
                    handles.DoDiameterMeasurement(ref settings.bottomDiameterX, higher, lower);
                else
                {
                    handles.DoDiameterMeasurement(ref settings.bottomDiameterX, cylinderHandles.bottomPoint, isTop: down);
                    if (settings.type == CylinderShapeType.ConicalFrustum)
                        handles.DoDiameterMeasurement(ref settings.topDiameterX, cylinderHandles.topPoint, isTop: !down);
                }
                settings.bottomDiameterZ = settings.bottomDiameterX;
                settings.topDiameterZ    = settings.topDiameterX;

                // two when it's round, or none
                if (horizonLines.Length > 1)
                {
                    Vector3 from = horizonLines[0].From, to = horizonLines[0].To;
                    var camera   = UnityEngine.Camera.current;
                    if (Vector3.Dot(handles.inverseMatrix.MultiplyVector(camera.transform.right), horizonLines[1].From - from) > 0)
                    {
                        from = horizonLines[1].From;
                        to   = horizonLines[1].To;
                    }
                    var typedHeight = math.abs(settings.height);
                    var outwards    = new Vector3(from.x, 0, from.z).normalized;
                    if (handles.DoDistanceMeasurement(ref typedHeight, from, new Vector3(from.x, to.y, from.z), "Change Height", offsetDirection: outwards, name: "Height"))
                        settings.height = (settings.height < 0 ? -1 : 1) * typedHeight;
                }
                return;
            }

            // the sizes of the box around it, as when it was placed
            var frustum  = settings.type == CylinderShapeType.ConicalFrustum;
            var sizeX    = math.max(math.abs(settings.bottomDiameterX), frustum ? math.abs(settings.topDiameterX) : 0);
            var sizeZ    = settings.isElliptical ? math.max(math.abs(settings.bottomDiameterZ), frustum ? math.abs(settings.topDiameterZ) : 0) : sizeX;
            var boxCenter = new Vector3(0, settings.bottomOffset + settings.height * 0.5f, 0);
            var box        = new Bounds(boxCenter, new Vector3(sizeX, math.abs(settings.height), sizeZ));
            var sizeBefore = box.size;
            if (handles.DoBoxMeasurements(ref box))
            {
                // a typed width scales both circles, so a cone or frustum keeps its shape; a typed height moves the top
                var size = box.size;
                if (size.x != sizeBefore.x)
                {
                    var scale = size.x / math.max(ChiselGeneratorLimits.kMinSize, sizeBefore.x);
                    settings.bottomDiameterX *= scale; settings.topDiameterX *= scale;
                    if (!settings.isElliptical) { settings.bottomDiameterZ = settings.bottomDiameterX; settings.topDiameterZ = settings.topDiameterX; }
                }
                if (size.z != sizeBefore.z)
                {
                    var scale = size.z / math.max(ChiselGeneratorLimits.kMinSize, sizeBefore.z);
                    settings.bottomDiameterZ *= scale; settings.topDiameterZ *= scale;
                    if (!settings.isElliptical) { settings.bottomDiameterX = settings.bottomDiameterZ; settings.topDiameterX = settings.topDiameterZ; }
                }
                if (size.y != sizeBefore.y)
                    settings.height = (settings.height < 0 ? -1 : 1) * size.y;
            }
        }
        #endregion
    }
}