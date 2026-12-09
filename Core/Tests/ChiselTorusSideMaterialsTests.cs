using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus's surfaces are where it starts and ends, then its sides: one for each piece round the ring, or one for each
    // side round the tube
    [TestFixture]
    public class ChiselTorusSideMaterialsTests
    {
        const int kCaps     = 2;
        const int kTubeSides = 6;

        // with straight sides along x, so it has pieces that are straight as well as curved
        static ChiselTorus Torus(TorusSideMaterials sideMaterials, float totalAngle = 360)
        {
            var settings = ChiselTorus.DefaultSettings;
            settings.outerDiameter      = 4;
            settings.tubeWidth          = 1;
            settings.tubeHeight         = 1;
            settings.horizontalSegments = 8;
            settings.verticalSegments   = kTubeSides;
            settings.straightLengthX    = 1;
            settings.totalAngle         = totalAngle;
            settings.sideMaterials      = sideMaterials;
            return settings;
        }

        static float3 Center(Face face)
        {
            var sum = float3.zero;
            foreach (var corner in face.corners)
                sum += corner;
            return sum / face.corners.Length;
        }

        // where a face is round the tube: from its lowest corner to its highest, on the tube's outside or inside. The
        // tube's corners are as high on every piece; a flat face is on neither
        static float3 AroundTheTube(Face face)
        {
            var low  = float.PositiveInfinity;
            var high = float.NegativeInfinity;
            foreach (var corner in face.corners)
            {
                low  = math.min(low,  corner.y);
                high = math.max(high, corner.y);
            }
            var outward = math.dot(face.plane.xz, math.normalizesafe(Center(face).xz));
            return new float3(low, high, outward > 1e-3f ? 1 : outward < -1e-3f ? -1 : 0);
        }

        [Test]
        public void ByDefault_ItsSides_AreRoundTheRing()
        {
            var settings = ChiselTorus.DefaultSettings;
            Assert.That(settings.sideMaterials, Is.EqualTo(TorusSideMaterials.RoundTheRing));
            Assert.That(settings.GetSurfaceName(0), Is.EqualTo("Start"));
            Assert.That(settings.GetSurfaceName(1), Is.EqualTo("End"));
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void RoundTheRing_EachPiece_HasASurfaceOfItsOwn(float totalAngle)
        {
            var settings = Torus(TorusSideMaterials.RoundTheRing, totalAngle);
            var brushes  = Of(settings);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + brushes.Count), "a side for each piece");
            for (int b = 0; b < brushes.Count; b++)
            {
                var tubeFaces = 0;
                foreach (var face in brushes[b])
                {
                    if (face.surface < kCaps)
                        continue;
                    Assert.That(face.surface, Is.EqualTo(kCaps + b), $"piece {b}");
                    tubeFaces++;
                }
                Assert.That(tubeFaces, Is.EqualTo(kTubeSides), $"piece {b}'s tube");
            }
            for (int i = 0; i < brushes.Count; i++)
                Assert.That(settings.GetSurfaceName(kCaps + i), Is.EqualTo(ChiselSurfaceNames.Side(i + 1)));
            Assert.That(settings.GetSurfaceName(kCaps + brushes.Count), Is.Null);
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void RoundTheTube_EachSideOfIt_HasASurfaceOfItsOwn_AllTheWayRound(float totalAngle)
        {
            var settings = Torus(TorusSideMaterials.RoundTheTube, totalAngle);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + kTubeSides), "a side for each side of the tube");
            var facing = new Dictionary<int, float3>();
            foreach (var brush in Of(settings))
            {
                var used = new HashSet<int>();
                foreach (var face in brush)
                {
                    if (face.surface < kCaps)
                        continue;
                    Assert.That(face.surface, Is.LessThan(kCaps + kTubeSides));
                    Assert.That(used.Add(face.surface), Is.True, $"surface {face.surface} once on each piece");
                    var around = AroundTheTube(face);
                    if (facing.TryGetValue(face.surface, out var first))
                        Assert.That(math.distance(around, first), Is.LessThan(kEpsilon), $"surface {face.surface} is at the same place round the tube");
                    else
                        facing.Add(face.surface, around);
                }
                Assert.That(used.Count, Is.EqualTo(kTubeSides));
            }
            for (int i = 0; i < kTubeSides; i++)
                Assert.That(settings.GetSurfaceName(kCaps + i), Is.EqualTo(ChiselSurfaceNames.Side(i + 1)));
            Assert.That(settings.GetSurfaceName(kCaps + kTubeSides), Is.Null);
        }

        // where a part of a ring starts and ends keeps its own surfaces
        [Test]
        public void APartOfARing_KeepsItsStartAndEnd([Values] TorusSideMaterials sideMaterials)
        {
            var settings = Torus(sideMaterials, 270);
            var brushes  = Of(settings);
            Assert.That(brushes[0].Exists(face => face.shown && face.surface == 0), Is.True, "start");
            Assert.That(brushes[brushes.Count - 1].Exists(face => face.shown && face.surface == 1), Is.True, "end");
            Assert.That(settings.IsSurfaceUsed(0) && settings.IsSurfaceUsed(1), Is.True);
        }
    }
}
