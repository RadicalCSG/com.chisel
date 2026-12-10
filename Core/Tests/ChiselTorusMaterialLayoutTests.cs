using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A torus's surfaces are where it starts and ends, then its tube's, by its material layout: one for all of it, one for
    // each piece round the ring, one for each side round the tube, or one for each face
    [TestFixture]
    public class ChiselTorusMaterialLayoutTests
    {
        const int kCaps      = 2;
        const int kTubeSides = 6;

        // with straight sides along x, so it has pieces that are straight as well as curved
        static ChiselTorus Torus(TorusMaterialLayout materialLayout, float totalAngle = 360)
        {
            var settings = ChiselTorus.DefaultSettings;
            settings.outerDiameter      = 4;
            settings.tubeWidth          = 1;
            settings.tubeHeight         = 1;
            settings.horizontalSegments = 8;
            settings.verticalSegments   = kTubeSides;
            settings.straightLengthX    = 1;
            settings.materialLayout     = materialLayout;
            TorusEnds.Set(ref settings, 0, totalAngle);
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

        // by piece, its tube's faces in order round the tube (the faces after where the piece starts and ends)
        static List<List<Face>> TubeFaces(ChiselTorus settings)
        {
            var pieces = new List<List<Face>>();
            foreach (var brush in Of(settings))
                pieces.Add(brush.GetRange(kCaps, brush.Count - kCaps));
            foreach (var piece in pieces)
                Assert.That(piece.Count, Is.EqualTo(kTubeSides), "a face for each side of the tube");
            return pieces;
        }

        // the faces with the same surface are at the same place round the tube on every piece, and those that aren't aren't
        static void AssertSameSurface_SamePlaceRoundTheTube(List<List<Face>> pieces, System.Func<int, int, int> sideOf)
        {
            var places = new Dictionary<int, float3>();
            for (int p = 0; p < pieces.Count; p++)
            for (int t = 0; t < kTubeSides; t++)
            {
                var side   = sideOf(p, t);
                var around = AroundTheTube(pieces[p][t]);
                if (places.TryGetValue(side, out var first))
                    Assert.That(math.distance(around, first), Is.LessThan(kEpsilon), $"side {side} is at the same place round the tube");
                else
                    places.Add(side, around);
            }
            Assert.That(places.Count, Is.EqualTo(kTubeSides));
        }

        [Test]
        public void ByDefault_ItHasASurfacePerPiece()
        {
            var settings = ChiselTorus.DefaultSettings;
            Assert.That(settings.materialLayout, Is.EqualTo(TorusMaterialLayout.PerPiece));
            Assert.That(settings.GetSurfaceName(0), Is.EqualTo("Start"));
            Assert.That(settings.GetSurfaceName(1), Is.EqualTo("End"));
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void OneMaterial_AllOfTheTube_HasOneSurface(float totalAngle)
        {
            var settings = Torus(TorusMaterialLayout.OneMaterial, totalAngle);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + 1));
            foreach (var piece in TubeFaces(settings))
                foreach (var face in piece)
                    Assert.That(face.surface, Is.EqualTo(kCaps));
            Assert.That(settings.GetSurfaceName(kCaps), Is.EqualTo("Tube"));
            Assert.That(settings.GetSurfaceName(kCaps + 1), Is.Null);
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void PerPiece_EachPiece_HasASurfaceOfItsOwn(float totalAngle)
        {
            var settings = Torus(TorusMaterialLayout.PerPiece, totalAngle);
            var pieces   = TubeFaces(settings);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + pieces.Count), "a surface for each piece");
            for (int p = 0; p < pieces.Count; p++)
                foreach (var face in pieces[p])
                    Assert.That(face.surface, Is.EqualTo(kCaps + p), $"piece {p}");
            for (int p = 0; p < pieces.Count; p++)
                Assert.That(settings.GetSurfaceName(kCaps + p), Is.EqualTo("Piece " + (p + 1)));
            Assert.That(settings.GetSurfaceName(kCaps + pieces.Count), Is.Null);
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void PerTubeSide_EachSideOfTheTube_HasASurfaceOfItsOwn_AllTheWayRound(float totalAngle)
        {
            var settings = Torus(TorusMaterialLayout.PerTubeSide, totalAngle);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + kTubeSides), "a surface for each side of the tube");
            var pieces = TubeFaces(settings);
            foreach (var piece in pieces)
            {
                var used = new HashSet<int>();
                foreach (var face in piece)
                {
                    Assert.That(face.surface, Is.InRange(kCaps, kCaps + kTubeSides - 1));
                    Assert.That(used.Add(face.surface), Is.True, $"surface {face.surface} once on each piece");
                }
            }
            AssertSameSurface_SamePlaceRoundTheTube(pieces, (p, t) => pieces[p][t].surface);
            for (int t = 0; t < kTubeSides; t++)
                Assert.That(settings.GetSurfaceName(kCaps + t), Is.EqualTo(ChiselSurfaceNames.Side(t + 1)));
            Assert.That(settings.GetSurfaceName(kCaps + kTubeSides), Is.Null);
        }

        [TestCase(360)]
        [TestCase(270)]
        [TestCase(91)]
        public void PerFace_EachFace_HasASurfaceOfItsOwn(float totalAngle)
        {
            var settings = Torus(TorusMaterialLayout.PerFace, totalAngle);
            var pieces   = TubeFaces(settings);
            Assert.That(settings.RequiredSurfaceCount, Is.EqualTo(kCaps + pieces.Count * kTubeSides), "a surface for each face");
            var used = new HashSet<int>();
            foreach (var piece in pieces)
                foreach (var face in piece)
                {
                    Assert.That(face.surface, Is.InRange(kCaps, kCaps + pieces.Count * kTubeSides - 1));
                    Assert.That(used.Add(face.surface), Is.True, $"surface {face.surface} on one face");
                }
            // counted piece by piece, side by side round the tube within each
            for (int p = 0; p < pieces.Count; p++)
                Assert.That((pieces[p][0].surface - kCaps) / kTubeSides, Is.EqualTo(p), $"piece {p}");
            AssertSameSurface_SamePlaceRoundTheTube(pieces, (p, t) => (pieces[p][t].surface - kCaps) % kTubeSides);
            Assert.That(settings.GetSurfaceName(kCaps), Is.EqualTo("Piece 1, Side 1"));
            Assert.That(settings.GetSurfaceName(kCaps + kTubeSides + 2), Is.EqualTo("Piece 2, Side 3"));
            Assert.That(settings.GetSurfaceName(kCaps + pieces.Count * kTubeSides), Is.Null);
        }

        // where a part of a ring starts and ends keeps its own surfaces
        [Test]
        public void APartOfARing_KeepsItsStartAndEnd([Values] TorusMaterialLayout materialLayout)
        {
            var settings = Torus(materialLayout, 270);
            var brushes  = Of(settings);
            Assert.That(brushes[0].Exists(face => face.shown && face.surface == 0), Is.True, "start");
            Assert.That(brushes[brushes.Count - 1].Exists(face => face.shown && face.surface == 1), Is.True, "end");
            Assert.That(settings.IsSurfaceUsed(0) && settings.IsSurfaceUsed(1), Is.True);
        }
    }
}
