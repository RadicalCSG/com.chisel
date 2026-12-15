using Unity.Collections;
using Unity.Mathematics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace Chisel.Core
{
    public struct SegmentVertex
    {
        public float2   position;
        public int      segmentIndex;
        // the edge from this corner is a cut between two convex pieces, inside the outline: no side of the shape
        public bool     cut;
    }

    public partial struct ChiselCurve2DBlob
    {
        public struct Point
        {
            public float2 position;
            public float2 tangent1;
            public float2 tangent2;
            public ControlPointConstraint constraint1;
            public ControlPointConstraint constraint2;
            public bool smoothSide;
            public float radius;
        }

        public bool closed;
        public BlobArray<Point> controlPoints;

        static Point Convert(CurveControlPoint2D srcPoint)
        {
            return new Point
            {
                position = srcPoint.position,
                tangent1 = srcPoint.tangent1,
                tangent2 = srcPoint.tangent2,
                constraint1 = srcPoint.constraint1,
                constraint2 = srcPoint.constraint2,
                smoothSide  = srcPoint.smoothSide,
                radius      = srcPoint.radius
            };
        }

        static float2 PointOnBezier(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            return (1 - t) * (1 - t) * (1 - t) * p0 + 3 * t * (1 - t) * (1 - t) * p1 + 3 * t * t * (1 - t) * p2 + t * t * t * p3;
        }

        // which way the curve goes at t, not normalized
        static float2 DirectionOnBezier(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            return ((1 - t) * (1 - t) * (p1 - p0)) + (2 * t * (1 - t) * (p2 - p1)) + (t * t * (p3 - p2));
        }

        // The outline with each curved side and rounded corner cut into curveSegments parts (a rounded corner into an even
        // number of them)
        public void AddPathVertices(int shapeCurveSegments, NativeList<SegmentVertex> shapeVertices)
        {
            var vertices = new UnsafeList<SegmentVertex>(controlPoints.Length * 4, Allocator.Temp);
            AddOutline(shapeCurveSegments, 0, ref vertices);
            for (int i = 0; i < vertices.Length; i++)
                shapeVertices.Add(vertices[i]);
            vertices.Dispose();
        }

        // Where the sides of the outline meet: its points, and a rounded one's where its arc meets its sides
        public void AddCornerPoints(NativeList<float2> cornerPoints)
        {
            using var corners = new NativeArray<Corner>(controlPoints.Length, Allocator.Temp);
            GetCorners(corners);
            for (int i = 0; i < corners.Length; i++)
            {
                if (corners[i].rounded)
                {
                    cornerPoints.Add(corners[i].start);
                    cornerPoints.Add(corners[i].end);
                } else
                    cornerPoints.Add(controlPoints[i].position);
            }
        }

        const int kTurnSamples = 64;

        // The path with each curved side and rounded corner cut into as many parts as it needs for none to turn more than
        // maxTurn (radians), each turning as much as the others
        public UnsafeList<SegmentVertex> GetPathVerticesByTurn(float maxTurn, Allocator allocator)
        {
            var shapeVertices = new UnsafeList<SegmentVertex>(controlPoints.Length * 4, allocator);
            AddOutline(0, maxTurn, ref shapeVertices);
            return shapeVertices;
        }

        // The outline cut into curveSegments per curved span, split where it crosses itself, and each loop decomposed into
        // convex pieces (ConvexDecomposition), counter-clockwise: their corners in polygonVerticesArray, each piece's end
        // in polygonVerticesSegments. False when no piece has area, or a loop can't be decomposed.
        public bool ConvexPartition(int curveSegments, out UnsafeList<SegmentVertex> polygonVerticesArray, out UnsafeList<int> polygonVerticesSegments,
                                    Allocator allocator = Allocator.Persistent) // Indirect
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            AddPathVertices(curveSegments, shapeVertices);

            // an outline that crosses itself is split where it crosses, into loops that don't, each filled on its own
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            SplitAtCrossings(shapeVertices, loopVertices, loopEnds);

            polygonVerticesArray    = new UnsafeList<SegmentVertex>(shapeVertices.Length * 2, allocator);
            polygonVerticesSegments = new UnsafeList<int>(shapeVertices.Length, allocator);
            using var loop = new NativeList<SegmentVertex>(Allocator.Temp);
            for (int l = 0; l < loopEnds.Length; l++)
            {
                var start = l == 0 ? 0 : loopEnds[l - 1];
                loop.Clear();
                for (int n = start; n < loopEnds[l]; n++)
                    loop.Add(loopVertices[n]);
                if (loop.Length < 3)
                    continue;
                if (!ConvexDecomposition.Decompose(loop, ref polygonVerticesArray, ref polygonVerticesSegments))
                {
                    polygonVerticesSegments.Clear();
                    break;
                }
            }
            if (polygonVerticesSegments.Length == 0)
            {
                polygonVerticesArray.Dispose();
                polygonVerticesSegments.Dispose();
                polygonVerticesArray = default;
                polygonVerticesSegments = default;
                return false;
            }
            return true;
        }

        // Splits a closed outline where two of its edges cross, over and over, until no loop crosses itself. At a crossing
        // the outline becomes two loops that both start at the crossing point: one runs along the part between the two
        // edges, the other along the rest. Each new corner keeps the side of the edge it starts
        public static void SplitAtCrossings(NativeList<SegmentVertex> vertices, NativeList<SegmentVertex> loopVertices, NativeList<int> loopEnds)
        {
            using var pending = new NativeList<SegmentVertex>(Allocator.Temp);
            using var pendingEnds = new NativeList<int>(Allocator.Temp);
            pending.AddRange(vertices.AsArray());
            pendingEnds.Add(pending.Length);

            using var loop  = new NativeList<SegmentVertex>(Allocator.Temp);
            using var first = new NativeList<SegmentVertex>(Allocator.Temp);
            using var other = new NativeList<SegmentVertex>(Allocator.Temp);
            // every split adds one loop; an outline can't cross itself more often than its edges can pair up
            var maxLoops = math.max(1, vertices.Length * vertices.Length);
            var done = 0;
            while (pendingEnds.Length > 0)
            {
                var start = pendingEnds.Length == 1 ? 0 : pendingEnds[pendingEnds.Length - 2];
                var end   = pendingEnds[pendingEnds.Length - 1];
                loop.Clear();
                for (int n = start; n < end; n++)
                    loop.Add(pending[n]);
                pending.ResizeUninitialized(start);
                pendingEnds.RemoveAt(pendingEnds.Length - 1);

                var count = loop.Length;
                var split = false;
                if (count > 3 && done < maxLoops)
                {
                    for (int i = 0; i < count && !split; i++)
                    {
                        var a0 = loop[i].position;
                        var a1 = loop[(i + 1) % count].position;
                        float2 low = math.min(a0, a1), high = math.max(a0, a1);
                        // edges next to each other share a corner, they don't cross
                        for (int j = i + 2; j < count && !split; j++)
                        {
                            if (i == 0 && j == count - 1)
                                continue;
                            var b0 = loop[j].position;
                            var b1 = loop[(j + 1) % count].position;
                            // apart in x or y: exact, as floats compare exactly
                            if (math.any(math.max(b0, b1) < low) || math.any(math.min(b0, b1) > high))
                                continue;
                            if (!Crossing(a0, a1, b0, b1, out var point))
                                continue;

                            first.Clear();
                            first.Add(new SegmentVertex { position = point, segmentIndex = loop[i].segmentIndex });
                            for (int n = i + 1; n <= j; n++)
                                first.Add(loop[n]);
                            other.Clear();
                            other.Add(new SegmentVertex { position = point, segmentIndex = loop[j].segmentIndex });
                            for (int n = j + 1; n < count; n++)
                                other.Add(loop[n]);
                            for (int n = 0; n <= i; n++)
                                other.Add(loop[n]);

                            pending.AddRange(first.AsArray());
                            pendingEnds.Add(pending.Length);
                            pending.AddRange(other.AsArray());
                            pendingEnds.Add(pending.Length);
                            split = true;
                            done++;
                        }
                    }
                }
                if (split)
                    continue;
                loopVertices.AddRange(loop.AsArray());
                loopEnds.Add(loopVertices.Length);
            }
        }

        // Where two edges cross each other, strictly inside both: each has an end on either side of the other's line,
        // decided exactly (ExactFloat2). The point is worked out in double and rounded to float.
        static bool Crossing(float2 a0, float2 a1, float2 b0, float2 b1, out float2 point)
        {
            point = default;
            if (ExactFloat2.Orientation(a0, a1, b0) * ExactFloat2.Orientation(a0, a1, b1) >= 0 ||
                ExactFloat2.Orientation(b0, b1, a0) * ExactFloat2.Orientation(b0, b1, a1) >= 0)
                return false;
            var da = (double2)a1 - a0;
            var db = (double2)b1 - b0;
            var offset = (double2)b0 - a0;
            var t = (offset.x * db.y - offset.y * db.x) / (da.x * db.y - da.y * db.x);
            // edges so nearly parallel that double loses where: somewhere on both, in the middle of the edge
            t = math.isfinite(t) ? math.clamp(t, 0, 1) : 0.5;
            point = (float2)(a0 + da * t);
            return true;
        }

        public static BlobAssetReference<ChiselCurve2DBlob> Convert(Curve2D curve, Allocator allocator)
        {
			using var builder = new BlobBuilder(Allocator.Temp);
			ref var root = ref builder.ConstructRoot<ChiselCurve2DBlob>();
			root.closed = curve.closed;
			var srcControlPoints = curve.controlPoints;
			var dstControlPoints = builder.Allocate(ref root.controlPoints, srcControlPoints.Length);
			for (int i = 0; i < srcControlPoints.Length; i++)
				dstControlPoints[i] = Convert(srcControlPoints[i]);
			return builder.CreateBlobAssetReference<ChiselCurve2DBlob>(allocator);
		}
    }
}