using System;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Burst;
using Unity.Mathematics;
using UnityEngine;
using Unity.Entities;

namespace Chisel.Core
{
    [Serializable]
    public struct ChiselExtrudedShape : IBranchGenerator
    {
        public const int kMinTwistedSidePieces     = 1;
        public const int kMaxTwistedSidePieces     = 16;
        public const int kDefaultTwistedSidePieces = 4;

        readonly static ChiselExtrudedShape kDefaultSettings = new()
        {
            curveSegments     = 8,
            twistedSidePieces = kDefaultTwistedSidePieces
        };
		public static ref readonly ChiselExtrudedShape DefaultSettings => ref kDefaultSettings;

		public int curveSegments;
        [Tooltip("Show the flat pieces the sides along a curve of the path are made of, instead of shading each side as one curved surface along it")]
        public bool facetedCurves;
        [Tooltip("The most pieces a side twisted along a step of the path is cut into across its width, so it follows the twist more closely; 1 keeps each side one piece. Not used when the curves are faceted")]
        [UnityEngine.Range(kMinTwistedSidePieces, kMaxTwistedSidePieces)] public int twistedSidePieces;

        // the most pieces a twisted side is cut into, whether validated yet or not (see Validate): none when faceted
        internal readonly int MaxSidePieces => facetedCurves ? 1 : TwistedSidePieces;
        readonly int TwistedSidePieces => twistedSidePieces == 0 ? kDefaultTwistedSidePieces
                                                                 : math.clamp(twistedSidePieces, kMinTwistedSidePieces, kMaxTwistedSidePieces);

        [UnityEngine.HideInInspector, NonSerialized] public BlobAssetReference<ChiselPathBlob>     pathBlob;
        [UnityEngine.HideInInspector, NonSerialized] public BlobAssetReference<ChiselCurve2DBlob>  curveBlob;

        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<SegmentVertex>            polygonVerticesList;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<int>                      polygonVerticesSegments;
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<float4x4>                 pathMatrices;
        // for each step of the path, the curve it is part of (ChiselPathBlob.GetUnsafeMatrices); none when faceted
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<ushort>                   pathCurves;
        // for each segment of the path, the matrix it starts at (ChiselPathBlob.GetUnsafeMatrices)
        [UnityEngine.HideInInspector, NonSerialized] internal UnsafeList<int>                      pathSegmentStarts;
        // what PrepareAndCountRequiredBrushMeshes or PrepareBatches made ready to build
        [UnityEngine.HideInInspector, NonSerialized] internal BrushMeshFactory.ExtrudedBrushes     brushes;

        // These settings as they are saved, without what building them makes
        public readonly ChiselExtrudedShape Saved => new() { curveSegments = curveSegments, facetedCurves = facetedCurves, twistedSidePieces = twistedSidePieces };

        #region Generate
        // a brush for each piece of the shape along each step of the path, from one of its matrices to the next (up to four
        // where the path bends round a point inside the piece)
        public int PrepareAndCountRequiredBrushMeshes() => Prepare(countSteps: true) ? brushes.count : 0;

        // a step of a path that twists the shape is a batch; a shape it doesn't twist is built in one
        public int PrepareBatches()
        {
            if (!Prepare(countSteps: false))
                return 0;
            return brushes.Steps > 0 ? brushes.Steps : brushes.count > 0 ? 1 : 0;
        }

        bool Prepare(bool countSteps)
        {
            brushes.Dispose();
            if (!curveBlob.IsCreated || !pathBlob.IsCreated)
                return false;

            if (polygonVerticesList.IsCreated) polygonVerticesList.Dispose();
            if (polygonVerticesSegments.IsCreated) polygonVerticesSegments.Dispose();
            ref var curve = ref curveBlob.Value;
            if (!curve.ConvexPartition(curveSegments, out polygonVerticesList, out polygonVerticesSegments))
                return false;

            if (pathMatrices.IsCreated) pathMatrices.Dispose();
            if (!pathCurves.IsCreated)
                pathCurves = new UnsafeList<ushort>(0, Allocator.Persistent);
            if (!pathSegmentStarts.IsCreated)
                pathSegmentStarts = new UnsafeList<int>(0, Allocator.Persistent);
            pathMatrices = pathBlob.Value.GetUnsafeMatrices(ref pathCurves, ref pathSegmentStarts, Allocator.Persistent);
            if (facetedCurves)
                pathCurves.Clear();
            brushes = BrushMeshFactory.ExtrudedBrushes.Prepare(in polygonVerticesList, in polygonVerticesSegments, in pathMatrices, in pathSegmentStarts,
                                                               MaxSidePieces, true, countSteps, in curveBlob, Allocator.Persistent);
            return true;
        }

