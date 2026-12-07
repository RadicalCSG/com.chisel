using Unity.Mathematics;
using Unity.Collections;
using Unity.Entities;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        // A torus seen from above: the corners of its outside are on an ellipse, and each edge of its hole is parallel to the
        // edge of its outside it's across from. That makes every segment a straight piece of tube cut off upright at its
        // ends, so it's convex and its faces are flat, however far apart its edges are.
        // Worked out on a circle with a radius of 1, stretched to the outside's size. The edges of the hole touch an ellipse
        // there, chosen so the hole is as wide and as deep as it's set to
        internal readonly struct TorusRing
        {
            // an edge of the hole the extrusion would take for a corner, with some room
            const float kMinInnerEdge = 0.015f;
            // how much more the edges can differ than the hole's width and depth do, so few segments still reach both
            const float kMaxGain      = 1.5f;

            readonly float2 outerRadius;
            readonly float  start, step;
            // how far from the middle the hole's edges are along x and along z, as a part of how far the outside's are, squared
            readonly float2 hole;
            readonly float  center, gain;

            public TorusRing(in ChiselTorus settings)
            {
                var segments = settings.horizontalSegments;
                outerRadius = settings.OuterDiameters * 0.5f;
                start       = math.radians(settings.startAngle);
                step        = math.radians(settings.totalAngle / segments);

                // the most an edge faces along x and along z, going all the way round
                float low = -1, high = 1;
                if (step > math.radians(2.0f))
                {
                    low  = 1;
                    high = -1;
                    var count = (int)math.ceil((2 * math.PI / step) - 0.001f);
                    for (int i = 0; i < count; i++)
                    {
                        var facing = math.cos(2 * (start + (i + 0.5f) * step));
                        low  = math.min(low,  facing);
                        high = math.max(high, facing);
                    }
                }
                center = (low + high) * 0.5f;
                gain   = math.min(kMaxGain, 2 / math.max(high - low, 0.001f));

                var part = math.saturate(1 - (2 * settings.TubeWidths / settings.OuterDiameters));
                hole = part * part;
                var most = math.cmax(part);
                if (most - math.cmin(part) < 1e-5f || HasRoom(segments, most))
                    return;

                // a hole too narrow for its length would have edges that cross: it's made as narrow as it can be
                var narrow = part.x < part.y ? new bool2(true, false) : new bool2(false, true);
                float tooNarrow = math.cmin(part), wide = most;
                for (int i = 0; i < 12; i++)
                {
                    var middle = (tooNarrow + wide) * 0.5f;
                    hole = math.select(hole, middle * middle, narrow);
                    if (HasRoom(segments, most)) wide      = middle;
                    else                         tooNarrow = middle;
                }
                hole = math.select(hole, wide * wide, narrow);
            }

            // how far an edge of the hole is from the middle, as a part of how far the outside's is
            float Part(int edge)
            {
                var facing = math.cos(2 * (start + (edge + 0.5f) * step));
                return math.sqrt(math.lerp(hole.y, hole.x, math.saturate(0.5f + 0.5f * gain * (facing - center))));
            }

            // whether every edge of the hole is long enough, or near as long as in a hole shaped like the outside
            bool HasRoom(int segments, float most)
            {
                math.sincos(step, out var sinStep, out var cosStep);
                var toEdge   = math.cos(step * 0.5f);
                var previous = Part(-1);
                var current  = Part(0);
                for (int i = 0; i < segments; i++)
                {
                    var next = Part(i + 1);
                    math.sincos(start + (i + 0.5f) * step, out var sin, out var cos);
                    var stretch = math.length(outerRadius * new float2(sin, cos));
                    var length  = toEdge * (previous + next - 2 * cosStep * current) / sinStep * stretch;
                    var similar = 2 * math.sin(step * 0.5f) * most * stretch;
                    if (length < math.min(kMinInnerEdge, similar * 0.25f))
                        return false;
                    previous = current;
                    current  = next;
                }
                return true;
            }

            // at 0 along -x, turning as Quaternion.AngleAxis does around y
            public float2 Outer(int corner)
            {
                math.sincos(start + corner * step, out var sin, out var cos);
                return outerRadius * new float2(-cos, sin);
            }

            // where the two edges that meet there cross
            public float2 Inner(int corner)
            {
                math.sincos(start + corner * step, out var sin, out var cos);
                var before  = Part(corner - 1);
                var after   = Part(corner);
                var outward = (before + after) * 0.5f;
                var along   = (after - before) * 0.5f / math.tan(step * 0.5f);
                return outerRadius * (outward * new float2(-cos, sin) + along * new float2(sin, cos));
            }
        }

        // The corners of the tube cut through, x: from -1 at the hole to 1 at the outside, y: the height from its middle
        static void TorusTubeCorners(in ChiselTorus settings, NativeArray<float2> corners)
        {
            var sides       = corners.Length;
            var angleOffset = math.radians((((sides & 1) == 1) ? 0.0f : ((360.0f / sides) * 0.5f)) + settings.tubeRotation);
            var radius      = new float2(1, settings.tubeHeight * 0.5f);
            var min = new float2(float.PositiveInfinity);
            var max = new float2(float.NegativeInfinity);
            for (int i = 0; i < sides; i++)
            {
                math.sincos(angleOffset + (i * math.radians(360.0f / sides)), out var sin, out var cos);
                corners[i] = new float2(-sin, cos) * radius;
                min = math.min(min, corners[i]);
                max = math.max(max, corners[i]);
            }
            if (!settings.fitCircle)
                return;
            var center = (max + min) * 0.5f;
            var scale  = radius / ((max - min) * 0.5f);
            for (int i = 0; i < sides; i++)
                corners[i] = (corners[i] - center) * scale;
        }

        // around offsetY: the tube's corners at each place where a segment starts, and where the last one ends
        public static NativeArray<float3> GenerateTorusVertices(in ChiselTorus settings, Allocator allocator = Allocator.Temp)
        {
            var sides = settings.verticalSegments;
            NativeArray<float2> tube;
            using var _tube = tube = new NativeArray<float2>(sides, Allocator.Temp);
            TorusTubeCorners(in settings, tube);

            var ring     = new TorusRing(in settings);
            var vertices = new NativeArray<float3>(sides * (settings.horizontalSegments + 1), allocator);
            for (int h = 0, v = 0; h <= settings.horizontalSegments; h++)
            {
                var inner = ring.Inner(h);
                var outer = ring.Outer(h);
                for (int i = 0; i < sides; i++, v++)
                {
                    var flat = math.lerp(inner, outer, (tube[i].x + 1) * 0.5f);
                    vertices[v] = new float3(flat.x, tube[i].y + settings.offsetY, flat.y);
                }
            }
            return vertices;
        }

        public static bool GenerateTorus(NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, 
                                                in NativeArray<float3> vertices, in ChiselTorus settings,
                                                in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                Allocator allocator = Allocator.Persistent)// Indirect
		{
            var verticalSegments   = settings.verticalSegments;
            var horizontalSegments = settings.horizontalSegments;
            var smoothingGroup     = settings.smoothingGroup;

            NativeArray<float2> sideV;
            using var _sideV = sideV = new NativeArray<float2>(verticalSegments, Allocator.Temp);
            MapTorusTube(in settings, sideV);
            var ring = new TorusRing(in settings);

            NativeArray<int> segmentIndices;
			using var _segmentIndices = segmentIndices = new NativeArray<int>(2 + verticalSegments, Allocator.Temp);

            segmentIndices[0] = 0;
            segmentIndices[1] = 1;

            for (int v = 0; v < verticalSegments; v++)
                segmentIndices[v + 2] = 2;

            for (int n1 = 1, n0 = 0; n1 < horizontalSegments + 1; n0 = n1, n1++)
            {

                brushMeshes[n0] = BlobAssetReference<BrushMeshBlob>.Null;

				using var builder = new BlobBuilder(Allocator.Temp);
				ref var root = ref builder.ConstructRoot<BrushMeshBlob>();

				var localVertices = builder.Allocate(ref root.localVertices, verticalSegments * 2);
				for (int v = 0; v < verticalSegments; v++)
				{
					localVertices[v] = vertices[(n0 * verticalSegments) + v];
					localVertices[v + verticalSegments] = vertices[(n1 * verticalSegments) + v];
				}

				var arrays = CreateExtrudedSubMesh(verticalSegments, segmentIndices, segmentIndices.Length, 0, 1, localVertices, in surfaceDefinitionBlob, in builder, ref root);
				var polygons = arrays.polygons;
				var halfEdges = arrays.halfEdges;
				// the segment's ends are where the torus starts and ends; round the tube, a face is on its top or bottom, or
				// on its outside or inside, by the way it faces
				for (int p = 0; p < polygons.Length; p++)
				{
					int index;
					if (p < 2)
						index = p;
					else
					{
						var normal  = CalculatePlane(in polygons[p], in halfEdges, in localVertices).xyz;
						var center  = PolygonCenter(in polygons[p], in halfEdges, in localVertices);
						var outward = math.dot(normal.xz, math.normalizesafe(center.xz));
						if (math.abs(normal.y) > math.abs(outward))
							index = normal.y > 0 ? 2 : 3;
						else
							index = outward > 0 ? 4 : 5;
					}
					SetSurface(ref polygons[p], index, ref surfaceDefinitionBlob.Value);
				}
				// the tube, not the segment's ends
				if (smoothingGroup != 0)
				{
					for (int p = 2; p < polygons.Length; p++)
						polygons[p].surface.details.smoothingGroup = smoothingGroup;
				}

				if (!Validate(in localVertices, in halfEdges, in polygons, logErrors: true))
					return false;

				var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
				root.localPlaneCount = polygons.Length;
				var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
				CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
				var halfEdgeUVs = builder.Allocate(ref root.halfEdgeUVs, halfEdges.Length);
				MapTorusSegment(in settings, in ring, n0, sideV, polygons, in halfEdges, in localVertices, in localPlanes, halfEdgeUVs);
				UpdateHalfEdgePolygonIndices(halfEdgePolygonIndices, in polygons);
				root.localBounds = CalculateBounds(in localVertices);
				brushMeshes[n0] = builder.CreateBlobAssetReference<BrushMeshBlob>(allocator); // Allocator.Persistent / Confirmed to dispose
			}
            return true;
        }

        // The place on the torus's map of both ends of each side of its tube (from its vertex to the next): the distance
        // round the tube, upwards from the middle of its outside, cut on its inside. A tube that isn't as wide along z
        // as along x has the average of the two there.
        static void MapTorusTube(in ChiselTorus settings, NativeArray<float2> sideV)
        {
            var sides = sideV.Length;
            NativeArray<float2> tube;
            using var _tube = tube = new NativeArray<float2>(sides, Allocator.Temp);
            TorusTubeCorners(in settings, tube);
            var width = math.csum(settings.TubeWidths) * 0.25f;

            var total = 0.0f;
            var outside = 0.0f; var outsideX = float.NegativeInfinity;
            for (int i = 0; i < sides; i++)
            {
                var from   = tube[i];
                var to     = tube[(i + 1) % sides];
                var length = math.length((to - from) * new float2(width, 1));
                // going up through the middle height is on the outside
                if (from.y <= 0 && to.y > 0)
                {
                    var t = -from.y / (to.y - from.y);
                    var x = math.lerp(from.x, to.x, t);
                    if (x > outsideX)
                    {
                        outsideX = x;
                        outside  = total + (length * t);
                    }
                }
                sideV[i] = new float2(total, total + length);
                total += length;
            }
            for (int i = 0; i < sides; i++)
            {
                var side = sideV[i] - outside;
                // each side is as a whole on one side of the cut; one right across from the outside goes with those above,
                // whatever way its middle is rounded
                var center = (side.x + side.y) * 0.5f;
                if (center > total * 0.501f)
                    side -= total;
                else if (center < total * -0.499f)
                    side += total;
                sideV[i] = side;
            }
        }

        // The distance along the ellipse through the middle of the tube, from where the angle is 0: the same at an angle
        // wherever the torus starts and ends
        static float TorusRingDistance(float radians, float radiusX, float radiusZ)
        {
            if (radiusX == radiusZ)
                return radians * radiusX;
            const int   kSteps   = 32; // even, for each quarter
            const float kQuarter = math.PI * 0.5f;

            static float Along(float to, float radiusX, float radiusZ)
            {
                var step = to / kSteps;
                var sum  = 0.0f;
                for (int i = 0; i <= kSteps; i++)
                {
                    math.sincos(i * step, out var sin, out var cos);
                    var weight = (i == 0 || i == kSteps) ? 1 : ((i & 1) == 1 ? 4 : 2);
                    sum += weight * math.length(new float2(sin * radiusX, cos * radiusZ));
                }
                return sum * step / 3;
            }

            // every quarter is as long, and every other one is the first one backwards
            var quarter       = (int)math.floor(radians / kQuarter);
            var rest          = radians - (quarter * kQuarter);
            var quarterLength = Along(kQuarter, radiusX, radiusZ);
            return (quarter & 1) == 0 ? (quarter * quarterLength) + Along(rest, radiusX, radiusZ)
                                      : ((quarter + 1) * quarterLength) - Along(kQuarter - rest, radiusX, radiusZ);
        }

        // The uvs of a segment as a part of one map of the torus, in units: u along the ring, at the middle of the tube, and v
        // round the tube (MapTorusTube). Its two ends are flat, from the middle of the tube.
        static void MapTorusSegment(in ChiselTorus settings, in TorusRing ring, int segment, NativeArray<float2> sideV,
                                    BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                    in BlobBuilderArray<float3> localVertices, in BlobBuilderArray<float4> localPlanes, BlobBuilderArray<float2> halfEdgeUVs)
        {
            var sides   = sideV.Length;
            var radius  = (settings.OuterDiameters - settings.TubeWidths) * 0.5f;
            var radiansPerSegment = math.radians(settings.totalAngle / settings.horizontalSegments);
            var startRadians      = math.radians(settings.startAngle);
            var fromRadians       = (segment * radiansPerSegment) + startRadians;
            var toRadians         = ((segment + 1) * radiansPerSegment) + startRadians;
            // against the angle, so the texture isn't mirrored seen from outside
            var fromU = -TorusRingDistance(fromRadians, radius.x, radius.y);
            var toU   = -TorusRingDistance(toRadians,   radius.x, radius.y);

            for (int p = 0; p < polygons.Length; p++)
            {
                ref var polygon = ref polygons[p];
                var lastEdge = polygon.firstEdge + polygon.edgeCount;
                if (p < 2)
                {
                    // both ends are upright; which of the two it is shows in the way it faces
                    var normal = localPlanes[p].xyz;
                    var right  = math.normalizesafe(new float2(-normal.z, normal.x));
                    var corner = halfEdges[polygon.firstEdge].vertexIndex < sides ? segment : segment + 1;
                    var middle = (ring.Inner(corner) + ring.Outer(corner)) * 0.5f;
                    for (int e = polygon.firstEdge; e < lastEdge; e++)
                    {
                        var vertex = localVertices[halfEdges[e].vertexIndex];
                        halfEdgeUVs[e] = new float2(math.dot(vertex.xz - middle, right), vertex.y - settings.offsetY);
                    }
                } else
                {
                    // the side of the tube it is on goes from one of its vertices to the next
                    int low = sides, high = 0;
                    for (int e = polygon.firstEdge; e < lastEdge; e++)
                    {
                        var index = halfEdges[e].vertexIndex % sides;
                        low  = math.min(low, index);
                        high = math.max(high, index);
                    }
                    var side = (high - low) == 1 ? low : high;
                    for (int e = polygon.firstEdge; e < lastEdge; e++)
                    {
                        var vertexIndex = halfEdges[e].vertexIndex;
                        var index       = vertexIndex % sides;
                        // without a hole the segment's two ends meet at the middle of the torus, between both
                        var meets = math.lengthsq(localVertices[index] - localVertices[index + sides]) < 0.0001f;
                        var u     = meets ? (fromU + toU) * 0.5f : (vertexIndex < sides ? fromU : toU);
                        halfEdgeUVs[e] = new float2(u, index == side ? sideV[side].x : sideV[side].y);
                    }
                }
                ApplyCornerMap(ref polygon, in halfEdges, in localVertices, localPlanes[p], halfEdgeUVs);
            }
        }

        public static bool GenerateTorusVertices(ChiselTorusDefinition definition, ref float3[] vertices)
        {
            using var generated = GenerateTorusVertices(in definition.settings, Allocator.Temp);
            if (vertices == null || vertices.Length != generated.Length)
                vertices = new float3[generated.Length];
            generated.CopyTo(vertices);
            return true;
        }
    }
}
