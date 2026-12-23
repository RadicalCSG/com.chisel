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
    public struct ChiselRevolvedShape : IBranchGenerator
    {
        readonly static ChiselRevolvedShape kDefaultSettings = new()
		{
            startAngle		= 0.0f,
            totalAngle		= 360.0f,
            curveSegments	= 8,
            revolveSegments	= 8
        };
		public static ref readonly ChiselRevolvedShape DefaultSettings => ref kDefaultSettings;

		public int      curveSegments;
        [PlacementOption] public int revolveSegments;
        [AngleValue] public float    startAngle;
        [AngleValue] public float    totalAngle;

        [UnityEngine.HideInInspector, NonSerialized] public BlobAssetReference<ChiselCurve2DBlob>   curveBlob;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<float4x4>                  pathMatrices;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<SegmentVertex>             polygonVerticesList;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<int>                       polygonVerticesSegments;

        // These settings as they are saved, without what building them makes
        public readonly ChiselRevolvedShape Saved => new()
        {
            curveSegments   = curveSegments,
            revolveSegments = revolveSegments,
            startAngle      = startAngle,
            totalAngle      = totalAngle
        };
                
        #region Generate
        public int PrepareAndCountRequiredBrushMeshes()
        {
            ref var curve = ref curveBlob.Value;
            if (!curve.ConvexPartition(curveSegments, out polygonVerticesList, out polygonVerticesSegments)) // Indirect
				return 0;

            if (pathMatrices.IsCreated) pathMatrices.Dispose();
			pathMatrices = BrushMeshFactory.GetCircleMatrices(revolveSegments, new float3(0, 1, 0), startAngle, totalAngle); // Indirect

            BrushMeshFactory.Split2DPolygonAlongOriginXAxis(ref polygonVerticesList, ref polygonVerticesSegments);

            // turned round an axis in the shape's plane, its sides stay flat: none is cut
            return BrushMeshFactory.CountExtrudedBrushes(in polygonVerticesList, in polygonVerticesSegments, in pathMatrices, default, 1);
        }

        // built all at once, by GenerateNodes
        public readonly int PrepareBatches() => 0;
        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent) => false;

        public readonly bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes, 
                                           Allocator allocator = Allocator.Persistent)// Indirect
		{
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
            generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);
            if (!BrushMeshFactory.GenerateExtrudedShape(generatedBrushMeshes,
                                                        in polygonVerticesList,
                                                        in polygonVerticesSegments,
                                                        in pathMatrices,
                                                        default,
                                                        default,
                                                        1,
                                                        false,
                                                        in curveBlob,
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

        public void Dispose()
        {
            if (curveBlob.IsCreated) curveBlob.Dispose(); curveBlob = default;
			if (pathMatrices.IsCreated) pathMatrices.Dispose(); pathMatrices = default;
			if (polygonVerticesList.IsCreated) polygonVerticesList.Dispose(); polygonVerticesList = default;
            if (polygonVerticesSegments.IsCreated) polygonVerticesSegments.Dispose(); polygonVerticesSegments = default;
        }
        #endregion

        #region Surfaces
        [BurstDiscard]
        public int RequiredSurfaceCount { get { return 2 + (curveBlob.IsCreated ? curveBlob.Value.controlPoints.Length : 3); } }

        [BurstDiscard]
        public void UpdateSurfaces(ref ChiselSurfaceArray surfaceDefinition) { }
        #endregion
        
        #region Validation
        public bool Validate()
        {
            curveSegments	    = math.max(curveSegments, 2);
            revolveSegments	    = math.max(revolveSegments, 1);

            totalAngle		    = math.clamp(totalAngle, 1, 360);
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
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselRevolvedShapeDefinition : SerializedBranchGenerator<ChiselRevolvedShape>
    {
        public const string kNodeTypeName = "Revolved Shape";

        readonly static Curve2D	kDefaultShape = new(new[]{ new CurveControlPoint2D(-1,-1), new CurveControlPoint2D( 1,-1), new CurveControlPoint2D( 1, 1), new CurveControlPoint2D(-1, 1) });
        // a copy: a shape is changed where it is, by the curve handles too
        public static Curve2D DefaultShape => new(kDefaultShape);

        [ClosedShape] public Curve2D shape;

        public override void Reset()
        {
            shape = DefaultShape;
            base.Reset();
        }

        public override bool Validate()
        {
            shape ??= DefaultShape;
            shape.closed = true;
            shape.Validate();
            return base.Validate();
        }

        // where it starts and ends going round, and a side for each point of its shape, along the span from that point
        // to the next
        public override int RequiredSurfaceCount { get { return 2 + (shape?.controlPoints?.Length ?? 0); } }

        public override string GetSurfaceName(int index)
        {
            if (index == 0) return "Start";
            if (index == 1) return "End";
            return (index < RequiredSurfaceCount) ? ChiselSurfaceNames.Side(index - 1) : null;
        }

        // all the way round it has no start or end; part of the way, they close it
        public override bool IsSurfaceUsed(int index) { return index >= 2 || settings.totalAngle < 360; }


        const Allocator defaultAllocator = Allocator.TempJob;
        public override ChiselRevolvedShape GetBranchGenerator()
        {
            settings.curveBlob = ChiselCurve2DBlob.Convert(shape, defaultAllocator);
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

        #region OnEdit
        //
        //


        // Whether an outline, its vertices from start to end, goes straight on at a point of it: what goes round there is
        // inside flat parts, not an edge. along is the way it goes there
        static bool GoesStraightOn(NativeList<SegmentVertex> vertices, int start, int end, float2 point, out float2 along)
        {
            along = float2.zero;
            const float kSamePoint = 1e-5f;
            const float kStraight  = 1e-4f;
            for (int i = start; i < end; i++)
            {
                if (math.distance(vertices[i].position, point) > kSamePoint)
                    continue;
                var before = math.normalizesafe(vertices[i].position - vertices[i > start ? i - 1 : end - 1].position);
                var after  = math.normalizesafe(vertices[i + 1 < end ? i + 1 : start].position - vertices[i].position);
                along = after;
                return math.dot(before, after) > 0 && math.abs(before.x * after.y - before.y * after.x) < kStraight;
            }
            return false;
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            if (shape?.controlPoints != null && shape.controlPoints.Length > 1)
                DrawSegments(renderer);
        }

        // The box what it fills makes when it goes all the way round: an outline that only cuts adds nothing to it
        Bounds RoundBox()
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            MinMaxAABB filled;
            using (var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp))
            {
                blob.Value.AddPathVertices(settings.curveSegments, shapeVertices, shapeEnds);
                filled = GetFilled(ref blob.Value, shapeVertices);
            }
            if (filled.IsEmpty)
                return default;
            var radius = math.max(math.abs(filled.Min.x), math.abs(filled.Max.x));
            return new Bounds(new Vector3(0, filled.GetCenter().y, 0), new Vector3(radius * 2, filled.GetSize().y, radius * 2));
        }

        // Its segments as they are built
        void DrawSegments(IChiselHandleRenderer renderer)
        {
            var baseColor		= renderer.color;
            var normal			= Vector3.up;

            // the outlines as they are built, and the points of them that go round
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            using var ringPoints    = new NativeList<float2>(Allocator.Temp);
            using var ringEnds      = new NativeList<int>(Allocator.Temp);
            // for each of them whether it cuts (ShapeProgram.GetRoles)
            using var cuts          = new NativeList<bool>(Allocator.Temp);
            using (var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp))
            {
                blob.Value.AddPathVertices(settings.curveSegments, shapeVertices, shapeEnds);
                blob.Value.AddCornerPoints(ringPoints, ringEnds);
                using var copiesProgram = new NativeList<ShapeInstruction>(Allocator.Temp);
                blob.Value.AddCopiesProgram(copiesProgram);
                using var fills = new NativeArray<bool>(shapeEnds.Length, Allocator.Temp);
                cuts.Resize(shapeEnds.Length, NativeArrayOptions.ClearMemory);
                ShapeProgram.GetRoles(copiesProgram.AsArray(), fills, cuts.AsArray());
            }
            // for each outline whether the way its sides face is on the right (1) of the way it goes, or on the left (-1):
            // away from what it fills, or into what it cuts out
            using var facing = new NativeList<float>(shapeEnds.Length, Allocator.Temp);
            // where a ring is inside flat parts, the way those face at no angle; else zero
            using var ringOutward = new NativeList<float3>(ringPoints.Length, Allocator.Temp);
            for (int o = 0, start = 0, p = 0; o < shapeEnds.Length; start = shapeEnds[o], o++)
            {
                var end  = shapeEnds[o];
                var area = 0.0f;
                for (int v0 = end - 1, v1 = start; v1 < end; v0 = v1, v1++)
                    area += shapeVertices[v0].position.x * shapeVertices[v1].position.y - shapeVertices[v1].position.x * shapeVertices[v0].position.y;
                facing.Add((area < 0) == cuts[o] ? 1.0f : -1.0f);
                for (; p < ringEnds[o]; p++)
                    ringOutward.Add(GoesStraightOn(shapeVertices, start, end, ringPoints[p], out var along) ? Outward(along, facing[o]) : float3.zero);
            }

            var horzSegments			= settings.revolveSegments;
            var horzDegreePerSegment	= settings.totalAngle / horzSegments;
            var horzOffset				= settings.startAngle;
            
            // all the way round it has no sides where it starts and ends
            var isClosed     = math.abs(settings.totalAngle) >= 360;
            var edgeColor	 = renderer.GetStateColor(baseColor, false, false);
            var segmentColor = ChiselHandleColors.Segment(edgeColor);
            for (int h = 1, pr = 0; h < horzSegments + 1; pr = h, h++)
            {
                var hDegree0	= math.radians((pr * horzDegreePerSegment) + horzOffset);
                var hDegree1	= math.radians((h  * horzDegreePerSegment) + horzOffset);
                var rotation0	= quaternion.AxisAngle(normal, hDegree0);
                var rotation1	= quaternion.AxisAngle(normal, hDegree1);
                var rotationMiddle = quaternion.AxisAngle(normal, (hDegree0 + hDegree1) * 0.5f);
                for (int p = 0; p < ringPoints.Length; p++)
                {
                    var isFlat  = math.any(ringOutward[p] != 0);
                    var point0	= ringPoints[p];
                    var vertexA	= math.mul(rotation0, new float3(point0.x, point0.y, 0));
                    var vertexB	= math.mul(rotation1, new float3(point0.x, point0.y, 0));
                    renderer.color = isFlat ? segmentColor : edgeColor;
                    if (isFlat)
                        renderer.RenderFlatLine(vertexA, vertexB, math.mul(rotationMiddle, ringOutward[p]));
                    else
                        renderer.RenderLine(vertexA, vertexB);
                }
            }

            // where an open one starts and ends is an edge, the others are between its segments: a level side makes one flat
            // part all round
            for (int h = 0; h < (isClosed ? horzSegments : horzSegments + 1); h++)
            {
                var rotation = quaternion.AxisAngle(normal, math.radians((h * horzDegreePerSegment) + horzOffset));
                var isEnd    = !isClosed && (h == 0 || h == horzSegments);
                for (int v1 = 0, outline = 0, start = 0; v1 < shapeVertices.Length; v1++)
                {
                    if (v1 == shapeEnds[outline])
                        start = shapeEnds[outline++];
                    var v0      = v1 > start ? v1 - 1 : shapeEnds[outline] - 1;
                    var point0	= shapeVertices[v0].position;
                    var point1	= shapeVertices[v1].position;
                    var vertexA	= math.mul(rotation, new float3(point0.x, point0.y, 0));
                    var vertexB	= math.mul(rotation, new float3(point1.x, point1.y, 0));
                    renderer.color = isEnd ? edgeColor : segmentColor;
                    if (!isEnd && point0.y == point1.y)
                        renderer.RenderFlatLine(vertexA, vertexB, Outward(point1 - point0, facing[outline]));
                    else
                        renderer.RenderLine(vertexA, vertexB);
                }
            }
            renderer.color = baseColor;
        }

        // the way a side that goes along faces
        static float3 Outward(float2 along, float facing) => new float3(along.y, -along.x, 0) * facing;

        // What the shape fills, empty when that is nothing. One outline fills all it goes round, of several a part can
        // be cut out
        MinMaxAABB GetFilled(ref ChiselCurve2DBlob curve, NativeList<SegmentVertex> outline)
        {
            var filled = MinMaxAABB.Empty;
            if (curve.outlineEnds.Length <= 1)
            {
                for (int i = 0; i < outline.Length; i++)
                    filled.Encapsulate(new float3(outline[i].position, 0));
                return filled;
            }
            if (!curve.ConvexPartition(settings.curveSegments, out var corners, out var ends, Allocator.Temp))
                return filled;
            for (int i = 0; i < corners.Length; i++)
                filled.Encapsulate(new float3(corners[i].position, 0));
            corners.Dispose();
            ends.Dispose();
            return filled;
        }

        // A copy, scaled sideways from the axis it turns around and up from its bottom, which stays where it is. Up from the
        // line in the middle when an outline is mirrored across that: its mirror image only fits it there
        internal static Curve2D Scaled(Curve2D shape, Vector2 scale, float bottom)
        {
            var scaled     = new Curve2D(shape);
            var fromHeight = bottom;
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                if ((shape.GetSymmetry(o) & ShapeSymmetry.Vertical) != 0)
                    fromHeight = 0;
            }
            for (int i = 0; i < scaled.controlPoints.Length; i++)
            {
                ref var point  = ref scaled.controlPoints[i];
                point.position = new Vector2(point.position.x * scale.x, fromHeight + (point.position.y - fromHeight) * scale.y);
                point.tangent1 *= scale;
                point.tangent2 *= scale;
            }
            return scaled;
        }

        public override void OnEdit(IChiselHandles handles)
        {
            var normal = Vector3.up;
            handles.DrawGeneratorOutline(this);
            var box    = RoundBox();

            {
                // edited where it starts, where its brushes begin
                handles.DoShapeHandle(ref shape, float4x4.RotateY(math.radians(settings.startAngle)));
                handles.DrawLine(normal * 10, normal * -10, dashSize: 4.0f);
            }

            // a typed size scales its shape that way
            var sizeBefore = box.size;
            var bottom     = box.min.y;
            if (sizeBefore.x > 0 && handles.shapeHandles.DoRoundMeasurements(ref box))
                handles.DoShapeChange(ref shape, Scaled(shape, new Vector2(box.size.x / sizeBefore.x, sizeBefore.y > 0 ? box.size.y / sizeBefore.y : 1), bottom), "Typed a length");
        }
        #endregion
    }
}