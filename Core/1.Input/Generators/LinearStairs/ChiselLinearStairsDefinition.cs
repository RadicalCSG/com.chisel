using System;
using Unity.Collections;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public enum StairsRiserType : byte
    {
        [EnumToggleIcon("riser_none", "None: nothing under the steps")]
        [InspectorName("None")] None,
        [EnumToggleIcon("riser_thin", "Thin Risers: a board at the back of each step")]
        [InspectorName("Thin Risers")] ThinRiser,
        [EnumToggleIcon("riser_thick", "Thick Risers: each step a solid block")]
        [InspectorName("Thick Risers")] ThickRiser,
//		Pyramid,
        [EnumToggleIcon("riser_slope", "Sloped Underside: the steps on a smooth slope")]
        [InspectorName("Sloped Underside")] Smooth,
        [EnumToggleIcon("riser_floor", "Solid To The Floor: filled below the steps")]
        [InspectorName("Solid To The Floor")] FillDown
    }

    [Serializable]
    public enum StairsSideType : byte
    {
        [EnumToggleIcon("rail_none", "None: no guard rail")]
        [InspectorName("None")] None,
        [EnumToggleIcon("rail_below", "Below The Steps: a guard rail below the steps")]
        [InspectorName("Below The Steps")] Down,
        [EnumToggleIcon("rail_above", "Above The Steps: a guard rail above the steps")]
        [InspectorName("Above The Steps")] Up,
        [EnumToggleIcon("rail_both", "Both: a guard rail below and above the steps")]
        [InspectorName("Both")] DownAndUp
    }

    // How far back the guard rails go beside the floor at the top of the stairs
    [Serializable]
    public enum StairsTopSideType : byte
    {
        [EnumToggleIcon("rail_top_full", "To The Back: all along the floor at the top")]
        [InspectorName("To The Back")] Full,
        [EnumToggleIcon("rail_top_none", "None: not beside the floor at the top")]
        [InspectorName("None")] None,
        [EnumToggleIcon("rail_top_length", "Set Length: along the floor at the top as far as set")]
        [InspectorName("Set Length")] Length
    }

    [Serializable]
    public struct ChiselLinearStairs : IBranchGenerator, IChiselSurfaceNames, IChiselGeneratorParts, IChiselListedSurfaces
    {
        readonly static ChiselLinearStairs kDefaultSettings = new()
		{
            stepHeight		= 0.20f,
            stepDepth		= 0.20f,
            treadHeight	    = 0.02f,
            nosingDepth	    = 0.02f,
            nosingWidth	    = 0.01f,

            Width			= 1,
            Height			= 1,
            Depth			= 1,

            plateauHeight	= 0,

            riserType		= StairsRiserType.ThinRiser,
            leftSide		= StairsSideType.None,
            rightSide		= StairsSideType.None,
            riserDepth		= 0.05f,
            sideDepth		= 0.125f,
            sideWidth		= 0.125f,
            sideHeight		= 0.5f
        };
		public static ref readonly ChiselLinearStairs DefaultSettings => ref kDefaultSettings;

		public MinMaxAABB bounds;

        [Tooltip("How high each step rises above the one below it")]
        [DistanceValue] public float	stepHeight;
        [Tooltip("How deep each step is, front to back")]
        [DistanceValue] public float	stepDepth;

        [ConditionalName("Tread Thickness"), Tooltip("How thick the slab on top of each step is; 0 for none")]
        [DistanceValue] public float	treadHeight;

        [ConditionalName("Tread Front Overhang"), Tooltip("How far each tread sticks out over the step below it")]
        [DistanceValue] public float	nosingDepth;
        [ConditionalName("Tread Side Overhang"), Tooltip("How far the treads stick out past a side without a wall")]
        [DistanceValue] public float	nosingWidth;

        [ConditionalName("Base Height"), Tooltip("How high the lowest step starts: the solid part under it. Stairs taller than their steps fit in get a higher base")]
        [DistanceValue] public float    plateauHeight;

        [ConditionalName("Under The Steps"), Tooltip("What is under the steps: nothing, a board at the back of each step, solid blocks, a sloped underside, or solid down to the floor")]
        [EnumToggleButtons] public StairsRiserType          riserType;
        [ConditionalName("Riser Thickness"), Tooltip("How thick the board at the back of each step is")]
        [ConditionalHide(nameof(riserType), StairsRiserType.None, StairsRiserType.ThickRiser, StairsRiserType.Smooth, StairsRiserType.FillDown)]
        [DistanceValue] public float	riserDepth;

        [ConditionalName("Left"), Tooltip("A guard rail on the left side: below the steps, above them, or both")]
        [EnumToggleButtons] public StairsSideType           leftSide;
        [ConditionalName("Right"), Tooltip("A guard rail on the right side: below the steps, above them, or both")]
        [EnumToggleButtons] public StairsSideType           rightSide;
        
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("Thickness"), Tooltip("How thick the guard rails are")]
        [DistanceValue] public float	sideWidth;
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("Height Above"), Tooltip("How high a guard rail above the steps reaches over them")]
        [DistanceValue] public float	sideHeight;
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("Depth Below"), Tooltip("How far a guard rail below the steps reaches under them")]
        [DistanceValue] public float	sideDepth;
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("Front Offset"), Tooltip("How far the guard rails reach out past the steps' fronts")]
        [DistanceValue] public float	sideFrontOffset;
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("End"), Tooltip("How far back the guard rails go beside the floor at the top of the stairs")]
        [EnumToggleButtons] public StairsTopSideType        topSide;
        [ConditionalHideIfAll(StairsSideType.None, nameof(leftSide), nameof(rightSide))]
        [ConditionalName("End Length"), Tooltip("How far back from the top step the guard rails go, when set")]
        [DistanceValue] public float	topSideLength;

        // how far back from the top step the guard rails go beside the top floor
        public readonly float TopSideLength => topSide switch
        {
            StairsTopSideType.None   => 0,
            StairsTopSideType.Length => math.max(0, topSideLength),
            _                        => float.PositiveInfinity
        };

        //[NamedItems("Top", "Bottom", "Left", "Right", "Front", "Back", "Tread", "Step", overflow = "Side {0}", fixedSize = 8)]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region Properties

        const float kStepSmudgeValue = BrushMeshFactory.LineairStairsData.kStepSmudgeValue;


        public float	Width  { get { return BoundsSize.x; } set { var size = BoundsSize; size.x = value; BoundsSize = size; } }
        public float	Height { get { return BoundsSize.y; } set { var size = BoundsSize; size.y = value; BoundsSize = size; } }
        public float	Depth  { get { return BoundsSize.z; } set { var size = BoundsSize; size.z = value; BoundsSize = size; } }

		public float3 BoundsSize
		{
			get { return bounds.Max - bounds.Min; }
			set { bounds.SetExtents(math.abs(value) * 0.5f); }
		}

		public float3 Center
        {
            get { return (bounds.Max + bounds.Min) * 0.5f; }
            set { bounds.SetCenter(value); }
        }
        
        public float3   BoundsMin   { get { return math.min(bounds.Min, bounds.Max); } }
        // the bounds with min below max on every axis, as the stairs are built (bounds keeps the sides as dragged)
        public readonly MinMaxAABB SortedBounds { get { return new MinMaxAABB { Min = math.min(bounds.Min, bounds.Max), Max = math.max(bounds.Min, bounds.Max) }; } }
        public float3   BoundsMax   { get { return math.max(bounds.Min, bounds.Max); } }
        
        public float	AbsWidth  { get { return math.abs(BoundsSize.x); } }
        public float	AbsHeight { get { return math.abs(BoundsSize.y); } }
        public float	AbsDepth  { get { return math.abs(BoundsSize.z); } }

        // The steps as they are built from the values set: as many as fit both above the base and in the depth, the base
        // taking up the rest of the height (stairs taller than their steps fit in start higher up, rather than every step
        // getting shallower), and no step deeper than its share of the depth. Worked out each time and never stored, so the
        // values set stay as they are and setting one back gives the same stairs back
        readonly void BuiltSteps(out int stepCount, out float baseHeight, out float builtStepDepth)
        {
            var size            = math.abs(bounds.Max - bounds.Min);
            var height          = math.max(stepHeight, size.y);
            var lowestBase      = math.clamp(plateauHeight, 0, height - stepHeight);
            stepCount           = math.max(1, (int)math.floor((height - lowestBase + kStepSmudgeValue) / stepHeight));
            var stepsThatFit    = math.max(1, (int)math.floor((size.z + kStepSmudgeValue) / stepDepth));
            stepCount           = math.min(stepCount, stepsThatFit);
            baseHeight          = math.max(0, height - stepCount * stepHeight);
            builtStepDepth      = math.clamp(stepDepth, kMinStepDepth, size.z / stepCount);
        }

        /// <summary>These stairs with the base height and step depth they are built with (see BuiltSteps)</summary>
        public readonly ChiselLinearStairs AsBuilt
        {
            get
            {
                BuiltSteps(out _, out var baseHeight, out var builtStepDepth);
                var built = this;
                built.plateauHeight = baseHeight;
                built.stepDepth     = builtStepDepth;
                return built;
            }
        }

        public readonly int StepCount
        {
            get
            {
                BuiltSteps(out var stepCount, out _, out _);
                return stepCount;
            }
        }

        public readonly float StepDepthOffset
        {
            get
            {
                BuiltSteps(out var stepCount, out _, out var builtStepDepth);
                return math.max(0, math.abs(bounds.Max.z - bounds.Min.z) - (stepCount * builtStepDepth));
            }
        }

        /// <summary>Whether a guard rail has a part beside the top floor, whose length topSide sets</summary>
        internal readonly bool HasTopSide(StairsSideType side)
        {
            var description = Description();
            return side switch
            {
                // on steps that are solid to the floor it is one with the part on the steps
                StairsSideType.Up        => description.stepDepthOffset > 0 && description.riserType != StairsRiserType.FillDown,
                StairsSideType.DownAndUp => BrushMeshFactory.LinearStairsSideData.HasTopWall(description.stepDepthOffset, description.sideDepth, description.riserType, float.PositiveInfinity),
                _ => false
            };
        }

        // How deep the flat part at the top is, from the back to where the steps start: the back moves, the steps stay as they are
        public void SetTopDepth(float topDepth)
        {
            BuiltSteps(out var stepCount, out _, out var builtStepDepth);
            var depth = stepCount * builtStepDepth + math.max(0, topDepth);
            var min   = bounds.Min;
            var max   = bounds.Max;
            if (min.z <= max.z) min.z = max.z - depth;
            else                max.z = min.z - depth;
            bounds.Min = min;
            bounds.Max = max;
        }
        #endregion

        #region Parts
        // the brushes are built in this order: the steps (and the shape under them), the treads, each side, the side
        // fronts, the base
        public enum Part { Step, Tread, LeftSide, RightSide, SideFront, Base }
        static readonly string[] kPartNames = { "Step", "Tread", "Left Side", "Right Side", "Side Front", "Base" };

        public readonly int PartRoleCount => kPartNames.Length;
        public readonly string GetPartRoleName(int role) { return role >= 0 && role < kPartNames.Length ? kPartNames[role] : null; }

        [BurstDiscard]
        public readonly int GetPartRole(int brushIndex)
        {
            var description = Description();
            return (int)PartOf(in description, brushIndex);
        }

        // what the brushes are built from: the stairs as built
        readonly BrushMeshFactory.LineairStairsData Description()
        {
            var built = AsBuilt;
            return new BrushMeshFactory.LineairStairsData(built.SortedBounds,
                                                          built.stepHeight, built.stepDepth,
                                                          built.treadHeight,
                                                          built.nosingDepth, built.nosingWidth,
                                                          built.plateauHeight,
                                                          built.riserType, built.riserDepth,
                                                          built.leftSide, built.rightSide,
                                                          built.sideWidth, built.sideHeight, built.sideDepth, sideFrontOffset: built.sideFrontOffset, topSideLength: built.TopSideLength);
        }

        /// <summary>The part the brush at this place of stairs built from a description is</summary>
        internal static Part PartOf(in BrushMeshFactory.LineairStairsData description, int brushIndex)
        {
            if (brushIndex < description.startTread)      return Part.Step;
            if (brushIndex < description.startLeftSide)   return Part.Tread;
            if (brushIndex < description.startRightSide)  return Part.LeftSide;
            if (brushIndex < description.startSideFronts) return Part.RightSide;
            if (brushIndex < description.startBase)       return Part.SideFront;
            return Part.Base;
        }
        #endregion

        #region Generate
        public int PrepareAndCountRequiredBrushMeshes()
        {
            var size = BoundsSize;
            if (math.any(size == 0))
                return 0;

            return Description().subMeshCount;
        }

        // built all at once, by GenerateNodes
        public readonly int PrepareBatches() => 0;
        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;

        public readonly bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                           NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent)// Indirect
		{
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);

            generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
            var description = Description();
            const int subMeshOffset = 0;
            if (!BrushMeshFactory.GenerateLinearStairsSubMeshes(generatedBrushMeshes,
                                                                subMeshOffset,
                                                                in description,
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
                nodes[i] = GeneratedNode.GenerateBrush(generatedBrushMeshes[i]);
            
            return true;
        }

        public readonly void Dispose() {}
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return StairsSurfaces.kCount; } }

        [BurstDiscard]
        public readonly string GetSurfaceName(int index) { return StairsSurfaces.Name(index); }

        public readonly bool IsSurfaceAlwaysListed(int index) { return StairsSurfaces.IsAlwaysAPart(index); }

        [BurstDiscard]
        public readonly bool IsSurfaceUsed(int index)
        {
            return StairsSurfaces.IsUsed(index, haveTread: treadHeight >= 0.0001f, haveRiser: riserType != StairsRiserType.None,
                                         haveWall: leftSide != StairsSideType.None || rightSide != StairsSideType.None, haveColumn: false,
                                         haveBase: riserType != StairsRiserType.None && riserType != StairsRiserType.FillDown && AsBuilt.plateauHeight > 0.001f);
        }

        [BurstDiscard]
        public readonly void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition)
        {
            StairsSurfaces.UpdateSurfaces(ref surfaceDefinition);
        }
        #endregion

        #region Validation
        public const float	kMinStepHeight			= 0.01f;
        public const float	kMinStepDepth			= 0.01f;
        public const float  kMinRiserDepth          = 0.01f;
        public const float  kMinSideWidth			= 0.01f;
        public const float	kMinWidth				= 0.0001f;

        // Each value is only kept within its own limits: how the values fit together (the base, the step depth) is worked
        // out when building (BuiltSteps). Changing a value here because of another would keep it changed once the other is
        // set back
        public bool Validate()
        {
            stepHeight		= math.max(kMinStepHeight, stepHeight);
            stepDepth		= math.max(kMinStepDepth, stepDepth);
            treadHeight	    = math.max(0, treadHeight);
            nosingDepth	    = math.max(0, nosingDepth);
            nosingWidth	    = math.max(0, nosingWidth);
            plateauHeight	= math.max(0, plateauHeight);

            // a negative width or depth stays as given, and a size is changed by moving its far side only (the side being
            // dragged), never 0. The stairs go up from their bottom: a top below it is the smallest height
            var max         = bounds.Max;
            max.x           = bounds.Min.x + ChiselGeneratorLimits.NotZero(Width, kMinWidth);
            max.y           = bounds.Min.y + math.max(ChiselGeneratorLimits.kMinSize, Height);
            max.z           = bounds.Min.z + ChiselGeneratorLimits.NotZero(Depth, kMinStepDepth);
            bounds.Max      = max;

            riserDepth		= math.max(kMinRiserDepth, riserDepth);
            sideDepth		= math.max(0, sideDepth);
            sideFrontOffset	= math.max(0, sideFrontOffset);
            sideWidth		= math.max(kMinSideWidth, sideWidth);
            sideHeight		= math.max(0, sideHeight);
            return true;
        }

        [BurstDiscard]
        public void GetWarningMessages(IChiselMessageHandler messages) { }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    // https://www.archdaily.com/892647/how-to-make-calculations-for-staircase-designs
    // https://inspectapedia.com/Stairs/2024s.jpg
    // https://landarchbim.com/2014/11/18/stair-nosing-treads-and-stringers/
    // https://en.wikipedia.org/wiki/Stairs
    [Serializable]
    public class ChiselLinearStairsDefinition : SerializedBranchGenerator<ChiselLinearStairs>
    {
        public const string kNodeTypeName = "Linear Stairs";

        //[NamedItems("Top", "Bottom", "Left", "Right", "Front", "Back", "Tread", "Step", overflow = "Side {0}", fixedSize = 8)]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        #region OnEdit
        //
        //

        // the lines dragged to change the base, the steps and the top: thicker than the others
        const float kThickLine = 5.0f;
        // how far in front of the stairs the base's line is, as part of a handle's size: without a base it would be on
        // the bottom front edge, where other handles are
        internal const float kBaseLineOffset = 0.25f;

        // stairs that aren't flat, and go up from their bottom
        static bool Buildable(MinMaxAABB bounds)
        {
            return !math.any(math.abs(bounds.Max - bounds.Min) < ChiselLinearStairs.kMinWidth) &&
                   bounds.Max.y - bounds.Min.y >= ChiselGeneratorLimits.kMinSize;
        }

        // Each side's profile as the pathed stairs draw theirs: whole where nothing is in front, dashed where something is
        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            var min        = math.min(settings.bounds.Min, settings.bounds.Max);
            var max        = math.max(settings.bounds.Min, settings.bounds.Max);
            var edgeHeight = max.y - settings.stepHeight * settings.StepCount;
            var slopeDepth = min.z + settings.StepDepthOffset;
            for (int side = 0; side < 2; side++)
            {
                var x          = side == 0 ? min.x : max.x;
                var floorFront = new Vector3(x, min.y, max.z);
                var baseFront  = new Vector3(x, edgeHeight, max.z);
                var slopeTop   = new Vector3(x, max.y, slopeDepth);
                var backTop    = new Vector3(x, max.y, min.z);
                var backFloor  = new Vector3(x, min.y, min.z);
                renderer.RenderLine(floorFront, baseFront);
                renderer.RenderLine(baseFront, slopeTop);
                renderer.RenderLine(slopeTop, backTop);
                renderer.RenderLine(backTop, backFloor);
                renderer.RenderLine(backFloor, floorFront);
            }
        }

        public override void OnEdit(IChiselHandles handles)
        {
            {
                var stepDepthOffset = settings.StepDepthOffset;
                var stepHeight      = settings.stepHeight;
                var stepCount       = settings.StepCount;
                var bounds          = settings.bounds;

                var steps		    = handles.moveSnappingSteps;
                steps.y			    = stepHeight;

                // a drag that would make them flat or upside down isn't taken
                var boundsBefore = bounds;
                if (handles.DoBoundsHandle(ref bounds, snappingSteps: steps))
                {
                    if (!Buildable(bounds))
                    {
                        bounds = boundsBefore;
                        handles.RefuseChange();
                    }
                    settings.bounds = bounds;
                }

                var min			= math.min(bounds.Min, bounds.Max);
                var max			= math.max(bounds.Min, bounds.Max);

                var size        = (max - min);

                var heightStart = bounds.Max.y + (size.y < 0 ? size.y : 0);

                var edgeHeight  = heightStart - stepHeight * stepCount;
                var pHeight0	= new Vector3(min.x, edgeHeight, max.z);
                var pHeight1	= new Vector3(max.x, edgeHeight, max.z);

                var depthStart = bounds.Min.z - (size.z < 0 ? size.z : 0);

                var pDepth0		= new Vector3(min.x, max.y, depthStart + stepDepthOffset);
                var pDepth1		= new Vector3(max.x, max.y, depthStart + stepDepthOffset);

                if (handles.DoTurnHandle(ref bounds))
                    settings.bounds = bounds;

                DrawOutline(handles);

                var baseLineOut = handles.GetHandleSize((pHeight0 + pHeight1) * 0.5f) * kBaseLineOffset;
                var baseLine0   = pHeight0 + Vector3.forward * baseLineOut;
                var baseLine1   = pHeight1 + Vector3.forward * baseLineOut;
                if (handles.DoEdgeHandle1D(out edgeHeight, Axis.Y, baseLine0, baseLine1, snappingStep: stepHeight, thickness: kThickLine))
                {
                    var totalStepHeight = math.clamp((heightStart - edgeHeight), size.y % stepHeight, size.y);
                    const float kSmudgeValue = 0.0001f;
                    var oldStepCount = settings.StepCount;
                    var newStepCount = math.max(1, (int)math.floor((math.abs(totalStepHeight) + kSmudgeValue) / stepHeight));

                    settings.stepDepth     = (oldStepCount * settings.AsBuilt.stepDepth) / newStepCount;
                    settings.plateauHeight = size.y - (stepHeight * newStepCount);
                }
                var baseFocused = handles.lastHandleHadFocus;

                if (handles.DoEdgeHandle1D(out stepDepthOffset, Axis.Z, pDepth0, pDepth1, snappingStep: ChiselLinearStairs.kMinStepDepth, thickness: kThickLine))
                {
                    stepDepthOffset -= depthStart;
                    stepDepthOffset = math.clamp(stepDepthOffset, 0, settings.AbsDepth - ChiselLinearStairs.kMinStepDepth);
                    settings.stepDepth = ((settings.AbsDepth - stepDepthOffset) / settings.StepCount);
                }
                var topFocused = handles.lastHandleHadFocus;

                float heightOffset;
                var prevModified = handles.modified;
                {
                    var direction = Vector3.Cross(Vector3.forward, pHeight0 - pDepth0).normalized;
                    handles.DoEdgeHandle1DOffset(out var height0vec, Axis.Y, pHeight0, pDepth0, direction, snappingStep: stepHeight, thickness: kThickLine);
                    handles.DoEdgeHandle1DOffset(out var height1vec, Axis.Y, pHeight1, pDepth1, direction, snappingStep: stepHeight, thickness: kThickLine);
                    var height0 = Vector3.Dot(direction, height0vec);
                    var height1 = Vector3.Dot(direction, height1vec);
                    if (math.abs(height0) > math.abs(height1)) heightOffset = height0; else heightOffset = height1;
                }
                if (prevModified != handles.modified)
                {
                    // direction points away from where the diagonal is dragged
                    settings.plateauHeight = settings.AsBuilt.plateauHeight - heightOffset;
                }
                var sorted = settings.SortedBounds;
                handles.DoMoveGizmo(new Vector3((sorted.Min.x + sorted.Max.x) * 0.5f, sorted.Min.y, (sorted.Min.z + sorted.Max.z) * 0.5f));

                // with the base or the top's line hovered, only what it changes; not while a measurement is typed in
                var editing = handles.isEditingMeasurement;
                if (baseFocused && !editing)
                {
                    var typed = settings.AsBuilt.plateauHeight;
                    if (handles.DoDistanceMeasurement(ref typed, new Vector3(min.x, min.y, max.z), pHeight0, name: "Base Height"))
                        settings.plateauHeight = math.clamp(typed, 0, size.y - stepHeight);
                    return;
                }
                if (topFocused && !editing)
                {
                    var typed = settings.StepDepthOffset;
                    if (typed > 0 && handles.DoDistanceMeasurement(ref typed, new Vector3(min.x, max.y, depthStart), pDepth0, name: "Top Depth"))
                        settings.SetTopDepth(typed);
                    return;
                }

                boundsBefore = settings.bounds;
                if (handles.DoBoxMeasurements(ref settings.bounds) && !Buildable(settings.bounds))
                    settings.bounds = boundsBefore;
            }
        }
        #endregion
    }
}