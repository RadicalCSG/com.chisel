using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    public sealed partial class BrushMeshFactory
    {
        /// <summary>
        /// The sides of an extruded shape as one strip along its path, for their texture. A point of a side is
        /// where it is along the shape's outline (u, its length there, as wide as the path makes the shape, moved as its sides
        /// slide along themselves) and along the path (v, the length it has gone itself: the inside of a bend less than its
        /// outside). u goes round each loop of the outline from the side of the curve's first corner, the way that has the
        /// texture read as the surfaces' own mapping does (not mirrored). Each is linear along a side and on every flat face
        /// of one, so a face's one mapping gives all its corners their uvs and faces that meet agree.
        /// </summary>
        internal struct SideMap : System.IDisposable
        {
            // for each corner of the shape's pieces, the place round the outline of the side from it (-1 for a cut)
            UnsafeList<int>         placeOf;
            // for each place round the outline, loop after loop: the side's corners, the outline's direction at them, the
            // first place of its loop, how many it has and which loop it is, ...
            UnsafeList<float2>      starts, ends;
            UnsafeList<int3>        loopOf;
            // ... and for each matrix of the path, the length of the outline before it in its loop there, and v at its
            // first corner; for each loop at each matrix, how far u is moved round it
            UnsafeList<float>       before;
            UnsafeList<float>       cornerV;
            UnsafeList<float>       slid;
            int                     loopCount;
            UnsafeList<float4x4>    matrices;
            // u along the outline (1) or against it (-1)
            float                   direction;

            public readonly bool IsCreated => placeOf.IsCreated;
            readonly int Places => starts.Length;

            const int kOnSideIterations = 8;
            // how far a point may be from a side and be on it
            const float kOnSideDistance = 1e-5f;

            public static SideMap Create(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices,
                                         in BlobAssetReference<ChiselCurve2DBlob> curve, Allocator allocator)
            {
                var count = vertices.Length;
                var map = new SideMap
                {
                    placeOf       = new UnsafeList<int>(count, allocator),
                    starts        = new UnsafeList<float2>(count, allocator),
                    ends          = new UnsafeList<float2>(count, allocator),
                    loopOf        = new UnsafeList<int3>(count, allocator),
                    before        = new UnsafeList<float>(count * matrices.Length, allocator),
                    cornerV       = new UnsafeList<float>(count * matrices.Length, allocator),
                    slid          = new UnsafeList<float>(matrices.Length, allocator),
                    matrices      = matrices,
                    direction     = 1
                };
                map.placeOf.Resize(count, NativeArrayOptions.UninitializedMemory);
                for (int i = 0; i < count; i++)
                    map.placeOf[i] = -1;
                if (matrices.Length < 2)
                    return map;

                // each corner's next in its piece, and the side that starts where a side ends
                NativeArray<int> next; NativeArray<bool> visited;
                using var _next      = next    = new NativeArray<int>(count, Allocator.Temp);
                using var _visited   = visited = new NativeArray<bool>(count, Allocator.Temp);
                using var startingAt = new NativeHashMap<int2, int>(count, Allocator.Temp);
                for (int p = 0; p < segments.Length; p++)
                {
                    var start = p == 0 ? 0 : segments[p - 1];
                    for (int i = start; i < segments[p]; i++)
                    {
                        next[i] = i + 1 < segments[p] ? i + 1 : start;
                        if (!vertices[i].cut)
                            startingAt.TryAdd(math.asint(vertices[i].position), i);
                    }
                }

                using var loop   = new NativeList<int>(count, Allocator.Temp);
                using var loops  = new NativeList<int2>(4, Allocator.Temp);
                for (int i = 0; i < count; i++)
                {
                    if (vertices[i].cut || visited[i])
                        continue;
                    loop.Clear();
                    var side = i;
                    while (!visited[side])
                    {
                        visited[side] = true;
                        loop.Add(side);
                        if (!startingAt.TryGetValue(math.asint(vertices[next[side]].position), out side))
                            break;
                    }
                    // from where a side meets the one before it, the first corner of the curve it has a part of: partway a
                    // curved side it would show where the texture starts. Which part of a side is nearest its first corner
                    // doesn't say where that is, as an outline that goes round clockwise, or a mirror image of one that
                    // doesn't, has its sides the other way round here
                    var first = -1;
                    for (int l = 0; l < loop.Length; l++)
                    {
                        var before = loop[l == 0 ? loop.Length - 1 : l - 1];
                        if (vertices[before].segmentIndex != vertices[loop[l]].segmentIndex &&
                            (first < 0 || StartsEarlier(in vertices, in curve, loop[l], loop[first])))
                            first = l;
                    }
                    // all one side
                    first = math.max(first, 0);
                    var placeStart = map.starts.Length;
                    for (int l = 0; l < loop.Length; l++)
                    {
                        var corner = loop[(first + l) % loop.Length];
                        map.placeOf[corner] = map.starts.Length;
                        map.starts.Add(vertices[corner].position);
                        map.ends.Add(vertices[next[corner]].position);
                        map.loopOf.Add(new int3(placeStart, loop.Length, loops.Length));
                    }
                    loops.Add(new int2(placeStart, loop.Length));
                }

                map.before.Resize(map.Places * matrices.Length, NativeArrayOptions.UninitializedMemory);
                for (int r = 0; r < matrices.Length; r++)
                {
                    foreach (var range in loops)
                    {
                        var length = 0.0f;
                        for (int place = range.x; place < range.x + range.y; place++)
                        {
                            map.before[r * map.Places + place] = length;
                            length += map.Width(r, place);
                        }
                    }
                }

                var travel = float3.zero;
                for (int r = 1; r < matrices.Length && math.all(travel == 0); r++)
                    travel = matrices[r].c3.xyz - matrices[r - 1].c3.xyz;
                // the shape's pieces go counterclockwise: seen from outside, along them the texture would be mirrored when
                // the shape's axes and the way the path goes are right handed
                var handed = math.dot(math.cross(matrices[0].c0.xyz, matrices[0].c1.xyz), travel);
                map.direction = handed > 0 ? -1 : 1;

                // u keeps the outline's length round the loop, moved each step by how far the sides slide along themselves on
                // average (past how far the outline before them grows), so a twist or a change of scale doesn't shear it.
                // v at a corner of the outline grows each step by how far the corner goes: as the step's turn moves it (its
                // own length along the path, going back past the line the step turns round counting against it), with
                // the loop's sides as a whole on average as far as they go across themselves, and its difference from the
                // loop's v scaled with the shape. On a turn the corners go as far as they are from the line it turns round,
                // as a flat face of a side's corners are apart; along a straight step that scales the shape, a side's ends
                // are apart as much more as the shape grows: so either way a flat face has one mapping
                map.loopCount = loops.Length;
                map.slid.Resize(loops.Length * matrices.Length, NativeArrayOptions.ClearMemory);
                map.cornerV.Resize(map.Places * matrices.Length, NativeArrayOptions.ClearMemory);
                NativeArray<float> turned;
                using var _turned = turned = new NativeArray<float>(map.Places, Allocator.Temp);
                for (int r = 1; r < matrices.Length; r++)
                {
                    var forward = (handed < 0 ? -1 : 1) * (math.cross(matrices[r - 1].c0.xyz, matrices[r - 1].c1.xyz) + math.cross(matrices[r].c0.xyz, matrices[r].c1.xyz));
                    var turn    = math.mul(Unscaled(matrices[r]), math.fastinverse(Unscaled(matrices[r - 1])));
                    // from a ring scaled to nothing the outline's differences in v start again, as where the path starts
                    var previous = Scale(matrices[r - 1]);
                    var grows    = previous > 0 ? Scale(matrices[r]) / previous : 1;
                    for (int l = 0; l < loops.Length; l++)
                    {
                        var range = loops[l];
                        float length = 0, width = 0, turnedOnAverage = 0, vOnAverage = 0; var moved = float2.zero;
                        for (int place = range.x; place < range.x + range.y; place++)
                        {
                            moved += map.Moved(r, place, forward, ref length);
                            var point = map.Point(r - 1, map.starts[place]);
                            var move  = math.transform(turn, point) - point;
                            turned[place] = math.dot(move, forward) < 0 ? -math.length(move) : math.length(move);
                        }
                        for (int place = range.x; place < range.x + range.y; place++)
                        {
                            var after = range.x + (place - range.x + 1) % range.y;
                            var w    = (map.Width(r - 1, place) + map.Width(r, place)) * 0.5f;
                            width           += w;
                            turnedOnAverage += w * (turned[place] + turned[after]) * 0.5f;
                            vOnAverage      += w * (map.cornerV[(r - 1) * map.Places + place] + map.cornerV[(r - 1) * map.Places + after]) * 0.5f;
                        }
                        var acrossOnAverage = length > 0 ? moved.y / length : 0;
                        if (width > 0)
                        {
                            turnedOnAverage /= width;
                            vOnAverage      /= width;
                        }
                        map.slid[r * loops.Length + l] = map.slid[(r - 1) * loops.Length + l] + (length > 0 ? moved.x / length : 0);
                        for (int place = range.x; place < range.x + range.y; place++)
                        {
                            var v = map.cornerV[(r - 1) * map.Places + place];
                            map.cornerV[r * map.Places + place] = v + acrossOnAverage + (turned[place] - turnedOnAverage) + (grows - 1) * (v - vOnAverage);
                        }
                    }
                }
                return map;
            }

            // whether the side from corner a is earlier round the curve than the one from corner b: of an earlier part of
            // it, or of the same part nearer its start
            static bool StartsEarlier(in UnsafeList<SegmentVertex> vertices, in BlobAssetReference<ChiselCurve2DBlob> curve, int a, int b)
            {
                var segmentA = vertices[a].segmentIndex;
                var segmentB = vertices[b].segmentIndex;
                if (segmentA != segmentB)
                    return segmentA < segmentB;
                if (!curve.IsCreated || segmentA < 0 || segmentA >= curve.Value.controlPoints.Length)
                    return false;
                var start = curve.Value.controlPoints[segmentA].position;
                return math.distancesq(vertices[a].position, start) < math.distancesq(vertices[b].position, start);
            }

            // the place round the outline of the side from a corner of the shape's pieces (-1 for a cut)
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly int PlaceOf(int corner) { return placeOf[corner]; }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly float3 Point(int ring, float2 point) { return math.transform(matrices[ring], new float3(point, 0)); }

            // a matrix of the path without its scale: where it is and which way it faces
            static float4x4 Unscaled(float4x4 matrix)
            {
                var x = math.normalizesafe(matrix.c0.xyz);
                var z = math.normalizesafe(math.cross(matrix.c0.xyz, matrix.c1.xyz));
                var y = math.cross(z, x);
                return new float4x4(new float4(x, 0), new float4(y, 0), new float4(z, 0), matrix.c3);
            }

            // how much a matrix of the path scales the shape, on average over its axes (by area)
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static float Scale(float4x4 matrix) { return math.sqrt(math.length(math.cross(matrix.c0.xyz, matrix.c1.xyz))); }

            // How the side at place moves from the matrix of the path before ring to ring, times its length (added to
            // length): how far it slides along itself past how far the outline before it grows (x), and how far it goes
            // across itself, back along the path (against forward) counting against it (y); each as its corners do, and
            // its points between them
            readonly float2 Moved(int ring, int place, float3 forward, ref float length)
            {
                float3 a0 = Point(ring - 1, starts[place]), b0 = Point(ring - 1, ends[place]);
                float3 a1 = Point(ring,     starts[place]), b1 = Point(ring,     ends[place]);
                var way   = (b0 - a0) + (b1 - a1);
                var width = math.length(way) * 0.5f;
                if (!(width > 0))
                    return float2.zero;
                way /= width * 2;
                float3 moveA = a1 - a0, moveB = b1 - b0;
                var slide = (math.dot(moveA, way) + math.dot(moveB, way)) * 0.5f;
                var beforeA = before[ring * Places + place] - before[(ring - 1) * Places + place];
                var beforeB = beforeA + Width(ring, place) - Width(ring - 1, place);
                var across  = (GoesAcross(moveA, way, forward) + GoesAcross(moveB, way, forward)) * 0.5f;
                length += width;
                return width * new float2(slide - (beforeA + beforeB) * 0.5f, across);
            }

            // how far a move goes across a side going way: back along the path (against forward) counts against it
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static float GoesAcross(float3 move, float3 way, float3 forward)
            {
                var across = math.length(move - math.dot(move, way) * way);
                return math.dot(move, forward) < 0 ? -across : across;
            }

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly float3 Across(int ring, float2 way) { return matrices[ring].c0.xyz * way.x + matrices[ring].c1.xyz * way.y; }

            // how wide the side at place is at a matrix of the path
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly float Width(int ring, int place) { return math.length(Across(ring, ends[place] - starts[place])); }

            /// <summary>Where a point is on the side at place along the step from a matrix of the path to the next: how far
            /// along the side (0 at its start, 1 at its end) and along the step, at the point of the surface between the
            /// side's two ends (each point of the side going straight from one to the other) nearest to it, and how far it is
            /// from that surface (not where it would go on past the side's corners)</summary>
            public readonly float2 OnSide(int place, int step, float3 point, out float distance)
            {
                var a0 = Point(step,     starts[place]); var b0 = Point(step,     ends[place]);
                var a1 = Point(step + 1, starts[place]); var b1 = Point(step + 1, ends[place]);
                float s = 0.5f, t = 0.5f;
                for (int i = 0; i < kOnSideIterations; i++)
                {
                    var p0 = math.lerp(a0, b0, s);
                    var p1 = math.lerp(a1, b1, s);
                    var ds = math.lerp(b0 - a0, b1 - a1, t);
                    var dt = p1 - p0;
                    var r  = point - math.lerp(p0, p1, t);
                    float ss = math.dot(ds, ds), st = math.dot(ds, dt), tt = math.dot(dt, dt);
                    var determinant = ss * tt - st * st;
                    if (!(determinant > 1e-12f))
                    {
                        // a side that doesn't go anywhere along the step (on a turn line) is only where it is across
                        if (ss > 1e-12f)
                            s += math.dot(ds, r) / ss;
                        break;
                    }
                    float rs = math.dot(ds, r), rt = math.dot(dt, r);
                    var moveS = (tt * rs - st * rt) / determinant;
                    var moveT = (ss * rt - st * rs) / determinant;
                    s += moveS;
                    t += moveT;
                    if (math.abs(moveS) + math.abs(moveT) < 1e-7f)
                        break;
                }
                float cs = math.saturate(s), ct = math.saturate(t);
                distance = math.distance(point, math.lerp(math.lerp(a0, b0, cs), math.lerp(a1, b1, cs), ct));
                // a point of the side at an end of the step is there: where the side hardly moves (near the line the
                // step turns round) the surface passes it all along the step
                var onSide = new float2(s, t);
                var onEnd  = kOnSideDistance;
                OnEnd(a0, b0, 0, point, ref onSide, ref onEnd);
                OnEnd(a1, b1, 1, point, ref onSide, ref onEnd);
                if (onEnd < kOnSideDistance)
                {
                    distance = math.min(distance, onEnd);
                    // one the step doesn't move (on the line it turns round) is at both its ends: halfway, as at the pole of a
                    // sphere, the texture is sheared least
                    if (math.distancesq(math.lerp(a0, b0, onSide.x), math.lerp(a1, b1, onSide.x)) <= kTravelEpsilon * kTravelEpsilon)
                        onSide.y = 0.5f;
                }
                return onSide;
            }

            // where a point is on the side from a to b at an end of the step, when it is nearer to it than nearest
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static void OnEnd(float3 a, float3 b, float end, float3 point, ref float2 onSide, ref float nearest)
            {
                var side = b - a;
                var lengthSq = math.lengthsq(side);
                if (!(lengthSq > 0))
                    return;
                var along = math.saturate(math.dot(point - a, side) / lengthSq);
                var off   = math.distance(point, a + side * along);
                if (off >= nearest)
                    return;
                nearest = off;
                onSide  = new float2(along, end);
            }

            /// <summary>The (u, v) of a corner of a face of the side at place on a step. A corner that is on a side next to it, and not on it, has the uv it has on that side, as the faces of
            /// that side give it: a corner has one uv, whichever face it is of</summary>
            public readonly float2 UV(int place, int step, float3 point)
            {
                var onSide = OnSide(place, step, point, out var distance);
                var at = onSide;
                var on = place;
                var u  = Along(place, step, onSide);
                if (distance > kOnSideDistance)
                {
                    var loop  = loopOf[place];
                    var index = place - loop.x;
                    for (int by = -1; by <= 1; by += 2)
                    {
                        var other = loop.x + (index + by + loop.y) % loop.y;
                        if (other == place)
                            continue;
                        var there = OnSide(other, step, point, out var otherDistance);
                        if (otherDistance >= distance)
                            continue;
                        distance = otherDistance;
                        at       = there;
                        on       = other;
                        u        = Along(other, step, there);
                        // over the start of the loop, a whole outline further round
                        var last = loop.x + loop.y - 1;
                        if      (by < 0 && place == loop.x) u -= LoopLength(last, step, there.y);
                        else if (by > 0 && place == last)   u += LoopLength(last, step, there.y);
                    }
                }
                var loopIndex = loopOf[place].z;
                var slide = math.lerp(slid[step * loopCount + loopIndex], slid[(step + 1) * loopCount + loopIndex], at.y);
                var onLoop = loopOf[on];
                var end    = onLoop.x + (on - onLoop.x + 1) % onLoop.y;
                var v0     = math.lerp(cornerV[step * Places + on],       cornerV[step * Places + end],       at.x);
                var v1     = math.lerp(cornerV[(step + 1) * Places + on], cornerV[(step + 1) * Places + end], at.x);
                return new float2(direction * (u + slide), math.lerp(v0, v1, at.y));
            }

            // how far along the outline a point of the side at place is (where OnSide has it), from the start of its loop
            readonly float Along(int place, int step, float2 onSide)
            {
                var at0 = step * Places + place;
                var at1 = at0 + Places;
                var u0  = before[at0] + onSide.x * Width(step,     place);
                var u1  = before[at1] + onSide.x * Width(step + 1, place);
                return math.lerp(u0, u1, onSide.y);
            }

            // the length of the loop ending with the side at last, t along the step
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            readonly float LoopLength(int last, int step, float t) { return Along(last, step, new float2(1, t)); }

            public void Dispose()
            {
                if (placeOf.IsCreated)       placeOf.Dispose();
                if (starts.IsCreated)        starts.Dispose();
                if (ends.IsCreated)          ends.Dispose();
                if (loopOf.IsCreated)        loopOf.Dispose();
                if (before.IsCreated)        before.Dispose();
                if (cornerV.IsCreated)       cornerV.Dispose();
                if (slid.IsCreated)          slid.Dispose();
                this = default;
            }
        }

        /// <summary>
        /// The mappings of the faces of a step's brushes on the strip of the shape's sides (SideMap): a face of a side of the
        /// shape (as the brush's faces are named) gets the flat mapping that gives its corners their place on the strip, with
        /// the surface's own mapping applied to it. The strip is linear on every flat face of a side (SideMap), so each face's
        /// mapping is exact at its corners and faces that meet agree along their edges. Any other face (an end, a cut
        /// between pieces, a surface textured in world space) keeps its own mapping. Nothing changes when there is no map
        /// </summary>
        internal struct SideMappings : IBrushMappings
        {
            public SideMap  map;
            // the step of the path the brushes are built along
            public int      step;

            public readonly void Add(BlobBuilderArray<BrushMeshBlob.Polygon> polygons, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                     in BlobBuilderArray<float3> localVertices, in BlobBuilderArray<float4> localPlanes, System.ReadOnlySpan<int> sides)
            {
                if (!map.IsCreated)
                    return;
                for (int p = 0; p < polygons.Length; p++)
                {
                    ref var polygon = ref polygons[p];
                    var place = sides[p] < 0 ? -1 : map.PlaceOf(sides[p]);
                    if (place < 0 || (polygon.surface.details.detailFlags & SurfaceDetailFlags.TextureIsInWorldSpace) != 0)
                        continue;
                    var toPlane = MathExtensions.GenerateLocalToPlaneSpaceMatrix(localPlanes[p]);
                    polygon.surface.details.UV0 = Fitted(polygon.surface.details.UV0, toPlane, ref polygon, in halfEdges, in localVertices, place);
                }
            }

            // the surface's own mapping applied to a point of the strip, as it is to a point of a plane
            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            static float2 Apply(UVMatrix surfaceUV, float2 point)
            {
                float4 u = surfaceUV.U, v = surfaceUV.V;
                return new float2(u.x * point.x + u.y * point.y + u.w, v.x * point.x + v.y * point.y + v.w);
            }

            // The mapping in a face's plane that gives its corners their places on the strip at place, the surface's own
            // mapping (given) applied to them (UVMatrix.Through). The strip is linear on the face (SideMap), so it is
            // exact at every corner
            readonly UVMatrix Fitted(UVMatrix surfaceUV, float4x4 toPlane, ref BrushMeshBlob.Polygon polygon, in BlobBuilderArray<BrushMeshBlob.HalfEdge> halfEdges,
                                     in BlobBuilderArray<float3> localVertices, int place)
            {
                var count = polygon.edgeCount;
                System.Span<double2> onPlane = stackalloc double2[count];
                System.Span<double2> uvs     = stackalloc double2[count];
                for (int i = 0; i < count; i++)
                {
                    var corner = localVertices[halfEdges[polygon.firstEdge + i].vertexIndex];
                    onPlane[i] = (double2)math.transform(toPlane, corner).xy;
                    uvs[i]     = (double2)Apply(surfaceUV, map.UV(place, step, corner));
                }
                return UVMatrix.Through(onPlane, uvs, out var fitted) ? fitted : surfaceUV;
            }
        }
    }
}
