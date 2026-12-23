using Unity.Collections.LowLevel.Unsafe;
using Unity.Collections;
using Unity.Mathematics;

namespace Chisel.Core
{
    // (The methods here aren't readonly: a defensive copy of a BlobArray breaks its offset into the blob)
    // The outline as sides between the points, each straight or a cubic bezier, and corners at the points; a Rounded
    // point's corner is cut by an arc that meets both its sides along them
    public partial struct ChiselCurve2DBlob
    {
        const float kTinyLengthSq   = 1e-12f;
        // less than this (radians) and a corner goes on straight: nothing to round
        const float kMinTurn        = 1e-5f;
        const int   kSideSamples    = 64;
        const int   kSearchSteps    = 40;
        // where both ends of a side are this close, it has no length left
        const float kNoLengthSq     = 1e-12f;
        // where the arcs at both ends of a side are this close along it (as t), they meet: the side is used up
        const float kMeetT          = 1e-5f;

        // A side, from a point to the next: a cubic bezier, or a straight line when neither end has a tangent
        internal struct Side
        {
            public float2 p0, p1, p2, p3;
            public bool   curved;

            public readonly float2 PointAt(float t) => curved ? PointOnBezier(p0, p1, p2, p3, t) : math.lerp(p0, p3, t);

            // Which way the side goes at t, unit length. Where a bezier's tangent has no length (a control point on its
            // end), the way it bends off from there
            public readonly float2 DirectionAt(float t)
            {
                if (!curved)
                    return math.normalizesafe(p3 - p0);
                var direction = DirectionOnBezier(p0, p1, p2, p3, t);
                if (math.lengthsq(direction) < kTinyLengthSq)
                    direction = t < 0.5f ? p2 - p0 : p3 - p1;
                if (math.lengthsq(direction) < kTinyLengthSq)
                    direction = p3 - p0;
                return math.normalizesafe(direction);
            }

            // How far a position is from the side, and where on it (t) the closest point is
            public readonly float Distance(float2 position, out float t)
            {
                if (!curved)
                {
                    var along    = p3 - p0;
                    var lengthSq = math.lengthsq(along);
                    t = lengthSq > 0 ? math.saturate(math.dot(position - p0, along) / lengthSq) : 0;
                    return math.distance(position, math.lerp(p0, p3, t));
                }

                var best         = 0;
                var bestDistance = float.PositiveInfinity;
                for (int s = 0; s <= kSideSamples; s++)
                {
                    var distance = math.distancesq(position, PointAt(s / (float)kSideSamples));
                    if (distance < bestDistance)
                    {
                        bestDistance = distance;
                        best = s;
                    }
                }
                // the closest sample's neighborhood, narrowed down
                var lo = math.max(0, best - 1) / (float)kSideSamples;
                var hi = math.min(kSideSamples, best + 1) / (float)kSideSamples;
                for (int step = 0; step < kSearchSteps; step++)
                {
                    var a = math.lerp(lo, hi, 1 / 3f);
                    var b = math.lerp(lo, hi, 2 / 3f);
                    if (math.distancesq(position, PointAt(a)) <= math.distancesq(position, PointAt(b)))
                        hi = b;
                    else
                        lo = a;
                }
                t = (lo + hi) * 0.5f;
                return math.distance(position, PointAt(t));
            }
        }

        // A corner's arc: from start, on the side coming in at tIn, round center to end, on the side going out at tOut.
        // A corner that isn't rounded is its point: tIn 1 and tOut 0
        internal struct Corner
        {
            public bool   rounded;
            public float  tIn, tOut;
            public float2 start, end, center;
            // the angle from start to end round center, counter-clockwise positive
            public float  sweep;

            public static Corner Sharp => new Corner { tIn = 1, tOut = 0 };

            public readonly float2 PointOnArc(float fraction)
            {
                math.sincos(sweep * fraction, out var sin, out var cos);
                var from = start - center;
                return center + new float2(cos * from.x - sin * from.y, sin * from.x + cos * from.y);
            }

            // how far along the arc (0 to 1) the point of it is that is closest to position: measured round its center from
            // the arc's middle, so that past either end it is that end
            public readonly float FractionAt(float2 position)
            {
                var middle = PointOnArc(0.5f) - center;
                var to     = position - center;
                if (!rounded || !(math.abs(sweep) > 0) || math.lengthsq(to) < kTinyLengthSq)
                    return 0.5f;
                var angle = math.atan2(Cross(middle, to), math.dot(middle, to));
                return math.saturate(0.5f + angle / sweep);
            }
        }

