using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;

namespace Chisel.Core
{
    public struct ChiselPathBlob
    {
        /// <summary>A point of a path as the path goes through it (see Resolve)</summary>
        public struct Point
        {
            public float3       position;
            // the shape's frame in the point's plane, inverted: its z goes back the way the plane faces
            public quaternion   rotation;
            public float        scale;
            // the tangents the curves on either side go along
            public float3       tangentIn;
            public float3       tangentOut;
            // the way the path comes into the point and goes on from it; the point's plane faces halfway between them
            public float3       directionIn;
            public float3       directionOut;
            // the shape stretched in the point's plane across a bend: along xyz, by 1 + w
            public float4       miter;
            // the point's own roll (radians): a curve's steps are placed by how far it turns the shape, this included
            public float        roll;

            [MethodImpl(MethodImplOptions.AggressiveInlining)]
            public readonly float4x4 ToMatrix()
            {
                var matrix = float4x4.TRS(position, math.inverse(rotation), new float3(scale, scale, -1));
                if (miter.w != 0)
                {
                    matrix.c0.xyz += miter.xyz * (miter.w * math.dot(miter.xyz, matrix.c0.xyz));
                    matrix.c1.xyz += miter.xyz * (miter.w * math.dot(miter.xyz, matrix.c1.xyz));
                }
                return matrix;
            }

            // the shape's frame, not stretched, across the way the path comes in and the way it goes on
            public readonly quaternion FrameIn  => math.mul(FromTo(DirectionOf(in this), directionIn),  math.inverse(rotation));
            public readonly quaternion FrameOut => math.mul(FromTo(DirectionOf(in this), directionOut), math.inverse(rotation));
        }

        public const int    kDefaultCurveSteps  = 8;
        // the most steps a segment is cut into (a curve's rings are kept on the stack)
        public const int    kMaxCurveSteps      = 64;
        public const float  kDefaultStepDegrees = 15;
        public const float  kMinStepDegrees     = 1;
        public const float  kMaxStepDegrees     = 90;

        /// <summary>How a path is cut into steps. A curved segment is cut into exactly <see cref="segments"/> steps, or
        /// when smooth into one for each <see cref="degrees"/> it turns, at most <see cref="segments"/>; a straight segment
        /// that rolls the shape into one for each <see cref="degrees"/> it rolls it, at most <see cref="segments"/>; any
        /// other straight segment is one step</summary>
        public readonly struct Stepping
        {
            public readonly int   segments;
            public readonly bool  smooth;
            public readonly float degrees;

            public Stepping(int segments, bool smooth = false, float degrees = kDefaultStepDegrees)
            {
                this.segments = math.clamp(segments, 1, kMaxCurveSteps);
                this.smooth   = smooth;
                // never zero: it divides how far a segment turns
                this.degrees  = math.clamp(math.isfinite(degrees) ? degrees : kDefaultStepDegrees, kMinStepDegrees, kMaxStepDegrees);
            }
        }

        // the parts a curved segment is measured in, to find how it turns the shape and where
        const int kTurnSamples = 64;

        /// <summary>
        /// A matrix for each point of the path, and steps between them, as the path's stepping cuts its segments. The shape
        /// at a point is in its plane (see Resolve). A straight segment takes it straight from one plane to the other, in a
        /// step for each step degrees it is rolled. A curved segment leaves and reaches its points along their tangents,
        /// its steps along circular arcs fitted to it at about equal turn (the bend and the roll together), each turning the
        /// shape round a line in the planes at both its ends so that its sides stay flat; the roll and size the end point
        /// has beyond that are spread along it. A closed path goes on from its last point to its first.
        /// </summary>
        public UnsafeList<float4x4> GetUnsafeMatrices(Allocator allocator)
        {
            var none   = default(UnsafeList<ushort>);
            var starts = default(UnsafeList<int>);
            return GetUnsafeMatrices(ref none, ref starts, allocator);
        }

