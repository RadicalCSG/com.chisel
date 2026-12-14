using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A path's points have no rotation: the shape's plane at a point is halfway between the way the path comes in and the
    // way it goes on, and at the ends of an open path its two end points (which make nothing) are the points before the
    // first and after the last. The shape is stretched across a bend so the extrusion keeps its width (a miter), sized by
    // one scale per point, and turned along the path as little as it can be, its roll added
    [TestFixture]
    public class ChiselPathOrientationTests
    {
        const float kEpsilon = 1e-4f;

        static readonly float2[] kShapePoints = { new(1, 0), new(0, 1), new(-1, -1), new(0.5f, -0.25f) };

        static List<float4x4> Matrices(ChiselPath path) { return ChiselPathCurveTests.Matrices(path, 8); }

        static ChiselPath Path(params Vector3[] positions)
        {
            var points = new ChiselPathPoint[positions.Length];
            for (int i = 0; i < positions.Length; i++)
                points[i] = new ChiselPathPoint(positions[i]);
            return new ChiselPath(points);
        }

        static float3 Along(float4x4 matrix) { return math.normalize(matrix.c2.xyz); }

        static float3 At(float4x4 matrix, float2 point) { return math.transform(matrix, new float3(point, 0)); }

        static void AssertSameDirection(float3 found, float3 expected, string message)
        {
            Assert.That(math.dot(math.normalize(found), math.normalize(expected)), Is.GreaterThan(1 - kEpsilon), $"{message}: {found} is not along {expected}");
        }

        static void AssertParallel(float3 found, float3 direction, string message)
        {
            Assert.That(math.length(math.cross(found, math.normalize(direction))), Is.LessThan(kEpsilon), $"{message}: {found} is not along {direction}");
        }

        [Test]
        public void ACorner_HasItsPlaneHalfwayBetweenItsSegments()
        {
            var matrices = Matrices(Path(Vector3.zero, new Vector3(0, 2, 0), new Vector3(2, 2, 0)));
            Assert.That(matrices.Count, Is.EqualTo(3), "a step for each straight segment");
            AssertSameDirection(Along(matrices[1]), new float3(1, 1, 0), "the corner");
        }

        // Every point of the shape goes straight along each segment: the shape at the corner is the shape before it moved
        // along the segment into the corner's plane, and the same for the one after it, so it keeps its width
        [Test]
        public void ACorner_IsMitered([Values(30f, 90f, 135f)] float degrees)
        {
            var turn   = Quaternion.AngleAxis(-degrees, Vector3.forward);
            var corner = new Vector3(0, 2, 0);
            var matrices = Matrices(Path(Vector3.zero, corner, corner + turn * new Vector3(0, 3, 0)));
            Assert.That(matrices.Count, Is.EqualTo(3));
            float3 into = new float3(0, 1, 0), onto = (float3)(turn * Vector3.up);
            foreach (var point in kShapePoints)
            {
                AssertParallel(At(matrices[1], point) - At(matrices[0], point), into, $"{point} into the corner");
                AssertParallel(At(matrices[2], point) - At(matrices[1], point), onto, $"{point} out of the corner");
            }
        }

        [Test]
        public void AnOpenPath_EndsAcrossItsEndSegments()
        {
            var matrices = Matrices(Path(Vector3.zero, new Vector3(0, 2, 0), new Vector3(2, 2, 1)));
            AssertSameDirection(Along(matrices[0]), new float3(0, 1, 0), "the start");
            AssertSameDirection(Along(matrices[matrices.Count - 1]), new float3(2, 0, 1), "the end");
        }

        // the end points are the neighbours before the first point and after the last
        [Test]
        public void AnOpenPathsEndPoints_TurnItsEnds()
        {
            var path = Path(Vector3.zero, new Vector3(0, 2, 0));
            path.beforeStart = new Vector3(-1, -1, 0);
            path.afterEnd    = new Vector3(0, 1, 1);
            var matrices = Matrices(path);
            Assert.That(matrices.Count, Is.EqualTo(2), "the ends make no steps");
            AssertSameDirection(Along(matrices[0]), math.normalize(new float3(1, 1, 0)) + new float3(0, 1, 0), "the start");
            AssertSameDirection(Along(matrices[1]), new float3(0, 1, 0) + math.normalize(new float3(0, 1, 1)), "the end");
            Assert.That(math.distance(matrices[0].c3.xyz, float3.zero), Is.LessThan(kEpsilon), "where the path starts");
            Assert.That(math.distance(matrices[1].c3.xyz, new float3(0, 2, 0)), Is.LessThan(kEpsilon), "where it ends");
        }

        [Test]
        public void AClosedPath_HasNoEndPoints()
        {
            var path = Path(Vector3.zero, new Vector3(2, 0, 0), new Vector3(2, 2, 0), new Vector3(0, 2, 0));
            path.closed      = true;
            path.beforeStart = new Vector3(5, 7, 1);
            path.afterEnd    = new Vector3(-3, 1, 2);
            var matrices = Matrices(path);
            Assert.That(matrices.Count, Is.EqualTo(5), "the first point again at the end");
            AssertSameDirection(Along(matrices[0]), new float3(1, -1, 0), "the first point, between the last segment and the first");
            for (int c = 0; c < 4; c++)
                Assert.That(math.distance(matrices[0][c], matrices[4][c]), Is.LessThan(kEpsilon), "the shape is as it started when it comes back");
        }

        [Test]
        public void APathPoint_SizesTheShapeEvenly()
        {
            var path = Path(Vector3.zero, new Vector3(0, 2, 0));
            path.segments[1].scale = 2;
            var matrices = Matrices(path);
            Assert.That(math.length(matrices[0].c0.xyz), Is.EqualTo(1).Within(kEpsilon));
            Assert.That(math.length(matrices[1].c0.xyz), Is.EqualTo(2).Within(kEpsilon), "x");
            Assert.That(math.length(matrices[1].c1.xyz), Is.EqualTo(2).Within(kEpsilon), "y");
        }

        // the shape's x starts level, and along x where the path starts going up (as it is put down)
        [Test]
        public void TheShape_StartsLevel()
        {
            AssertSameDirection(Matrices(Path(Vector3.zero, new Vector3(0, 2, 0)))[0].c0.xyz, new float3(1, 0, 0), "going up");
            var across = Matrices(Path(Vector3.zero, new Vector3(1, 0.5f, 2)))[0].c0.xyz;
            Assert.That(across.y, Is.EqualTo(0).Within(kEpsilon), "going across");
        }

        // past a corner the shape is turned round the corner as little as it can be: not rolled
        [Test]
        public void ACorner_DoesNotRollTheShape()
        {
            var matrices = Matrices(Path(Vector3.zero, new Vector3(0, 2, 0), new Vector3(0, 2, 2), new Vector3(3, 2, 2)));
            var x = (float3)Vector3.right;
            x = (float3)(Quaternion.FromToRotation(Vector3.up, Vector3.forward) * (Vector3)x);
            x = (float3)(Quaternion.FromToRotation(Vector3.forward, Vector3.right) * (Vector3)x);
            AssertSameDirection(matrices[matrices.Count - 1].c0.xyz, x, "x at the end");
        }

        // a point a curve goes smoothly through faces along it
        [Test]
        public void ACurve_LeavesItsStartAcrossItsTangent()
        {
            var path = ChiselPathCurveTests.QuarterCircle();
            var matrices = Matrices(path);
            AssertSameDirection(Along(matrices[0]), (float3)path.segments[0].tangentOut, "the start");
            AssertSameDirection(Along(matrices[matrices.Count - 1]), -(float3)path.segments[1].tangentIn, "the end");
        }

        // a straight segment is rolled in steps of at most step degrees
        [Test]
        public void AStraightSegment_IsRolledInSteps()
        {
            var path = Path(Vector3.zero, new Vector3(0, 2, 0));
            path.segments[1].roll = 90;
            var matrices = ChiselPathCurveTests.Matrices(path, 8, degrees: 15);
            Assert.That(matrices.Count, Is.EqualTo(7), "the start and a step for each 15 degrees");
            for (int n = 0; n < matrices.Count; n++)
            {
                AssertSameDirection(Along(matrices[n]), new float3(0, 1, 0), $"step {n} faces along the segment");
                Assert.That(math.distance(matrices[n].c3.xyz, new float3(0, 2 * n / 6f, 0)), Is.LessThan(kEpsilon), $"step {n} is along it");
            }
            var first = matrices[0].c0.xyz;
            var last  = matrices[matrices.Count - 1].c0.xyz;
            Assert.That(math.degrees(math.acos(math.clamp(math.dot(math.normalize(first), math.normalize(last)), -1, 1))), Is.EqualTo(90).Within(0.01f), "rolled 90 degrees");
        }
    }
}