        static float Cross(float2 a, float2 b) => a.x * b.y - a.y * b.x;
        static float2 Left(float2 direction) => new float2(-direction.y, direction.x);

        internal Side GetSide(int index)
        {
            var a = controlPoints[index];
            var b = controlPoints[a.next];
            var leaves  = CurveControlPoint2D.HasTangent(a.constraint2);
            var arrives = CurveControlPoint2D.HasTangent(b.constraint1);
            return new Side
            {
                p0     = a.position,
                p1     = leaves  ? a.position - a.tangent2 : a.position,
                p2     = arrives ? b.position - b.tangent1 : b.position,
                p3     = b.position,
                curved = leaves || arrives
            };
        }

        // Whether a point is a corner that can be rounded: it has a side on either side of it
        bool CanRound(int index)
        {
            var point = controlPoints[index];
            if (!HasTwoSides(index) || !(point.radius > 0) ||
                (point.constraint1 != ControlPointConstraint.Rounded && point.constraint2 != ControlPointConstraint.Rounded))
                return false;
            return closed || (index > 0 && index < controlPoints.Length - 1);
        }

        // whether the side coming into a point and the one going out are two: its outline has three points or more
        bool HasTwoSides(int index) => controlPoints[index].previous != controlPoints[index].next;

        // The arc of a radius that meets both sides along them. Its ends may lie past the far ends of straight sides
        // (tIn below 0, tOut above 1), which is for the caller to find too big; false when a curved side has no place
        // for it at all. Where the sides go on straight, or radius is 0, the corner stays sharp
        internal static bool Fillet(in Side incoming, in Side outgoing, float radius, out Corner corner)
        {
            corner = Corner.Sharp;
            if (!(radius > 0))
                return true;
            var dirIn  = incoming.DirectionAt(1);
            var dirOut = outgoing.DirectionAt(0);
            var turn   = math.atan2(Cross(dirIn, dirOut), math.dot(dirIn, dirOut));
            if (math.abs(turn) < kMinTurn)
                return true;
            // turning back on itself: no circle meets both sides
            if (math.abs(turn) > math.PI - kMinTurn)
                return false;
            // the circle is on the inside of the turn
            var inside = turn > 0 ? radius : -radius;

            if (!incoming.curved && !outgoing.curved)
            {
                var setback   = radius * math.tan(math.abs(turn) * 0.5f);
                var lengthIn  = math.distance(incoming.p0, incoming.p3);
                var lengthOut = math.distance(outgoing.p0, outgoing.p3);
                if (!(lengthIn > 0) || !(lengthOut > 0))
                    return false;
                var point = outgoing.p0;
                corner.tIn    = 1 - setback / lengthIn;
                corner.tOut   = setback / lengthOut;
                corner.start  = point - dirIn  * setback;
                corner.end    = point + dirOut * setback;
                corner.center = corner.start + Left(dirIn) * inside;
            } else
            {
                // A circle that touches the side going out at u has its center inside of it there; the arc's circle is
                // the first one, going out from the corner, that only touches the side coming in too
                var lo = 0f;
                var hi = -1f;
                for (int s = 1; s <= kSideSamples; s++)
                {
                    var u = s / (float)kSideSamples;
                    if (Gap(incoming, outgoing, u, inside, radius, out _) >= 0)
                    {
                        hi = u;
                        break;
                    }
                    lo = u;
                }
                if (hi < 0)
                    return false;
                for (int step = 0; step < kSearchSteps; step++)
                {
                    var mid = (lo + hi) * 0.5f;
                    if (Gap(incoming, outgoing, mid, inside, radius, out _) >= 0)
                        hi = mid;
                    else
                        lo = mid;
                }
                Gap(incoming, outgoing, hi, inside, radius, out var tIn);
                // touching the side coming in only at its far end: the circle doesn't fit along it
                if (!(tIn > 0))
                    return false;
                corner.tIn    = tIn;
                corner.tOut   = hi;
                corner.end    = outgoing.PointAt(hi);
                corner.center = corner.end + Left(outgoing.DirectionAt(hi)) * inside;
                corner.start  = incoming.PointAt(tIn);
            }

            var from = corner.start - corner.center;
            var to   = corner.end   - corner.center;
            corner.sweep   = math.atan2(Cross(from, to), math.dot(from, to));
            corner.rounded = true;
            return true;
        }