        /// <summary>
        /// The matrices (see GetUnsafeMatrices), and when curves is created, for each step from one to the next the curve
        /// it is part of: 0 on a straight segment, else 1, 2, ... Curved segments that go on from one another (the point
        /// between them has its tangents in line) are one curve, also round the start of a closed path. When
        /// segmentStarts is created, for each segment the matrix it starts at.
        /// </summary>
        public UnsafeList<float4x4> GetUnsafeMatrices(ref UnsafeList<ushort> curves, ref UnsafeList<int> segmentStarts, Allocator allocator)
        {
            var matrices = new UnsafeList<float4x4>(segments.Length, allocator) { segments[0].ToMatrix() };
            if (curves.IsCreated)
                curves.Clear();
            if (segmentStarts.IsCreated)
                segmentStarts.Clear();
            ushort curve = 0;
            var previousCurved = false;
            for (int s = 0; s < SegmentCount; s++)
            {
                var pathPointA = segments[s];
                var pathPointB = segments[(s + 1) % segments.Length];
                var before = matrices.Length;
                if (segmentStarts.IsCreated)
                    segmentStarts.Add(before - 1);
                if (IsCurved(in pathPointA, in pathPointB))
                {
                    if (!previousCurved || !TangentsInLine(in pathPointA))
                        curve++;
                    CurveSteps(in pathPointA, in pathPointB, in stepping, ref matrices);
                    previousCurved = true;
                } else
                {
                    StraightSteps(in pathPointA, in pathPointB, in stepping, ref matrices);
                    previousCurved = false;
                }
                if (!curves.IsCreated)
                    continue;
                var along = previousCurved ? curve : (ushort)0;
                for (int n = before; n < matrices.Length; n++)
                    curves.Add(along);
            }

            // the last curve goes on into the first round the start of a closed path
            if (curves.IsCreated && curve > 1 && previousCurved && SegmentCount == segments.Length &&
                curves[0] == 1 && TangentsInLine(in segments[0]))
            {
                for (int n = 0; n < curves.Length; n++)
                    if (curves[n] == curve) curves[n] = 1;
            }
            return matrices;
        }

        // Whether the curve goes on through a point the way it comes in: its tangents are in line
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static bool TangentsInLine(in Point point)
        {
            // within about a degree
            const float kInLine = 0.9998f;
            if (math.lengthsq(point.tangentIn) <= 0 || math.lengthsq(point.tangentOut) <= 0)
                return false;
            return math.dot(math.normalize(point.tangentOut), -math.normalize(point.tangentIn)) >= kInLine;
        }

        /// <summary>The segments from each point to the next, and from the last to the first when closed (with more than
        /// two points)</summary>
        public int SegmentCount => closed && segments.Length > 2 ? segments.Length : segments.Length - 1;

        /// <summary>The steps the segment from point segment to the next is cut into (none between two points that are the
        /// same), as GetUnsafeMatrices cuts it</summary>
        public int StepCount(int segment)
        {
            var pathPointA = segments[segment];
            var pathPointB = segments[(segment + 1) % segments.Length];
            var none = default(UnsafeList<float4x4>);
            if (IsCurved(in pathPointA, in pathPointB))
                return CurveSteps(in pathPointA, in pathPointB, in stepping, ref none);
            return StraightSteps(in pathPointA, in pathPointB, in stepping, ref none);
        }

        // How far the shape is rolled along the straight segment from a to b
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float StraightRoll(in Point a, in Point b)
        {
            return RollBetween(a.FrameOut, b.FrameIn);
        }

        /// <summary>Whether a segment is curved, and whether it rolls the shape along it</summary>
        internal void KindOf(int segment, out bool curved, out bool rolled)
        {
            // less than this, in radians, isn't cut into more than one step
            const float kNoRoll = 1e-4f;
            ref var a = ref segments[segment];
            ref var b = ref segments[(segment + 1) % segments.Length];
            curved = IsCurved(in a, in b);
            rolled = math.abs(curved ? b.roll - a.roll : StraightRoll(in a, in b)) > kNoRoll;
        }

