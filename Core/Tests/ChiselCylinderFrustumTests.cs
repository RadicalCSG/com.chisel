using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using static Chisel.Core.Tests.GeneratedBrushes;

namespace Chisel.Core.Tests
{
    // A conical frustum whose top isn't its bottom scaled the same along x and z has sides that don't lie in planes, and
    // isn't convex: it is made of convex brushes that together are its shape
    [TestFixture]
    public class ChiselCylinderFrustumTests
    {
        static ChiselCylinder Frustum(float2 top, float2 bottom, int sides)
        {
            var settings = ChiselCylinder.DefaultSettings;
            settings.type            = CylinderShapeType.ConicalFrustum;
            settings.isElliptical    = true;
            settings.topDiameterX    = top.x;
            settings.topDiameterZ    = top.y;
            settings.bottomDiameterX = bottom.x;
            settings.bottomDiameterZ = bottom.y;
            settings.height          = 2;
            settings.sides           = sides;
            return settings;
        }

        static List<List<Face>> Brushes(ChiselCylinder settings) => GeneratedBrushes.Of(settings);

        static bool Inside(List<Face> brush, float3 point)
        {
            foreach (var face in brush)
            {
                if (math.dot(face.plane.xyz, point) + face.plane.w > 1e-6f)
                    return false;
            }
            return true;
        }

        // Points of a face: its middle, and towards each corner and the middle of each edge from it
        static IEnumerable<float3> Samples(Face face)
        {
            var center = float3.zero;
            foreach (var corner in face.corners)
                center += corner;
            center /= face.corners.Length;
            yield return center;
            for (int i = 0; i < face.corners.Length; i++)
            {
                var next = face.corners[(i + 1) % face.corners.Length];
                yield return math.lerp(center, face.corners[i], 0.9f);
                yield return math.lerp(center, (face.corners[i] + next) * 0.5f, 0.9f);
            }
        }

        // The faces that are output close round the shape and are its outside, no other brush over them; every face
        // that isn't is inside another brush, so the brushes leave no gap
        static void AssertTheShownFacesCloseRoundTheBrushes(List<List<Face>> brushes)
        {
            var shown = new List<Face>();
            foreach (var brush in brushes)
                foreach (var face in brush)
                    if (face.shown) shown.Add(face);

            var edges = new Dictionary<(float3, float3), int>();
            foreach (var face in shown)
            {
                for (int i = 0; i < face.corners.Length; i++)
                {
                    var key = (face.corners[i], face.corners[(i + 1) % face.corners.Length]);
                    edges.TryGetValue(key, out var n);
                    edges[key] = n + 1;
                }
            }
            foreach (var edge in edges)
            {
                edges.TryGetValue((edge.Key.Item2, edge.Key.Item1), out var back);
                Assert.That(back, Is.EqualTo(edge.Value), $"the shown faces have a hole at {edge.Key.Item1} to {edge.Key.Item2}");
            }

            for (int b = 0; b < brushes.Count; b++)
            {
                foreach (var face in brushes[b])
                {
                    foreach (var sample in Samples(face))
                    {
                        var outside = sample + face.plane.xyz * 1e-4f;
                        var covered = false;
                        for (int o = 0; o < brushes.Count && !covered; o++)
                            covered = o != b && Inside(brushes[o], outside);
                        if (face.shown)
                            Assert.That(covered, Is.False, $"brush {b}: a shown face at {sample} is inside another brush");
                        else
                            Assert.That(covered, Is.True, $"brush {b}: a face inside the shape at {sample} is a hole");
                    }
                }
            }
        }

        // The caps on their planes, the bottom lowest, each side with its own surface
        static void AssertTheSurfaces(List<List<Face>> brushes, int sides)
        {
            float lowest = float.MaxValue, highest = float.MinValue;
            foreach (var brush in brushes)
                foreach (var face in brush)
                    foreach (var corner in face.corners)
                    {
                        lowest  = math.min(lowest, corner.y);
                        highest = math.max(highest, corner.y);
                    }
            var used = new HashSet<int>();
            foreach (var brush in brushes)
            {
                foreach (var face in brush)
                {
                    if (!face.shown)
                        continue;
                    used.Add(face.surface);
                    if (face.surface == 0)
                        foreach (var corner in face.corners) Assert.That(corner.y, Is.EqualTo(lowest).Within(kEpsilon), "the bottom on the bottom");
                    else if (face.surface == 1)
                        foreach (var corner in face.corners) Assert.That(corner.y, Is.EqualTo(highest).Within(kEpsilon), "the top on the top");
                    else
                        Assert.That(face.surface, Is.InRange(2, sides + 1), "a side's surface");
                }
            }
            for (int s = 0; s < sides + 2; s++)
                Assert.That(used, Does.Contain(s), $"surface {s} is shown");
        }

