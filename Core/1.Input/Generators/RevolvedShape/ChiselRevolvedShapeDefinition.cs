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
        public int      revolveSegments;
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

        //[NamedItems(overflow = "Surface {0}")]
        //public ChiselSurfaceDefinition  surfaceDefinition;

        public override void Reset()
        {
            shape = DefaultShape;
            base.Reset();
        }

        public override bool Validate()
        {
            shape ??= DefaultShape;
            shape.closed = true;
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


        const float kLineDash					= 2.0f;
        const float kHorzLineThickness			= 1.0f;

        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;
            var normal			= Vector3.up;

            // the outline as it is built, and where it goes round: its points, a rounded one's where its arc meets its sides
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ringPoints    = new NativeList<float2>(Allocator.Temp);
            using (var blob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp))
            {
                blob.Value.AddPathVertices(settings.curveSegments, shapeVertices);
                var corners = new NativeArray<ChiselCurve2DBlob.Corner>(shape.controlPoints.Length, Allocator.Temp);
                blob.Value.GetCorners(corners);
                for (int i = 0; i < corners.Length; i++)
                {
                    if (corners[i].rounded)
                    {
                        ringPoints.Add(corners[i].start);
                        ringPoints.Add(corners[i].end);
                    } else
                        ringPoints.Add(shape.controlPoints[i].position);
                }
                corners.Dispose();
            }

            
            var horzSegments			= settings.revolveSegments;
            var horzDegreePerSegment	= settings.totalAngle / horzSegments;
            var horzOffset				= settings.startAngle;
            
            var noZTestcolor = handles.GetStateColor(baseColor, false, true);
            var zTestcolor	 = handles.GetStateColor(baseColor, false, false);
            for (int h = 1, pr = 0; h < horzSegments + 1; pr = h, h++)
            {
                var hDegree0	= math.radians((pr * horzDegreePerSegment) + horzOffset);
                var hDegree1	= math.radians((h  * horzDegreePerSegment) + horzOffset);
                var rotation0	= quaternion.AxisAngle(normal, hDegree0);
                var rotation1	= quaternion.AxisAngle(normal, hDegree1);
                for (int p = 0; p < ringPoints.Length; p++)
                {
                    var point0	= ringPoints[p];
                    var vertexA	= math.mul(rotation0, new float3(point0.x, point0.y, 0));
                    var vertexB	= math.mul(rotation1, new float3(point0.x, point0.y, 0));

                    handles.color = noZTestcolor;
                    handles.DrawLine(vertexA, vertexB, lineMode: LineMode.NoZTest, thickness: kHorzLineThickness);//, dashSize: kLineDash);

                    handles.color = zTestcolor;
                    handles.DrawLine(vertexA, vertexB, lineMode: LineMode.ZTest,   thickness: kHorzLineThickness);//, dashSize: kLineDash);
                }

                for (int v0 = shapeVertices.Length - 1, v1 = 0; v1 < shapeVertices.Length; v0=v1, v1++)
                {
                    var point0	= shapeVertices[v0].position;
                    var point1	= shapeVertices[v1].position;
                    var vertexA	= math.mul(rotation0, new float3(point0.x, point0.y, 0));
                    var vertexB	= math.mul(rotation0, new float3(point1.x, point1.y, 0));

                    handles.color = noZTestcolor;
                    handles.DrawLine(vertexA, vertexB, lineMode: LineMode.NoZTest, thickness: kHorzLineThickness, dashSize: kLineDash);

                    handles.color = zTestcolor;
                    handles.DrawLine(vertexA, vertexB, lineMode: LineMode.ZTest,   thickness: kHorzLineThickness, dashSize: kLineDash);
                }
            }
            handles.color = baseColor;

            {
                // edited where it starts, where its brushes begin
                handles.DoShapeHandle(ref shape, float4x4.RotateY(math.radians(settings.startAngle)));
                handles.DrawLine(normal * 10, normal * -10, dashSize: 4.0f);
            }
        }
        #endregion
    }
}