        public readonly bool GenerateBatch(int batch, BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, NativeList<GeneratedNode> nodes,
                                           Allocator allocator = Allocator.Persistent)// Indirect
        {
            NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
            using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(Allocator.Temp);
            bool built;
            if (brushes.Steps > 0)
                built = brushes.BuildStep(batch, generatedBrushMeshes, in polygonVerticesList, in pathMatrices, in pathCurves, in curveBlob, in surfaceDefinitionBlob, allocator);
            else
            {
                generatedBrushMeshes.Resize(brushes.count, NativeArrayOptions.ClearMemory);
                built = brushes.Build(generatedBrushMeshes, in polygonVerticesList, in polygonVerticesSegments, in pathMatrices, in pathCurves, in curveBlob,
                                      in surfaceDefinitionBlob, allocator);
            }
            for (int i = 0; i < generatedBrushMeshes.Length; i++)
                nodes.Add(GeneratedNode.GenerateBrush(generatedBrushMeshes[i])); // Confirmed to dispose
            return built;
        }

        public bool GenerateNodes(BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob, 
                                  NativeList<GeneratedNode> nodes, Allocator allocator = Allocator.Persistent)// Indirect
		{
			NativeList<BlobAssetReference<BrushMeshBlob>> generatedBrushMeshes;
			using var _generatedBrushMeshes = generatedBrushMeshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(nodes.Length, Allocator.Temp);
			generatedBrushMeshes.Resize(nodes.Length, NativeArrayOptions.ClearMemory);

			if (!brushes.Build(generatedBrushMeshes, in polygonVerticesList, in polygonVerticesSegments, in pathMatrices, in pathCurves, in curveBlob,
							   in surfaceDefinitionBlob, allocator))// Indirect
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
			// Confirmed to be called
			if (pathBlob.IsCreated) pathBlob.Dispose();
            if (curveBlob.IsCreated) curveBlob.Dispose();
            if (polygonVerticesList.IsCreated) polygonVerticesList.Dispose();
            if (polygonVerticesSegments.IsCreated) polygonVerticesSegments.Dispose();
            if (pathMatrices.IsCreated) pathMatrices.Dispose();
            if (pathCurves.IsCreated) pathCurves.Dispose();
            if (pathSegmentStarts.IsCreated) pathSegmentStarts.Dispose();
            brushes.Dispose();
            pathBlob = default;
            curveBlob = default;
            polygonVerticesList = default;
            polygonVerticesSegments = default;
            pathMatrices = default;
            pathCurves = default;
            pathSegmentStarts = default;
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
            // shapes saved before their sides could be cut have none set: they get the default
            twistedSidePieces = TwistedSidePieces;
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
    public class ChiselExtrudedShapeDefinition : SerializedBranchGenerator<ChiselExtrudedShape>
    {
        public const string kNodeTypeName = "Extruded Shape";

        readonly static Curve2D         kDefaultShape           = new Curve2D(new[]{ new CurveControlPoint2D(-1,-1), new CurveControlPoint2D( 1,-1), new CurveControlPoint2D( 1, 1), new CurveControlPoint2D(-1, 1) });
        // a copy: a shape is changed where it is, by the curve handles too
        public static Curve2D           DefaultShape            => new(kDefaultShape);

        [ClosedShape] public Curve2D    shape;
        public ChiselPath               path;

        public override void Reset()
        {
            shape = DefaultShape;
            path  = new ChiselPath(ChiselPath.Default);
            base.Reset();
        }

        public override int RequiredSurfaceCount { get { return 2 + shape.controlPoints.Length; } }

        // as a cylinder: where it starts and ends along its path, and a side for each point of its shape, along the span
        // from that point to the next
        public override string GetSurfaceName(int index)
        {
            if (index == 0) return ChiselSurfaceNames.Bottom;
            if (index == 1) return ChiselSurfaceNames.Top;
            return (index < RequiredSurfaceCount) ? ChiselSurfaceNames.Side(index - 1) : null;
        }

        public override bool IsSurfaceUsed(int index) { return true; }


        public override bool Validate()
        {
            shape ??= DefaultShape;
            path  ??= new ChiselPath(ChiselPath.Default);
            // its sides go all the way round, as its handles show them
            shape.closed = true;
            shape.Validate();
            // below nothing the shape would be turned inside out
            for (int i = 0; path.segments != null && i < path.segments.Length; i++)
                path.segments[i].scale = Mathf.Max(0, path.segments[i].scale);
            // never flat: a point of the path on the one before it is moved out by the smallest size, the way the path
            // goes on there (up at its start)
            for (int i = 1; path.segments != null && i < path.segments.Length; i++)
            {
                var point = path.segments[i];
                if (Vector3.Distance(point.position, path.segments[i - 1].position) >= ChiselGeneratorLimits.kMinSize)
                    continue;
                var along = i > 1 ? (path.segments[i - 1].position - path.segments[i - 2].position).normalized : Vector3.zero;
                if (along.sqrMagnitude == 0)
                    along = ChiselPathPoint.DefaultDirection;
                point.position = path.segments[i - 1].position + along * ChiselGeneratorLimits.kMinSize;
                path.segments[i] = point;
            }
            return base.Validate();
        }

        const Allocator defaultAllocator = Allocator.TempJob;
        public override ChiselExtrudedShape GetBranchGenerator()
        {
            settings.pathBlob = ChiselPathBlob.Convert(path, defaultAllocator);
            settings.curveBlob = ChiselCurve2DBlob.Convert(shape, defaultAllocator);
            return base.GetBranchGenerator();
        }

        public override UnityEngine.Hash128 GetInputHash()
        {
            var saved = settings.Saved;
            var hash  = new UnityEngine.Hash128();
            hash.Append(ref saved);
            shape.AppendTo(ref hash);
            path.AppendTo(ref hash);
            return hash;
        }

        #region OnEdit
        //
        //


        public override void OnEdit(IChiselHandles handles)
        {
            var baseColor		= handles.color;

            path.UpgradeIfNecessary();

            // first: its controls are known from one event to the next by the order they're made in, and a point it adds
            // adds a shape handle below
            handles.color = baseColor;
            handles.DoPathHandle(ref path, shape);

            var pathBlob = ChiselPathBlob.Convert(path, Allocator.Temp);
            var matrices = pathBlob.Value.GetUnsafeMatrices(Allocator.Temp);
            try
            {
                // the shape at each point of the path, as the path has it there
                for (int i = 0, step = 0; i < path.segments.Length; i++)
                {
                    handles.color = baseColor;
                    handles.DoShapeHandle(ref shape, (Matrix4x4)matrices[step]);
                    if (i < pathBlob.Value.SegmentCount)
                        step += pathBlob.Value.StepCount(i);
                }

                handles.color = handles.GetStateColor(baseColor, false, false);
                handles.DrawGeneratorOutline(this);
            }
            finally
            {
                matrices.Dispose();
                pathBlob.Dispose();
            }
            handles.color = baseColor;
        }

        public override void DrawOutline(IChiselHandleRenderer renderer)
        {
            if (shape?.controlPoints == null || shape.controlPoints.Length < 2 ||
                path?.segments == null || path.segments.Length < 2)
                return;
            var pathBlob = ChiselPathBlob.Convert(path, Allocator.Temp);
            var matrices = pathBlob.Value.GetUnsafeMatrices(Allocator.Temp);
            try
            {
                DrawOutline(renderer, matrices);
            }
            finally
            {
                matrices.Dispose();
                pathBlob.Dispose();
            }
        }

        void DrawOutline(IChiselHandleRenderer renderer, UnsafeList<float4x4> matrices)
        {
            var edgeColor    = renderer.color;
            var segmentColor = ChiselHandleColors.Segment(edgeColor);

            // the shape as it is built, its curves and arcs cut into parts
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            using var cornerPoints  = new NativeList<float2>(Allocator.Temp);
            using var cornerEnds    = new NativeList<int>(Allocator.Temp);
            using (var curveBlob = ChiselCurve2DBlob.Convert(shape, Allocator.Temp))
            {
                curveBlob.Value.AddPathVertices(settings.curveSegments, shapeVertices, shapeEnds);
                curveBlob.Value.AddCornerPoints(cornerPoints, cornerEnds);
            }

            // the shape's corners along every step of the path
            var cornerLine = new Vector3[matrices.Length];
            for (int c = 0; c < cornerPoints.Length; c++)
            {
                var corner = new float3(cornerPoints[c], 0);
                for (int n = 0; n < matrices.Length; n++)
                    cornerLine[n] = math.transform(matrices[n], corner);
                renderer.RenderLines(cornerLine, 0, cornerLine.Length);
            }

            // the shape's outlines at every step, where one ends and the next starts
            for (int o = 0, start = 0; o < shapeEnds.Length; start = shapeEnds[o], o++)
            {
                var outline = new Vector3[shapeEnds[o] - start];
                for (int n = 0; n < matrices.Length; n++)
                {
                    var atEnd = !path.closed && (n == 0 || n == matrices.Length - 1);
                    for (int c = 0; c < outline.Length; c++)
                        outline[c] = math.transform(matrices[n], new float3(shapeVertices[start + c].position, 0));
                    renderer.color = atEnd ? edgeColor : segmentColor;
                    renderer.RenderOutline(outline, 0, outline.Length);
                }
            }
            renderer.color = edgeColor;
        }
        #endregion
    }
}
