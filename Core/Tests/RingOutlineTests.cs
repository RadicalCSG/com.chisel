using NUnit.Framework;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // An ellipse 2 by 1.2 with straight sides 1.5 long along x and 0.75 along y, and a place on it as one number going round
    [TestFixture]
    public class RingOutlineTests
    {
        const float kEpsilon = 1e-4f;

        static readonly RingOutline kOutline = new(new float2(2, 1.2f), new float2(1.5f, 0.75f));

        static void AreEqual(float2 expected, float2 actual, string message = null)
        {
            Assert.That(math.distance(expected, actual), Is.LessThan(kEpsilon), $"{message}: expected {expected}, was {actual}");
        }

        // the straight side at 0 degrees goes along y, at the ellipse's x moved out by half the side along x
        [Test]
        public void ItsStraightSides_AreBetweenItsQuarters()
        {
            AreEqual(new float2(2.75f, -0.375f), kOutline.Point(0), "the side at 0 degrees, its end before");
            AreEqual(new float2(2.75f,  0.375f), kOutline.Point(1), "the side at 0 degrees, its end after");
            AreEqual(new float2( 0.75f, 1.575f), kOutline.Point(2), "the side at 90 degrees, its end before");
            AreEqual(new float2(-0.75f, 1.575f), kOutline.Point(3), "the side at 90 degrees, its end after");
            AreEqual(new float2(0, 1.575f), kOutline.Point(2.5f), "halfway along the side at 90 degrees");
        }

        // each quarter is the ellipse's, moved out by half the straight sides
        [TestCase(30)]
        [TestCase(135)]
        [TestCase(260)]
        public void ItsQuarters_AreTheEllipsesMovedOut(float angle)
        {
            var position = kOutline.Position(angle, 0);
            math.sincos(math.radians(angle), out var sin, out var cos);
            var onEllipse = new float2(cos * 2, sin * 1.2f);
            AreEqual(onEllipse + math.sign(onEllipse) * new float2(0.75f, 0.375f), kOutline.Point(position));
        }

        [TestCase(0.0f)]
        [TestCase(0.3f)]
        [TestCase(1.0f)]
        [TestCase(1.4f)]
        [TestCase(2.6f)]
        [TestCase(3.9f)]
        [TestCase(5.5f)]
        [TestCase(6.0f)]
        [TestCase(7.25f)]
        public void APointAtAPosition_IsNearestThere(float position)
        {
            Assert.That(kOutline.PositionOf(kOutline.Point(position)), Is.EqualTo(position).Within(kEpsilon));
        }

        // beside a straight side, further out or further in, it is the same place on it
        [TestCase(0.4f, 0.5f)]
        [TestCase(2.8f, -0.3f)]
        [TestCase(4.3f, 2)]
        public void APointBesideAStraightSide_IsThePlaceOnItItIsBeside(float position, float outwards)
        {
            var point = kOutline.Point(position);
            // the sides at 0 and 180 degrees face along x, those at 90 and 270 along y
            var k     = (int)math.floor(position * 0.5f);
            var side  = (k & 1) == 0 ? new float2(math.sign(point.x), 0) : new float2(0, math.sign(point.y));
            Assert.That(kOutline.PositionOf(point + side * outwards), Is.EqualTo(position).Within(kEpsilon));
        }

        // between all its straight sides, nearest the one along x above it
        [Test]
        public void APointBetweenItsStraightSides_IsOnTheNearestOne()
        {
            Assert.That(kOutline.PositionOf(new float2(0.25f, 0.3f)), Is.EqualTo(2 + (0.75f - 0.25f) / 1.5f).Within(kEpsilon));
            Assert.That(kOutline.PositionOf(new float2(0.7f, -0.1f)), Is.EqualTo(6 + (0.7f + 0.75f) / 1.5f).Within(kEpsilon));
        }

        // an angle, and on a straight side where on it, is a position, and back
        [TestCase(0, 0.25f, 0.25f)]
        [TestCase(90, 1, 3)]
        [TestCase(45, 0, 1.5f)]
        [TestCase(-90, 0.5f, -1.5f)]
        [TestCase(405, 0.5f, 9.5f)]
        [TestCase(-30, 0, -1 / 3.0f)]
        public void AnAngle_IsAPosition_AndBack(float angle, float along, float position)
        {
            Assert.That(kOutline.Position(angle, along), Is.EqualTo(position).Within(kEpsilon), "its position");
            Assert.That(RingOutline.Angle(position), Is.EqualTo(angle).Within(kEpsilon), "its angle");
            if (math.frac(position * 0.5f) < 0.5f)
                Assert.That(RingOutline.Along(position), Is.EqualTo(along).Within(kEpsilon), "where on its side");
        }

        // the sum of two angles a little off a quarter turn is still on the straight side there
        [Test]
        public void AnAngleALittleOffAQuarterTurn_IsOnTheStraightSideThere()
        {
            Assert.That(kOutline.Position(-89.7f + 179.7f, 0.5f), Is.EqualTo(2.5f).Within(kEpsilon));
        }

        // half a degree or less from a straight side is on it, and a little from one of its ends is at that end; without a
        // straight side there, it is where it is
        [Test]
        public void AnAngleNearAStraightSide_IsOnIt()
        {
            Assert.That(kOutline.Position(269.6f, 0.3f), Is.EqualTo(6.3f).Within(kEpsilon), "near the side");
            Assert.That(kOutline.Position(-89.4f, 0.3f), Is.EqualTo(-1 + 0.6f / 90).Within(kEpsilon), "further from it");
            Assert.That(kOutline.Position(0, 0.004f), Is.EqualTo(0), "near its end");
            Assert.That(kOutline.Position(0, 0.997f), Is.EqualTo(1), "near its other end");
            var round = new RingOutline(new float2(2, 1.2f), float2.zero);
            Assert.That(round.Position(90.3f, 0), Is.EqualTo(3 + 0.3f / 90).Within(kEpsilon), "without a straight side");
        }

        // a straight side without length is one place, where the quarter after it starts
        [Test]
        public void AStraightSideWithoutLength_IsOnePlace()
        {
            var round = new RingOutline(new float2(2, 1.2f), new float2(1.5f, 0));
            Assert.That(round.Position(0, 0.3f), Is.EqualTo(1), "its position");
            Assert.That(round.Position(180, 1), Is.EqualTo(5), "its position");
            Assert.That(round.Position(90, 0.3f), Is.EqualTo(2.3f).Within(kEpsilon), "one with length");
            AreEqual(round.Point(0), round.Point(1), "its ends");
            Assert.That(round.PositionOf(round.Point(1)), Is.EqualTo(1).Within(kEpsilon), "the place it is");
        }

        [Test]
        public void AFullTurn_IsTheSamePlace()
        {
            AreEqual(kOutline.Point(2.5f), kOutline.Point(2.5f + RingOutline.kTurn));
            AreEqual(kOutline.Point(5.3f), kOutline.Point(5.3f - 2 * RingOutline.kTurn));
        }

        // the straight sides from position 0, the start of the side at 0 degrees, up to a position
        [TestCase(0, 0)]
        [TestCase(0.5f, 0.375f)]
        [TestCase(1.5f, 0.75f)]
        [TestCase(2.5f, 0.75f + 0.75f)]
        [TestCase(4, 0.75f + 1.5f)]
        [TestCase(8, 2 * (0.75f + 1.5f))]
        [TestCase(-1, 0)]
        [TestCase(-1.5f, -0.75f)]
        [TestCase(-3, -1.5f)]
        public void TheStraightSidesBeforeAPosition_AreAddedUp(float position, float length)
        {
            Assert.That(kOutline.StraightBefore(position), Is.EqualTo(length).Within(kEpsilon));
        }

        static readonly RingOutline kRound      = new(new float2(2, 1.2f), float2.zero);
        static readonly RingOutline kSidesAlongX = new(new float2(2, 1.2f), new float2(1.5f, 0));

        // A place's part of the way round counts each of its pieces as an equal part, its quarters and its straight sides
        // with length alike, whatever their lengths
        [TestCase(0.5f, 0.5f / 8)]
        [TestCase(2.5f, 2.5f / 8)]
        [TestCase(7,    7.0f / 8)]
        public void APartOfTheWayRound_CountsEachPieceAlike(float position, float part)
        {
            Assert.That(kOutline.PartOf(position), Is.EqualTo(part).Within(kEpsilon));
            Assert.That(kOutline.AtPart(part), Is.EqualTo(position).Within(kEpsilon));
        }

        // Straight sides without length aren't pieces: round, a quarter of the way round is a quarter turn
        [Test]
        public void StraightSidesWithoutLength_AreNoPartOfTheWayRound()
        {
            Assert.That(kRound.PieceCount, Is.EqualTo(4));
            Assert.That(kRound.PartOf(3), Is.EqualTo(0.25f).Within(kEpsilon), "90 degrees");
            Assert.That(RingOutline.Angle(kRound.AtPart(0.25f)), Is.EqualTo(90).Within(kEpsilon));
            Assert.That(RingOutline.Angle(kRound.AtPart(0.6f)), Is.EqualTo(216).Within(kEpsilon));
            Assert.That(kRound.PartOf(0.3f), Is.Zero, "on the side at 0 degrees without length: at 0 degrees");

            // with sides along x only, at 90 and 270 degrees: six pieces
            Assert.That(kSidesAlongX.PieceCount, Is.EqualTo(6));
            Assert.That(kSidesAlongX.AtPart(1 / 6.0f), Is.EqualTo(2).Within(kEpsilon), "the side at 90 degrees, its start");
            Assert.That(kSidesAlongX.AtPart(1.5f / 6), Is.EqualTo(2.5f).Within(kEpsilon), "halfway along it");
            Assert.That(kSidesAlongX.PartOf(5.5f), Is.EqualTo(3.5f / 6).Within(kEpsilon), "halfway round the quarter after 180 degrees");
        }

        // A place is where a position is, from 0 to a turn: on a side without length, its one place; next to the end of a
        // piece, at that end
        [TestCase(8.5f,             0.5f)]
        [TestCase(-1.5f,            6.5f)]
        [TestCase(0.001f,           0)]
        [TestCase(0.999f,           1)]
        [TestCase(1.002f,           1)]
        [TestCase(4.4f,             4.4f)]
        public void APlace_IsWhereAPositionIs(float position, float place)
        {
            Assert.That(kOutline.Place(position), Is.EqualTo(place).Within(kEpsilon));
        }

        [Test]
        public void APlaceOnASideWithoutLength_IsThatSidesOnePlace()
        {
            Assert.That(kRound.Place(0.3f), Is.EqualTo(1).Within(kEpsilon));
            Assert.That(kRound.Place(4.7f), Is.EqualTo(5).Within(kEpsilon));
            Assert.That(kSidesAlongX.Place(2.3f), Is.EqualTo(2.3f).Within(kEpsilon), "the side at 90 degrees has length");
            Assert.That(kRound.Place(1.999995f), Is.EqualTo(3).Within(kEpsilon), "the end of a quarter, at a side without length");
        }

        // Across from a place on a straight side is the same place on the side across, straight across from it; across
        // from a place on a quarter, half a turn round
        [TestCase(2.25f, 1, -1)]
        [TestCase(6.25f, 1, -1)]
        [TestCase(0.25f, -1, 1)]
        [TestCase(5,     -1, 1)]
        [TestCase(3.5f,  -1, -1)]
        [TestCase(7.9f,  -1, -1)]
        public void AcrossFromAPlace_IsStraightAcrossOnAStraightSide(float position, float x, float y)
        {
            var across = kOutline.Across(position);
            Assert.That(across, Is.InRange(0, RingOutline.kTurn), "from 0 to a turn");
            AreEqual(kOutline.Point(position) * new float2(x, y), kOutline.Point(across));
        }

        // a straight side without length is a place on a quarter
        [Test]
        public void AcrossFromASideWithoutLength_IsHalfATurnRound()
        {
            Assert.That(kRound.Across(1), Is.EqualTo(5).Within(kEpsilon));
            Assert.That(kRound.Across(0.4f), Is.EqualTo(5).Within(kEpsilon));
        }

        // dragged on past a full turn, the short way
        [TestCase(7.5f, 0.5f, 1)]
        [TestCase(0.5f, 7.5f, -1)]
        [TestCase(1, 3.5f, 2.5f)]
        [TestCase(9, 0.5f, -0.5f)]
        public void HowFarItTurned_IsTheShortWay(float from, float to, float turned)
        {
            Assert.That(RingOutline.Turned(from, to), Is.EqualTo(turned).Within(kEpsilon));
        }
    }
}