        [Test]
        public void AnUndistortedEllipticalFrustum_IsOneBrush()
        {
            var brushes = Brushes(Frustum(new float2(1, 0.5f), new float2(2, 1), 16));
            Assert.That(brushes.Count, Is.EqualTo(1));
            AssertConvexAndPlanar(brushes);
            AssertTheSurfaces(brushes, 16);
        }

        [Test]
        public void AWarpedFrustum_IsMadeOfConvexBrushes_ThatAreItsShape([Values(3, 5, 7, 16)] int sides)
        {
            var brushes = Brushes(Frustum(new float2(2, 0.5f), new float2(0.5f, 2), sides));
            Assert.That(brushes.Count, Is.EqualTo(sides), "it isn't convex: a brush for each side");
            AssertConvexAndPlanar(brushes);
            AssertTheShownFacesCloseRoundTheBrushes(brushes);
            AssertTheSurfaces(brushes, sides);
        }

        [Test]
        public void AFrustumTwistedFarAround_IsMadeOfConvexBrushes_ThatAreItsShape()
        {
            var brushes = Brushes(Frustum(new float2(10, 0.1f), new float2(0.1f, 10), 7));
            AssertConvexAndPlanar(brushes);
            AssertTheShownFacesCloseRoundTheBrushes(brushes);
            AssertTheSurfaces(brushes, 7);
        }

        // Four sides, each across one axis, lie in their planes however the top and bottom are stretched: one brush
        [Test]
        public void AFrustumWithFourFlatSides_IsOneBrush()
        {
            var brushes = Brushes(Frustum(new float2(2, 0.5f), new float2(0.5f, 2), 4));
            Assert.That(brushes.Count, Is.EqualTo(1));
            AssertConvexAndPlanar(brushes);
            AssertTheSurfaces(brushes, 4);
        }

        [Test]
        public void AFrustumWiderAtTheTop_IsMadeOfConvexBrushes_ThatAreItsShape()
        {
            var brushes = Brushes(Frustum(new float2(4, 1), new float2(0.5f, 2), 12));
            AssertConvexAndPlanar(brushes);
            AssertTheShownFacesCloseRoundTheBrushes(brushes);
            AssertTheSurfaces(brushes, 12);
        }

        // A top with one diameter at 0 is a line: it gets the smallest size, so its top is a face, and it isn't a cone
        [Test]
        public void ATopWithOneDiameterAtZero_MakesAValidShape([Values] bool zeroAlongX)
        {
            var top      = zeroAlongX ? new float2(0, 1) : new float2(1, 0);
            var settings = Frustum(top, new float2(2, 2), 16);
            var brushes  = Brushes(settings);
            AssertConvexAndPlanar(brushes);
            AssertTheShownFacesCloseRoundTheBrushes(brushes);
            AssertTheSurfaces(brushes, 16);

            var extent = float2.zero;
            foreach (var brush in brushes)
                foreach (var face in brush)
                    if (face.shown && face.surface == 1)
                        foreach (var corner in face.corners)
                            extent = math.max(extent, math.abs(corner.xz));
            var along  = zeroAlongX ? extent.y : extent.x;
            var across = zeroAlongX ? extent.x : extent.y;
            Assert.That(along, Is.EqualTo(0.5f).Within(kEpsilon), "the top is as wide as it was set");
            Assert.That(across, Is.EqualTo(ChiselGeneratorLimits.kMinSize * 0.5f).Within(kEpsilon), "and the smallest size across");
        }

        // Its sides fold by less the smaller its top is
        [Test]
        public void AWarpedFrustumWithASmallTop_IsMadeOfConvexBrushes([Values(0.01f, 0.05f, 0.2f)] float top, [Values(16, 64)] int sides, [Values(2, 20)] float width)
        {
            var brushes = Brushes(Frustum(new float2(top, top), new float2(width, width * 0.5f), sides));
            Assert.That(brushes.Count, Is.EqualTo(sides), "it isn't convex: a brush for each side");
            AssertConvexAndPlanar(brushes);
            AssertTheSurfaces(brushes, sides);
        }

        [Test]
        public void AFrustumWarpedByVeryLittle_IsMadeOfConvexBrushes([Values(1e-6f, 1e-5f, 1e-4f, 1e-3f, 1e-2f)] float more, [Values(5, 16, 64)] int sides)
        {
            var brushes = Brushes(Frustum(new float2(1, 0.5f + more), new float2(2, 1), sides));
            AssertConvexAndPlanar(brushes);
            AssertTheSurfaces(brushes, sides);
        }

        // A cone, or a frustum whose top is 0, with a given height and base
        static ChiselCylinder Cone(CylinderShapeType type, float2 bottom, float height, int sides)
        {
            var settings = Frustum(float2.zero, bottom, sides);
            settings.type         = type;
            settings.isElliptical = bottom.x != bottom.y;
            settings.height       = height;
            return settings;
        }

        static float3 FaceCenter(Face face)
        {
            var center = float3.zero;
            foreach (var corner in face.corners)
                center += corner;
            return center / face.corners.Length;
        }