        // The steps of a straight segment, added to matrices when it's created, else only counted: none between two points
        // that are the same, else a step for each step degrees it rolls the shape (one when it doesn't). The shape goes
        // straight along it from a's plane to b's, across it in between, rolled and sized evenly
        static int StraightSteps(in Point a, in Point b, in Stepping stepping, ref UnsafeList<float4x4> matrices)
        {
            var roll = StraightRoll(in a, in b);
            if (math.all(a.position == b.position) && a.scale == b.scale && roll == 0)
                return 0;
            var steps = StepsFor(math.abs(roll), in stepping);
            if (!matrices.IsCreated)
                return steps;
            var frame = a.FrameOut;
            for (int n = 1; n < steps; n++)
            {
                var t     = n / (float)steps;
                var scale = math.lerp(a.scale, b.scale, t);
                matrices.Add(float4x4.TRS(math.lerp(a.position, b.position, t), Rolled(frame, roll * t), new float3(scale, scale, -1)));
            }
            matrices.Add(b.ToMatrix());
            return steps;
        }

        // The steps a turn by angle (in radians) is cut into, one for each step degrees of it or part of them, at least
        // one, at most stepping's segments
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static int StepsFor(float angle, in Stepping stepping)
        {
            // within float precision of a whole number of steps, that number
            var steps = (int)math.ceil(math.degrees(angle) / stepping.degrees - 1e-4f);
            return math.clamp(steps, 1, stepping.segments);
        }

        // How far a rotation turns, in radians
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Angle(quaternion rotation)
        {
            return 2 * math.atan2(math.length(rotation.value.xyz), math.abs(rotation.value.w));
        }

        // The least rotation from one direction to another (both of length 1); turned back, round a line across them
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static quaternion FromTo(float3 from, float3 to)
        {
            var w = 1 + math.dot(from, to);
            if (w < 1e-6f)
                return quaternion.AxisAngle(Perpendicular(from), math.PI);
            return math.normalize(new quaternion(new float4(math.cross(from, to), w)));
        }

        /// <summary>A segment is curved when either point at its ends has a tangent towards the other</summary>
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static bool IsCurved(in Point a, in Point b)
        {
            return math.lengthsq(a.tangentOut) > 0 || math.lengthsq(b.tangentIn) > 0;
        }

        // The way a point's plane faces
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 DirectionOf(in Point point)
        {
            // the point's rotation is applied inverted (ToMatrix): its frame is the inverse
            return math.rotate(math.inverse(point.rotation), new float3(0, 0, -1));
        }

        // A shape's frame rolled round the way it faces
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static quaternion Rolled(quaternion frame, float angle)
        {
            return math.mul(frame, quaternion.AxisAngle(new float3(0, 0, -1), angle));
        }