        // how far the circle touching the side going out at u stays clear of the side coming in
        static float Gap(in Side incoming, in Side outgoing, float u, float inside, float radius, out float tIn)
        {
            var center = outgoing.PointAt(u) + Left(outgoing.DirectionAt(u)) * inside;
            return incoming.Distance(center, out tIn) - radius;
        }

        // The biggest radius, up to the point's own, for which a circle fits along the sides of a corner at all: next to a
        // curved side a bigger one may touch the other side nowhere. This is the corner's own limit, whatever the arcs at
        // the other ends of its sides do
        float RadiusThatFits(NativeArray<Side> sides, int index)
        {
            var incoming = sides[controlPoints[index].previous];
            var outgoing = sides[index];
            var radius   = controlPoints[index].radius;
            if (Fillet(incoming, outgoing, radius, out _))
                return radius;
            var lo = 0f;
            var hi = radius;
            for (int step = 0; step < kSearchSteps; step++)
            {
                var mid = (lo + hi) * 0.5f;
                if (Fillet(incoming, outgoing, mid, out _))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        // Whether the arcs at both ends of a side fit on it without passing each other: a settled end at its own factor of
        // its radius, an unsettled one at factor
        bool FitsOnSide(NativeArray<Side> sides, int side, float factor, NativeArray<float> radii, NativeArray<float> cornerFactors, NativeArray<bool> settled)
        {
            var first = side;
            var last  = controlPoints[side].next;
            var atStart = Corner.Sharp;
            var atEnd   = Corner.Sharp;
            if (CanRound(first) && !Fillet(sides[controlPoints[first].previous], sides[side], radii[first] * (settled[first] ? cornerFactors[first] : factor), out atStart))
                return false;
            if (CanRound(last) && !Fillet(sides[side], sides[last], radii[last] * (settled[last] ? cornerFactors[last] : factor), out atEnd))
                return false;
            return atStart.tOut <= atEnd.tIn;
        }

        // How much the unsettled arcs at the ends of a side shrink to fit on it, next to the settled ones as they are: 1
        // when they fit as they are
        float SideFactor(NativeArray<Side> sides, int side, NativeArray<float> radii, NativeArray<float> cornerFactors, NativeArray<bool> settled)
        {
            if (FitsOnSide(sides, side, 1, radii, cornerFactors, settled))
                return 1;
            var lo = 0f;
            var hi = 1f;
            for (int step = 0; step < kSearchSteps; step++)
            {
                var mid = (lo + hi) * 0.5f;
                if (FitsOnSide(sides, side, mid, radii, cornerFactors, settled))
                    lo = mid;
                else
                    hi = mid;
            }
            return lo;
        }

        // The sides and the corners as their arcs are; usedUp says which sides their arcs use up all of.
        // A rounded corner is as big as its radius, or as the biggest circle that fits along its sides, or smaller where
        // it runs into the arc at another end of its sides. The side that needs its arcs shrunk most goes first: its
        // unsettled arcs shrink by one factor, so they meet, and are settled. The sides next to them are measured again
        // with those arcs as they now are, and so on, so that an arc only gives way to the room its neighbors take, not
        // to the radius they ask for
        internal void GetSidesAndCorners(NativeArray<Side> sides, NativeArray<Corner> corners, NativeArray<bool> usedUp)
        {
            var count = controlPoints.Length;
            for (int i = 0; i < count; i++)
                sides[i] = GetSide(i);

            var sideCount     = closed ? count : count - 1;
            var radii         = new NativeArray<float>(count, Allocator.Temp);
            var cornerFactors = new NativeArray<float>(count, Allocator.Temp);
            var settled       = new NativeArray<bool>(count, Allocator.Temp);
            var sideFactors   = new NativeArray<float>(count, Allocator.Temp);
            for (int i = 0; i < count; i++)
            {
                var canRound = CanRound(i);
                radii[i]         = canRound ? RadiusThatFits(sides, i) : 0;
                cornerFactors[i] = 1;
                settled[i]       = !canRound;
            }
            for (int s = 0; s < sideCount; s++)
                sideFactors[s] = SideFactor(sides, s, radii, cornerFactors, settled);

            while (true)
            {
                // the side with unsettled arcs at its ends that needs them shrunk most
                var tightest = -1;
                for (int s = 0; s < sideCount; s++)
                {
                    if (settled[s] && settled[controlPoints[s].next])
                        continue;
                    if (tightest < 0 || sideFactors[s] < sideFactors[tightest])
                        tightest = s;
                }
                if (tightest < 0)
                    break;

                // every arc left has room for its radius
                var factor = sideFactors[tightest];
                if (factor >= 1)
                    break;

                for (int end = 0; end < 2; end++)
                {
                    var corner = end == 0 ? tightest : controlPoints[tightest].next;
                    if (settled[corner])
                        continue;
                    cornerFactors[corner] = factor;
                    settled[corner]       = true;
                    // the corner's other side, measured again with it as it now is
                    var other = end == 0 ? controlPoints[corner].previous : corner;
                    if (other < sideCount && !(settled[other] && settled[controlPoints[other].next]))
                        sideFactors[other] = SideFactor(sides, other, radii, cornerFactors, settled);
                }
            }

            for (int i = 0; i < count; i++)
            {
                var corner = Corner.Sharp;
                if (CanRound(i) && !Fillet(sides[controlPoints[i].previous], sides[i], radii[i] * cornerFactors[i], out corner))
                    corner = Corner.Sharp;
                corners[i] = corner;
            }

            for (int s = 0; s < count; s++)
            {
                var next = controlPoints[s].next;
                var used = false;
                if (s < sideCount && (corners[s].rounded || corners[next].rounded))
                {
                    // where the arcs at its ends meet (or one reaches its other end). An arc can also be shrunk by a
                    // curved side it doesn't reach the end of, when no bigger circle fits along it
                    var from = corners[s].rounded    ? corners[s].end      : controlPoints[s].position;
                    var to   = corners[next].rounded ? corners[next].start : controlPoints[next].position;
                    used = corners[s].tOut >= corners[next].tIn - kMeetT || math.distancesq(from, to) < kNoLengthSq;
                }
                usedUp[s] = used;
            }
            radii.Dispose();
            cornerFactors.Dispose();
            settled.Dispose();
            sideFactors.Dispose();
        }

        // The corners as their arcs are, shrunk where they don't fit
        internal void GetCorners(NativeArray<Corner> corners)
        {
            var count = controlPoints.Length;
            var sides  = new NativeArray<Side>(count, Allocator.Temp);
            var usedUp = new NativeArray<bool>(count, Allocator.Temp);
            GetSidesAndCorners(sides, corners, usedUp);
            sides.Dispose();
            usedUp.Dispose();
        }

        // The radius whose arc, as Fillet builds it, goes through position. 0 where the sides go on straight, or position is
        // outside the corner. Past either side, the circle that comes closest to it; where no circle that fits along a
        // curved side reaches it, the biggest that does
        internal float RadiusAt(int index, float2 position)
        {
            if (!HasTwoSides(index))
                return 0;
            var incoming = GetSide(controlPoints[index].previous);
            var outgoing = GetSide(index);
            var dirIn  = incoming.DirectionAt(1);
            var dirOut = outgoing.DirectionAt(0);
            var turn   = math.abs(math.atan2(Cross(dirIn, dirOut), math.dot(dirIn, dirOut)));
            if (turn < kMinTurn || turn > math.PI - kMinTurn)
                return 0;
            // The circle touching both sides, where they are straight, has its center s along the line that splits the
            // corner and radius s sin(half), half being half the angle inside the corner. Through position w (from the
            // point): |w - b s| = s sin(half), so s^2 cos^2(half) - 2 s (b.w) + |w|^2 = 0. The bigger s is the circle whose
            // arc, facing the point, goes through w.
            // Its discriminant, (b.w)^2 - cos^2(half) |w|^2, is d (2 (b.w) sin(half) - d), d being how far w is inside the
            // nearer side. Taken that way it is 0 for a position on a side, where the difference of squares would be
            // rounding, which the square root makes big
            math.sincos((math.PI - turn) * 0.5f, out var halfSin, out var halfCos);
            var bisector = math.normalize(dirOut - dirIn);
            var offset   = position - controlPoints[index].position;
            var along    = math.dot(offset, bisector);
            if (!(along > 0))
                return 0;
            var inside   = math.sign(Cross(dirIn, dirOut));
            var depth    = math.min(Cross(dirIn, offset), Cross(dirOut, offset)) * inside;
            var cosSq    = halfCos * halfCos;
            var root     = math.sqrt(math.max(0, depth * (2 * along * halfSin - depth)));
            var straight = (along + root) / cosSq * halfSin;
            if (!incoming.curved && !outgoing.curved)
                return straight;

            // Next to a curved side the circle's center isn't on that line: search for the radius whose arc, as it is
            // built along the curve, goes through position. The bigger an arc, the more of the corner it cuts off, so the
            // radius is the smallest whose arc cuts position off
            var point = controlPoints[index].position;
            var lo = 0f;
            var hi = math.max(straight, kMinRadius);
            for (int grow = 0; grow < kSearchSteps && !CutsOff(incoming, outgoing, hi, point, position); grow++)
            {
                lo = hi;
                hi *= 2;
            }
            for (int step = 0; step < kSearchSteps; step++)
            {
                var mid = (lo + hi) * 0.5f;
                if (CutsOff(incoming, outgoing, mid, point, position))
                    hi = mid;
                else
                    lo = mid;
            }
            return hi;
        }

        // the smallest radius RadiusAt searches from, where the straight-side circle has none
        const float kMinRadius = 1e-4f;

        // The radius whose arc meets a side of the corner at index at t: the side coming in (incoming), or going out. Its
        // circle touches that side there, its center r along the side's normal at t, r from the other side. Where the other
        // side is straight that is exact, as the center's distance from it goes linearly with r. Next to a curve it is
        // searched along the normal to float precision: the center's signed distance from the curve changes no faster
        // than r, so distance - r only goes down and has one root. 0 where the sides go on straight, or where no circle
        // touching the side there reaches the other one
        internal float RadiusMeeting(int index, bool incoming, float t)
        {
            if (!HasTwoSides(index))
                return 0;
            var sideIn  = GetSide(controlPoints[index].previous);
            var sideOut = GetSide(index);
            var dirIn   = sideIn.DirectionAt(1);
            var dirOut  = sideOut.DirectionAt(0);
            var turn    = math.atan2(Cross(dirIn, dirOut), math.dot(dirIn, dirOut));
            if (math.abs(turn) < kMinTurn || math.abs(turn) > math.PI - kMinTurn)
                return 0;
            // the circle is on the inside of the turn
            var inside = turn > 0 ? 1f : -1f;
            var on     = incoming ? sideIn  : sideOut;
            var other  = incoming ? sideOut : sideIn;
            var point  = on.PointAt(t);
            var normal = Left(on.DirectionAt(t)) * inside;

            if (!other.curved)
            {
                // (point + normal r - q).m = r, m being the other side's normal toward the circle and q a point of it
                var m = Left(math.normalizesafe(other.p3 - other.p0)) * inside;
                var denominator = 1 - math.dot(normal, m);
                if (!(denominator > 0))
                    return 0;
                var radius = math.dot(point - other.p0, m) / denominator;
                return radius > 0 ? radius : 0;
            }

            if (!(SignedDistance(other, point, inside) > 0))
                return 0;
            var lo = 0f;
            var hi = math.max(math.distance(point, other.PointAt(incoming ? 0 : 1)), kMinRadius);
            var grow = 0;
            for (; grow < kSearchSteps && SignedDistance(other, point + normal * hi, inside) > hi; grow++)
            {
                lo = hi;
                hi *= 2;
            }
            if (grow == kSearchSteps)
                return 0;
            for (int step = 0; step < kSearchSteps; step++)
            {
                var mid = (lo + hi) * 0.5f;
                if (SignedDistance(other, point + normal * mid, inside) > mid)
                    lo = mid;
                else
                    hi = mid;
            }
            return (lo + hi) * 0.5f;
        }

        // how far position is from a side, positive on the inside of the corner's turn (inside: 1 turning left, -1 right)
        static float SignedDistance(in Side side, float2 position, float inside)
        {
            var distance = side.Distance(position, out var t);
            var offset   = position - side.PointAt(t);
            return math.dot(offset, Left(side.DirectionAt(t))) * inside >= 0 ? distance : -distance;
        }

        // Whether the arc of radius cuts position off the corner at point. Seen from the arc's center: past an end of the
        // arc, when it is on the point's side of the line from the center to that end; in the arc's angle, when it is
        // outside the circle. That is measured from the arc's end nearest to it, E: |p - c|^2 - r^2 = |p - E|^2 -
        // 2 (p - E).(c - E). Measured from the center, a position on a side next to where the arc meets it would be too
        // close to the circle to tell in floats. Where no circle of that radius fits along the sides, as if it does
        static bool CutsOff(in Side incoming, in Side outgoing, float radius, float2 point, float2 position)
        {
            if (!Fillet(incoming, outgoing, radius, out var corner) || !corner.rounded)
                return true;
            var middle   = corner.PointOnArc(0.5f) - corner.center;
            var to       = position - corner.center;
            var fraction = 0.5f + math.atan2(Cross(middle, to), math.dot(middle, to)) / corner.sweep;
            var end      = fraction < 0.5f ? corner.start : corner.end;
            if (fraction < 0 || fraction > 1)
            {
                var radial = end - corner.center;
                return Cross(radial, to) * Cross(radial, point - corner.center) >= 0;
            }
            var fromEnd = position - end;
            return math.lengthsq(fromEnd) >= 2 * math.dot(fromEnd, corner.center - end);
        }

        // an arc's parts: an even number, so that its halves meet at a vertex
        static int EvenParts(int parts) => math.max(2, parts + (parts & 1));

        // how far a part of an arc turns, at most, for curveSegments parts to a quarter turn
        internal static float QuarterTurnPart(int curveSegments) => (math.PI / 2) / curveSegments;

        // how many parts an arc is cut into, none turning more than partTurn (radians)
        internal static int ArcParts(in Corner corner, float partTurn) => EvenParts((int)math.ceil(math.abs(corner.sweep) / partTurn - 1e-4f));

        // a big arc's parts turn at least this much less than a quarter turn in curveSegments parts
        const float kMaxPartsScale = 4;

        // How far a part of an arc of radius turns, at most, for it to stray as far from its circle as a part of a quarter
        // turn in curveSegments parts does on a radius of 1: smaller arcs get fewer parts, bigger ones more, up to
        // kMaxPartsScale times as many. A part turning a stays 2 r sin^2(a / 4) inside its circle
        internal static float SizedPartTurn(float radius, int curveSegments)
        {
            var quarterPart = QuarterTurnPart(curveSegments);
            if (!(radius > 0))
                return math.PI;
            var sin = math.sin(quarterPart / 4) / math.sqrt(radius);
            var turn = sin < 1 ? 4 * math.asin(sin) : math.PI;
            return math.clamp(turn, quarterPart / kMaxPartsScale, math.PI);
        }

        // how many parts an arc is cut into for curveSegments, by its size
        internal static int SizedArcParts(in Corner corner, int curveSegments) => ArcParts(corner, SizedPartTurn(math.distance(corner.start, corner.center), curveSegments));

        // A rounded corner's arc in parts: its first half the side coming in, its second half the side going out. Without
        // its end where the side going out is used up: the next corner's arc starts there
        static void AddArc(in Corner corner, int sideIn, int sideOut, int parts, bool withEnd, ref UnsafeList<SegmentVertex> vertices)
        {
            vertices.Add(new SegmentVertex { position = corner.start, segmentIndex = sideIn });
            for (int n = 1; n < parts; n++)
                vertices.Add(new SegmentVertex { position = corner.PointOnArc(n / (float)parts), segmentIndex = n < parts / 2 ? sideIn : sideOut });
            if (withEnd)
                vertices.Add(new SegmentVertex { position = corner.end, segmentIndex = sideOut });
        }
    
        // The outlines, one after the other, where each ends added to vertexEnds: each corner (its point, or its arc), then
        // the side from it to the next. A rounded corner's arc is
        // cut into an even number of parts, none turning more than maxTurn (radians), or by its size for curveSegments
        // without maxTurn (SizedPartTurn). A curved side is cut likewise (AddCurve). Without either nothing is curved or
        // rounded. The mirror images of an outline, when they are asked for, come right after it
        void AddOutlines(int curveSegments, float maxTurn, bool withMirrorImages, NativeList<int> vertexEnds, ref UnsafeList<SegmentVertex> vertices)
        {
            var count = controlPoints.Length;
            var byTurn = maxTurn > 0;
            if (count == 0)
                return;
            if (!byTurn && curveSegments <= 0)
            {
                for (int o = 0, i = 0; o < outlineEnds.Length; o++)
                {
                    var start = vertices.Length;
                    for (; i < outlineEnds[o]; i++)
                        vertices.Add(new SegmentVertex { position = controlPoints[i].position, segmentIndex = i });
                    EndOutline(o, start, withMirrorImages, vertexEnds, ref vertices);
                }
                return;
            }

            using var sides   = new NativeArray<Side>(count, Allocator.Temp);
            using var corners = new NativeArray<Corner>(count, Allocator.Temp);
            using var usedUp  = new NativeArray<bool>(count, Allocator.Temp);
            GetSidesAndCorners(sides, corners, usedUp);

            var partsSoFar = new NativeArray<float>(kTurnSamples + 1, Allocator.Temp);
            var outlineStart = 0;
            for (int i = 0, outline = 0; i < count; i++)
            {
                if (i == outlineEnds[outline])
                {
                    EndOutline(outline, outlineStart, withMirrorImages, vertexEnds, ref vertices);
                    outlineStart = vertices.Length;
                    outline++;
                }
                var corner = corners[i];
                var sideIn = controlPoints[i].previous;
                if (corner.rounded)
                {
                    var parts = byTurn ? ArcParts(corner, maxTurn) : SizedArcParts(corner, curveSegments);
                    AddArc(corner, sideIn, i, parts, !usedUp[i], ref vertices);
                } else if (!usedUp[i])
                    vertices.Add(new SegmentVertex { position = controlPoints[i].position, segmentIndex = i });
                // else the next corner's arc starts on this point, with the same side

                var side = sides[i];
                if (!side.curved || usedUp[i])
                    continue;
                var from = corner.tOut;
                var to   = corners[controlPoints[i].next].tIn;
                AddCurve(side, from, to, maxTurn, curveSegments, i, partsSoFar, ref vertices);
            }
            EndOutline(outlineEnds.Length - 1, outlineStart, withMirrorImages, vertexEnds, ref vertices);
            partsSoFar.Dispose();
        }

        // an outline's vertices are there, from start to the last
        void EndOutline(int outline, int start, bool withMirrorImages, NativeList<int> vertexEnds, ref UnsafeList<SegmentVertex> vertices)
        {
            vertexEnds.Add(vertices.Length);
            if (withMirrorImages)
                AddMirrorImages(outline, start, vertexEnds, ref vertices);
        }

        // The part of a curved side from t = from to t = to, without its ends. By turn (maxTurn above 0) it is cut into as
        // many parts as it needs for none to turn more than maxTurn; otherwise as an arc is for curveSegments, each piece
        // of it as one of an arc of its own bend and size (SizedPartTurn). The parts are spread so each is as much of a
        // part as the others
        static void AddCurve(in Side side, float from, float to, float maxTurn, int curveSegments, int segmentIndex, NativeArray<float> partsSoFar, ref UnsafeList<SegmentVertex> vertices)
        {
            // how many parts it takes by each sample
            partsSoFar[0] = 0;
            var prevPosition  = side.PointAt(from);
            var prevDirection = side.DirectionAt(from);
            for (int s = 1; s <= kTurnSamples; s++)
            {
                var t         = math.lerp(from, to, s / (float)kTurnSamples);
                var position  = side.PointAt(t);
                var direction = side.DirectionAt(t);
                var turn      = math.abs(math.atan2(Cross(prevDirection, direction), math.dot(prevDirection, direction)));
                var parts     = 0.0f;
                if (turn > 0)
                {
                    var partTurn = maxTurn > 0 ? maxTurn : SizedPartTurn(math.distance(prevPosition, position) / turn, curveSegments);
                    parts = turn / partTurn;
                }
                partsSoFar[s] = partsSoFar[s - 1] + parts;
                prevPosition  = position;
                prevDirection = direction;
            }

            var total = partsSoFar[kTurnSamples];
            var count = (int)math.ceil(total - 1e-4f);
            for (int n = 1, s = 1; n < count; n++)
            {
                var target = total * n / count;
                while (s < kTurnSamples && partsSoFar[s] < target)
                    s++;
                var span = partsSoFar[s] - partsSoFar[s - 1];
                var fraction = (span > 0) ? (target - partsSoFar[s - 1]) / span : 0;
                var t = (s - 1 + fraction) / kTurnSamples;
                vertices.Add(new SegmentVertex { position = side.PointAt(math.lerp(from, to, t)), segmentIndex = segmentIndex });
            }
        }
    }
}
