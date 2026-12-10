using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus with straight sides is a torus split at every 90 degrees, with a straight piece of tube put in between: the
    // pieces along x where it is split at 90 and 270 degrees, those along z where it is split at 0 and 180 degrees
    [TestFixture]
    public class ChiselTorusStraightSidesTests
    {
        const int kCaps = 2; // the surfaces where the torus starts and ends come first

        static ChiselTorus Torus(float straightX, float straightZ, int segments = 8, float startAngle = 0, float totalAngle = 360, bool elliptical = false,
                                 float startStraight = 0, float endStraight = 0)
        {
            var settings = ChiselTorus.DefaultSettings;
            settings.outerDiameter      = 4;
            settings.isElliptical       = elliptical;
            settings.outerDiameterZ     = elliptical ? 3 : 4;
            settings.tubeWidth          = 1;
            settings.tubeHeight         = 0.5f;
            settings.horizontalSegments = segments;
            settings.straightLengthX    = straightX;
            settings.straightLengthZ    = straightZ;
            TorusEnds.Set(ref settings, startAngle, totalAngle, startStraight, endStraight);
            return settings;
        }

        [TestCase(2, 0)]
        [TestCase(0, 1.5f)]
        [TestCase(2, 1.5f)]
        public void ItsStraightSides_MakeItLongerByTheirLength(float straightX, float straightZ)
        {
            var (min, max) = Extents(Of(Torus(straightX, straightZ)));
            Assert.That(max.x - min.x, Is.EqualTo(4 + straightX).Within(kEpsilon), "width");
            Assert.That(max.z - min.z, Is.EqualTo(4 + straightZ).Within(kEpsilon), "depth");
            Assert.That(max.y - min.y, Is.EqualTo(0.5f).Within(kEpsilon), "height");
        }

        // A straight piece is a brush of its own, and a segment it splits is two; starting where a straight side is, it has
        // all of it, and ending where one is, none. The segments are as long as a full ring's, counted from where it starts;
        // a corner between two that would be less than a quarter of a segment from where it ends, or from a straight side,
        // is left out
        [TestCase(8,  0, 360, 0, 0, ExpectedResult = 8)]
        [TestCase(8,  0, 360, 2, 0, ExpectedResult = 10)]
        [TestCase(8,  0, 360, 2, 1, ExpectedResult = 12)]
        [TestCase(6,  0, 360, 2, 0, ExpectedResult = 10)]
        [TestCase(6,  0, 360, 0, 1, ExpectedResult = 8)]
        [TestCase(8, 10, 360, 2, 1, ExpectedResult = 13)]
        [TestCase(8,  0,  90, 2, 1, ExpectedResult = 3)]
        [TestCase(4,  0, 180, 2, 1, ExpectedResult = 4)]
        [TestCase(8,  0, 270, 2, 1, ExpectedResult = 9)]
        // also where straight sides are at negative angles
        [TestCase(8, -90, 180, 2, 1, ExpectedResult = 6)]
        [TestCase(8, -180, 360, 2, 1, ExpectedResult = 12)]
        [TestCase(8, -100, 200, 2, 1, ExpectedResult = 9)]
        // a part of a ring: the last segment cut short where it ends, or longer than the others where that would be little
        [TestCase(8,  0, 110, 0, 0, ExpectedResult = 3)]
        [TestCase(8,  0, 100, 0, 0, ExpectedResult = 2)]
        [TestCase(8,  0, 90.2f, 0, 0, ExpectedResult = 2)]
        [TestCase(16, 0, 91, 0, 0, ExpectedResult = 4)]
        public int ItHasABrushForEachSegmentAndStraightPiece(int segments, float startAngle, float totalAngle, float straightX, float straightZ)
        {
            return Of(Torus(straightX, straightZ, segments, startAngle, totalAngle)).Count;
        }

        [Test]
        public void ItsBrushes_AreConvexWithFlatFaces([Values(3, 5, 8, 13)] int segments, [Values(0, 10, 90)] float startAngle,
                                                      [Values(360, 200)] float totalAngle, [Values] bool elliptical)
        {
            AssertConvexAndPlanar(Of(Torus(1.5f, 0.75f, segments, startAngle, totalAngle, elliptical)));
        }

        static bool Same(float3[] a, float3[] b)
        {
            if (a.Length != b.Length)
                return false;
            foreach (var corner in a)
            {
                var found = false;
                foreach (var other in b)
                    found |= math.distance(corner, other) < kEpsilon;
                if (!found)
                    return false;
            }
            return true;
        }

        // every piece's end is where the next one starts, except where the torus starts and ends; going all the way round
        // from a straight side, also where it starts and ends on it, unless it ends somewhere else on it
        [TestCase(0, 360, 0, 0, ExpectedResult = 0)]
        [TestCase(10, 360, 0, 0, ExpectedResult = 0)]
        [TestCase(10, 200, 0, 0, ExpectedResult = 2)]
        [TestCase(0, 360, 0.5f, 0.5f, ExpectedResult = 0)]
        [TestCase(0, 360, 0.5f, 1, ExpectedResult = 2)]
        [TestCase(0, 360, 0.5f, 0.2f, ExpectedResult = 2)]
        [TestCase(0, 270, 0.5f, 0.5f, ExpectedResult = 2)]
        public int ItsPieces_FollowOnWithoutGaps(float startAngle, float totalAngle, float startStraight, float endStraight)
        {
            return UnmatchedEnds(Of(Torus(2, 1, 8, startAngle, totalAngle, startStraight: startStraight, endStraight: endStraight)));
        }

        // Starting and ending anywhere, on a curve, at a straight side or along one: every brush is made, convex with flat
        // faces, and each piece goes on from where the one before it ends
        [Test]
        public void StartingAndEndingAnywhere_ItsBrushesAreMadeAndFollowOn([Values(5, 8, 16)] int segments, [Values(0, 0.3f, 1)] float along)
        {
            var startAngles = new[] { -270, -181, -180, -95, -90, -89.9f, -45, 0, 0.05f, 10, 44.9f, 90, 135.5f, 180, 269.99f, 270 };
            var totalAngles = new[] { 1, 30, 89.9f, 90, 91, 180, 271, 359.5f, 360 };
            foreach (var startAngle in startAngles)
            foreach (var totalAngle in totalAngles)
            {
                var settings = Torus(2, 1, segments, startAngle, totalAngle, startStraight: along, endStraight: along);
                var brushes = Of(settings);
                AssertConvexAndPlanar(brushes);
                var closed = BrushMeshFactory.TorusRing.IsClosed(in settings);
                Assert.That(UnmatchedEnds(brushes), Is.EqualTo(closed ? 0 : 2), $"from {startAngle} round {totalAngle}");
            }
        }

        // Starting a quarter of the way along its straight side along x at +z, from -x, and ending on a curve at 200 degrees:
        // as its straight sides get longer or shorter it still starts a quarter of the way along that side, and ends at 200
        // degrees
        [TestCase(2, 1)]
        [TestCase(4, 1)]
        [TestCase(2, 0)]
        [TestCase(0.5f, 3)]
        public void ItsEnds_StayOnTheirPieces_AsItsStraightSidesChange(float straightX, float straightZ)
        {
            var settings = Torus(2, 1, totalAngle: 200);
            settings.start = 2.25f;
            settings.straightLengthX = straightX;
            settings.straightLengthZ = straightZ;

            var start = Middle(Of(settings)[0].Find(face => face.surface == 0));
            Assert.That(start.x, Is.EqualTo(-0.25f * straightX).Within(kEpsilon), "a quarter of the way along the side");
            Assert.That(start.z, Is.GreaterThan(1), "on the side at +z");
            BrushMeshFactory.TorusRing.Ends(in settings, out _, out var to, out var closed);
            Assert.That(RingOutline.Angle(to), Is.EqualTo(200).Within(kEpsilon), "where it ends");
            Assert.That(closed, Is.False);
        }

        // starting and ending on its straight side along z at -x, from -0.5 to 0.5 along z, the end after the start: it is
        // one straight piece from one to the other, cut straight across
        [Test]
        public void StartingAndEndingOnOneStraightSide_ItIsOneStraightPiece()
        {
            var settings = Torus(2, 1);
            settings.start = 0.2f;
            settings.end   = 0.7f;
            var brushes = Of(settings);
            Assert.That(brushes.Count, Is.EqualTo(1));
            AssertConvexAndPlanar(brushes);
            foreach (var (surface, z) in new[] { (0, -0.3f), (1, 0.2f) })
            {
                var end = brushes[0].Find(face => face.surface == surface);
                foreach (var corner in end.corners)
                    Assert.That(corner.z, Is.EqualTo(z).Within(kEpsilon), $"its end {surface}, cut straight across");
            }
        }

        // ending before it starts, it goes on round past 0: from 270 degrees to 90, half way round
        [Test]
        public void EndingBeforeItStarts_ItGoesOnRoundPast0()
        {
            var settings = Torus(0, 0, 8);
            var outline  = BrushMeshFactory.TorusRing.Outline(in settings);
            settings.start = outline.Position(270, 0);
            settings.end   = outline.Position(90, 0);
            BrushMeshFactory.TorusRing.Ends(in settings, out var from, out var to, out var closed);
            Assert.That(RingOutline.Angle(from), Is.EqualTo(270).Within(kEpsilon), "where it starts");
            Assert.That(RingOutline.Angle(to),   Is.EqualTo(450).Within(kEpsilon), "where it ends, past 0");
            Assert.That(closed, Is.False);
            Assert.That(Of(settings).Count, Is.EqualTo(4), "a piece for each eighth");
        }

        // ending where it starts it goes all the way round, ending just after it, it goes round at least a degree
        [TestCase(0.001f)]
        [TestCase(0.0001f)]
        public void EndingJustAfterItStarts_ItGoesRoundAtLeastADegree(float after)
        {
            var settings = Torus(0, 0, 8);
            settings.start = 3.5f;
            settings.end   = 3.5f + after;
            settings.Validate();
            BrushMeshFactory.TorusRing.Ends(in settings, out var from, out var to, out var closed);
            Assert.That(closed, Is.False);
            Assert.That(RingOutline.Angle(to) - RingOutline.Angle(from), Is.EqualTo(1).Within(kEpsilon));
        }

        static float3 Middle(Face face)
        {
            var middle = float3.zero;
            foreach (var corner in face.corners)
                middle += corner;
            return middle / face.corners.Length;
        }

        // the ends of pieces that aren't where another piece ends
        static int UnmatchedEnds(List<List<Face>> brushes)
        {
            var unmatched = 0;
            for (int b = 0; b < brushes.Count; b++)
                foreach (var end in brushes[b])
                {
                    if (end.surface >= kCaps)
                        continue;
                    var matched = false;
                    for (int o = 0; o < brushes.Count; o++)
                        foreach (var other in brushes[o])
                            matched |= o != b && other.surface < kCaps && Same(end.corners, other.corners);
                    unmatched += matched ? 0 : 1;
                }
            return unmatched;
        }

        // Going round from 0 degrees to 270, with straight sides 2 long along x and 1 along z: it starts on the one along z
        // at -x, from -0.5 to 0.5 along z, and ends on the one along x at -z, from 1 to -1 along x. It starts and ends where on
        // them it is set to, with a piece for any of them it has
        [TestCase(0,    0,    9)]
        [TestCase(1,    0,    8)]
        [TestCase(0.25f, 0,   9)]
        [TestCase(0,    0.5f, 10)]
        [TestCase(1,    1,    9)]
        public void WhereItStartsAndEndsOnAStraightSide_ItHasThatMuchOfIt(float startStraight, float endStraight, int pieces)
        {
            var settings = Torus(2, 1, 8, 0, 270, startStraight: startStraight, endStraight: endStraight);
            var brushes = Of(settings);

            Assert.That(brushes.Count, Is.EqualTo(pieces), "pieces");
            var start = Middle(brushes[0].Find(face => face.surface == 0));
            var end   = Middle(brushes[^1].Find(face => face.surface == 1));
            Assert.That(start.z, Is.EqualTo(-0.5f + startStraight).Within(kEpsilon), "where it starts");
            Assert.That(start.x, Is.LessThan(-2), "on the side at -x");
            Assert.That(end.x, Is.EqualTo(1 - 2 * endStraight).Within(kEpsilon), "where it ends");
            Assert.That(end.z, Is.LessThan(-1), "on the side at -z");
        }

        // the outside of the straight piece in front, and how far the texture goes along it
        [Test]
        public void ItsStraightSide_IsFlat_AndItsTextureGoesAlongIt([Values] bool elliptical)
        {
            var brushes = Of(Torus(2, 0, elliptical: elliptical));
            var front   = Extents(brushes).max.z;
            var found   = 0;
            foreach (var brush in brushes)
                foreach (var face in brush)
                {
                    var flat = true;
                    foreach (var corner in face.corners)
                        flat &= math.abs(corner.z - front) < kEpsilon;
                    if (!flat)
                        continue;
                    float minX = float.MaxValue, maxX = float.MinValue, minU = float.MaxValue, maxU = float.MinValue;
                    for (int i = 0; i < face.corners.Length; i++)
                    {
                        minX = math.min(minX, face.corners[i].x); maxX = math.max(maxX, face.corners[i].x);
                        minU = math.min(minU, face.cornerUVs[i].x); maxU = math.max(maxU, face.cornerUVs[i].x);
                    }
                    Assert.That(minX, Is.EqualTo(-1).Within(kEpsilon), "where it starts");
                    Assert.That(maxX, Is.EqualTo(1).Within(kEpsilon), "where it ends");
                    Assert.That(maxU - minU, Is.EqualTo(2).Within(1e-3f), "the texture, as long as the side");
                    found++;
                }
            Assert.That(found, Is.EqualTo(1), "one flat face in front");
        }

        // Where it would be without its straight pieces, as seen from its middle
        static float2 Rounded(float2 point, float2 straight)
        {
            return math.sign(point) * math.max(0, math.abs(point) - straight * 0.5f);
        }

        // the texture goes on across the straight pieces, and is cut along one line inside the ring, as on a round one; going
        // all the way round it is also cut where the ring starts
        [Test]
        public void TheTubesFaces_MeetInItsUVs_ExceptAlongOneLineInside([Values(0, 20)] float startAngle, [Values(270, 200)] float totalAngle)
        {
            var settings = Torus(2, 1, 8, startAngle, totalAngle);
            var faces = new List<Face>();
            foreach (var brush in Of(settings))
                faces.AddRange(brush);
            var straight = new float2(2, 1);
            var middle   = (settings.outerDiameter - settings.tubeWidth) * 0.5f;
            var cuts     = new List<float>();
            var met      = 0;
            for (int a = 0; a < faces.Count; a++)
            for (int b = a + 1; b < faces.Count; b++)
            {
                if (faces[a].surface < kCaps || faces[b].surface < kCaps)
                    continue;
                for (int i = 0; i < faces[a].corners.Length; i++)
                for (int j = 0; j < faces[b].corners.Length; j++)
                {
                    var corner = faces[a].corners[i];
                    if (math.distance(corner, faces[b].corners[j]) > kEpsilon)
                        continue;
                    met++;
                    if (math.distance(faces[a].cornerUVs[i], faces[b].cornerUVs[j]) < 1e-3f)
                        continue;
                    Assert.That(math.length(Rounded(corner.xz, straight)), Is.LessThan(middle), $"the texture jumps outside, at {corner}");
                    if (!cuts.Exists(y => math.abs(y - corner.y) < kEpsilon))
                        cuts.Add(corner.y);
                }
            }
            Assert.That(met, Is.GreaterThan(0));
            Assert.That(cuts.Count, Is.LessThanOrEqualTo(1), "one line the texture is cut along");
        }

        [Test]
        public void NegativeLengths_AreNone()
        {
            var settings = Torus(-1, -2);
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.straightLengthX, Is.EqualTo(0));
            Assert.That(settings.straightLengthZ, Is.EqualTo(0));
        }
    }
}