        [Test]
        public void ACone_IsOneBrush_WhoseFacesFaceOut([Values(CylinderShapeType.Cone, CylinderShapeType.ConicalFrustum)] CylinderShapeType type,
                                                       [Values(3, 4, 16)] int sides, [Values(2, -2)] float height, [Values] bool elliptical)
        {
            var brushes = Brushes(Cone(type, elliptical ? new float2(2, 1) : new float2(2, 2), height, sides));
            Assert.That(brushes.Count, Is.EqualTo(1));
            Assert.That(brushes[0].Count, Is.EqualTo(sides + 1), "its base and its sides");
            AssertConvexAndPlanar(brushes);

            var (min, max) = Extents(brushes);
            Assert.That(min.y, Is.EqualTo(math.min(height, 0)).Within(kEpsilon));
            Assert.That(max.y, Is.EqualTo(math.max(height, 0)).Within(kEpsilon));
        }

        // Making a frustum's top smaller until it is a point leaves every other face its surface
        [Test]
        public void AConesFaces_HaveTheSurfacesOfAFrustumWithASmallTop([Values(3, 4, 16)] int sides, [Values(2, -2)] float height)
        {
            var cone    = Brushes(Cone(CylinderShapeType.Cone, new float2(2, 2), height, sides))[0];
            var settings = Cone(CylinderShapeType.ConicalFrustum, new float2(2, 2), height, sides);
            settings.topDiameterX = settings.topDiameterZ = 0.01f;
            var frustum = Brushes(settings)[0];
            foreach (var face in cone)
            {
                var nearest = frustum[0];
                foreach (var other in frustum)
                    if (math.distancesq(FaceCenter(other), FaceCenter(face)) < math.distancesq(FaceCenter(nearest), FaceCenter(face)))
                        nearest = other;
                Assert.That(face.surface, Is.EqualTo(nearest.surface), $"the face at {FaceCenter(face)}");
            }
        }

        // Edited, the edges drawn are those of the brushes it's made of, a fold in a side out of its plane included; not
        // those that meet in the middle of its ends, which are between faces in one plane
        [Test]
        public void TheEdgesDrawnAreItsBrushes([Values(3, 5, 6, 16)] int sides, [Values] bool fitToBounds, [Values(-2, 2)] float height,
                                               [Values(CylinderShapeType.Cylinder, CylinderShapeType.Cone, CylinderShapeType.ConicalFrustum)] CylinderShapeType type)
        {
            var settings = Frustum(new float2(1, 3), new float2(4, 2), sides);
            settings.type        = type;
            settings.fitToBounds = fitToBounds;
            settings.height      = height;
            AssertTheEdgesDrawnAreItsBrushes(settings);
        }

        // a side bent by very little is folded as one bent further is
        [Test]
        public void TheEdgesDrawnOfAFrustumWarpedByVeryLittle_AreItsBrushes([Values(0, 1e-6f, 1e-5f, 1e-4f, 1e-3f)] float more, [Values(5, 16)] int sides)
        {
            AssertTheEdgesDrawnAreItsBrushes(Frustum(new float2(1, 0.5f + more), new float2(2, 1), sides));
        }

        static void AssertTheEdgesDrawnAreItsBrushes(ChiselCylinder settings)
        {
            UnityEngine.Vector3[] vertices = null;
            settings.GetVertices(ref vertices);
            var handles = new FakeChiselHandles();
            ChiselCylinderDefinition.DrawOutline(handles, in settings, vertices);

            var edges = new List<(float3 from, float3 to)>();
            foreach (var brush in Brushes(settings))
            {
                foreach (var face in brush)
                {
                    if (!face.shown)
                        continue;
                    for (int i = 0; i < face.corners.Length; i++)
                    {
                        var from = face.corners[i];
                        var to   = face.corners[(i + 1) % face.corners.Length];
                        if (settings.type != CylinderShapeType.ConicalFrustum || (math.any(math.abs(from.xz) > 1e-4f) && math.any(math.abs(to.xz) > 1e-4f)))
                            edges.Add((from, to));
                    }
                }
            }

            static bool Same((float3 from, float3 to) a, (float3 from, float3 to) b)
            {
                const float kNear = 1e-4f;
                return (math.distance(a.from, b.from) < kNear && math.distance(a.to, b.to)   < kNear) ||
                       (math.distance(a.from, b.to)   < kNear && math.distance(a.to, b.from) < kNear);
            }
            var drawn = handles.outlines.ConvertAll(line => ((float3)line.from, (float3)line.to));
            foreach (var edge in edges)
                Assert.That(drawn.Exists(line => Same(line, edge)), Is.True, $"not drawn: {edge}");
            foreach (var line in drawn)
                Assert.That(edges.Exists(edge => Same(line, edge)), Is.True, $"not an edge: {line}");
            Assert.That(drawn.Count, Is.EqualTo(edges.Count / 2), "each once");
        }
    }
}
