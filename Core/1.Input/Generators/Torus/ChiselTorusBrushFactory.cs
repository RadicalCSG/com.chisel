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
        // there, chosen so the hole is as wide and as deep as it's set to.
        // With straight sides its quarters are moved apart by them, along its outline (RingOutline). Its pieces are cut
        // from that outline between where it starts and where it ends: one for each straight side, and its round part in
        // segments as long as a full ring's, counted from where it starts
        internal struct TorusRing : System.IDisposable
        {
            // an edge of the hole the extrusion would take for a corner, with some room
            const float kMinInnerEdge = 0.015f;
            // how much more the edges can differ than the hole's width and depth do, so few segments still reach both
            const float kMaxGain      = 1.5f;
            // of a segment: a corner between segments this near where it starts or ends, or a straight side, is left out
            const float kMinSegment   = 0.25f;

            readonly float2 outerRadius;
            readonly float  step;
            readonly bool   closed;
            // how far from the middle the hole's edges are along x and along z, as a part of how far the outside's are, squared
            float2 hole;
            readonly float  center, gain;
            // the angles, in radians, of the round ring's corners from where it starts to where it ends: one for both ends of
            // a straight side
            NativeList<float> corners;

            // the ends of its pieces, from where it starts to where it ends; going all the way round, the last is the first
            public NativeList<float2> outer, inner;
            // the distance along the middle of the tube, against the angle, for the texture
            public NativeList<float>  along;

            public readonly int Pieces => outer.Length - 1;

            // its outline seen from above, x along -x: as its angles turn, as Quaternion.AngleAxis does around y
            public static RingOutline Outline(in ChiselTorus settings)
            {
                return new RingOutline(settings.OuterDiameters * 0.5f, new float2(settings.straightLengthX, settings.straightLengthZ));
            }

            // in positions: ends this near each other are at the same place
            const float kSamePlace = 1e-5f;

            // Where it starts and where it ends on its outline, at the places they are, it ending after it starts and less
            // than a turn on, and at least the least it is built going round. Ending where it starts, it goes all the way
            // round, a turn on
            public static void Ends(in ChiselTorus settings, out float from, out float to, out bool closed)
            {
                var outline = Outline(in settings);
                from   = outline.Place(settings.start);
                to     = outline.Place(settings.end);
                closed = math.abs(RingOutline.Turned(from, to)) < kSamePlace;
                if (closed)
                    to = from + RingOutline.kTurn;
                else
                {
                    if (to < from)
                        to += RingOutline.kTurn;
                    to = math.max(to, from + ChiselTorus.kMinLength);
                }
            }

            // whether it goes all the way round without a gap
            public static bool IsClosed(in ChiselTorus settings)
            {
                Ends(in settings, out _, out _, out var closed);
                return closed;
            }

            // the number of brushes, without working out where they are
            public static int CountPieces(in ChiselTorus settings)
            {
                using var places = new NativeList<float>(settings.horizontalSegments + 12, Allocator.Temp);
                FindPlaces(in settings, places);
                return places.Length - 1;
            }

            // The ends of its pieces on its outline, in order: where it starts and ends, both ends of each straight side in
            // between, and where the segments of its round part meet, unless that is too near one of the others
            static void FindPlaces(in ChiselTorus settings, NativeList<float> places)
            {
                var outline = Outline(in settings);
                Ends(in settings, out var from, out var to, out _);
                places.Clear();
                places.Add(from);
                for (var k = math.floor(from * 0.5f); 2 * k < to; k++)
                {
                    if (outline.SideLength((int)k) <= 0)
                        continue;
                    if (2 * k > from)
                        places.Add(2 * k);
                    if (2 * k + 1 > from && 2 * k + 1 < to)
                        places.Add(2 * k + 1);
                }

                var step     = 360.0f / settings.horizontalSegments;
                var minimum  = step * kMinSegment;
                var start    = RingOutline.Angle(from);
                var end      = RingOutline.Angle(to);
                for (var i = 1; start + i * step < end - minimum; i++)
                {
                    var angle   = start + i * step;
                    var quarter = math.round(angle / 90);
                    if (math.abs(angle - quarter * 90) < minimum && outline.SideLength((int)quarter) > 0)
                        continue;
                    places.Add(outline.Position(angle, 0));
                }
                places.Add(to);
                places.Sort();
            }

            public TorusRing(in ChiselTorus settings, Allocator allocator)
            {
                var segments = settings.horizontalSegments;
                outerRadius = settings.OuterDiameters * 0.5f;
                step        = math.radians(360.0f / segments);
                Ends(in settings, out _, out _, out closed);

                using var places = new NativeList<float>(segments + 12, Allocator.Temp);
                FindPlaces(in settings, places);
                corners = new NativeList<float>(places.Length, Allocator.Temp);
                for (int i = 0; i < places.Length; i++)
                {
                    var angle = math.radians(RingOutline.Angle(places[i]));
                    if (corners.Length == 0 || corners[corners.Length - 1] != angle)
                        corners.Add(angle);
                }

                // the most an edge faces along x and along z, going all the way round
                float low = -1, high = 1;
                if (step > math.radians(2.0f))
                {
                    low  = 1;
                    high = -1;
                    for (int i = 0; i < segments; i++)
                    {
                        var facing = math.cos(2 * (corners[0] + (i + 0.5f) * step));
                        low  = math.min(low,  facing);
                        high = math.max(high, facing);
                    }
                }
                center = (low + high) * 0.5f;
                gain   = math.min(kMaxGain, 2 / math.max(high - low, 0.001f));

                hole  = default;
                outer = new NativeList<float2>(places.Length, allocator);
                inner = new NativeList<float2>(places.Length, allocator);
                along = new NativeList<float>(places.Length, allocator);
                FitHole(in settings);
                AddPieceEnds(in settings, places);
            }

            public void Dispose()
            {
                if (corners.IsCreated) corners.Dispose();
                if (outer.IsCreated)   outer.Dispose();
                if (inner.IsCreated)   inner.Dispose();
                if (along.IsCreated)   along.Dispose();
            }

            void FitHole(in ChiselTorus settings)
            {
                var part = math.saturate(1 - (2 * settings.TubeWidths / settings.OuterDiameters));
                hole = part * part;
                var most = math.cmax(part);
                if (most - math.cmin(part) < 1e-5f || HasRoom(most))
                    return;

                // a hole too narrow for its length would have edges that cross: it's made as narrow as it can be
                var narrow = part.x < part.y ? new bool2(true, false) : new bool2(false, true);
                float tooNarrow = math.cmin(part), wide = most;
                for (int i = 0; i < 12; i++)
                {
                    var middle = (tooNarrow + wide) * 0.5f;
                    hole = math.select(hole, middle * middle, narrow);
                    if (HasRoom(most)) wide      = middle;
                    else               tooNarrow = middle;
                }
                hole = math.select(hole, wide * wide, narrow);
            }

            // at 0 along -x, turning as Quaternion.AngleAxis does around y
            static float2 Facing(float angle)
            {
                math.sincos(angle, out var sin, out var cos);
                return new float2(-cos, sin);
            }

            // The angle in the middle of an edge of the round ring, and half the angle it goes round. Before its first edge
            // and after its last, the one around the ring; for a torus that isn't a full ring, the edge at its end mirrored,
            // so the hole's corner there is straight in from the outside's, and its end is cut straight across
            readonly void Edge(int edge, out float middle, out float half)
            {
                var last = corners.Length - 1;
                float from, to;
                if (last == 0)
                {
                    // all of it on one straight side: around its one corner a segment either way, so it's cut straight
                    // across at both ends
                    from = corners[0] - (edge < 0 ? step : 0);
                    to   = corners[0] + (edge < 0 ? 0 : step);
                } else if (edge < 0)
                {
                    from = closed ? corners[last - 1] - 2 * math.PI : 2 * corners[0] - corners[1];
                    to   = closed ? corners[last]     - 2 * math.PI : corners[0];
                } else if (edge >= last)
                {
                    from = closed ? corners[0] + 2 * math.PI : corners[last];
                    to   = closed ? corners[1] + 2 * math.PI : 2 * corners[last] - corners[last - 1];
                } else
                {
                    from = corners[edge];
                    to   = corners[edge + 1];
                }
                middle = (from + to) * 0.5f;
                half   = (to - from) * 0.5f;
            }

            // how far an edge of the hole is from the middle, as a part of how far the outside's is
            readonly float Part(float middle)
            {
                var facing = math.cos(2 * middle);
                return math.sqrt(math.lerp(hole.y, hole.x, math.saturate(0.5f + 0.5f * gain * (facing - center))));
            }

            // where the two edges of the hole that meet at a corner of the round ring cross, on a circle with a radius of 1
            readonly float2 InnerOnCircle(int corner)
            {
                Edge(corner - 1, out var middleBefore, out var halfBefore);
                Edge(corner,     out var middleAfter,  out var halfAfter);
                // each edge is as far from the middle as its part of the way to the outside's edge
                var before = Part(middleBefore) * math.cos(halfBefore);
                var after  = Part(middleAfter)  * math.cos(halfAfter);
                math.sincos(halfBefore, out var sinBefore, out var cosBefore);
                math.sincos(halfAfter,  out var sinAfter,  out var cosAfter);
                var crossing = math.sin(halfBefore + halfAfter);
                var outward  = ((before * sinAfter) + (after * sinBefore)) / crossing;
                var sideways = ((after * cosBefore) - (before * cosAfter)) / crossing;
                math.sincos(corners[corner], out var sin, out var cos);
                return (outward * new float2(-cos, sin)) + (sideways * new float2(sin, cos));
            }

            // whether every edge of the hole is long enough, or near as long as in a hole shaped like the outside
            readonly bool HasRoom(float most)
            {
                var previous = InnerOnCircle(0);
                for (int i = 0; i < corners.Length - 1; i++)
                {
                    var next = InnerOnCircle(i + 1);
                    Edge(i, out var middle, out var half);
                    math.sincos(middle, out var sin, out var cos);
                    var direction = new float2(sin, cos);
                    var stretch   = math.length(outerRadius * direction);
                    var length    = math.dot(next - previous, direction) * stretch;
                    var similar   = 2 * math.sin(half) * most * stretch;
                    if (length < math.min(kMinInnerEdge, similar * 0.25f))
                        return false;
                    previous = next;
                }
                return true;
            }

            // Each piece end: its corner of the round ring, moved out as its place on the outline is. Going all the way
            // round, the last is the first
            void AddPieceEnds(in ChiselTorus settings, NativeList<float> places)
            {
                var outline = Outline(in settings);
                var middle  = (settings.OuterDiameters - settings.TubeWidths) * 0.5f;
                var corner  = 0;
                for (int i = 0; i < places.Length; i++)
                {
                    var angle = math.radians(RingOutline.Angle(places[i]));
                    while (corners[corner] != angle)
                        corner++;
                    // the outline's x is along -x
                    var offset = outline.Offset(places[i]) * new float2(-1, 1);
                    outer.Add(outerRadius * Facing(angle) + offset);
                    inner.Add(outerRadius * InnerOnCircle(corner) + offset);
                    along.Add(-(TorusRingDistance(angle, middle.x, middle.y) + outline.StraightBefore(places[i])));
                }
                if (closed)
                {
                    outer[outer.Length - 1] = outer[0];
                    inner[inner.Length - 1] = inner[0];
                }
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

        // around offsetY: the tube's corners at each place where a piece starts, and where the last one ends
        public static NativeArray<float3> GenerateTorusVertices(in ChiselTorus settings, Allocator allocator = Allocator.Temp)
        {
            using var ring = new TorusRing(in settings, Allocator.Temp);
            return GenerateTorusVertices(in settings, in ring, allocator);
        }

        static NativeArray<float3> GenerateTorusVertices(in ChiselTorus settings, in TorusRing ring, Allocator allocator)
        {
            var sides = settings.verticalSegments;
            NativeArray<float2> tube;
            using var _tube = tube = new NativeArray<float2>(sides, Allocator.Temp);
            TorusTubeCorners(in settings, tube);

            var vertices = new NativeArray<float3>(sides * (ring.Pieces + 1), allocator);
            for (int h = 0, v = 0; h <= ring.Pieces; h++)
            {
                var inner = ring.inner[h];
                var outer = ring.outer[h];
                for (int i = 0; i < sides; i++, v++)
                {
                    var flat = math.lerp(inner, outer, (tube[i].x + 1) * 0.5f);
                    vertices[v] = new float3(flat.x, tube[i].y + settings.offsetY, flat.y);
                }
            }
            return vertices;
        }

        // a brush for each segment and each straight piece
        public static bool GenerateTorus(NativeList<BlobAssetReference<BrushMeshBlob>> brushMeshes, in ChiselTorus settings,
                                                in BlobAssetReference<InternalChiselSurfaceArray> surfaceDefinitionBlob,
                                                Allocator allocator = Allocator.Persistent)// Indirect
		{
            var verticalSegments   = settings.verticalSegments;

            using var ring     = new TorusRing(in settings, Allocator.Temp);
            using var vertices = GenerateTorusVertices(in settings, in ring, Allocator.Temp);
            var pieces = ring.Pieces;
            if (brushMeshes.Length != pieces)
                return false;
            var sideSurfaces = settings.SideSurfaceCountOf(pieces);
            if (surfaceDefinitionBlob.Value.surfaces.Length < ChiselTorus.kCapSurfaces + sideSurfaces)
                return false;

            NativeArray<float2> sideV;
            using var _sideV = sideV = new NativeArray<float2>(verticalSegments, Allocator.Temp);
            MapTorusTube(in settings, sideV);

            NativeArray<int> segmentIndices;
			using var _segmentIndices = segmentIndices = new NativeArray<int>(2 + verticalSegments, Allocator.Temp);

            segmentIndices[0] = 0;
            segmentIndices[1] = 1;

            for (int v = 0; v < verticalSegments; v++)
                segmentIndices[v + 2] = 2;

            for (int n1 = 1, n0 = 0; n1 < pieces + 1; n0 = n1, n1++)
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
				// the segment's ends are where the torus starts and ends; round the tube (after the ends, in order round it), a
				// face's surface is by the material layout
				for (int p = 0; p < polygons.Length; p++)
				{
					var index = p < ChiselTorus.kCapSurfaces ? p : settings.SideSurface(n0, p - ChiselTorus.kCapSurfaces);
					SetSurface(ref polygons[p], index, ref surfaceDefinitionBlob.Value);
				}

				if (!Validate(in localVertices, in halfEdges, in polygons, logErrors: true))
					return false;

				var localPlanes = builder.Allocate(ref root.localPlanes, polygons.Length);
				root.localPlaneCount = polygons.Length;
				var halfEdgePolygonIndices = builder.Allocate(ref root.halfEdgePolygonIndices, halfEdges.Length);
				CalculatePlanes(localPlanes, in polygons, in halfEdges, in localVertices);
				var straightenings = builder.Allocate(ref root.straightenings, polygons.Length);
				MapTorusSegment(in settings, in ring, n0, sideV, polygons, in halfEdges, in localVertices, in localPlanes, straightenings);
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

        // A piece as a part of one map of the torus, in units: u along the ring, at the middle of the tube, and v round the
        // tube (MapTorusTube). It's shorter inside the ring than outside, so its sides narrow: straightened, they have the
        // same u all the way round the tube. Its two ends are flat, from the middle of the tube.
        static void MapTorusSegment(in ChiselTorus settings, in TorusRing ring, int segment, NativeArray<float2> sideV,
                                    BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                    in BlobBuilderArray<float3> localVertices, in BlobBuilderArray<float4> localPlanes,
                                    BlobBuilderArray<FaceStraightening> straightenings)
        {
            var sides = sideV.Length;
            // against the angle, so the texture isn't mirrored seen from outside
            var fromU = ring.along[segment];
            var toU   = ring.along[segment + 1];
            var most  = 0;
            for (int p = 0; p < polygons.Length; p++)
                most = math.max(most, polygons[p].edgeCount);
            System.Span<float2> map = stackalloc float2[most];

            for (int p = 0; p < polygons.Length; p++)
            {
                ref var polygon = ref polygons[p];
                var count = polygon.edgeCount;
                straightenings[p] = default;
                if (p < 2)
                {
                    // both ends are upright; which of the two it is shows in the way it faces
                    var normal = localPlanes[p].xyz;
                    var right  = math.normalizesafe(new float2(-normal.z, normal.x));
                    var corner = halfEdges[polygon.firstEdge].vertexIndex < sides ? segment : segment + 1;
                    var middle = (ring.inner[corner] + ring.outer[corner]) * 0.5f;
                    for (int e = 0; e < count; e++)
                    {
                        var vertex = localVertices[halfEdges[polygon.firstEdge + e].vertexIndex];
                        map[e] = new float2(math.dot(vertex.xz - middle, right), vertex.y - settings.offsetY);
                    }
                } else
                {
                    // the side of the tube it is on goes from one of its vertices to the next
                    int low = sides, high = 0;
                    for (int e = 0; e < count; e++)
                    {
                        var index = halfEdges[polygon.firstEdge + e].vertexIndex % sides;
                        low  = math.min(low, index);
                        high = math.max(high, index);
                    }
                    var side = (high - low) == 1 ? low : high;
                    var next = (side + 1) % sides;
                    if ((polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) == 0)
                        straightenings[p] = FaceStraightening.Between(localVertices[side], localVertices[side + sides], localVertices[next], localVertices[next + sides]);
                    for (int e = 0; e < count; e++)
                    {
                        var vertexIndex = halfEdges[polygon.firstEdge + e].vertexIndex;
                        var index       = vertexIndex % sides;
                        // without a hole the segment's two ends meet at the middle of the torus, between both
                        var meets = math.lengthsq(localVertices[index] - localVertices[index + sides]) < 0.0001f;
                        var u     = meets ? (fromU + toU) * 0.5f : (vertexIndex < sides ? fromU : toU);
                        map[e] = new float2(u, index == side ? sideV[side].x : sideV[side].y);
                    }
                }
                MapFaceThrough(ref polygon, in halfEdges, in localVertices, localPlanes[p], map.Slice(0, count), straightenings[p]);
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
