using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using Unity.Burst;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselPathedStairs : IBranchGenerator, IChiselSurfaceNames, IChiselGeneratorParts, IChiselListedSurfaces
    {
        readonly static ChiselPathedStairs kDefaultSettings = new()
		{
            closed         = true,
            stairs          = ChiselLinearStairs.DefaultSettings
		};
		public static ref readonly ChiselPathedStairs DefaultSettings => ref kDefaultSettings;

		[NonSerialized] public bool closed;

        // a curve is cut into parts that each turn at most this much
        public const float kMaxTurnPerPart = math.PI / 12;

        // the side wall where two parts of the path meet, standing on the plane they share; the stairs' own left and
        // right side walls are at an open path's start and end
        [EnumToggleButtons] public StairsSideType cornerSide;
        // how far back that wall goes beside the floor at the top, as the stairs' own side walls' do
        [EnumToggleButtons] public StairsTopSideType cornerTopSide;
        [DistanceValue] public float cornerTopSideLength;

        public readonly float CornerTopSideLength => cornerTopSide switch
        {
            StairsTopSideType.None   => 0,
            StairsTopSideType.Length => math.max(0, cornerTopSideLength),
            _                        => float.PositiveInfinity
        };

        [HideFoldout] public ChiselLinearStairs stairs;

        [UnityEngine.HideInInspector, NonSerialized] public BlobAssetReference<ChiselCurve2DBlob> curveBlob;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<SegmentVertex> shapeVertices;

        // These settings as they are saved, without what building them makes (closed is the shape's)
        public readonly ChiselPathedStairs Saved => new()
        {
            cornerSide          = cornerSide,
            cornerTopSide       = cornerTopSide,
            cornerTopSideLength = cornerTopSideLength,
            stairs              = stairs
        };

        #region Parts
        // each part of the path is linear stairs (their parts), and a corner wall where it turns
        public const int kCornerPart = 6;
        static readonly string[] kPartNames = { "Step", "Tread", "Left Side", "Right Side", "Side Front", "Base", "Corner" };

        public readonly int PartRoleCount => kPartNames.Length;
        public readonly string GetPartRoleName(int role) { return role >= 0 && role < kPartNames.Length ? kPartNames[role] : null; }

        public readonly int GetPartRole(int brushIndex)
        {
            if (!shapeVertices.IsCreated)
                return 0;
            var built = stairs.AsBuilt;
            return BrushMeshFactory.PathedStairsPartOf(brushIndex, shapeVertices, closed, built.bounds,
                                                       built.stepHeight, built.stepDepth, built.treadHeight, built.nosingDepth,
                                                       built.plateauHeight, built.riserType, built.riserDepth,
                                                       built.leftSide, built.rightSide, cornerSide,
                                                       built.sideWidth, built.sideHeight, built.sideDepth, built.sideFrontOffset, built.TopSideLength, CornerTopSideLength);
        }
        #endregion

        #region Generate
        // The points the stairs are built between: those of the path, its curves cut into parts. Points closer together than
        // the narrowest stairs are one point, where the side after the last of them starts
        internal static UnsafeList<SegmentVertex> GetPathPoints(ref ChiselCurve2DBlob curve, Allocator allocator)
        {
            var points = curve.GetPathVerticesByTurn(kMaxTurnPerPart, allocator);
            var count  = 0;
            for (int i = 0; i < points.Length; i++)
            {
                if (count > 0 && math.distance(points[count - 1].position, points[i].position) < ChiselLinearStairs.kMinWidth)
                    points.ElementAt(count - 1).segmentIndex = points[i].segmentIndex;
                else
                    points[count++] = points[i];
            }
            while (curve.closed && count > 1 && math.distance(points[count - 1].position, points[0].position) < ChiselLinearStairs.kMinWidth)
                count--;
            points.Length = count;
            return points;
        }

        public int PrepareAndCountRequiredBrushMeshes()
        {
            ref var curve = ref curveBlob.Value;
            var bounds = stairs.bounds;
            if (shapeVertices.IsCreated) shapeVertices.Dispose();
			shapeVertices = GetPathPoints(ref curve, Allocator.Persistent);
            if (shapeVertices.Length < 2)
                return 0;

            var built = stairs.AsBuilt;
            return BrushMeshFactory.CountPathedStairBrushes(shapeVertices, closed, bounds,
                                                            built.stepHeight, built.stepDepth, built.treadHeight, built.nosingDepth,
                                                            built.plateauHeight, built.riserType, built.riserDepth,
                                                            built.leftSide, built.rightSide, cornerSide,
                                                            built.sideWidth, built.sideHeight, built.sideDepth, built.sideFrontOffset, built.TopSideLength, CornerTopSideLength);
        }

        // built all at once, by GenerateNodes
        public readonly int PrepareBatches() => 0;
        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;

        public bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, 
                                  Allocator allocator = Allocator.Persistent) // Indirect
        {
            if (!shapeVertices.IsCreated || shapeVertices.Length < 2)
                return false;
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
            generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
                
            ref var curve = ref curveBlob.Value;
            var bounds = stairs.bounds;
            var built  = stairs.AsBuilt;

            using var brushTransformations = new NativeList<float4x4>(nodes.Length, Allocator.Temp);
            brushTransformations.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
            if (!BrushMeshFactory.GeneratePathedStairs(generatedBrushMeshes, brushTransformations,
                                                        shapeVertices, closed, bounds,
                                                        built.stepHeight, built.stepDepth, built.treadHeight, built.nosingDepth, built.nosingWidth,
                                                        built.plateauHeight, built.riserType, built.riserDepth,
                                                        built.leftSide, built.rightSide, cornerSide,
                                                        built.sideWidth, built.sideHeight, built.sideDepth, built.sideFrontOffset, built.TopSideLength, CornerTopSideLength,
                                                        in surfaceDefinitionBlob, allocator)) // Indirect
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
                nodes[i] = GeneratedNode.GenerateBrush(generatedBrushMeshes[i], brushTransformations[i]); // Confirmed to dispose
			return true;
        }

        public void Dispose()
        {
            if (shapeVertices.IsCreated) shapeVertices.Dispose(); shapeVertices = default;
			if (curveBlob.IsCreated) curveBlob.Dispose(); curveBlob = default;
        }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return stairs.RequiredSurfaceCount; } }

        public readonly string GetSurfaceName(int index) { return StairsSurfaces.Name(index); }
        public readonly bool IsSurfaceUsed(int index) { return IsSurfaceUsed(index, closed, haveCorners: true); }
        public readonly bool IsSurfaceAlwaysListed(int index) { return StairsSurfaces.IsAlwaysAPart(index); }

        // the guard rails are the walls at the path's corners, and the stairs' own left and right ones at an open path's
        // start and end
        public readonly bool IsSurfaceUsed(int index, bool closedPath, bool haveCorners)
        {
            var haveWall = (haveCorners && cornerSide != StairsSideType.None) ||
                           (!closedPath && (stairs.leftSide != StairsSideType.None || stairs.rightSide != StairsSideType.None));
            if ((StairsSurface)index == StairsSurface.Wall || (StairsSurface)index == StairsSurface.WallTop || (StairsSurface)index == StairsSurface.WallBottom)
                return haveWall;
            return stairs.IsSurfaceUsed(index);
        }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition)
        {
            stairs.UpdateSurfaces(ref surfaceDefinition);
        }
        #endregion

        #region Validation
        public bool Validate()
        {
            return stairs.Validate();
        }

        [BurstDiscard]
        public void GetWarningMessages(IChiselMessageHandler messages) { }
        #endregion

        #region Reset
        public void Reset() { this = DefaultSettings; }
        #endregion
    }

    [Serializable]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselPathedStairsDefinition : SerializedBranchGenerator<ChiselPathedStairs>
    {
        public const string kNodeTypeName = "Pathed Stairs";

        readonly static Curve2D	kDefaultShape = new(new[]{ new CurveControlPoint2D(-1,-1), new CurveControlPoint2D( 1,-1), new CurveControlPoint2D( 1, 1), new CurveControlPoint2D(-1, 1) });
        // a copy: a shape is changed where it is, by the curve handles too
        public static Curve2D DefaultShape => new(kDefaultShape);


		public Curve2D shape;
        
        //public ChiselLinearStairsDefinition stairs;

        public override void Reset()
        {
            shape = DefaultShape;
            base.Reset();
        }

        public override bool Validate()
        {
            shape ??= DefaultShape;
            shape.Validate();
            return base.Validate();
        }

        // a path turns at each of its points, but for an open one's first and last
        public override bool IsSurfaceUsed(int index)
        {
            var closed = shape == null || shape.closed;
            var points = shape?.controlPoints == null ? 0 : shape.OutlineEnd(0);
            return settings.IsSurfaceUsed(index, closed, haveCorners: closed ? points >= 2 : points >= 3);
        }

        const Allocator defaultAllocator = Allocator.TempJob;
        public override ChiselPathedStairs GetBranchGenerator()
        {
            settings.curveBlob = ChiselCurve2DBlob.Convert(shape, defaultAllocator, firstOutlineOnly: true);
            settings.closed = shape.closed;
            return base.GetBranchGenerator();
        }

        public override UnityEngine.Hash128 GetInputHash()
        {
            var saved = settings.Saved;
            var hash  = new UnityEngine.Hash128();
            hash.Append(ref saved);
            shape.AppendTo(ref hash);
            return hash;
        }

        // the lines dragged to change the base, the steps and the top: thicker than the others
        const float kThickLine = 5.0f;

        // The path as the stairs are built along it, curves cut into their parts. They stand on floor
        readonly struct BuiltPath
        {
            readonly Vector2[] points;
            readonly bool[]    isControlPoint;
            readonly bool      closed;
            readonly float     floor;

            public int Count => points.Length;
            public int Parts => closed ? points.Length : points.Length - 1;

            public BuiltPath(Curve2D shape, float floor)
            {
                this.floor = floor;
                closed     = shape.closed;
                using var curveBlob    = ChiselCurve2DBlob.Convert(shape, Allocator.Temp, firstOutlineOnly: true);
                using var pathVertices = ChiselPathedStairs.GetPathPoints(ref curveBlob.Value, Allocator.Temp);
                points         = new Vector2[pathVertices.Length];
                isControlPoint = new bool[pathVertices.Length];
                for (int i = 0; i < pathVertices.Length; i++)
                {
                    points[i]         = pathVertices[i].position;
                    isControlPoint[i] = i == 0 || pathVertices[i].segmentIndex != pathVertices[i - 1].segmentIndex;
                }
            }

            // not a point inside a curve
            public bool IsControlPoint(int i) { return isControlPoint[i % Count]; }

            public Vector3 Point(int i) { var p = points[(i + Count) % Count]; return new Vector3(p.x, floor, p.y); }

            public Vector3 Inward(int part) { var along = (Point(part + 1) - Point(part)).normalized; return new Vector3(-along.z, 0, along.x); }

            // a point on the cutting plane at a corner (square to the path at an open end), at a distance from the path
            public Vector3 Offset(int i, float distance)
            {
                var hasBefore = closed || i > 0;
                var hasAfter  = closed || i < Count - 1;
                var after     = Inward(hasAfter ? i : i - 1);
                if (!hasBefore || !hasAfter)
                    return Point(i) + after * distance;
                var before    = Inward(i - 1);
                var miter     = (before + after).normalized;
                var cos       = Vector3.Dot(miter, after);
                return Point(i) + miter * (cos > 0.01f ? distance / cos : distance);
            }
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            if (shape?.controlPoints == null || shape.controlPoints.Length < 2)
                return;
            DrawOutline(renderer, new BuiltPath(shape, math.min(settings.stairs.bounds.Min.y, settings.stairs.bounds.Max.y)));
        }

        // On every cutting plane the stairs' profile: up the front to the base, along the slope of the steps, across the flat
        // top to the back, down it and back along the floor; between those the front on the floor and the top at the back.
        // Inside a curve they are faint, and only where nothing is in front
        void DrawOutline(IChiselHandleRenderer renderer, in BuiltPath path)
        {
            var stairs     = settings.stairs;
            var built      = stairs.AsBuilt;
            var height     = Vector3.up * stairs.AbsHeight;
            var baseHeight = Vector3.up * built.plateauHeight;
            var depth      = stairs.AbsDepth;
            var run        = stairs.StepCount * built.stepDepth;
            var color      = renderer.color;
            var subtle     = ChiselHandleColors.Subtle(color);

            void Line(Vector3 from, Vector3 to, bool insideCurve)
            {
                if (!insideCurve)
                {
                    renderer.RenderLine(from, to);
                    return;
                }
                renderer.color = subtle;
                renderer.DrawLine(from, to, lineMode: LineMode.ZTest, thickness: 1.0f);
                renderer.color = color;
            }

            for (int i = 0; i < path.Count; i++)
            {
                var insideCurve = !path.IsControlPoint(i);
                var foot        = path.Point(i);
                var front       = foot + baseHeight;
                var slope       = path.Offset(i, run) + height;
                var back        = path.Offset(i, depth);
                var top         = back + height;
                if (built.plateauHeight > 0)
                    Line(foot, front, insideCurve);
                Line(front, slope, insideCurve);
                Line(slope, top,   insideCurve);
                Line(top,   back,  insideCurve);
                Line(back,  foot,  insideCurve);
            }
            for (int i = 0; i < path.Parts; i++)
            {
                if ((path.Point(i + 1) - path.Point(i)).sqrMagnitude <= 0)
                    continue;
                var insideCurve = !path.IsControlPoint(i) || !path.IsControlPoint(i + 1);
                Line(path.Point(i), path.Point(i + 1), insideCurve);
                Line(path.Offset(i, depth) + height, path.Offset(i + 1, depth) + height, insideCurve);
            }
        }

        public override void OnEdit(IChiselHandles handles)
        {
            handles.DoMoveGizmo(PathCenter);
            handles.DoShapeHandle(ref shape);
            if (shape == null || shape.controlPoints == null || shape.controlPoints.Length < 2)
                return;

            // along every part of the path, lines to drag: the top at the back (the height), the top of the base at the
            // front, the back on the floor (the depth) and where the steps end at the top (how deep, so how steep, they are). The
            // lowest step is at the path, the floor at the top furthest from it
            ref var stairs   = ref settings.stairs;
            var built        = stairs.AsBuilt;
            var stepHeight   = stairs.stepHeight;
            var stepCount    = stairs.StepCount;
            var height       = stairs.AbsHeight;
            var depth        = stairs.AbsDepth;
            var baseHeight   = built.plateauHeight;
            var stepDepth    = built.stepDepth;
            var run          = stepCount * stepDepth;
            var floor        = math.min(stairs.bounds.Min.y, stairs.bounds.Max.y);

            var path   = new BuiltPath(shape, floor);
            var count  = path.Count;
            var parts  = path.Parts;
            var up     = Vector3.up;
            Vector3 Point(int i)                  { return path.Point(i); }
            Vector3 Inward(int part)              { return path.Inward(part); }
            Vector3 Offset(int i, float distance) { return path.Offset(i, distance); }

            // the base's line along a part, at a point of it: in front of the path by a part of a handle's size there
            Vector3 BaseLine(int i, int part = -1)
            {
                if (part < 0) part = i;
                var at = Point(i) + up * baseHeight;
                return at - Inward(part) * (handles.GetHandleSize(at) * ChiselLinearStairsDefinition.kBaseLineOffset);
            }

            var color  = handles.color;
            var hidden = ChiselHandleColors.Hidden(color);
            handles.DrawGeneratorOutline(this);

            // on every cutting plane the slope of the steps is dragged across itself to move them up or down: they keep their
            // size, so there are fewer or more of them
            for (int i = 0; i < count; i++)
            {
                var front = Point(i) + up * baseHeight;
                var slope = Offset(i, run) + up * height;
                if (!path.IsControlPoint(i))
                    continue;
                var across = Vector3.Cross(slope - front, Vector3.Cross(up, slope - front)).normalized;
                if (Vector3.Dot(across, up) < 0)
                    across = -across;
                if (handles.DoEdgeHandle1DOffset(out Vector3 shifted, Axis.Y, front, slope, across, undoMessage: "Move Steps", thickness: kThickLine))
                {
                    var rise = Vector3.Dot(shifted, across) / math.max(0.01f, Vector3.Dot(up, across));
                    var steps = math.round(rise / stepHeight);
                    stairs.plateauHeight = math.clamp(baseHeight + steps * stepHeight, 0, height - stepHeight);
                }
            }

            bool baseFocused = false, topFocused = false;
            for (int i = 0; i < parts; i++)
            {
                var j = i + 1;
                if ((Point(j) - Point(i)).sqrMagnitude <= 0)
                    continue;
                var inward = Inward(i);
                // the base alone: the steps share what's left of the height, so they change height, not number. Its line
                // is a little in front of the path, which it would be on without a base
                if (handles.DoEdgeHandle1DOffset(out Vector3 moved, Axis.Y, BaseLine(i), BaseLine(j, i), up, undoMessage: "Change Base Height", thickness: kThickLine))
                    SetBaseHeight(baseHeight + moved.y);
                baseFocused |= handles.lastHandleHadFocus;
                if (handles.DoEdgeHandle1DOffset(out moved, Axis.Z, Offset(i, depth), Offset(j, depth), inward, snappingStep: stepDepth, undoMessage: "Change Depth"))
                    SetSize(ref stairs.bounds, 2, math.max(stepDepth, depth + Vector3.Dot(moved, inward)));
                if (handles.DoEdgeHandle1DOffset(out moved, Axis.Z, Offset(i, run) + up * height, Offset(j, run) + up * height, inward, undoMessage: "Change Step Depth", thickness: kThickLine))
                    stairs.stepDepth = math.clamp(run + Vector3.Dot(moved, inward), ChiselLinearStairs.kMinStepDepth * stepCount, depth) / stepCount;
                topFocused |= handles.lastHandleHadFocus;
            }

            // the line being hovered or dragged lit up all along the path
            if (baseFocused || topFocused)
            {
                handles.color = handles.GetStateColor(color, hasFocus: true, isBackfaced: false);
                for (int i = 0; i < parts; i++)
                {
                    var j = i + 1;
                    if (baseFocused)
                        handles.DrawLine(BaseLine(i), BaseLine(j, i), lineMode: LineMode.NoZTest, thickness: 3.0f);
                    else
                        handles.DrawLine(Offset(i, run) + up * height, Offset(j, run) + up * height, lineMode: LineMode.NoZTest, thickness: 3.0f);
                }
            }
            handles.color = color;

            // the height: a point at the top in the middle of the path, dashed down to a point on the floor, as a
            // cylinder's from the control points, so it doesn't move when a curve is cut into more parts. Each point
            // leaves the other where it is
            var center = PathCenter;
            if (handles.generatorState is not IChiselNormalHandle[] endHandles)
                handles.generatorState = endHandles = new[] { handles.CreateNormalHandle(Vector3.zero, Vector3.up),
                                                              handles.CreateNormalHandle(Vector3.zero, Vector3.down) };
            endHandles[0].Origin = center + up * height;
            endHandles[0].Normal = up;
            endHandles[1].Origin = center;
            endHandles[1].Normal = -up;
            handles.color = hidden;
            handles.DrawLine(center, center + up * height, lineMode: LineMode.NoZTest, thickness: 1.0f, dashSize: 2.0f);
            handles.color = color;
            var topPoint = center + up * height;
            if (handles.DoSlider1DHandle(ref topPoint, up, endHandles[0], snappingStep: stepHeight, undoMessage: "Change Height"))
                SetSize(ref stairs.bounds, 1, math.max(stepHeight, topPoint.y - floor));
            var floorPoint = center;
            if (handles.DoSlider1DHandle(ref floorPoint, -up, endHandles[1], snappingStep: stepHeight, undoMessage: "Change Height"))
                SetFloor(math.min(floorPoint.y, floor + height - stepHeight));

            // how high, how deep and how high the base is, where the first part of the path starts; with the base or the
            // top's line hovered, only what it changes
            var editing = handles.isEditingMeasurement;
            var showAll = editing || (!baseFocused && !topFocused);
            var typed = height;
            if (showAll && handles.DoDistanceMeasurement(ref typed, center, center + up * height, name: "Height"))
                SetSize(ref stairs.bounds, 1, math.max(stepHeight, typed));
            if (count > 1)
            {
                typed = depth;
                if (showAll && handles.DoDistanceMeasurement(ref typed, Point(0), Offset(0, depth), name: "Depth"))
                    SetSize(ref stairs.bounds, 2, math.max(stepDepth, typed));
                // the flat part at the top, from the back to where the steps start
                typed = depth - run;
                if ((editing || !baseFocused) && typed > 0 && handles.DoDistanceMeasurement(ref typed, Offset(0, run) + up * height, Offset(0, depth) + up * height, name: "Top Depth"))
                    stairs.SetTopDepth(typed);
                typed = baseHeight;
                if ((editing || !topFocused) && baseHeight > 0 && handles.DoDistanceMeasurement(ref typed, Point(0), Point(0) + up * baseHeight, name: "Base Height"))
                    SetBaseHeight(typed);
            }
        }

        // the base alone: the steps share what's left of the height, so they change height, not number
        public void SetBaseHeight(float baseHeight)
        {
            ref var stairs  = ref settings.stairs;
            var stepCount   = stairs.StepCount;
            var height      = stairs.AbsHeight;
            var newBase     = math.clamp(baseHeight, 0, height - ChiselLinearStairs.kMinStepHeight * stepCount);
            stairs.plateauHeight = newBase;
            stairs.stepHeight    = (height - newBase) / stepCount;
        }

        // the middle of the path on the floor: where the stairs' own position is shown, to move them by
        public Vector3 PathCenter
        {
            get
            {
                var bounds = settings.stairs.bounds;
                var center = new Vector3(0, math.min(bounds.Min.y, bounds.Max.y), 0);
                if (shape == null || shape.controlPoints == null || shape.controlPoints.Length == 0)
                    return center;
                var count = shape.OutlineEnd(0);
                for (int i = 0; i < count; i++)
                    center += new Vector3(shape.controlPoints[i].position.x, 0, shape.controlPoints[i].position.y) / count;
                return center;
            }
        }

        // the floor moved, the top staying where it is (validated, the top is above the bottom)
        void SetFloor(float floor)
        {
            ref var bounds = ref settings.stairs.bounds;
            var min = bounds.Min;
            min.y = floor;
            bounds.Min = min;
        }

        // a size is changed by moving its far side only, keeping its sign
        static void SetSize(ref MinMaxAABB bounds, int axis, float size)
        {
            var max = bounds.Max;
            max[axis] = bounds.Min[axis] + size * (bounds.Max[axis] < bounds.Min[axis] ? -1 : 1);
            bounds.Max = max;
        }
    }
}