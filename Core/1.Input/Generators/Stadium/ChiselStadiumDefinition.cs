using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselStadium : IBrushGenerator, IChiselSurfaceNames
    {
        readonly static ChiselStadium kDefaultSettings = new()
		{
            width			= 1.0f,
            height			= 1.0f,
            length			= 1.0f,

            topLength		= 0.25f,
            bottomLength	= 0.25f,

            // half of a default cylinder's each
            topSides		= 8,
            bottomSides		= 8,

            origin			= float3.zero
        };
		public static ref readonly ChiselStadium DefaultSettings => ref kDefaultSettings;

		public float                width;        
        public float                height;
        public float                length;
        public float                topLength;
        public float                bottomLength;
        
        public int                  topSides;
        public int                  bottomSides;

        // the middle of its base, so a side can be moved without the one opposite it
        [DistanceValue] public float3 origin;

        #region Properties
        internal const float kNoCenterEpsilon = 0.0001f;

        internal int				Sides				{ get { return BrushMeshFactory.StadiumSides(length, topLength, topSides, bottomLength, bottomSides); } }
        internal int				FirstTopSide		{ get { return 0; } }
        // an end that isn't rounded is one side
        internal int				LastTopSide			{ get { return HaveRoundedTop ? topSides : 1; } }
        internal int				FirstBottomSide		{ get { return LastTopSide + 1; } }
        internal int				LastBottomSide		{ get { return Sides - 1; } }

        internal bool				HaveRoundedTop		{ get { return (topLength    > 0) && (topSides    > 1); } }
        internal bool				HaveRoundedBottom	{ get { return (bottomLength > 0) && (bottomSides > 1); } }
        internal bool				HaveCenter			{ get { return (length - ((HaveRoundedTop ? topLength : 0) + (HaveRoundedBottom ? bottomLength : 0))) >= kNoCenterEpsilon; } }
        #endregion

        #region Generate
        public readonly BlobAssetReference<BrushMeshBlob> GenerateMesh(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, Allocator allocator = Allocator.Persistent)// Indirect
		{
            if (!BrushMeshFactory.GenerateStadium(origin, width, height, length,
                                                  topLength, topSides,
                                                  bottomLength, bottomSides,
                                                  in surfaceDefinitionBlob,
                                                  out var newBrushMesh,
                                                  allocator))// Indirect
				return default;
            return newBrushMesh;
        }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return 6; } }

        // the same surfaces as a box, in the same places
        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return default(ChiselBox).GetSurfaceName(index); }

        // without a straight part in the middle it has no left and right sides
        [BurstDiscard]
        public bool IsSurfaceUsed(int index)
        {
            var side = (BrushMeshFactory.BoxSides)index;
            return HaveCenter || (side != BrushMeshFactory.BoxSides.Left && side != BrushMeshFactory.BoxSides.Right);
        }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { }
        #endregion

        #region Validation
        public const float	kMinDiameter    = 0.01f;
        public const float	kMinLength	    = 0.01f;
        public const float	kMinHeight	    = 0.01f;

        public bool Validate()
        {
            topLength	    = math.max(topLength,    0);
            bottomLength	= math.max(bottomLength, 0);
            length			= math.max(math.abs(length), (HaveRoundedTop ? topLength : 0) + (HaveRoundedBottom ? bottomLength : 0));
            length			= math.max(math.abs(length), kMinLength);

            // a negative height is built downwards
            height			= ChiselGeneratorLimits.NotZero(height, kMinHeight);
            width			= math.max(math.abs(width), kMinDiameter);

            topSides		= math.max(topSides,	 1);
            bottomSides	    = math.max(bottomSides, 1);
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
    public class ChiselStadiumDefinition : SerializedBrushGenerator<ChiselStadium>
    {
        public const string kNodeTypeName = "Stadium";

        //[NamedItems(overflow = "Surface {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //


        const float kLineDash					= 2.0f;
        const float kVertLineThickness			= 0.75f;
        const float kSideLineThickness			= 1.0f;
        const float kCapLineThickness			= 2.0f;
        const float kCapLineThicknessSelected   = 2.5f;

        // its lines up its sides; dotted, as a placement preview, drawn as the cylinder's are
        internal static void DrawOutline(IChiselHandleRenderer renderer, ChiselStadiumDefinition definition, Vector3[] vertices, LineMode lineMode, bool dotted = false)
        {
            var sides				= definition.settings.Sides;
            var topSides			= math.max(definition.settings.topSides, 1) + 1;
            var bottomSides			= math.max(definition.settings.bottomSides, 1) + 1;

            var haveRoundedTop		= definition.settings.HaveRoundedTop;
            var haveRoundedBottom	= definition.settings.HaveRoundedBottom;
            var haveCenter			= definition.settings.HaveCenter;
            //renderer.DrawLineLoop(vertices,     0, sides, lineMode: lineMode, thickness: kCapLineThickness);
            //renderer.DrawLineLoop(vertices, sides, sides, lineMode: lineMode, thickness: kCapLineThickness);

            var firstTopSide = definition.settings.FirstTopSide;
            var lastTopSide  = definition.settings.LastTopSide;
            for (int k = firstTopSide; k <= lastTopSide; k++)
            {
                var sideLine	= !haveRoundedTop || (k == firstTopSide) || (k == lastTopSide);
                var thickness	= (sideLine ? kSideLineThickness : kVertLineThickness);
                var dashSize	= (sideLine ? 0                  : kLineDash);
                if (dotted)
                    renderer.RenderLine(vertices[k], vertices[sides + k]);
                else
                    renderer.DrawLine(vertices[k], vertices[sides + k], lineMode: lineMode, thickness: thickness, dashSize: dashSize);
            }

            var firstBottomSide = definition.settings.FirstBottomSide;
            var lastBottomSide  = definition.settings.LastBottomSide;
            for (int k = firstBottomSide; k <= lastBottomSide; k++)
            {
                var sideLine	= haveCenter && (!haveRoundedBottom || (k == firstBottomSide) || (k == lastBottomSide));
                var thickness	= (sideLine ? kSideLineThickness : kVertLineThickness);
                var dashSize	= (sideLine ? 0                  : kLineDash);
                if (dotted)
                    renderer.RenderLine(vertices[k], vertices[sides + k]);
                else
                    renderer.DrawLine(vertices[k], vertices[sides + k], lineMode: lineMode, thickness: thickness, dashSize: dashSize);
            }

            //renderer.DrawLine(vertices[firstBottomSide], vertices[lastBottomSide], lineMode: lineMode, thickness: kVertLineThickness);
            //renderer.DrawLine(vertices[firstTopSide   ], vertices[lastTopSide   ], lineMode: lineMode, thickness: kVertLineThickness);

            //renderer.DrawLine(vertices[sides + firstBottomSide], vertices[sides + lastBottomSide], lineMode: lineMode, thickness: kVertLineThickness);
            //renderer.DrawLine(vertices[sides + firstTopSide   ], vertices[sides + lastTopSide   ], lineMode: lineMode, thickness: kVertLineThickness);
        }

        // between two opposite sides, the dragged one kept at least the smallest size from the other
        static (float size, float middle) SizeAndMiddle(float low, float high, float minSize, bool highDragged)
        {
            if (highDragged) high = math.max(high, low + minSize);
            else             low  = math.min(low, high - minSize);
            return (high - low, (low + high) * 0.5f);
        }

        // The edges where the straight part meets a rounded end, across its top and base and up its sides: dragged along
        // it, they change how long that end is. A flat end's are at its end, to make it round again. Where the two ends
        // meet, their edges are in the same place and only one can be picked: it takes the other end's along, so it can
        // always be moved
        void DoInnerEdges(IChiselHandles handles, bool front, Color baseColor)
        {
            // an end of one side can't be round
            if ((front ? settings.bottomSides : settings.topSides) <= 1)
                return;

            var endLength   = front ? settings.bottomLength : settings.topLength;
            var otherLength = front ? (settings.HaveRoundedTop    ? settings.topLength    : 0)
                                    : (settings.HaveRoundedBottom ? settings.bottomLength : 0);
            var inwards     = front ? -1.0f : 1.0f;
            var halfWidth   = settings.width * 0.5f;
            var middle      = (Vector3)settings.origin + new Vector3(0, settings.height * 0.5f, inwards * (endLength - settings.length * 0.5f));
            var right       = new Vector3(halfWidth, 0, 0);
            var up          = new Vector3(0, settings.height * 0.5f, 0);

            // how much longer the end is dragged
            var longer = 0.0f;
            void Edge(Vector3 center, Vector3 half, Vector3 normal)
            {
                handles.color     = baseColor;
                handles.backfaced = handles.IsSufaceBackFaced(center, normal);
                if (handles.DoEdgeHandle1DOffset(out Vector3 moved, Axis.Z, center - half, center + half, Vector3.forward, undoMessage: "Change End Length", thickness: kCapLineThickness))
                    longer = moved.z * inwards;
                handles.backfaced = false;
            }
            Edge(middle + up,    right, settings.height < 0 ? Vector3.down : Vector3.up);
            Edge(middle - up,    right, settings.height < 0 ? Vector3.up   : Vector3.down);
            Edge(middle + right, up,    Vector3.right);
            Edge(middle - right, up,    Vector3.left);
            handles.color = baseColor;
            if (longer == 0)
                return;

            // too short to see, an end is flat
            endLength += longer;
            if (endLength < ChiselGeneratorLimits.kMinSize)
                endLength = 0;
            else if (endLength > settings.length - ChiselGeneratorLimits.kMinSize)
                endLength = settings.length;

            var left   = settings.length - endLength;
            var pushed = otherLength > left;
            // too close to the other end to see, it meets it
            if (!pushed && otherLength > left - ChiselGeneratorLimits.kMinSize)
                endLength = settings.length - otherLength;

            if (front) settings.bottomLength = endLength;
            else       settings.topLength    = endLength;
            if (!pushed)
                return;
            if (front) settings.topLength    = left;
            else       settings.bottomLength = left;
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor       = handles.color;
            var upVector		= Vector3.up;
            var rightVector		= Vector3.right;
            var forwardVector	= Vector3.forward;

            Vector3[] vertices = null;
            if (BrushMeshFactory.GenerateStadiumVertices(this, ref vertices))
            {
                handles.color = handles.GetStateColor(baseColor, false, false);
                DrawOutline(handles, this, vertices, lineMode: LineMode.ZTest);

                handles.color = handles.GetStateColor(baseColor, false, true);
                DrawOutline(handles, this, vertices, lineMode: LineMode.NoZTest);
                handles.color = baseColor;
            }

            var height		        = settings.height;
            var length		        = settings.length;
            var diameter	        = settings.width;
            var sides		        = settings.Sides;
            
            var firstTopSide	    = settings.FirstTopSide;
            var lastTopSide		    = settings.LastTopSide;
            var firstBottomSide     = settings.FirstBottomSide;
            var lastBottomSide      = settings.LastBottomSide;

            var haveRoundedTop		= settings.HaveRoundedTop;
            var haveRoundedBottom	= settings.HaveRoundedBottom;
            var haveCenter			= settings.HaveCenter;
            var topLength			= settings.topLength;
            var bottomLength		= settings.bottomLength;
            

            var origin		= (Vector3)settings.origin;
            var midY		= height * 0.5f;
            var halfLength	= length * 0.5f;
            var midZ		= ((halfLength - (haveRoundedTop ? topLength : 0)) - (halfLength - (haveRoundedBottom ? bottomLength : 0))) * -0.5f;
            //	haveCenter ? ((vertices[firstTopSide].z + vertices[firstBottomSide].z) * 0.5f) : 0;

            var topPoint	= origin + new Vector3(0, height, midZ);
            var bottomPoint = origin + new Vector3(0, 0, midZ);
            var frontPoint	= origin + new Vector3(0, midY,  halfLength);
            var backPoint	= origin + new Vector3(0, midY, -halfLength);
            var leftPoint	= origin + new Vector3(diameter *  0.5f, midY, midZ);
            var rightPoint	= origin + new Vector3(diameter * -0.5f, midY, midZ);

            bool heightDragged, frontDragged, backDragged, leftDragged, rightDragged;

            {
                {
                    var isTopBackfaced		= handles.IsSufaceBackFaced(topPoint, upVector);

                    handles.backfaced = isTopBackfaced;
                    heightDragged = handles.DoDirectionHandle(ref topPoint, upVector);
                    var topHasFocus = handles.lastHandleHadFocus;
                    handles.backfaced = false;
                    //if (settings.haveRoundedTop)
                    {
                        var thickness = topHasFocus ? kCapLineThicknessSelected : kCapLineThickness;

                        handles.color = handles.GetStateColor(handles.color, topHasFocus, true);
                        handles.DrawLineLoop(vertices, sides, sides, lineMode: LineMode.NoZTest, thickness: thickness);
                        if (haveRoundedTop)
                            handles.DrawLine(vertices[sides + firstTopSide   ], vertices[sides + lastTopSide   ], lineMode: LineMode.NoZTest, thickness: kVertLineThickness);
                        if (haveRoundedBottom && haveCenter)
                            handles.DrawLine(vertices[sides + firstBottomSide], vertices[sides + lastBottomSide], lineMode: LineMode.NoZTest, thickness: kVertLineThickness);

                        handles.color = handles.GetStateColor(handles.color, topHasFocus, false);
                        handles.DrawLineLoop(vertices, sides, sides, lineMode: LineMode.ZTest,   thickness: thickness);
                        if (haveRoundedTop)
                            handles.DrawLine(vertices[sides + firstTopSide   ], vertices[sides + lastTopSide   ], lineMode: LineMode.ZTest, thickness: kVertLineThickness);
                        if (haveRoundedBottom && haveCenter)
                            handles.DrawLine(vertices[sides + firstBottomSide], vertices[sides + lastBottomSide], lineMode: LineMode.ZTest, thickness: kVertLineThickness);
                    }
                }
                
                {
                    var isBottomBackfaced	= handles.IsSufaceBackFaced(bottomPoint, -upVector);

                    handles.backfaced = isBottomBackfaced;
                    heightDragged |= handles.DoDirectionHandle(ref bottomPoint, -upVector);
                    var bottomHasFocus = handles.lastHandleHadFocus;
                    handles.backfaced = false;
                    //if (settings.haveRoundedBottom)
                    {
                        var thickness = bottomHasFocus ? kCapLineThicknessSelected : kCapLineThickness;

                        handles.color = handles.GetStateColor(baseColor, bottomHasFocus, true);
                        handles.DrawLineLoop(vertices,     0, sides, lineMode: LineMode.NoZTest, thickness: thickness);
                        if (haveRoundedTop)
                            handles.DrawLine(vertices[firstTopSide   ], vertices[lastTopSide   ], lineMode: LineMode.NoZTest, thickness: kVertLineThickness);
                        if (haveRoundedBottom && haveCenter)
                            handles.DrawLine(vertices[firstBottomSide], vertices[lastBottomSide], lineMode: LineMode.NoZTest, thickness: kVertLineThickness);

                        handles.color = handles.GetStateColor(baseColor, bottomHasFocus, false);
                        handles.DrawLineLoop(vertices,     0, sides, lineMode: LineMode.ZTest,   thickness: thickness);
                        if (haveRoundedTop)
                            handles.DrawLine(vertices[firstTopSide   ], vertices[lastTopSide   ], lineMode: LineMode.ZTest, thickness: kVertLineThickness);
                        if (haveRoundedBottom && haveCenter)
                            handles.DrawLine(vertices[firstBottomSide], vertices[lastBottomSide], lineMode: LineMode.ZTest, thickness: kVertLineThickness);
                    }
                }

                {
                    var isTopBackfaced		= handles.IsSufaceBackFaced(frontPoint, forwardVector);
                    
                    handles.backfaced = isTopBackfaced;
                    frontDragged = handles.DoDirectionHandle(ref frontPoint, forwardVector);
                    handles.backfaced = false;
                }
                
                {
                    var isBottomBackfaced	= handles.IsSufaceBackFaced(backPoint, -forwardVector);
                    
                    handles.backfaced = isBottomBackfaced;
                    backDragged = handles.DoDirectionHandle(ref backPoint, -forwardVector);
                    handles.backfaced = false;
                }

                {
                    var isTopBackfaced		= handles.IsSufaceBackFaced(leftPoint, rightVector);
                    
                    handles.backfaced = isTopBackfaced;                    
                    leftDragged = handles.DoDirectionHandle(ref leftPoint, rightVector);
                    handles.backfaced = false;
                }
                
                {
                    var isBottomBackfaced	= handles.IsSufaceBackFaced(rightPoint, -rightVector);
                    
                    handles.backfaced = isBottomBackfaced;
                    rightDragged = handles.DoDirectionHandle(ref rightPoint, -rightVector);
                    handles.backfaced = false;
                }
            }

            // the side opposite the dragged one stays where it is; a drag that would make it flat isn't taken, and its
            // sides can't be dragged through each other
            if (heightDragged && math.abs(topPoint.y - bottomPoint.y) >= ChiselGeneratorLimits.kMinSize)
            {
                settings.height   = topPoint.y - bottomPoint.y;
                settings.origin.y = bottomPoint.y;
            }
            if (leftDragged || rightDragged)
                (settings.width, settings.origin.x) = SizeAndMiddle(rightPoint.x, leftPoint.x, ChiselStadium.kMinDiameter, highDragged: leftDragged);
            if (frontDragged || backDragged)
            {
                // no shorter than its rounded ends
                var minLength = math.max(ChiselStadium.kMinLength, (haveRoundedTop ? topLength : 0) + (haveRoundedBottom ? bottomLength : 0));
                (settings.length, settings.origin.z) = SizeAndMiddle(backPoint.z, frontPoint.z, minLength, highDragged: frontDragged);
            }

            DoInnerEdges(handles, front: false, baseColor);
            DoInnerEdges(handles, front: true,  baseColor);

            // the sizes of the box around it
            var box        = new Bounds((Vector3)settings.origin + new Vector3(0, settings.height * 0.5f, 0), new Vector3(settings.width, math.abs(settings.height), settings.length));
            var sizeBefore = box.size;
            if (handles.DoBoxMeasurements(ref box))
            {
                var size = box.size;
                if (size.x != sizeBefore.x) settings.width  = size.x;
                if (size.z != sizeBefore.z) settings.length = size.z;
                if (size.y != sizeBefore.y) settings.height = (settings.height < 0 ? -1 : 1) * size.y;
            }
        }
        #endregion
    }
}