        // How far a frame is rolled from another that faces the same way (Rolled), at most half round either way
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float RollBetween(quaternion from, quaternion to)
        {
            var roll = math.mul(math.inverse(from), to).value;
            return 2 * math.atan2(roll.w < 0 ? roll.z : -roll.z, math.abs(roll.w));
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 Bezier(float3 p0, float3 p1, float3 p2, float3 p3, float t)
        {
            var u = 1 - t;
            return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 BezierDirection(float3 p0, float3 p1, float3 p2, float3 p3, float t)
        {
            var u = 1 - t;
            return 3 * u * u * (p1 - p0) + 6 * u * t * (p2 - p1) + 3 * t * t * (p3 - p2);
        }

        // The frame facing along direction with the shape's x as close to right as it can be
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static quaternion FrameOf(float3 right, float3 direction)
        {
            // the point's rotation is applied inverted (ToMatrix): its frame's z goes back along the way it faces
            var z = -direction;
            var x = math.normalize(right - math.dot(right, z) * z);
            return new quaternion(new float3x3(x, math.cross(z, x), z));
        }

        // The control points of the curve from a to b
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static void CurveOf(in Point a, in Point b, out float3 p0, out float3 p1, out float3 p2, out float3 p3)
        {
            p0 = a.position;
            p3 = b.position;
            p1 = p0 + a.tangentOut;
            p2 = p3 + b.tangentIn;
        }

        // How far the shape has turned by each of kTurnSamples + 1 samples of the curve from a to b (at equal steps of its
        // parameter), the bend and the points' own roll (spread along its length) together, and how far along it each is
        static void Turned(in Point a, in Point b, ref FixedList512Bytes<float> turned, ref FixedList512Bytes<float> lengths)
        {
            CurveOf(in a, in b, out var p0, out var p1, out var p2, out var p3);
            lengths.Clear();
            lengths.Add(0);
            var previous = p0;
            for (int k = 1; k <= kTurnSamples; k++)
            {
                var position = k == kTurnSamples ? p3 : Bezier(p0, p1, p2, p3, k / (float)kTurnSamples);
                lengths.Add(lengths[k - 1] + math.distance(previous, position));
                previous = position;
            }

            var length = lengths[kTurnSamples];
            var roll   = b.roll - a.roll;
            turned.Clear();
            turned.Add(0);
            var direction = a.directionOut;
            for (int k = 1; k <= kTurnSamples; k++)
            {
                var next = k == kTurnSamples ? b.directionIn : math.normalizesafe(BezierDirection(p0, p1, p2, p3, k / (float)kTurnSamples), direction);
                var bend = Arc.Between(float3.zero, direction, next, 0);
                var spin = length > 0 ? roll * (lengths[k] - lengths[k - 1]) / length : roll / kTurnSamples;
                // round lines across each other: the bend round one across the way it goes, the roll round that way
                turned.Add(turned[k - 1] + Angle(math.mul(quaternion.AxisAngle(next, spin), quaternion.AxisAngle(bend.axis, bend.angle))));
                direction = next;
            }
        }

        // Where the curve has turned the shape to at (in turned), or where none turn, gone to at (in lengths): its parameter
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float ParameterAt(float at, bool byTurn, in FixedList512Bytes<float> turned, in FixedList512Bytes<float> lengths)
        {
            var k = 1;
            while (k < kTurnSamples && (byTurn ? turned[k] : lengths[k]) < at)
                k++;
            var reached = byTurn ? turned[k - 1] : lengths[k - 1];
            var span    = (byTurn ? turned[k] : lengths[k]) - reached;
            return (k - 1 + (span > 0 ? math.saturate((at - reached) / span) : 1)) / kTurnSamples;
        }

        // The steps the curved segment from a to b is cut into
        static int CurveCount(in Point a, in Point b, in Stepping stepping)
        {
            if (!stepping.smooth)
                return stepping.segments;
            var turned  = new FixedList512Bytes<float>();
            var lengths = new FixedList512Bytes<float>();
            Turned(in a, in b, ref turned, ref lengths);
            return StepsFor(turned[kTurnSamples], in stepping);
        }

        // The rings at the ends of the count steps of the curved segment from a to b, along circular arcs fitted to it, a's
        // frame (unrolled by b) carried along them; the frame they bring it to at b, and how long they are.
        // The curve is cut where the shape has turned as far (where it doesn't turn, gone as far) into pieces of two steps,
        // the last of three when the count is odd (one when it is one). Each piece leaves and reaches the curve the way it
        // goes there and is fitted with two arcs (a biarc) turning as far as their steps: one each, two along the first in a
        // piece of three (a single step goes along both). Each step along an arc turns the shape round a line in the planes
        // at both its ends, so the sides stay flat where the shape isn't rolled
        static void CurveRings(in Point a, in Point b, int count, ref FixedList4096Bytes<Ring> rings, out quaternion frame, out float length)
        {
            CurveOf(in a, in b, out var p0, out var p1, out var p2, out var p3);
            var pieces  = math.max(1, count / 2);
            var turned  = new FixedList512Bytes<float>();
            var lengths = new FixedList512Bytes<float>();
            if (pieces > 1)
                Turned(in a, in b, ref turned, ref lengths);
            var byTurn = pieces > 1 && turned[kTurnSamples] > 0;
            var reach  = pieces > 1 ? (byTurn ? turned[kTurnSamples] : lengths[kTurnSamples]) : 0;

            rings.Clear();
            frame  = a.FrameOut;
            length = 0;
            float3 from = p0, fromDirection = a.directionOut;
            for (int j = 1; j <= pieces; j++)
            {
                float3 to, toDirection;
                if (j == pieces)
                {
                    to = p3; toDirection = b.directionIn;
                } else
                {
                    var t = ParameterAt(reach * (2 * j) / count, byTurn, in turned, in lengths);
                    to          = Bezier(p0, p1, p2, p3, t);
                    toDirection = math.normalizesafe(BezierDirection(p0, p1, p2, p3, t), fromDirection);
                }

                // a step along each arc, each turning as far: in a piece of three, two along the first; a single step goes
                // along both
                var steps      = j == pieces ? count - 2 * (pieces - 1) : 2;
                var firstSteps = steps == 1 ? 0 : steps - 1;
                Biarc(from, fromDirection, to, toDirection, steps == 1 ? 0.5f : firstSteps / (float)steps, out var first, out var second);
                AddRings(in first,  firstSteps,         ref frame, ref length, ref rings);
                AddRings(in second, steps - firstSteps, ref frame, ref length, ref rings);

                // the piece ends on the curve, facing along it
                frame = FrameOf(math.rotate(frame, new float3(1, 0, 0)), toDirection);
                rings[rings.Length - 1] = new Ring { position = to, frame = frame, length = length };
                from = to; fromDirection = toDirection;
            }
        }

        // The steps of a curved segment (see GetUnsafeMatrices), added to matrices when it's created, else only counted
        static int CurveSteps(in Point a, in Point b, in Stepping stepping, ref UnsafeList<float4x4> matrices)
        {
            var count = CurveCount(in a, in b, in stepping);
            if (!matrices.IsCreated)
                return count;

            var rings = new FixedList4096Bytes<Ring>();
            CurveRings(in a, in b, count, ref rings, out var frame, out var length);

            // the roll b has beyond where the arcs turned a's shape to, and the change in size, spread along the curve; b
            // itself as it is
            var roll = RollBetween(frame, b.FrameIn);
            for (int r = 0; r < rings.Length - 1; r++)
            {
                var along = length > 0 ? rings[r].length / length : (r + 1) / (float)rings.Length;
                var scale = math.lerp(a.scale, b.scale, along);
                matrices.Add(float4x4.TRS(rings[r].position, Rolled(rings[r].frame, roll * along), new float3(scale, scale, -1)));
            }
            matrices.Add(b.ToMatrix());
            return count;
        }

        // A circular arc from a, going along ta, to b, going along tb: the turn from ta to tb (as an axis and angle), and
        // the length of its tangent lines (from a and from b to where they meet)
        struct Arc
        {
            public float3 start, along, axis;
            public float  angle, tangent;

            public static Arc Between(float3 a, float3 ta, float3 tb, float tangent)
            {
                var axis  = math.cross(ta, tb);
                var sin   = math.length(axis);
                var angle = math.atan2(sin, math.dot(ta, tb));
                if (sin > 1e-7f)
                    axis /= sin;
                else
                {
                    // in line: no turn; turned back: round any line across it
                    axis = math.normalize(math.cross(ta, math.abs(ta.x) < 0.9f ? new float3(1, 0, 0) : new float3(0, 1, 0)));
                    if (angle < 1e-6f)
                        angle = 0;
                }
                return new Arc { start = a, along = ta, axis = axis, angle = angle, tangent = tangent };
            }

            // how far it goes
            public readonly float Length => angle > 1e-6f ? tangent * angle / math.tan(angle / 2) : 2 * tangent;

            // where it is at fraction f of the way along, and its turn from the start there: the chord to it goes half
            // as far round as the arc does
            public readonly float3 At(float f, out quaternion turn)
            {
                turn = quaternion.AxisAngle(axis, angle * f);
                var chord = angle > 1e-6f ? 2 * tangent * math.sin(angle * f / 2) / math.tan(angle / 2) : 2 * tangent * f;
                return start + math.rotate(quaternion.AxisAngle(axis, angle * f / 2), along) * chord;
            }
        }

        // The two arcs fitted to the piece of curve from p1 going along t1 to p2 going along t2 (a biarc), the first turning
        // share of what the two turn together. Every biarc has its chords in one plane: v = p2 - p1 = d1 (t1 + tm) +
        // d2 (tm + t2) for its tangent lines d1, d2 and the tangent tm where the arcs meet, so tm is on the circle of
        // directions where det(v, t1 + tm, tm + t2) = (v x (t1 - t2)) . tm + det(v, t1, t2) is zero. Along that circle, from
        // the biarc with tangent lines as long at both ends, the nearest tm where the first arc turns its share (and both
        // tangent lines are positive); that biarc itself when there is none
        static void Biarc(float3 p1, float3 t1, float3 p2, float3 t2, float share, out Arc first, out Arc second)
        {
            var v  = p2 - p1;
            var vv = math.dot(v, v);
            var vt = math.dot(v, t1 + t2);
            var denominator = vt + math.sqrt(vt * vt + 2 * (1 - math.dot(t1, t2)) * vv);
            var d  = denominator > 1e-12f ? vv / denominator : math.sqrt(vv) / 2;
            var q1 = p1 + d * t1;
            var q2 = p2 - d * t2;
            var tm = math.normalizesafe(q2 - q1, t1);
            first  = Arc.Between(p1, t1, tm, d);
            second = Arc.Between((q1 + q2) / 2, tm, t2, d);
            if (math.abs(Share(first, second) - share) <= kShareEpsilon)
                return;

            // the circle of directions the joint tangent can have
            var n      = math.cross(v, t1 - t2);
            var nn     = math.dot(n, n);
            var offset = math.dot(v, math.cross(t1, t2));
            if (nn <= 1e-20f || offset * offset >= nn)
                return;
            var normal = n * math.rsqrt(nn);
            var center = normal * (-offset * math.rsqrt(nn));
            var radius = math.sqrt(1 - offset * offset / nn);
            var u      = math.normalizesafe(tm - center - math.dot(tm - center, normal) * normal, Perpendicular(normal));
            var w      = math.cross(normal, u);

            // from the biarc above (at 0) both ways round, a step at a time, until the share is passed
            const int kSearch = 32;
            const int kHalve  = 24;
            var start = Fitted(p1, t1, t2, v, center + radius * u, share);
            for (int k = 1; k <= kSearch / 2; k++)
            {
                for (int side = -1; side <= 1; side += 2)
                {
                    float a0 = side * (k - 1) * math.PI / kSearch, a1 = side * k * math.PI / kSearch;
                    var h0 = k == 1 ? start : Fitted(p1, t1, t2, v, center + radius * (math.cos(a0) * u + math.sin(a0) * w), share);
                    var h1 = Fitted(p1, t1, t2, v, center + radius * (math.cos(a1) * u + math.sin(a1) * w), share);
                    if (!math.isfinite(h0) || !math.isfinite(h1) || (h0 > 0) == (h1 > 0))
                        continue;
                    for (int halve = 0; halve < kHalve; halve++)
                    {
                        var am = (a0 + a1) / 2;
                        var hm = Fitted(p1, t1, t2, v, center + radius * (math.cos(am) * u + math.sin(am) * w), share);
                        if (!math.isfinite(hm))
                            break;
                        if ((hm > 0) == (h0 > 0)) { a0 = am; h0 = hm; } else { a1 = am; h1 = hm; }
                    }
                    var at = math.abs(h0) < math.abs(h1) ? a0 : a1;
                    if (Fit(p1, t1, t2, v, math.normalize(center + radius * (math.cos(at) * u + math.sin(at) * w)), out var fittedFirst, out var fittedSecond))
                    {
                        first  = fittedFirst;
                        second = fittedSecond;
                        return;
                    }
                }
            }
        }

        // how close to its share the first arc of a biarc has to turn
        const float kShareEpsilon = 1e-5f;

        // what share of a biarc's turn its first arc turns
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float Share(in Arc first, in Arc second)
        {
            var both = first.angle + second.angle;
            return both > 0 ? first.angle / both : 0.5f;
        }

        // a direction across the given one
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 Perpendicular(float3 direction)
        {
            return math.normalize(math.cross(direction, math.abs(direction.x) < 0.9f ? new float3(1, 0, 0) : new float3(0, 1, 0)));
        }

        // The biarc from p1 (along t1) to p1 + v (along t2) whose arcs meet going along tm, when its tangent lines are both
        // positive: v = d1 (t1 + tm) + d2 (tm + t2), solved in the plane of its chords
        static bool Fit(float3 p1, float3 t1, float3 t2, float3 v, float3 tm, out Arc first, out Arc second)
        {
            var a  = t1 + tm;
            var b  = tm + t2;
            float aa = math.dot(a, a), ab = math.dot(a, b), bb = math.dot(b, b);
            var determinant = aa * bb - ab * ab;
            first = second = default;
            if (!(determinant > 1e-12f))
                return false;
            float av = math.dot(a, v), bv = math.dot(b, v);
            var d1 = (av * bb - bv * ab) / determinant;
            var d2 = (bv * aa - av * ab) / determinant;
            if (!(d1 > 0) || !(d2 > 0))
                return false;
            first  = Arc.Between(p1, t1, tm, d1);
            second = Arc.Between(p1 + d1 * a, tm, t2, d2);
            return true;
        }

        // How far from its share the first arc of the biarc meeting going along tm (taken onto the sphere) turns; not
        // finite where there is no such biarc
        static float Fitted(float3 p1, float3 t1, float3 t2, float3 v, float3 tm, float share)
        {
            return Fit(p1, t1, t2, v, math.normalize(tm), out var first, out var second) ? Share(first, second) - share : float.NaN;
        }

        // A step of a curve: where it ends, the way the shape faces there (as the arcs turn it), and how far along the
        // arcs it is
        struct Ring
        {
            public float3     position;
            public quaternion frame;
            public float      length;
        }

        // The steps along an arc (none: only gone along), each as far round it, added to rings; the shape's frame turned
        // with it
        static void AddRings(in Arc arc, int steps, ref quaternion frame, ref float length, ref FixedList4096Bytes<Ring> rings)
        {
            var arcLength = arc.Length;
            for (int s = 1; s <= steps; s++)
            {
                var position = arc.At(s / (float)steps, out var turn);
                rings.Add(new Ring { position = position, frame = math.mul(turn, frame), length = length + arcLength * s / steps });
            }
            frame = math.normalize(math.mul(quaternion.AxisAngle(arc.axis, arc.angle), frame));
            length += arcLength;
        }

        public BlobArray<Point> segments;
        public bool             closed;
        // how the segments are cut into steps (ChiselPath.Stepping): the points' rotations are resolved for these steps
        public Stepping         stepping;

        // A path's points as it goes through them (see Point). A point's plane is halfway between the way the path comes in
        // and the way it goes on; at an open path's ends from and to its points before and after it, else straight on. The
        // shape in it is stretched across a bend so that it keeps its width going into it and out of it. Its x is level at
        // the first point, and it is turned along the path as little as the path turns it, with each point's own roll
        // when withRoll. Round a closed path the shape can come back rolled from how it started: rolled back evenly along
        // the path
        internal static Point[] Resolve(ChiselPath path, bool withRoll)
        {
            var count  = path.segments.Length;
            var points = new Point[count];
            for (int i = 0; i < count; i++)
            {
                var point = path.segments[i];
                points[i] = new Point { position = point.position, scale = point.scale, roll = math.radians(point.roll) };
            }
            if (count == 0)
                return points;
            var segmentCount = path.SegmentCount;
            for (int s = 0; s < segmentCount; s++)
            {
                var b = (s + 1) % count;
                path.GetCurve(s, out var c0, out var c1, out var c2, out var c3);
                float3 p0 = c0, p1 = c1, p2 = c2, p3 = c3;
                points[s].tangentOut   = p1 - p0;
                points[b].tangentIn    = p2 - p3;
                points[s].directionOut = FirstDirection(p1 - p0, p2 - p0, p3 - p0);
                points[b].directionIn  = FirstDirection(p3 - p2, p3 - p1, p3 - p0);
            }
            var closed = segmentCount == count;
            if (!closed)
            {
                points[0].directionIn          = math.normalizesafe(-(float3)path.beforeStart);
                points[count - 1].directionOut = math.normalizesafe((float3)path.afterEnd);
            }
            FillDirections(points);

            // the shape's frame where the path comes into each point, carried along it
            var stepping = path.Stepping;
            var rings    = new FixedList4096Bytes<Ring>();
            var along    = new float[count + 1];
            var start    = FrameOf(LevelRight(points[0].directionIn), points[0].directionIn);
            var frame    = start;
            for (int i = 0; i < count; i++)
            {
                SetPlane(ref points[i], frame);
                along[i + 1] = along[i];
                if (i >= segmentCount)
                    continue;
                var b = (i + 1) % count;
                if (IsCurved(in points[i], in points[b]))
                {
                    CurveRings(in points[i], in points[b], CurveCount(in points[i], in points[b], in stepping), ref rings, out frame, out var length);
                    along[i + 1] += length;
                } else
                {
                    frame = points[i].FrameOut;
                    along[i + 1] += math.distance(points[i].position, points[b].position);
                }
            }

            var rolls = new float[count];
            if (closed && along[count] > 0)
            {
                var off = RollBetween(start, frame);
                for (int i = 1; i < count; i++)
                    rolls[i] = -off * along[i] / along[count];
            }
            for (int i = 0; i < count; i++)
            {
                var roll = rolls[i] + (withRoll ? points[i].roll : 0);
                if (roll != 0)
                    points[i].rotation = math.inverse(Rolled(math.inverse(points[i].rotation), roll));
            }
            return points;
        }

        // the first of the directions that has any length, as one of length 1; none when none has
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 FirstDirection(float3 a, float3 b, float3 c)
        {
            if (math.lengthsq(a) > 0) return math.normalize(a);
            if (math.lengthsq(b) > 0) return math.normalize(b);
            if (math.lengthsq(c) > 0) return math.normalize(c);
            return float3.zero;
        }

        // Where a point has no way in or out (a segment without length, an end without a point beyond it), it goes straight
        // on; where it has neither, the way the path goes before it, else after it, else the default
        static void FillDirections(Point[] points)
        {
            for (int i = 0; i < points.Length; i++)
            {
                if (math.lengthsq(points[i].directionIn) == 0)
                    points[i].directionIn = points[i].directionOut;
                if (math.lengthsq(points[i].directionOut) == 0)
                    points[i].directionOut = points[i].directionIn;
            }
            for (int i = 1; i < points.Length; i++)
            {
                if (math.lengthsq(points[i].directionIn) == 0)
                    points[i].directionIn = points[i].directionOut = points[i - 1].directionOut;
            }
            for (int i = points.Length - 2; i >= 0; i--)
            {
                if (math.lengthsq(points[i].directionIn) == 0)
                    points[i].directionIn = points[i].directionOut = points[i + 1].directionIn;
            }
            for (int i = 0; i < points.Length; i++)
            {
                if (math.lengthsq(points[i].directionIn) == 0)
                    points[i].directionIn = points[i].directionOut = ChiselPathPoint.DefaultDirection;
            }
        }

        // the shape's x, level, across a direction
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static float3 LevelRight(float3 direction)
        {
            var right = math.cross(new float3(0, 1, 0), direction);
            return math.lengthsq(right) > 1e-8f ? math.normalize(right) : new float3(1, 0, 0);
        }

        // how much a miter may stretch the shape at most, as the cosine of half the turn: past this the bend is so sharp
        // the path folds back onto itself
        const float kMinMiterCos = 0.1f;

        // A point's plane, halfway between the way the path comes in and the way it goes on, with the shape's frame turned
        // into it from the one it comes in with (frameIn) as little as can be, and stretched across the bend so its
        // corners go straight on along both
        static void SetPlane(ref Point point, quaternion frameIn)
        {
            float3 into = point.directionIn, onto = point.directionOut;
            var sum    = into + onto;
            var length = math.length(sum);
            var faces  = length > 1e-4f ? sum / length : into;
            point.rotation = math.inverse(math.mul(FromTo(into, faces), frameIn));
            point.miter    = float4.zero;
            var bend = math.cross(into, onto);
            var cos  = math.dot(faces, into);
            if (length > 1e-4f && math.lengthsq(bend) > 1e-12f && cos < 1)
                point.miter = new float4(math.normalize(math.cross(bend, faces)), 1 / math.max(cos, kMinMiterCos) - 1);
        }

        public static BlobAssetReference<ChiselPathBlob> Convert(ChiselPath path, Allocator allocator)
        {
            path.UpgradeIfNecessary();
			using var builder = new BlobBuilder(Allocator.Temp);
			ref var root = ref builder.ConstructRoot<ChiselPathBlob>();
			var srcControlPoints = Resolve(path, withRoll: true);
			var dstControlPoints = builder.Allocate(ref root.segments, srcControlPoints.Length);
			for (int i = 0; i < srcControlPoints.Length; i++)
				dstControlPoints[i] = srcControlPoints[i];
            root.closed   = path.closed;
            root.stepping = path.Stepping;
			return builder.CreateBlobAssetReference<ChiselPathBlob>(allocator);
		}
    }
}
