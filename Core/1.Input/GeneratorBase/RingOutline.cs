using Unity.Mathematics;

namespace Chisel.Core
{
    // An ellipse cut at every quarter turn, its quarters moved apart by straight sides: a rounded rectangle, a stadium, or
    // without straight sides the ellipse itself. In its own plane x is where the angle is 0, y where it is 90 degrees.
    // A place on it is one number going round it, its position: each straight side and each quarter of the ellipse is one
    // unit long. From 2k to 2k + 1 is the straight side at k quarter turns, from its end before that angle to its end after
    // it; from 2k + 1 to 2k + 2 the quarter of the ellipse after it. Going round once is kTurn, and a position a turn
    // further on is the same place a turn further round. A straight side without length is one place, at 2k + 1
    public readonly struct RingOutline
    {
        public const float kTurn = 8;

        // in degrees: an angle this near a quarter turn is there, as an angle that is the sum of two others can be off by a
        // little
        const float kOnSide = 1e-3f;
        // in quarter turns, and of a straight side: this near one of its ends is at that end, so no piece cut there is a
        // sliver too thin to be a brush
        const float kNearSide = 1 / 180.0f;

        // the ellipse's radius along x and along y
        public readonly float2 radius;
        // the lengths of the straight sides along x, at 90 and 270 degrees, and of those along y, at 0 and 180 degrees
        public readonly float2 straight;

        public RingOutline(float2 radius, float2 straight)
        {
            this.radius   = radius;
            this.straight = math.max(straight, 0);
        }

        // the length of the straight side at k quarter turns
        public float SideLength(int k) => (k & 1) == 0 ? straight.y : straight.x;

        // The position at an angle in degrees: on a straight side, along says where on it, from its end before the angle (0)
        // to its end after it (1)
        public float Position(float angle, float along)
        {
            var quarters = angle / 90;
            var k        = math.round(quarters);
            var off      = math.abs(quarters - k);
            if (SideLength((int)k) > 0 ? off <= kNearSide : off * 90 <= kOnSide)
            {
                if (SideLength((int)k) <= 0)
                    return 2 * k + 1;
                along = math.saturate(along);
                along = along < kNearSide ? 0 : (along > 1 - kNearSide ? 1 : along);
                return 2 * k + along;
            }
            var quarter = math.floor(quarters);
            return 2 * quarter + 1 + (quarters - quarter);
        }

        // The place a position is at, from 0 to a turn. On a straight side without length, that side's one place. Next to
        // an end of a straight side, or of a quarter where a straight side is, at that end, so no piece cut there is a
        // sliver too thin to be a brush; next to the end of a quarter without one, at it, as an angle is
        public float Place(float position)
        {
            position -= kTurn * math.floor(position / kTurn);
            var k    = math.floor(position * 0.5f);
            var rest = position - 2 * k;
            float place;
            if (rest <= 1)
            {
                if (SideLength((int)k) <= 0)
                    return 2 * k + 1;
                place = 2 * k + (rest < kNearSide ? 0 : (rest > 1 - kNearSide ? 1 : rest));
            } else
            {
                var part = rest - 1;
                if (part <= Near(k))
                    return 2 * k + 1;
                if (1 - part <= Near(k + 1))
                    return Place(2 * k + 2);
                place = position;
            }
            return place >= kTurn ? place - kTurn : place;
        }

        // in quarters: how near the straight side at k quarter turns a place on a quarter is at it
        float Near(float k) => SideLength((int)k) > 0 ? kNearSide : kOnSide / 90;

        // the number of its pieces: its four quarters, and its straight sides that have length
        public int PieceCount => 4 + (straight.x > 0 ? 2 : 0) + (straight.y > 0 ? 2 : 0);

        // How far round it the place at a position is, from 0 to 1 from position 0: each of its pieces an equal part, its
        // quarters and its straight sides alike, whatever their lengths
        public float PartOf(float position)
        {
            return Pieces(Place(position)) / PieceCount;
        }

        // How many of its pieces (see PieceCount) a position is past position 0, less than none before it. Unlike a
        // position it goes straight on past a straight side without length, so it is what a drag round it adds up
        public float Pieces(float position)
        {
            var k     = math.floor(position * 0.5f);
            var rest  = position - 2 * k;
            // of the sides before the one at k, ceil(k / 2) are along y and floor(k / 2) along x
            var sides = (straight.y > 0 ? math.ceil(k * 0.5f) : 0) + (straight.x > 0 ? math.floor(k * 0.5f) : 0);
            var side  = SideLength((int)k) > 0 ? math.min(rest, 1) : 0;
            return k + sides + side + math.max(0, rest - 1);
        }

        // The position this many of its pieces past position 0 (see Pieces)
        public float AtPieces(float pieces)
        {
            var turns = math.floor(pieces / PieceCount);
            return kTurn * turns + AtPart(pieces / PieceCount - turns);
        }

        // The position a part of the way round is at (see PartOf); a whole turn more or less is the same place
        public float AtPart(float part)
        {
            var units = (part - math.floor(part)) * PieceCount;
            for (int k = 0; k < 4; k++)
            {
                if (SideLength(k) > 0)
                {
                    if (units <= 1)
                        return 2 * k + units;
                    units -= 1;
                }
                if (units <= 1)
                    return 2 * k + 1 + units;
                units -= 1;
            }
            return 0;
        }

        // The angle in degrees at a position; all along a straight side, the angle it is at
        public static float Angle(float position)
        {
            var k    = math.floor(position * 0.5f);
            var rest = position - 2 * k;
            return 90 * (k + math.max(0, rest - 1));
        }

        // Where on the straight side at its angle a position is, from its end before the angle (0) to its end after it (1);
        // past it, on the quarter after it, 1
        public static float Along(float position)
        {
            var k = math.floor(position * 0.5f);
            return math.min(1, position - 2 * k);
        }

        // The place across from where a position is: on a straight side with length, the same place on the side across,
        // straight across from it; otherwise half a turn round
        public float Across(float position)
        {
            var place = Place(position);
            var across = OnSide(place, out var k) && SideLength((int)k) > 0
                ? 2 * (k + 2) + (1 - (place - 2 * k))
                : place + kTurn * 0.5f;
            return across >= kTurn ? across - kTurn : across;
        }

        // Whether a position is on a straight side, at either of its ends too, and which one: at k quarter turns
        public static bool OnSide(float position, out float k)
        {
            k = math.floor(position * 0.5f);
            return position - 2 * k <= 1;
        }

        // how far a position is from another going the short way round, as a drag that turns on past a full turn adds up
        public static float Turned(float from, float to)
        {
            var turned = to - from;
            return turned - kTurn * math.round(turned / kTurn);
        }

        // the signs along x and y of the quarter from k to k + 1 quarter turns
        static float2 QuarterSign(float k)
        {
            var quarter = (int)(k - 4 * math.floor(k * 0.25f));
            return quarter switch { 0 => new float2(1, 1), 1 => new float2(-1, 1), 2 => new float2(-1, -1), _ => new float2(1, -1) };
        }

        // the point on the ellipse at k quarter turns, exactly
        float2 QuarterPoint(float k)
        {
            var quarter = (int)(k - 4 * math.floor(k * 0.25f));
            return quarter switch { 0 => new float2(radius.x, 0), 1 => new float2(0, radius.y), 2 => new float2(-radius.x, 0), _ => new float2(0, -radius.y) };
        }

        // how far the place at a position is moved out from the ellipse by the straight sides
        public float2 Offset(float position)
        {
            var k    = math.floor(position * 0.5f);
            var rest = position - 2 * k;
            var sign = rest < 1 ? math.lerp(QuarterSign(k - 1), QuarterSign(k), rest) : QuarterSign(k);
            return sign * straight * 0.5f;
        }

        public float2 Point(float position)
        {
            var k    = math.floor(position * 0.5f);
            var rest = position - 2 * k;
            if (rest <= 1)
                return QuarterPoint(k) + Offset(position);
            math.sincos(math.radians(90 * (k + rest - 1)), out var sin, out var cos);
            return new float2(cos, sin) * radius + Offset(position);
        }

        // The position of the place on it a point is nearest to, from 0 to a turn: beside a straight side, where on that
        // side it is; otherwise where a line from the middle of its quarter's ellipse crosses it
        public float PositionOf(float2 point)
        {
            var half    = straight * 0.5f;
            var rounded = math.sign(point) * math.max(0, math.abs(point) - half);
            if (rounded.x == 0 && rounded.y == 0)
            {
                if (math.all(straight <= 0))
                    return 1;
                // between all its straight sides: on the nearest one, those along x unless one along y is nearer
                var toSide = radius + half - math.abs(point);
                if (straight.x <= 0 || (straight.y > 0 && toSide.x < toSide.y))
                    rounded.x = point.x >= 0 ? 1 : -1;
            }
            if (rounded.x == 0)
                return OnSide(point.y > 0 ? 1 : 3, point);
            if (rounded.y == 0)
                return OnSide(point.x > 0 ? 0 : 2, point);

            var angle   = math.degrees(math.atan2(rounded.y * radius.x, rounded.x * radius.y));
            if (angle < 0)
                angle += 360;
            var quarter = math.min(3, math.floor(angle / 90));
            return 2 * quarter + 1 + (angle / 90 - quarter);
        }

        float OnSide(int k, float2 point)
        {
            if (SideLength(k) <= 0)
                return 2 * k + 1;
            var from = Point(2 * k);
            var side = Point(2 * k + 1) - from;
            return 2 * k + math.saturate(math.dot(point - from, side) / math.lengthsq(side));
        }

        // The lengths of the straight sides from position 0 to a position, going round; going back, less than none
        public float StraightBefore(float position)
        {
            var k    = math.floor(position * 0.5f);
            var rest = position - 2 * k;
            // of the sides from 0 up to the one at k, ceil(k / 2) are along y and floor(k / 2) along x
            return math.ceil(k * 0.5f) * straight.y + math.floor(k * 0.5f) * straight.x + math.min(1, rest) * SideLength((int)k);
        }
    }
}
