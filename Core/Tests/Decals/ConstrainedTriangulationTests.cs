using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core.Tests
{
    // A triangle divided into triangles that keep given lines (ConstrainedTriangulation): whatever it is given, the
    // triangles fill it exactly, none is flat or turned over, and the only points on its sides are those it was given
    [TestFixture]
    public sealed class ConstrainedTriangulationTests
    {
        const int kSize = ConstrainedTriangulation.kSize;

        ConstrainedTriangulation mesh;
        int outlineCount;

        [SetUp]
        public void SetUp() => mesh = ConstrainedTriangulation.Create(Allocator.Persistent);

        [TearDown]
        public void TearDown() => mesh.Dispose();

        // The outline with these places on its three sides, each how far along its side out of 16, in order
        void Outline(int[] first, int[] second, int[] third)
        {
            mesh.Begin(new double3(0, 0, 0), new double3(3, 0, 1), new double3(1, 2, 0));
            const int step = kSize / 16;
            mesh.AddOutlinePoint(new int2(0, 0));
            foreach (var along in first)  mesh.AddOutlinePoint(new int2(along * step, 0));
            mesh.AddOutlinePoint(new int2(kSize, 0));
            foreach (var along in second) mesh.AddOutlinePoint(new int2(kSize - along * step, along * step));
            mesh.AddOutlinePoint(new int2(0, kSize));
            foreach (var along in third)  mesh.AddOutlinePoint(new int2(0, kSize - along * step));
            outlineCount = mesh.points.Length;
            mesh.FillOutline();
        }

        void Outline() => Outline(new int[0], new int[0], new int[0]);

        // Every triangle turns left, together they are as large as the outline, each edge is run once each way or is one
        // of the outline's, and every point is a corner
        void AssertWhole(string what = "")
        {
            long area  = 0;
            var  edges = new HashSet<(int, int)>();
            var  used  = new HashSet<int>();
            for (int t = 0; t < mesh.triangles.Length; t++)
            {
                var triangle = mesh.triangles[t];
                var size     = ConstrainedTriangulation.Orientation(mesh.points[triangle.x], mesh.points[triangle.y], mesh.points[triangle.z]);
                Assert.That(size, Is.GreaterThan(0), $"{what} triangle {t} ({triangle}) is flat or turned over");
                area += size;
                for (int e = 0; e < 3; e++)
                {
                    Assert.That(edges.Add((triangle[e], triangle[(e + 1) % 3])), Is.True, $"{what} two triangles run {triangle[e]} to {triangle[(e + 1) % 3]}");
                    used.Add(triangle[e]);
                }
            }
            Assert.That(area, Is.EqualTo((long)kSize * kSize), $"{what} the triangles together are the outline");
            Assert.That(used.Count, Is.EqualTo(mesh.points.Length), $"{what} every point is a corner");
            foreach (var (from, to) in edges)
            {
                if (edges.Contains((to, from)))
                    continue;
                Assert.That(from < outlineCount && to == (from + 1) % outlineCount, Is.True, $"{what} only a triangle on one side of {from} to {to}, which is not the outline's");
            }
            Assert.That(mesh.triangles.Length, Is.EqualTo(2 * (mesh.points.Length - outlineCount) + outlineCount - 2), $"{what} as many triangles as its points make");
        }

        bool HasEdge(int a, int b)
        {
            for (int t = 0; t < mesh.triangles.Length; t++)
            {
                var triangle = mesh.triangles[t];
                for (int e = 0; e < 3; e++)
                {
                    if ((triangle[e] == a && triangle[(e + 1) % 3] == b) || (triangle[e] == b && triangle[(e + 1) % 3] == a))
                        return true;
                }
            }
            return false;
        }

        [Test]
        public void TheTriangleItself_IsOneTriangle()
        {
            Outline();
            AssertWhole();
            Assert.That(mesh.triangles.Length, Is.EqualTo(1));
        }

        static IEnumerable<TestCaseData> Outlines()
        {
            yield return new TestCaseData(new[] { 8 }, new int[0], new int[0]).SetName("PointsOnTheSides_MakeNoFlatTriangles(one)");
            yield return new TestCaseData(new[] { 3, 8, 13 }, new int[0], new int[0]).SetName("PointsOnTheSides_MakeNoFlatTriangles(three on one side)");
            yield return new TestCaseData(new[] { 8 }, new[] { 8 }, new[] { 8 }).SetName("PointsOnTheSides_MakeNoFlatTriangles(one on each)");
            yield return new TestCaseData(new[] { 1, 2, 3, 4, 5 }, new[] { 11, 12, 13, 14, 15 }, new[] { 6, 7, 8 }).SetName("PointsOnTheSides_MakeNoFlatTriangles(many)");
            yield return new TestCaseData(new[] { 1, 15 }, new[] { 1, 15 }, new[] { 1, 15 }).SetName("PointsOnTheSides_MakeNoFlatTriangles(beside the corners)");
        }

        [TestCaseSource(nameof(Outlines))]
        public void PointsOnTheSides_MakeNoFlatTriangles(int[] first, int[] second, int[] third)
        {
            Outline(first, second, third);
            AssertWhole();
            mesh.Improve();
            AssertWhole("improved:");
        }

        [Test]
        public void APointInside_DividesItsTriangle_AndIsFoundAgain()
        {
            Outline();
            var point = mesh.AddPoint(new int2(kSize / 4, kSize / 4));
            Assert.That(point, Is.EqualTo(3));
            AssertWhole();
            Assert.That(mesh.triangles.Length, Is.EqualTo(3));
            Assert.That(mesh.AddPoint(new int2(kSize / 4, kSize / 4)), Is.EqualTo(point), "the point that is there");
            Assert.That(mesh.AddPoint(new int2(0, 0)), Is.EqualTo(0), "a corner");
            Assert.That(mesh.points.Length, Is.EqualTo(4));
        }

        [Test]
        public void APointOnAnEdge_DividesTheTrianglesOnBothSidesOfIt()
        {
            Outline();
            var first  = mesh.AddPoint(new int2(kSize / 4, kSize / 4));
            // halfway between the first corner and that point
            var second = mesh.AddPoint(new int2(kSize / 8, kSize / 8));
            AssertWhole();
            Assert.That(HasEdge(0, second) && HasEdge(second, first), Is.True);
            Assert.That(HasEdge(0, first), Is.False);
        }

        [Test]
        public void APointOutside_IsNotAdded()
        {
            Outline();
            Assert.That(mesh.AddPoint(new int2(kSize, kSize)), Is.EqualTo(-1));
            Assert.That(mesh.points.Length, Is.EqualTo(3));
        }

        [Test]
        public void ALine_BecomesAnEdge_ThatStays()
        {
            Outline(new[] { 4, 12 }, new[] { 4, 12 }, new[] { 4, 12 });
            // from a point on the first side to one on the third, across the edges between the others
            for (int inside = 0; inside < 6; inside++)
                mesh.AddPoint(new int2(kSize / 8 + inside * (kSize / 16), kSize / 3 - inside * (kSize / 40)));
            mesh.AddConstraint(1, 7);
            AssertWhole();
            Assert.That(HasEdge(1, 7), Is.True);
            Assert.That(mesh.IsConstraint(1, 7), Is.True);
            mesh.Improve();
            Assert.That(HasEdge(1, 7), Is.True, "improving keeps it");
            AssertWhole("improved:");
        }

        [Test]
        public void ALineThroughAPoint_EndsThere_AndGoesOn()
        {
            Outline(new[] { 8 }, new int[0], new[] { 8 });
            var middle = mesh.AddPoint(new int2(kSize / 4, kSize / 4));
            // from the middle of the first side to the middle of the third: through (1/4, 1/4)
            mesh.AddConstraint(1, 4);
            AssertWhole();
            Assert.That(mesh.IsConstraint(1, middle) && mesh.IsConstraint(middle, 4), Is.True);
            Assert.That(HasEdge(1, 4), Is.False);
        }

        [Test]
        public void TwoLinesThatCross_GetAPointInCommon()
        {
            Outline(new[] { 8 }, new[] { 8 }, new[] { 8 });
            var top = mesh.AddPoint(new int2(kSize / 4, kSize / 2));
            var low = mesh.AddPoint(new int2(kSize / 4, kSize / 8));
            mesh.AddConstraint(1, 5);       // the middle of the first side to the middle of the third
            mesh.AddConstraint(top, low);   // across it
            AssertWhole();
            Assert.That(mesh.points.Length, Is.EqualTo(9), "a point where they cross");
            var crossing = 8;
            Assert.That(mesh.IsConstraint(1, crossing) && mesh.IsConstraint(crossing, 5) && mesh.IsConstraint(top, crossing) && mesh.IsConstraint(crossing, low), Is.True);
            var parts = new UnsafeList<int>(16, Allocator.Temp);
            Assert.That(mesh.FindParts(ref parts), Is.EqualTo(2), "the line between two sides divides it; the one inside doesn't");
            parts.Dispose();
        }

        [Test]
        public void ALoopOfLines_HasAnInsideOfItsOwn()
        {
            Outline(new[] { 8 }, new int[0], new int[0]);
            var loop = new[]
            {
                mesh.AddPoint(new int2(kSize / 8, kSize / 8)), mesh.AddPoint(new int2(kSize / 2, kSize / 8)),
                mesh.AddPoint(new int2(kSize / 2, kSize / 4)), mesh.AddPoint(new int2(kSize / 8, kSize / 2))
            };
            for (int i = 0; i < loop.Length; i++)
                mesh.AddConstraint(loop[i], loop[(i + 1) % loop.Length]);
            mesh.Improve();
            AssertWhole();
            var parts = new UnsafeList<int>(16, Allocator.Temp);
            Assert.That(mesh.FindParts(ref parts), Is.EqualTo(2));
            long inside = 0;
            for (int t = 0; t < mesh.triangles.Length; t++)
            {
                var triangle = mesh.triangles[t];
                if (triangle.x >= outlineCount && triangle.y >= outlineCount && triangle.z >= outlineCount)
                    inside += ConstrainedTriangulation.Orientation(mesh.points[triangle.x], mesh.points[triangle.y], mesh.points[triangle.z]);
            }
            long expected = 0;
            for (int i = 1; i + 1 < loop.Length; i++)
                expected += ConstrainedTriangulation.Orientation(mesh.points[loop[0]], mesh.points[loop[i]], mesh.points[loop[i + 1]]);
            Assert.That(inside, Is.EqualTo(expected), "the triangles between the loop's points are what it goes round");
            parts.Dispose();
        }

        // Points and lines at random, lines through points and across each other among them: the triangles stay whole
        [Test]
        public void WhateverPointsAndLines_TheTrianglesStayWhole([Range(0, 199)] int seed)
        {
            var random = new Random((uint)(seed * 7907 + 3));
            int[] Side()
            {
                var places = new SortedSet<int>();
                for (int i = random.NextInt(0, 6); i > 0; i--)
                    places.Add(random.NextInt(1, 16));
                var list = new int[places.Count];
                places.CopyTo(list);
                return list;
            }
            Outline(Side(), Side(), Side());
            // on a coarse grid some seeds, so points fall on lines and on each other
            var grid = seed % 3 == 0 ? kSize / 32 : 1;
            var added = new List<int>();
            for (int i = random.NextInt(0, 40); i > 0; i--)
            {
                var x = random.NextInt(1, kSize / grid - 2);
                var y = random.NextInt(1, kSize / grid - 1 - x);
                var point = mesh.AddPoint(new int2(x * grid, y * grid));
                Assert.That(point, Is.GreaterThanOrEqualTo(0));
                added.Add(point);
            }
            AssertWhole("points:");
            for (int i = random.NextInt(0, 30); i > 0 && mesh.points.Length > 1; i--)
            {
                mesh.AddConstraint(random.NextInt(0, mesh.points.Length), random.NextInt(0, mesh.points.Length));
                AssertWhole($"line {i}:");
            }
            mesh.Improve();
            AssertWhole("improved:");
            var parts = new UnsafeList<int>(16, Allocator.Temp);
            var count = mesh.FindParts(ref parts);
            Assert.That(count, Is.GreaterThan(0));
            for (int t = 0; t < mesh.triangles.Length; t++)
                Assert.That(parts[t], Is.InRange(0, count - 1));
            parts.Dispose();
        }

        // A polygon of lines that don't cross: each of its sides is an edge that stays
        [Test]
        public void TheSidesOfAPolygon_AreAllEdges([Range(0, 49)] int seed)
        {
            var random = new Random((uint)(seed * 1301 + 11));
            Outline(new[] { 8 }, new[] { 8 }, new[] { 8 });
            for (int i = random.NextInt(0, 20); i > 0; i--)
                mesh.AddPoint(new int2(random.NextInt(1, kSize / 3), random.NextInt(1, kSize / 3)));
            // round the middle of the triangle, each further round than the one before
            var count  = random.NextInt(3, 40);
            var corner = new int[count];
            for (int i = 0; i < count; i++)
            {
                var angle  = (i + random.NextDouble(0.1, 0.9)) * 2 * math.PI_DBL / count;
                var radius = random.NextDouble(0.05, 0.2) * kSize;
                corner[i] = mesh.AddPoint(new int2((int)(kSize * 0.3 + math.cos(angle) * radius), (int)(kSize * 0.3 + math.sin(angle) * radius)));
            }
            var pointsBefore = mesh.points.Length;
            for (int i = 0; i < count; i++)
                mesh.AddConstraint(corner[i], corner[(i + 1) % count]);
            mesh.Improve();
            AssertWhole();
            Assert.That(mesh.points.Length, Is.EqualTo(pointsBefore), "no lines cross");
            for (int i = 0; i < count; i++)
            {
                int from = corner[i], to = corner[(i + 1) % count];
                if (from == to)
                    continue;
                // through the points that lie on it
                Assert.That(Joined(from, to), Is.True, $"side {i}");
            }
            var parts = new UnsafeList<int>(16, Allocator.Temp);
            Assert.That(mesh.FindParts(ref parts), Is.GreaterThanOrEqualTo(2));
            parts.Dispose();
        }

        // Whether edges that stay run from one point to another along the line between them
        bool Joined(int from, int to)
        {
            if (mesh.IsConstraint(from, to))
                return true;
            for (int via = 0; via < mesh.points.Length; via++)
            {
                if (via == from || via == to || ConstrainedTriangulation.Orientation(mesh.points[from], mesh.points[to], mesh.points[via]) != 0)
                    continue;
                var along = (long2)(mesh.points[to] - mesh.points[from]);
                var at    = (long2)(mesh.points[via] - mesh.points[from]);
                var reach = along.x * at.x + along.y * at.y;
                if (reach > 0 && reach < along.x * along.x + along.y * along.y && mesh.IsConstraint(from, via) && Joined(via, to))
                    return true;
            }
            return false;
        }

        struct long2
        {
            public long x, y;
            public static explicit operator long2(int2 value) => new long2 { x = value.x, y = value.y };
        }
    }
}
