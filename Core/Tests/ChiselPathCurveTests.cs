using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // A path's segments are straight, or curved by the tangents of the points at either end of them. A straight segment
    // rolls the shape as its points' rolls do; a curved one is cut into steps that face along the curve
    [TestFixture]
    public class ChiselPathCurveTests
    {
        const float kEpsilon = 1e-4f;

        // a copy of the path cut into steps as asked
        internal static ChiselPath Stepped(ChiselPath path, int segments, bool smooth = false, float degrees = ChiselPathBlob.kDefaultStepDegrees)
        {
            return new ChiselPath(path) { curveSegments = segments, smoothCurves = smooth, stepDegrees = degrees };
        }

        // the matrices of a path whose curved segments are each cut into exactly segments steps (when smooth, at most)
        internal static List<float4x4> Matrices(ChiselPath path, int segments, bool smooth = false, float degrees = ChiselPathBlob.kDefaultStepDegrees)
        {
            var blob = ChiselPathBlob.Convert(Stepped(path, segments, smooth, degrees), Allocator.Temp);
            try
            {
                var matrices = blob.Value.GetUnsafeMatrices(Allocator.Temp);
                try
                {
                    var list = new List<float4x4>(matrices.Length);
                    for (int i = 0; i < matrices.Length; i++)
                        list.Add(matrices[i]);
                    return list;
                }
                finally
                {
                    matrices.Dispose();
                }
            }
            finally
            {
                blob.Dispose();
            }
        }

        static float3 Bezier(float3 p0, float3 p1, float3 p2, float3 p3, float t)
        {
            var u = 1 - t;
            return u * u * u * p0 + 3 * u * u * t * p1 + 3 * u * t * t * p2 + t * t * t * p3;
        }

        static float3 BezierDirection(float3 p0, float3 p1, float3 p2, float3 p3, float t)
        {
            var u = 1 - t;
            return math.normalize(3 * u * u * (p1 - p0) + 6 * u * t * (p2 - p1) + 3 * t * t * (p3 - p2));
        }

        // a quarter of a circle of radius 2 in the XY plane, from going up to going along x
        internal static ChiselPath QuarterCircle()
        {
            const float kHandle = 2 * 0.5523f;
            var start = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, kHandle, 0), tangentMode = ChiselPathTangentMode.Broken };
            var end   = new ChiselPathPoint(new Vector3(2, 2, 0)) { tangentIn = new Vector3(-kHandle, 0, 0), tangentMode = ChiselPathTangentMode.Broken };
            return new ChiselPath(new[] { start, end });
        }

        // a 15 degree arc of a circle of radius 4 in the XY plane, from going up toward x: none of its steps turn far
        internal static ChiselPath GentleCurve()
        {
            const float kHandle = 4 * (4f / 3) * 0.0655435f;    // tan(15 / 4 degrees)
            var start = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, kHandle, 0), tangentMode = ChiselPathTangentMode.Broken };
            var end   = new ChiselPathPoint(new Vector3(0.136296f, 1.035276f, 0)) { tangentIn = -kHandle * new Vector3(0.258819f, 0.965926f, 0), tangentMode = ChiselPathTangentMode.Broken };
            return new ChiselPath(new[] { start, end });
        }

        // the distance from point to the curve from p0 to p3 (p1, p2 its control points between), found along it
        static float DistanceToCurve(float3 point, float3 p0, float3 p1, float3 p2, float3 p3)
        {
            return math.distance(point, Bezier(p0, p1, p2, p3, NearestOnCurve(point, p0, p1, p2, p3)));
        }

        // where along the curve from p0 to p3 point is nearest
        static float NearestOnCurve(float3 point, float3 p0, float3 p1, float3 p2, float3 p3)
        {
            float nearest = float.MaxValue, at = 0;
            for (int i = 0; i <= 2000; i++)
            {
                var distance = math.distance(point, Bezier(p0, p1, p2, p3, i / 2000f));
                if (distance < nearest) { nearest = distance; at = i / 2000f; }
            }
            return at;
        }

        // the distance from point to the line from a to b, between them
        static float DistanceToLine(float3 point, float3 a, float3 b)
        {
            var ab = b - a;
            var t  = math.saturate(math.dot(point - a, ab) / math.max(math.dot(ab, ab), 1e-12f));
            return math.distance(point, a + t * ab);
        }

        // the curve of a segment as the path makes it: leaving and reaching its points along their tangents
        static void CurveOf(ChiselPath path, int segment, out float3 p0, out float3 p1, out float3 p2, out float3 p3)
        {
            var a = path.segments[segment];
            var b = path.segments[segment + 1];
            p0 = a.position;
            p3 = b.position;
            p1 = p0 + (float3)a.tangentOut;
            p2 = p3 + (float3)b.tangentIn;
        }

        // A curved segment's steps go along its curve: its pieces of two steps start and end on it (the even rings), and in
        // between their rings and the middles of their steps are no further from it than the straight line across the
        // piece is
        [Test]
        public void ACurvedSegment_IsCutIntoStepsAlongTheCurve([Values(0, 1, 2)] int curve)
        {
            var path = ACurve(curve);
            var matrices = Matrices(path, 8);
            CurveOf(path, 0, out var p0, out var p1, out var p2, out var p3);
            for (int n = 0; n < matrices.Count; n += 2)
                Assert.That(DistanceToCurve(matrices[n].c3.xyz, p0, p1, p2, p3), Is.LessThan(2e-3f), $"ring {n} on the curve");
            for (int n = 0; n + 2 < matrices.Count; n += 2)
            {
                float3 from = matrices[n].c3.xyz, joint = matrices[n + 1].c3.xyz, to = matrices[n + 2].c3.xyz;
                float t0 = NearestOnCurve(from, p0, p1, p2, p3), t1 = NearestOnCurve(to, p0, p1, p2, p3);
                var straight = 0f;
                for (int i = 0; i <= 200; i++)
                    straight = math.max(straight, DistanceToLine(Bezier(p0, p1, p2, p3, math.lerp(t0, t1, i / 200f)), from, to));
                Assert.That(DistanceToCurve(joint, p0, p1, p2, p3),               Is.LessThanOrEqualTo(straight), $"ring {n + 1}");
                Assert.That(DistanceToCurve((from + joint) / 2, p0, p1, p2, p3), Is.LessThanOrEqualTo(straight), $"step {n + 1}");
                Assert.That(DistanceToCurve((joint + to) / 2, p0, p1, p2, p3),   Is.LessThanOrEqualTo(straight), $"step {n + 2}");
            }
        }

        static ChiselPath ACurve(int curve)
        {
            return curve == 0 ? GentleCurve() : curve == 1 ? QuarterCircle() : UTurn();
        }

        // the degrees each curve of ACurve turns
        static readonly float[] kCurveDegrees = { 15, 90, 180 };

        // Not smooth, a curved segment is cut into exactly as many steps as asked for, however little or far it turns
        [Test]
        public void ACurvedSegment_IsCutIntoExactlyAsManyStepsAsAskedFor([Values(0, 1, 2)] int curve, [Values(1, 4, 8)] int segments)
        {
            Assert.That(Matrices(ACurve(curve), segments).Count - 1, Is.EqualTo(segments));
        }

        // Smooth, a curved segment is cut into a step for each step degrees it turns (or part of them), none turning
        // further than that
        [Test]
        public void ASmoothCurvedSegment_IsCutByHowFarItTurns([Values(0, 1, 2)] int curve)
        {
            var matrices = Matrices(ACurve(curve), 64, smooth: true, degrees: 15);
            Assert.That(matrices.Count - 1, Is.EqualTo((int)(kCurveDegrees[curve] / 15)), "steps");
            for (int n = 1; n < matrices.Count; n++)
                Assert.That(Degrees(matrices[n - 1], matrices[n]), Is.LessThan(15.05f), $"step {n} of {matrices.Count - 1}");
        }

        // Smooth, a curved segment is still cut into no more steps than Path Curve Segments
        [Test]
        public void ASmoothCurvedSegment_IsCutIntoNoMoreStepsThanAskedFor()
        {
            Assert.That(Matrices(UTurn(), 4, smooth: true, degrees: 15).Count - 1, Is.EqualTo(4));
        }

        // a quarter of a circle rolled 40 degrees along it
        static ChiselPath ARolledQuarterCircle()
        {
            var path = QuarterCircle();
            path.segments[1].roll = 40;
            return path;
        }

        // The steps of a curved segment each turn the shape as far, the bend and the roll together
        [Test]
        public void TheStepsOfACurvedSegment_EachTurnTheShapeAsFar([Values(0, 1, 2)] int curve)
        {
            var path     = curve == 1 ? ARolledQuarterCircle() : ACurve(curve);
            var matrices = Matrices(path, 8);
            var total    = 0f;
            for (int n = 1; n < matrices.Count; n++)
                total += Degrees(matrices[n - 1], matrices[n]);
            var each = total / (matrices.Count - 1);
            for (int n = 1; n < matrices.Count; n++)
                Assert.That(Degrees(matrices[n - 1], matrices[n]), Is.EqualTo(each).Within(each * 0.02f + 0.01f), $"step {n}");
        }

        // Where a curve is cut into pieces doesn't depend on how many steps it has: half way round (where the shape has
        // turned half as far) it is cut in 4, 8 or 16 steps, there on the curve and facing along it
        [Test]
        public void ACurveHalfWayRound_IsCutThereHoweverManyStepsItHas([Values(0, 1, 2)] int curve)
        {
            var path = curve == 0 ? ARolledQuarterCircle() : curve == 1 ? UTurn() : TheFreeDrawShape().path;
            var half = Matrices(path, 4)[2];
            foreach (var segments in new[] { 8, 16 })
            {
                var found = Matrices(path, segments)[segments / 2];
                Assert.That(math.distance(found.c3.xyz, half.c3.xyz), Is.LessThan(kEpsilon), $"{segments} steps: where");
                Assert.That(math.dot(math.normalize(found.c2.xyz), math.normalize(half.c2.xyz)), Is.GreaterThan(1 - kEpsilon), $"{segments} steps: facing");
            }
        }

        // A straight segment that doesn't roll the shape is one step, also when the shape changes size along it
        [Test]
        public void AStraightSegmentThatDoesNotRoll_IsOneStep()
        {
            var a = new ChiselPathPoint(Vector3.zero);
            var b = new ChiselPathPoint(new Vector3(0, 2, 0), 2);
            Assert.That(Matrices(new ChiselPath(new[] { a, b }), 8).Count - 1, Is.EqualTo(1));
        }

        // A straight segment that rolls the shape is cut into a step for each step degrees it rolls it, at most Path Curve
        // Segments, each rolling it as far
        [Test]
        public void AStraightSegmentThatRolls_IsCutByHowFarItRolls([Values(20, 60, 120)] float degrees, [Values(4, 8)] int segments)
        {
            var a = new ChiselPathPoint(Vector3.zero);
            var b = new ChiselPathPoint(new Vector3(0, 2, 0)) { roll = degrees };
            var matrices = Matrices(new ChiselPath(new[] { a, b }), segments, degrees: 15);
            var steps = math.min((int)math.ceil(degrees / 15), segments);
            Assert.That(matrices.Count - 1, Is.EqualTo(steps), "steps");
            for (int n = 1; n < matrices.Count; n++)
                Assert.That(Degrees(matrices[n - 1], matrices[n]), Is.EqualTo(degrees / steps).Within(0.01f), $"step {n}");
        }

        // A curve leaves a point, and reaches the next, along their tangents: the shape at each end of an open path faces
        // that way, and the first and last steps go along them
        [Test]
        public void ACurve_GoesAlongItsTangents()
        {
            var start = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(1, 1, 0), tangentMode = ChiselPathTangentMode.Broken };
            var end   = new ChiselPathPoint(new Vector3(2, 2, 0)) { tangentIn = new Vector3(0, -1, 0), tangentMode = ChiselPathTangentMode.Broken };
            var path = new ChiselPath(new[] { start, end });
            var matrices = Matrices(path, 8);
            var leavesAlong  = math.normalize((float3)start.tangentOut);
            var reachesAlong = -math.normalize((float3)end.tangentIn);
            Assert.That(math.dot(math.normalize(matrices[0].c2.xyz), leavesAlong), Is.GreaterThan(1 - kEpsilon), "the start faces along its tangent");
            Assert.That(math.dot(math.normalize(matrices[matrices.Count - 1].c2.xyz), reachesAlong), Is.GreaterThan(1 - kEpsilon), "the end faces along its tangent");
            // each step goes along an arc: its chord half way between the ways the shape faces at its ends
            var leaves  = math.normalize(matrices[1].c3.xyz - matrices[0].c3.xyz);
            var reaches = math.normalize(matrices[matrices.Count - 1].c3.xyz - matrices[matrices.Count - 2].c3.xyz);
            var firstHalf = Degrees(matrices[0], matrices[1]) / 2;
            var lastHalf  = Degrees(matrices[matrices.Count - 2], matrices[matrices.Count - 1]) / 2;
            Assert.That(Vector3.Angle((Vector3)leaves, (Vector3)leavesAlong), Is.EqualTo(firstHalf).Within(0.05f), "leaves along the start's tangent");
            Assert.That(Vector3.Angle((Vector3)reaches, (Vector3)reachesAlong), Is.EqualTo(lastHalf).Within(0.05f), "reaches the end along its tangent");
        }

        // up, then through a point going along x, to one going along z
        static ChiselPath OutOfPlane()
        {
            var start  = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, 1.5f, 0), tangentMode = ChiselPathTangentMode.Broken };
            var middle = new ChiselPathPoint(new Vector3(2, 3, 1)) { tangentIn = new Vector3(-1, 0, 0), tangentOut = new Vector3(1, 0, 0), tangentMode = ChiselPathTangentMode.Mirrored };
            var end    = new ChiselPathPoint(new Vector3(4, 2, 4)) { tangentIn = new Vector3(0, 0, -1.5f), tangentMode = ChiselPathTangentMode.Broken };
            return new ChiselPath(new[] { start, middle, end });
        }

        // A point's roll is its own: the shape is rolled to it, and back to the next point
        [Test]
        public void APointsRoll_RollsTheShapeThereAlone()
        {
            var expected = Matrices(OutOfPlane(), 8);
            var path = OutOfPlane();
            path.segments[1].roll = 30;
            var found  = Matrices(path, 8);
            var middle = StepsOf(path, 0, 8);
            Assert.That(found.Count, Is.EqualTo(expected.Count));
            Assert.That(Vector3.Angle((Vector3)expected[middle].c0.xyz, (Vector3)found[middle].c0.xyz), Is.EqualTo(30).Within(0.01f));
            AssertSameMatrices(expected.GetRange(0, 1), found.GetRange(0, 1), kEpsilon);
            AssertSameMatrices(expected.GetRange(expected.Count - 1, 1), found.GetRange(found.Count - 1, 1), kEpsilon);
        }

        // A closed path out of one plane brings the shape back rolled from how it started: it is rolled back evenly along
        // the whole of it, and ends as it started
        [Test]
        public void AClosedPathOutOfPlane_IsRolledEvenlyAllRound()
        {
            var path = new ChiselPath(new[]
            {
                new ChiselPathPoint(new Vector3( 3,  1, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3( 0, -1, 3)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3(-3,  2, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3( 0,  0,-3)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
            }) { closed = true };
            var matrices = Matrices(path, 8);
            AssertSameMatrices(matrices.GetRange(0, 1), matrices.GetRange(matrices.Count - 1, 1), kEpsilon);
            float rolled = 0, length = 0;
            for (int n = 1; n < matrices.Count; n++)
            {
                rolled += Roll(matrices[n - 1], matrices[n]);
                length += math.distance(matrices[n - 1].c3.xyz, matrices[n].c3.xyz);
            }
            Assert.That(math.abs(math.degrees(rolled)), Is.InRange(0.5f, 180), "a loop that needs rolling back");
            for (int n = 1; n < matrices.Count; n++)
                Assert.That(Roll(matrices[n - 1], matrices[n]) / math.distance(matrices[n - 1].c3.xyz, matrices[n].c3.xyz),
                            Is.EqualTo(rolled / length).Within(math.abs(rolled / length) * 0.02f), $"step {n}");
        }

        // Along a path that doesn't roll it, each step of a convex shape is one brush, or two where the shape is wider than
        // the bend and crosses the line the step turns it round: its sides are flat, and not cut
        [Test]
        public void AWideShapeAlongAPathThatDoesNotRoll_IsABrushForEachSideOfItsTurn([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            var definition = AWideShapeWithItsMiddleAt(middle);
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                var count    = settings.PrepareAndCountRequiredBrushMeshes();
                var vertices = settings.polygonVerticesList;
                var segments = settings.polygonVerticesSegments;
                var matrices = settings.pathMatrices;
                var most     = 0;
                for (int p = 0; p < segments.Length; p++)
                {
                    var range = new Range { start = p == 0 ? 0 : segments[p - 1], end = segments[p] };
                    for (int s = 0; s + 1 < matrices.Length; s++)
                        most += BrushMeshFactory.CrossesItsTurn(in vertices, range, matrices[s], matrices[s + 1]) ? 2 : 1;
                }
                Assert.That(count, Is.LessThanOrEqualTo(most), $"{matrices.Length - 1} steps of {segments.Length} pieces");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // A diamond: none of its sides along the shape's x or y
        static readonly float2[] kDiamond = { new float2(1, 0), new float2(0, 1), new float2(-1, 0), new float2(0, -1) };

        // A bend that doesn't roll the shape round the way it goes turns each step round a line in the planes at both of
        // its ends (along arcs fitted to the curve): every side of the shape stays flat, whatever the curve, also where the
        // curve isn't part of a circle, or in one plane
        [Test]
        public void ABend_LeavesEverySideFlat([Values(0, 1, 2, 3)] int bend)
        {
            ChiselPath path;
            if (bend == 0)      path = QuarterCircle();
            else if (bend == 1) path = UTurn();
            else if (bend == 3) path = OutOfPlane();
            else
            {
                // far from a circle: long handles
                var start = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, 2.5f, 0), tangentMode = ChiselPathTangentMode.Broken };
                var end   = new ChiselPathPoint(new Vector3(2, 2, 0)) { tangentIn = new Vector3(-0.4f, 0, 0), tangentMode = ChiselPathTangentMode.Broken };
                path = new ChiselPath(new[] { start, end });
            }
            var matrices = Matrices(path, 8);
            var steps = matrices.Count - 1;
            for (int n = 1; n < matrices.Count; n++)
            {
                for (int i = 0; i < kDiamond.Length; i++)
                {
                    var twist = BrushMeshFactory.SideTwist(kDiamond[i], kDiamond[(i + 1) % kDiamond.Length], matrices[n - 1], matrices[n]);
                    Assert.That(twist, Is.LessThan(1e-5f), $"side {i} of step {n} of {steps}");
                }
            }
        }

        // A step turning the shape round a line in the planes at both its ends, where the shape is wider than the bend: its
        // sides across that line are flat, crossed over themselves where they cross it, not twisted
        [Test]
        public void ASideCrossingTheLineAStepTurnsRound_IsFlat()
        {
            // on a bend of radius 0.5 round (1, 1.75, 0), going clockwise in the XY plane, the shape's x toward the middle
            static float4x4 Ring(float degrees)
            {
                var turn = quaternion.AxisAngle(new float3(0, 0, 1), math.radians(degrees));
                return new float4x4(new float4(math.rotate(turn, new float3(0, -1, 0)), 0),
                                    new float4(0, 0, 1, 0),
                                    new float4(math.rotate(turn, new float3(1, 0, 0)), 0),
                                    new float4(new float3(1, 1.75f, 0) + math.rotate(turn, new float3(0, 0.5f, 0)), 1));
            }
            for (int i = 0; i < kDiamond.Length; i++)
            {
                var twist = BrushMeshFactory.SideTwist(kDiamond[i], kDiamond[(i + 1) % kDiamond.Length], Ring(2.5f), Ring(0));
                Assert.That(twist, Is.LessThan(1e-5f), $"side {i}");
            }
        }

        // A point rolled round the way the path goes: the shape is rolled to it evenly along the steps of the curve to it,
        // and ends as the point has it
        [Test]
        public void ARolledEnd_IsReachedEvenly()
        {
            var path = QuarterCircle();
            path.segments[1].roll = 30;
            var matrices = Matrices(path, 8);
            // the end as it is without the roll, rolled round the way it faces
            var last  = Matrices(QuarterCircle(), 8)[matrices.Count - 1];
            var round = quaternion.AxisAngle(math.normalize(last.c2.xyz), math.radians(30));
            last.c0.xyz = math.rotate(round, last.c0.xyz);
            last.c1.xyz = math.rotate(round, last.c1.xyz);
            for (int c = 0; c < 4; c++)
                Assert.That(math.distance(matrices[matrices.Count - 1][c], last[c]), Is.LessThan(kEpsilon), "the end, column " + c);
            // each step rolls the shape round the way it goes (beyond turning it with the curve) as far as it is long
            var rolls   = new List<float>();
            var lengths = new List<float>();
            for (int n = 1; n < matrices.Count; n++)
            {
                rolls.Add(Roll(matrices[n - 1], matrices[n]));
                lengths.Add(math.distance(matrices[n - 1].c3.xyz, matrices[n].c3.xyz));
            }
            Assert.That(math.degrees(rolls.Sum()), Is.EqualTo(30).Within(0.01f), "rolled as far as the end is");
            var perLength = rolls.Sum() / lengths.Sum();
            for (int n = 0; n < rolls.Count; n++)
                Assert.That(rolls[n] / lengths[n], Is.EqualTo(perLength).Within(perLength * 0.01f), $"step {n + 1} of {rolls.Count}");
        }

        // How far the shape is rolled round the way the path goes from one matrix to the next, beyond the least turn from
        // the way it goes at the first to the way it goes at the second, in radians
        static float Roll(float4x4 from, float4x4 to)
        {
            var d0 = math.normalize(from.c2.xyz);
            var d1 = math.normalize(to.c2.xyz);
            var axis = math.cross(d0, d1);
            var sin  = math.length(axis);
            var turned = math.normalize(from.c0.xyz);
            if (sin > 1e-7f)
                turned = math.rotate(quaternion.AxisAngle(axis / sin, math.atan2(sin, math.dot(d0, d1))), turned);
            var x = math.normalize(to.c0.xyz);
            return math.atan2(math.dot(math.cross(turned, x), d1), math.dot(turned, x));
        }

        // a U-turn, turning fastest half way: from going up to going down, 2 along x
        static ChiselPath UTurn()
        {
            var start = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, 3, 0), tangentMode = ChiselPathTangentMode.Broken };
            var end   = new ChiselPathPoint(new Vector3(2, 0, 0)) { tangentIn = new Vector3(0, 3, 0), tangentMode = ChiselPathTangentMode.Broken };
            return new ChiselPath(new[] { start, end });
        }

        // how far one matrix of the path is turned from another, in degrees
        static float Degrees(float4x4 from, float4x4 to)
        {
            var a = new float3x3(math.normalize(from.c0.xyz), math.normalize(from.c1.xyz), math.normalize(from.c2.xyz));
            var b = new float3x3(math.normalize(to.c0.xyz),   math.normalize(to.c1.xyz),   math.normalize(to.c2.xyz));
            var turn = math.mul(b, math.transpose(a));
            return math.degrees(math.acos(math.clamp((turn.c0.x + turn.c1.y + turn.c2.z - 1) / 2, -1, 1)));
        }

        // the steps the path's segments are cut into are where they start and end in its matrices
        [Test]
        public void TheStepsOfASegment_AreTheMatricesItHas([Values(1, 8)] int curveSteps)
        {
            var points = new[] { UTurn().segments[0], UTurn().segments[1], new ChiselPathPoint(new Vector3(2, -2, 0)) };
            var path = new ChiselPath(points);
            var blob = ChiselPathBlob.Convert(Stepped(path, curveSteps), Allocator.Temp);
            try
            {
                var steps = 0;
                for (int s = 0; s < blob.Value.SegmentCount; s++)
                    steps += blob.Value.StepCount(s);
                Assert.That(Matrices(path, curveSteps).Count, Is.EqualTo(steps + 1));
            }
            finally
            {
                blob.Dispose();
            }
        }

        // the shape stays as it was given, only turned: its size isn't changed by the curve
        [Test]
        public void ACurvedSegment_KeepsTheShapesSize()
        {
            foreach (var matrix in Matrices(QuarterCircle(), 8))
            {
                Assert.That(math.length(matrix.c0.xyz), Is.EqualTo(1).Within(kEpsilon));
                Assert.That(math.length(matrix.c1.xyz), Is.EqualTo(1).Within(kEpsilon));
                Assert.That(math.abs(math.dot(matrix.c0.xyz, matrix.c1.xyz)), Is.LessThan(kEpsilon), "square");
                Assert.That(math.abs(math.dot(matrix.c0.xyz, matrix.c2.xyz)), Is.LessThan(kEpsilon), "square to the curve");
            }
        }

        [Test]
        public void TangentModes_KeepTheirTangentsTogether()
        {
            var point = new ChiselPathPoint(Vector3.zero) { tangentIn = new Vector3(-1, 0, 0), tangentOut = new Vector3(3, 0, 0), tangentMode = ChiselPathTangentMode.Mirrored };
            point.SetTangent(1, new Vector3(0, 2, 0));
            Assert.That(point.tangentIn, Is.EqualTo(new Vector3(0, -2, 0)), "mirrored: the same length, the other way");

            point.tangentMode = ChiselPathTangentMode.Continuous;
            point.SetTangent(1, new Vector3(4, 0, 0));
            Assert.That(Vector3.Distance(point.tangentIn, new Vector3(-2, 0, 0)), Is.LessThan(kEpsilon), "continuous: in line, its own length");

            point.tangentMode = ChiselPathTangentMode.Broken;
            point.SetTangent(0, new Vector3(0, 0, 5));
            Assert.That(point.tangentOut, Is.EqualTo(new Vector3(4, 0, 0)), "broken: each its own");

            point.SetTangentMode(ChiselPathTangentMode.Linear);
            Assert.That(point.tangentIn,  Is.EqualTo(Vector3.zero));
            Assert.That(point.tangentOut, Is.EqualTo(Vector3.zero));
        }

        // a point between two others, smooth on its own: its tangents go from the point before it to the one after it
        [Test]
        public void AnAutoSmoothPoint_CurvesThroughItsNeighbors()
        {
            var points = new[]
            {
                new ChiselPathPoint(Vector3.zero),
                new ChiselPathPoint(new Vector3(1, 1, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3(2, 0, 0))
            };
            var path     = new ChiselPath(points);
            var matrices = Matrices(path, 8);
            var middle   = StepsOf(path, 0, 8);
            Assert.That(middle, Is.GreaterThanOrEqualTo(8), "curved");
            Assert.That(StepsOf(path, 1, 8), Is.GreaterThanOrEqualTo(8), "curved");
            // at the middle point it goes along x, the way from its neighbor before to the one after
            Assert.That(math.distance(matrices[middle].c3.xyz, new float3(1, 1, 0)), Is.LessThan(kEpsilon));
            Assert.That(math.dot(math.normalize(matrices[middle].c2.xyz), new float3(1, 0, 0)), Is.GreaterThan(1 - kEpsilon));
        }

        // the steps a path's segment is cut into
        static int StepsOf(ChiselPath path, int segment, int curveSteps)
        {
            var blob = ChiselPathBlob.Convert(Stepped(path, curveSteps), Allocator.Temp);
            try
            {
                return blob.Value.StepCount(segment);
            }
            finally
            {
                blob.Dispose();
            }
        }

        // A closed path goes on from its last point to its first
        [Test]
        public void AClosedPath_GoesBackToItsStart()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)), new ChiselPathPoint(new Vector3(2, 2, 0)) };
            var open   = Matrices(new ChiselPath(points), 8);
            var closed = Matrices(new ChiselPath(points) { closed = true }, 8);
            Assert.That(closed.Count, Is.GreaterThan(open.Count));
            Assert.That(math.distance(closed[closed.Count - 1].c3.xyz, float3.zero), Is.LessThan(kEpsilon), "back at the start");
        }

        // An extruded shape along a curve: a brush for each step, each convex
        [Test]
        public void AnExtrudedShapeAlongACurve_IsConvexBrushesAlongIt()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = QuarterCircle();
            definition.path.curveSegments = 6;
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(definition);
            Assert.That(brushes.Count, Is.EqualTo(StepsOf(definition.path, 0, 6)));
            for (int b = 0; b < brushes.Count; b++)
            {
                var (vertices, planes) = brushes[b];
                foreach (var plane in planes)
                    foreach (var vertex in vertices)
                        Assert.That(math.dot(plane.xyz, vertex) + plane.w, Is.LessThan(kEpsilon), $"brush {b} isn't convex");
            }
        }

        // A path going straight up to (0, 0, 0), then along the quarter circle from there; middle the point between them
        static ChiselPath StraightThenCurved(out ChiselPathPoint middle)
        {
            var curve = QuarterCircle();
            middle = curve.segments[0];
            return new ChiselPath(new[] { new ChiselPathPoint(new Vector3(0, -2, 0)), middle, curve.segments[1] });
        }

        // the smoothing group of each side face of each step of a shape's path, by the step and the surface of the side
        // (caps left out), checking each step is one brush
        static Dictionary<(int step, int surface), HashSet<uint>> SideGroups(ChiselExtrudedShapeDefinition definition, out int steps)
        {
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            var surfaces = BrushMeshManager.BuildInternalSurfaceArrayBlob(definition.RequiredSurfaceCount, Allocator.TempJob);
            try
            {
                var count = settings.PrepareAndCountRequiredBrushMeshes();
                steps = settings.pathMatrices.Length - 1;
                Assert.That(count, Is.EqualTo(steps), "a brush for each step");
                var nodes = new NativeList<GeneratedNode>(count, Allocator.Temp);
                try
                {
                    nodes.Resize(count, NativeArrayOptions.ClearMemory);
                    Assert.That(settings.GenerateNodes(surfaces, nodes, Allocator.Temp), Is.True, "generated");
                    var groups = new Dictionary<(int, int), HashSet<uint>>();
                    for (int step = 0; step < nodes.Length; step++)
                    {
                        Assert.That(nodes[step].brushMesh.IsCreated, $"step {step} is built");
                        ref var polygons = ref nodes[step].brushMesh.Value.polygons;
                        for (int p = 0; p < polygons.Length; p++)
                        {
                            if (polygons[p].descriptionIndex < 2)
                                continue;
                            var key = (step, polygons[p].descriptionIndex);
                            if (!groups.TryGetValue(key, out var set))
                                groups[key] = set = new HashSet<uint>();
                            set.Add(polygons[p].surface.details.smoothingGroup);
                        }
                        nodes[step].brushMesh.Dispose();
                    }
                    return groups;
                }
                finally
                {
                    nodes.Dispose();
                }
            }
            finally
            {
                surfaces.Dispose();
                settings.Dispose();
            }
        }

        // The one smoothing group a side has along the steps from first to last (it has one), checking it has it on all
        static uint GroupAlong(Dictionary<(int step, int surface), HashSet<uint>> groups, int surface, int first, int last)
        {
            var group = groups[(first, surface)];
            Assert.That(group.Count, Is.EqualTo(1), $"side {surface} at step {first} is in one group");
            var value = group.First();
            for (int step = first; step <= last; step++)
                Assert.That(groups[(step, surface)], Is.EquivalentTo(new[] { value }), $"side {surface} at step {step}");
            return value;
        }

        // Each side of a shape along a curved segment of its path is shaded as one curved surface along it (in a smoothing
        // group of its own: its corners with the other sides stay sharp), and along a straight one is left flat
        [Test]
        public void ASideAlongACurvedSegment_IsSmoothAlongIt()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = StraightThenCurved(out _);
            definition.path.curveSegments = 6;
            var groups   = SideGroups(definition, out var steps);
            var straight = StepsOf(definition.path, 0, 6);

            var sides = new List<uint>();
            for (int surface = 2; surface < definition.RequiredSurfaceCount; surface++)
            {
                for (int step = 0; step < straight; step++)
                    Assert.That(groups[(step, surface)], Is.EquivalentTo(new[] { 0u }), $"side {surface} along the straight segment");
                var group = GroupAlong(groups, surface, straight, steps - 1);
                Assert.That(group, Is.Not.Zero, $"side {surface} along the curve");
                sides.Add(group);
            }
            Assert.That(sides, Is.Unique, "a group for each side");
        }

        // A shape can be wanted faceted along a curve as well
        [Test]
        public void ACurvedSegmentFaceted_LeavesItsSidesFlat()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = StraightThenCurved(out _);
            definition.path.curveSegments = 6;
            definition.settings.facetedCurves = true;
            var groups = SideGroups(definition, out _);
            foreach (var pair in groups)
                Assert.That(pair.Value, Is.EquivalentTo(new[] { 0u }), $"side {pair.Key.surface} at step {pair.Key.step}");
        }

        // Two curved segments are one curved surface where the point between them has its tangents in line; left out of
        // line, the path has a corner there, and its sides an edge
        [Test]
        public void CurvedSegmentsMeetingAtAPoint_AreOneSmoothSurfaceWhereTheyAreInLine([Values] bool inLine)
        {
            const float kHandle = 2 * 0.5523f;
            var start  = new ChiselPathPoint(Vector3.zero) { tangentOut = new Vector3(0, kHandle, 0), tangentMode = ChiselPathTangentMode.Broken };
            var middle = new ChiselPathPoint(new Vector3(2, 2, 0)) { tangentIn = new Vector3(-kHandle, 0, 0), tangentMode = ChiselPathTangentMode.Broken };
            // out of line by 20 degrees
            middle.tangentOut = inLine ? new Vector3(kHandle, 0, 0) : Quaternion.AngleAxis(-20, Vector3.forward) * new Vector3(kHandle, 0, 0);
            var end    = new ChiselPathPoint(new Vector3(4, 0, 0)) { tangentIn = new Vector3(0, kHandle, 0), tangentMode = ChiselPathTangentMode.Broken };
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = new ChiselPath(new[] { start, middle, end });
            definition.path.curveSegments = 6;
            var groups = SideGroups(definition, out var steps);
            var first  = StepsOf(definition.path, 0, 6);

            for (int surface = 2; surface < definition.RequiredSurfaceCount; surface++)
            {
                var before = GroupAlong(groups, surface, 0, first - 1);
                var after  = GroupAlong(groups, surface, first, steps - 1);
                if (inLine) Assert.That(after, Is.EqualTo(before),     $"side {surface} goes on smoothly");
                else        Assert.That(after, Is.Not.EqualTo(before), $"side {surface} has an edge at the corner");
            }
        }

        // A closed path curved all the way round, every point's tangents in line, is one curved surface all the way round
        [Test]
        public void AClosedPathCurvedAllRound_IsOneSmoothSurface()
        {
            const float kHandle = 2 * 0.5523f;
            var points = new[]
            {
                new ChiselPathPoint(new Vector3( 2, 0, 0)) { tangentIn = new Vector3(0, -kHandle, 0), tangentOut = new Vector3(0,  kHandle, 0), tangentMode = ChiselPathTangentMode.Mirrored },
                new ChiselPathPoint(new Vector3( 0, 2, 0)) { tangentIn = new Vector3( kHandle, 0, 0), tangentOut = new Vector3(-kHandle, 0, 0), tangentMode = ChiselPathTangentMode.Mirrored },
                new ChiselPathPoint(new Vector3(-2, 0, 0)) { tangentIn = new Vector3(0,  kHandle, 0), tangentOut = new Vector3(0, -kHandle, 0), tangentMode = ChiselPathTangentMode.Mirrored },
                new ChiselPathPoint(new Vector3( 0,-2, 0)) { tangentIn = new Vector3(-kHandle, 0, 0), tangentOut = new Vector3( kHandle, 0, 0), tangentMode = ChiselPathTangentMode.Mirrored },
            };
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = new ChiselPath(points) { closed = true };
            definition.path.curveSegments = 4;
            var groups = SideGroups(definition, out var steps);
            for (int surface = 2; surface < definition.RequiredSurfaceCount; surface++)
                Assert.That(GroupAlong(groups, surface, 0, steps - 1), Is.Not.Zero, $"side {surface}");
        }

        static void AssertSameMatrices(List<float4x4> expected, List<float4x4> found, float epsilon)
        {
            Assert.That(found.Count, Is.EqualTo(expected.Count), "steps");
            for (int n = 0; n < expected.Count; n++)
                for (int c = 0; c < 4; c++)
                    Assert.That(math.distance(found[n][c], expected[n][c]), Is.LessThan(epsilon), $"step {n}, column {c}");
        }

        // A point put into a curved segment splits the curve where it is: the same curve, roll and size, cut into steps of
        // its own on either side
        [Test]
        public void APointInsertedInACurvedSegment_KeepsTheCurve()
        {
            var path = QuarterCircle();
            path.segments[1].roll  = 40;
            path.segments[1].scale = 2;
            var curve  = new ChiselPath(path);
            var before = Matrices(path, 8);

            Assert.That(path.InsertPoint(0, 0.5f), Is.EqualTo(1));
            Assert.That(path.segments.Length, Is.EqualTo(3));
            var after = Matrices(path, 8);
            CurveOf(curve, 0, out var p0, out var p1, out var p2, out var p3);
            for (int n = 0; n < after.Count; n++)
                Assert.That(DistanceToCurve(after[n].c3.xyz, p0, p1, p2, p3), Is.LessThan(1e-3f), $"step {n} on the curve");
            AssertSameMatrices(before.GetRange(0, 1), after.GetRange(0, 1), 1e-3f);
            AssertSameMatrices(before.GetRange(before.Count - 1, 1), after.GetRange(after.Count - 1, 1), 1e-3f);

            // half way round: turned 45 degrees by the curve, half rolled, and half as much larger
            var half = after[StepsOf(path, 0, 8)];
            var direction = math.normalize(new float3(1, 1, 0));
            var x = math.rotate(quaternion.AxisAngle(direction, math.radians(20)), math.rotate(quaternion.RotateZ(math.radians(-45)), math.normalize(before[0].c0.xyz)));
            Assert.That(math.distance(math.normalize(half.c2.xyz), direction), Is.LessThan(1e-3f));
            Assert.That(math.distance(half.c0.xyz, x * 1.5f), Is.LessThan(1e-3f));
            Assert.That(math.length(half.c1.xyz), Is.EqualTo(1.5f).Within(1e-3f));
        }

        // its neighbors' tangents made from the points around them: the curve is kept, though they're now next to it
        [Test]
        public void APointInsertedNextToAutoSmoothPoints_KeepsTheCurve()
        {
            var points = new[]
            {
                new ChiselPathPoint(Vector3.zero),
                new ChiselPathPoint(new Vector3(1, 1, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3(2, 0, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3(3, 1, 0))
            };
            for (int segment = 0; segment < 3; segment++)
            {
                var path   = new ChiselPath(points);
                var before = new ChiselPath(path);
                Assert.That(path.InsertPoint(segment, 0.5f), Is.EqualTo(segment + 1));
                for (int n = 0; n <= 8; n++)
                {
                    var u = n / 8f;
                    for (int s = 0; s < 3; s++)
                    {
                        if (s == segment)
                        {
                            Assert.That(Vector3.Distance(path.PositionOn(s, u),     before.PositionOn(s, u / 2)),       Is.LessThan(kEpsilon), $"segment {s}, first half at {u}");
                            Assert.That(Vector3.Distance(path.PositionOn(s + 1, u), before.PositionOn(s, 0.5f + u / 2)), Is.LessThan(kEpsilon), $"segment {s}, second half at {u}");
                        } else
                            Assert.That(Vector3.Distance(path.PositionOn(s < segment ? s : s + 1, u), before.PositionOn(s, u)), Is.LessThan(kEpsilon), $"segment {s} at {u}, split {segment}");
                    }
                }
                var was = Matrices(before, 8);
                var now = Matrices(path, 8);
                AssertSameMatrices(was.GetRange(was.Count - 1, 1), now.GetRange(now.Count - 1, 1), 1e-3f);
            }
        }

        // half way along, half rolled and sized: the shape is where the segment's middle step had it
        [Test]
        public void APointInsertedInAStraightSegment_IsHalfWayAlongIt()
        {
            var a = new ChiselPathPoint(Vector3.zero);
            var b = new ChiselPathPoint(new Vector3(0, 2, 0), 2) { roll = 30 };
            var path = new ChiselPath(new[] { a, b });
            var before = Matrices(path, 8, degrees: 15);
            Assert.That(before.Count, Is.EqualTo(3), "a step for each 15 degrees it rolls");

            Assert.That(path.InsertPoint(0, 0.5f), Is.EqualTo(1));
            var middle = path.segments[1];
            Assert.That(middle.tangentMode, Is.EqualTo(ChiselPathTangentMode.Linear));
            Assert.That(Vector3.Distance(middle.position, new Vector3(0, 1, 0)), Is.LessThan(kEpsilon));
            Assert.That(middle.scale, Is.EqualTo(1.5f).Within(kEpsilon));
            Assert.That(middle.roll, Is.EqualTo(15).Within(kEpsilon));
            AssertSameMatrices(before, Matrices(path, 8, degrees: 15), kEpsilon);
        }

        [Test]
        public void APointInsertedInTheSegmentClosingAPath_GoesBetweenItsLastPointAndItsFirst()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)), new ChiselPathPoint(new Vector3(2, 2, 0)) };
            var path = new ChiselPath(points) { closed = true };
            Assert.That(path.SegmentCount, Is.EqualTo(3));
            Assert.That(path.InsertPoint(2, 0.5f), Is.EqualTo(3));
            Assert.That(Vector3.Distance(path.segments[3].position, new Vector3(1, 1, 0)), Is.LessThan(kEpsilon));
        }

        // a point added at an end, to be dragged out from it: where the end is, sized and rolled as it is, straight
        [Test]
        public void APathExtended_GetsAPointOnItsEnd()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0), 2) { roll = 20, tangentMode = ChiselPathTangentMode.Broken, tangentIn = Vector3.left } };
            var path = new ChiselPath(points);

            Assert.That(path.Extend(atStart: false), Is.EqualTo(2));
            var end = path.segments[2];
            Assert.That(end.position, Is.EqualTo(new Vector3(0, 2, 0)));
            Assert.That(end.roll, Is.EqualTo(20), "rolled as the end it goes on from");
            Assert.That(end.scale, Is.EqualTo(2));
            Assert.That(end.tangentMode, Is.EqualTo(ChiselPathTangentMode.Linear));

            Assert.That(path.Extend(atStart: true), Is.EqualTo(0));
            Assert.That(path.segments.Length, Is.EqualTo(4));
            Assert.That(path.segments[0].position, Is.EqualTo(Vector3.zero));
        }

        // a point added at an end and not dragged out from it (or dragged back) is taken out again: points on top of each
        // other can't be told apart in the scene view
        [Test]
        public void AnExtendedPointLeftOnItsEnd_IsRemoved()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)) });

            var added = path.Extend(atStart: false);
            Assert.That(path.RemoveIfOnNeighbor(added), Is.True, "not dragged");
            Assert.That(path.segments.Length, Is.EqualTo(2));

            // where a point dropped on its neighbor is put, the smallest size away
            added = path.Extend(atStart: false);
            path.segments[added].position += Vector3.up * ChiselGeneratorLimits.kMinSize;
            Assert.That(path.RemoveIfOnNeighbor(added), Is.True, "pushed off it as the smallest size");
            Assert.That(path.segments.Length, Is.EqualTo(2));

            added = path.Extend(atStart: true);
            path.segments[added].position += Vector3.down;
            Assert.That(path.RemoveIfOnNeighbor(added), Is.False, "dragged out");
            Assert.That(path.segments.Length, Is.EqualTo(3));
        }

        // an extrusion only goes forward: dragged back, a point added at an end stops on it
        [Test]
        public void AnExtendedPoint_OnlyGoesForward()
        {
            var from = new Vector3(0, 2, 0);
            Assert.That(ChiselPath.ForwardOnly(from, Vector3.up, new Vector3(0, 3, 0)), Is.EqualTo(new Vector3(0, 3, 0)));
            Assert.That(ChiselPath.ForwardOnly(from, Vector3.up, new Vector3(0, 1, 0)), Is.EqualTo(from), "back past the end");
        }

        // the way a path goes on past its ends: along its last segment, or the way its curve ends
        [Test]
        public void APathsEndDirections_AreTheWayItGoesThere()
        {
            var straight = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)) });
            Assert.That(Vector3.Distance(straight.EndDirection(atStart: false), Vector3.up),   Is.LessThan(kEpsilon));
            Assert.That(Vector3.Distance(straight.EndDirection(atStart: true),  Vector3.down), Is.LessThan(kEpsilon));

            var curved = QuarterCircle();
            Assert.That(Vector3.Distance(curved.EndDirection(atStart: false), Vector3.right), Is.LessThan(kEpsilon), "along x, the way it ends");
            Assert.That(Vector3.Distance(curved.EndDirection(atStart: true),  Vector3.down),  Is.LessThan(kEpsilon), "back along y, the way it starts");
        }

        // an open path's points before its start and after its end: where they were put, moving with their ends, or
        // straight on as far away as the neighboring point while none was; put back on their end, none again
        [Test]
        public void APathsPointsPastItsEnds_AreStraightOnUntilPut()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)), new ChiselPathPoint(new Vector3(3, 2, 0)) });
            Assert.That(Vector3.Distance(path.PointPastEnd(atStart: true),  new Vector3(0, -2, 0)), Is.LessThan(kEpsilon), "before the start");
            Assert.That(Vector3.Distance(path.PointPastEnd(atStart: false), new Vector3(6, 2, 0)),  Is.LessThan(kEpsilon), "after the end");

            path.SetPointPastEnd(atStart: false, new Vector3(4, 3, 0));
            Assert.That(path.afterEnd, Is.EqualTo(new Vector3(1, 1, 0)));
            Assert.That(path.PointPastEnd(atStart: false), Is.EqualTo(new Vector3(4, 3, 0)));
            path.segments[2].position += Vector3.forward;
            Assert.That(path.PointPastEnd(atStart: false), Is.EqualTo(new Vector3(4, 3, 1)), "moved with its end");

            path.SetPointPastEnd(atStart: false, path.segments[2].position + Vector3.up * (ChiselGeneratorLimits.kMinSize * 0.5f));
            Assert.That(path.afterEnd, Is.EqualTo(Vector3.zero), "on its end: none");
        }

        // a straight end tilted by the point after it (miterd): the way its shape faces, which is where the brush's end
        // face points
        [Test]
        public void ATiltedStraightEndsDirection_IsTheWayItsShapeFaces()
        {
            var path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)) });
            path.afterEnd = Quaternion.AngleAxis(60, Vector3.right) * Vector3.up;
            var matrices = Matrices(path, 8);
            var faces = (Vector3)math.normalize(matrices[matrices.Count - 1].c2.xyz);
            Assert.That(Vector3.Angle(faces, Vector3.up), Is.EqualTo(30).Within(1e-2f), "tilted off the segment");
            Assert.That(Vector3.Distance(path.EndDirection(atStart: false), faces), Is.LessThan(kEpsilon), "as the brushes have it");
        }

        // a point inserted anywhere along a curved segment keeps the curve
        [Test]
        public void APointInsertedAnywhereInACurvedSegment_KeepsTheCurve([Values(0.2f, 0.65f)] float t)
        {
            var path  = QuarterCircle();
            var split = new ChiselPath(path);
            split.InsertPoint(0, t);
            for (int n = 0; n <= 8; n++)
            {
                var u = n / 8f;
                Assert.That(Vector3.Distance(split.PositionOn(0, u), path.PositionOn(0, t * u)),           Is.LessThan(kEpsilon), $"first half at {u}");
                Assert.That(Vector3.Distance(split.PositionOn(1, u), path.PositionOn(0, t + (1 - t) * u)), Is.LessThan(kEpsilon), $"second half at {u}");
            }
        }

        // clicked in the scene view, as a 2D shape's point is: straight, smooth with mirrored tangents, broken; an end has
        // only the one tangent, so it goes from straight to broken and back
        [Test]
        public void APointsTangentMode_IsCycledAsAShapesPointIs()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(1, 1, 0)), new ChiselPathPoint(new Vector3(2, 0, 0)) };
            var path = new ChiselPath(points);
            path.CycleTangentMode(1); Assert.That(path.segments[1].tangentMode, Is.EqualTo(ChiselPathTangentMode.Mirrored));
            Assert.That(path.segments[1].tangentOut.sqrMagnitude, Is.GreaterThan(0), "given tangents");
            path.CycleTangentMode(1); Assert.That(path.segments[1].tangentMode, Is.EqualTo(ChiselPathTangentMode.Broken));
            path.CycleTangentMode(1); Assert.That(path.segments[1].tangentMode, Is.EqualTo(ChiselPathTangentMode.Linear));

            path.CycleTangentMode(2); Assert.That(path.segments[2].tangentMode, Is.EqualTo(ChiselPathTangentMode.Broken));
            path.CycleTangentMode(2); Assert.That(path.segments[2].tangentMode, Is.EqualTo(ChiselPathTangentMode.Linear));

            path.SetTangentMode(1, ChiselPathTangentMode.AutoSmooth);
            path.CycleTangentMode(1); Assert.That(path.segments[1].tangentMode, Is.EqualTo(ChiselPathTangentMode.Broken), "a mode only the inspector sets goes on to broken");
        }

        [Test]
        public void RemovingSelectedPoints_LeavesAtLeastTwo()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(Vector3.up), new ChiselPathPoint(Vector3.up * 2), new ChiselPathPoint(Vector3.up * 3) };
            var path = new ChiselPath(points);
            Assert.That(path.RemovePoints(new[] { 0, 1, 2 }), Is.False, "would leave one");
            Assert.That(path.segments.Length, Is.EqualTo(4));
            Assert.That(path.RemovePoints(new[] { 2, 0 }), Is.True);
            Assert.That(path.segments.Length, Is.EqualTo(2));
            Assert.That(path.segments[0].position, Is.EqualTo(Vector3.up));
            Assert.That(path.segments[1].position, Is.EqualTo(Vector3.up * 3));
        }

        // a closed path has no ends
        [Test]
        public void AClosedPath_IsNotExtended()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)), new ChiselPathPoint(new Vector3(2, 2, 0)) };
            var path = new ChiselPath(points) { closed = true };
            Assert.That(path.Extend(atStart: false), Is.EqualTo(-1));
            Assert.That(path.segments.Length, Is.EqualTo(3));
        }

        [Test]
        public void RemovingAPoint_LeavesAtLeastTwo()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)), new ChiselPathPoint(new Vector3(2, 2, 0)) };
            var path = new ChiselPath(points);
            Assert.That(path.RemovePoint(1), Is.True);
            Assert.That(path.segments.Length, Is.EqualTo(2));
            Assert.That(path.segments[1].position, Is.EqualTo(new Vector3(2, 2, 0)));
            Assert.That(path.RemovePoint(0), Is.False);
            Assert.That(path.segments.Length, Is.EqualTo(2));
        }

        // a made tangent dragged: the point keeps the curve through it, its tangents in line, and faces along them
        [Test]
        public void AnAutoSmoothPointsTangentDragged_StaysInLine()
        {
            var points = new[]
            {
                new ChiselPathPoint(Vector3.zero),
                new ChiselPathPoint(new Vector3(1, 1, 0)) { tangentMode = ChiselPathTangentMode.AutoSmooth },
                new ChiselPathPoint(new Vector3(2, 0, 0))
            };
            var path = new ChiselPath(points);
            path.GetTangents(1, out var madeIn, out _);
            path.SetTangent(1, 1, new Vector3(1, 0.5f, 0));

            var point = path.segments[1];
            Assert.That(point.tangentMode, Is.EqualTo(ChiselPathTangentMode.Continuous));
            Assert.That(point.tangentOut, Is.EqualTo(new Vector3(1, 0.5f, 0)));
            Assert.That(Vector3.Distance(point.tangentIn, -new Vector3(1, 0.5f, 0).normalized * madeIn.magnitude), Is.LessThan(kEpsilon));
            Assert.That(Vector3.Angle(path.OrientationAt(1) * Vector3.up, point.tangentOut), Is.LessThan(1e-2f), "facing along them");
        }

        // a straight point given tangents of its own: it curves as an AutoSmooth one would, and faces along the curve
        [Test]
        public void ALinearPointMadeMirrored_CurvesAsAutoSmoothWould()
        {
            var points = new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(1, 1, 0)), new ChiselPathPoint(new Vector3(2, 0, 0)) };
            var path = new ChiselPath(points);
            path.SetTangentMode(1, ChiselPathTangentMode.Mirrored);

            var point = path.segments[1];
            Assert.That(point.tangentMode, Is.EqualTo(ChiselPathTangentMode.Mirrored));
            Assert.That(Vector3.Distance(point.tangentOut, new Vector3(2, 0, 0) / 6), Is.LessThan(kEpsilon));
            Assert.That(Vector3.Distance(point.tangentIn, -point.tangentOut), Is.LessThan(kEpsilon));
            Assert.That(Vector3.Angle(path.OrientationAt(1) * Vector3.up, point.tangentOut), Is.LessThan(1e-2f), "facing along them");

            path.SetTangentMode(1, ChiselPathTangentMode.Linear);
            Assert.That(path.segments[1].tangentOut, Is.EqualTo(Vector3.zero));
        }

        static ChiselPathPoint P(Vector3 position, ChiselPathTangentMode mode, Vector3 tangentIn, Vector3 tangentOut)
        {
            return new ChiselPathPoint(position) { tangentMode = mode, tangentIn = tangentIn, tangentOut = tangentOut };
        }

        // A wide shape along a curve drawn in the scene view, its middle point dragged about (where it was, and moved
        // back along z where nothing was built): it is built, and every brush is convex and right side out
        [Test]
        public void AWideShapeAlongACurve_IsBuiltRightSideOut([Values(0f, -2f)] float middleZ)
        {
            AssertAWideShapeIsBuiltRightSideOut(new Vector3(2.875f, 7.75f, 1.75f + middleZ));
        }

        // where the middle point was dragged to, folding the shape over itself on the bend
        static readonly Vector3[] kFoldedMiddles =
        {
            new Vector3(-0.75f, 10f, 0f), new Vector3(-0.75f, 11f, 2f), new Vector3(1.75f, 5f, -4f), new Vector3(4.25f, 11f, 0f),
            new Vector3(5.5f, 9f, 2f),    new Vector3(5.5f, 11f, 0f),   new Vector3(6.75f, 6f, 0f)
        };

        // The same shape with its middle point dragged further, until it folds over itself on the bend: still built
        [Test]
        public void AWideShapeFoldedOverItsBend_IsBuiltRightSideOut([ValueSource(nameof(kFoldedMiddles))] Vector3 middle)
        {
            AssertAWideShapeIsBuiltRightSideOut(middle);
        }

        static void AssertAWideShapeIsBuiltRightSideOut(Vector3 middle)
        {
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(AWideShapeWithItsMiddleAt(middle));
            Assert.That(brushes, Is.Not.Empty);
            for (int b = 0; b < brushes.Count; b++)
            {
                var (vertices, planes) = brushes[b];
                var center = float3.zero;
                foreach (var vertex in vertices)
                    center += vertex;
                center /= vertices.Length;
                foreach (var plane in planes)
                {
                    Assert.That(math.dot(plane.xyz, center) + plane.w, Is.LessThan(0), $"brush {b} is inside out");
                    foreach (var vertex in vertices)
                        Assert.That(math.dot(plane.xyz, vertex) + plane.w, Is.LessThan(kEpsilon * 10), $"brush {b} isn't convex");
                }
            }
        }

        // The Free Draw shape as it was drawn in the scene view, copied exactly
        internal static ChiselExtrudedShapeDefinition TheFreeDrawShape()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(5.125f, 1.25f), new CurveControlPoint2D(-1.625f, -5.75f), new CurveControlPoint2D(-5.125f, 1.25f), new CurveControlPoint2D(-0.125f, 5.75f), new CurveControlPoint2D(3.375f, 4.75f) });
            definition.path = new ChiselPath(new[]
            {
                P(new Vector3(0f, 0f, 0f), ChiselPathTangentMode.Linear, Vector3.zero, Vector3.zero),
                P(new Vector3(2.875f, 7.75f, 1.75f), ChiselPathTangentMode.Mirrored, new Vector3(1.25f, -2f, -1f), new Vector3(-1.25f, 2f, 1f)),
                P(new Vector3(1.9728000164031982f, 12.553999900817871f, 0.6955000162124634f), ChiselPathTangentMode.Linear, Vector3.zero, Vector3.zero),
            });
            definition.path.curveSegments = 8;
            definition.settings.twistedSidePieces = 4;
            return definition;
        }

        // The Free Draw shape's two curved segments are each cut into Path Curve Segments steps
        [Test]
        public void TheFreeDrawShape_IsPathCurveSegmentsStepsAlongEachOfItsCurves()
        {
            var definition = TheFreeDrawShape();
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                Assert.That(settings.pathMatrices.Length, Is.EqualTo(2 * 8 + 1));
            }
            finally
            {
                settings.Dispose();
            }
        }

        // The Free Draw shape isn't rolled: every step turns it round a line in the planes at both its ends, so none of its
        // sides twist, and none are cut
        [Test]
        public void TheFreeDrawShape_HasFlatSides()
        {
            var definition = TheFreeDrawShape();
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var shape = definition.shape.controlPoints;
                for (int n = 1; n < settings.pathMatrices.Length; n++)
                    for (int i = 0; i < shape.Length; i++)
                    {
                        var twist = BrushMeshFactory.SideTwist(shape[i].position, shape[(i + 1) % shape.Length].position, settings.pathMatrices[n - 1], settings.pathMatrices[n]);
                        Assert.That(twist, Is.LessThan(1e-5f), $"side {i} of step {n}");
                    }
                Assert.That(MostSidePieces(in settings), Is.EqualTo(1), "pieces of the most cut side");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // Rolled at its middle point, the Free Draw shape's sides twist along its steps: they are cut across their width,
        // and the path into no more steps than it was
        [Test]
        public void TheFreeDrawShapeRolled_HasItsTwistedSidesCutAcrossTheirWidth()
        {
            var definition = TheFreeDrawShape();
            definition.path.segments[1].roll = 30;
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                Assert.That(settings.pathMatrices.Length, Is.EqualTo(2 * 8 + 1), "rings");
                Assert.That(MostSidePieces(in settings), Is.GreaterThan(1), "pieces of the most cut side");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // the most pieces a side of the shape is cut into across its width
        static int MostSidePieces(in ChiselExtrudedShape settings)
        {
            var cuts = BrushMeshFactory.CutSides(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in settings.pathMatrices, settings.MaxSidePieces, Allocator.Temp);
            var most = 0;
            for (int i = 0; i < cuts.Length; i++)
                most = math.max(most, cuts[i].pieces);
            cuts.Dispose();
            return most;
        }

        // the wide shape along the curve drawn in the scene view, its middle point where it was
        internal static ChiselExtrudedShapeDefinition AWideShapeAlongACurve()
        {
            return AWideShapeWithItsMiddleAt(new Vector3(2.875f, 7.75f, 1.75f));
        }

        // the same with its middle point dragged to middle
        static ChiselExtrudedShapeDefinition AWideShapeWithItsMiddleAt(Vector3 middle)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(5.125f, 1.25f), new CurveControlPoint2D(-1.625f, -5.75f), new CurveControlPoint2D(-5.125f, 1.25f), new CurveControlPoint2D(-0.125f, 5.75f), new CurveControlPoint2D(2.125f, 3.25f) });
            definition.path = new ChiselPath(new[]
            {
                P(new Vector3(0f, 0f, 0f), ChiselPathTangentMode.Linear, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f)),
                P(middle, ChiselPathTangentMode.Mirrored, new Vector3(-0.3125f, -2f, -0.0833333358f), new Vector3(0.3125f, 2f, 0.0833333358f)),
                P(new Vector3(1.875f, 12f, 0.5f), ChiselPathTangentMode.Linear, new Vector3(0f, 0f, 0f), new Vector3(0f, 0f, 0f)),
            });
            return definition;
        }

        // the same, rolled to its middle point and back: its sides are twisted
        static ChiselExtrudedShapeDefinition AWideShapeRolledAlongACurve()
        {
            var definition = AWideShapeAlongACurve();
            definition.path.segments[1].roll = 20;
            return definition;
        }

        // the same shape, rolled along a quarter of a circle
        internal static ChiselExtrudedShapeDefinition AWideShapeRolledAlongAQuarterCircle()
        {
            var definition = AWideShapeAlongACurve();
            definition.path = QuarterCircle();
            definition.path.segments[1].roll = 40;
            return definition;
        }

        // a box rolled a quarter turn along a quarter of a circle
        static ChiselExtrudedShapeDefinition ABoxRolledAlongAQuarterCircle()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1) });
            definition.path = QuarterCircle();
            definition.path.segments[1].roll = 90;
            return definition;
        }

        internal static readonly string[] kRolledShapes = { "a box", "a wide shape", "a wide shape that bends inside it" };

        internal static ChiselExtrudedShapeDefinition ARolledShape(string shape)
        {
            return shape == kRolledShapes[0] ? ABoxRolledAlongAQuarterCircle()
                 : shape == kRolledShapes[1] ? AWideShapeRolledAlongAQuarterCircle()
                 :                             AWideShapeRolledAlongACurve();
        }

        // where the middle point is (before it is scaled), the roll of the middle and the last point, and the scale
        static readonly (Vector3 middle, float roll, float endRoll, float scale)[] kSharpBends =
        {
            (new Vector3( 2.25258255f, 5.455426f,    3.95037079f),   34.3987961f,   15.7864952f, 0.593240738f),
            (new Vector3(-2.11173725f, 3.35470772f,  3.49052525f),  -28.117527f,   -24.4199257f, 0.163681492f),
            (new Vector3( 0.0779171f,  4.025072f,   -0.891275167f),  86.33766f,      0f,         0.220943719f),
            (new Vector3( 1.28071117f, 7.122836f,   -3.52868319f),   -3.75344038f,  39.46836f,   0.345787764f),
            (new Vector3(-1.77457833f, 7.42876959f, -1.43272853f), -78.71229f,   -10.1812468f, 0.8691378f),
            (new Vector3( 3.84504747f, 5.64273357f,  0.0889678f),   62.2301445f,  -4.75245857f, 0.2340551f)
        };

        // The wide shape rolled on a sharp bend, where a flat side of a brush has a corner all but on one of its edges and
        // folds as one face, a side is behind the line a step turns round at one of its ends, or a brush has a corner all but
        // between two others: it is built, with no brush refused (that logs an error)
        [Test]
        public void AWideShapeRolledOnASharpBend_IsBuilt([Values(0, 1, 2, 3, 4, 5)] int bend)
        {
            var (middle, roll, endRoll, scale) = kSharpBends[bend];
            var definition = AWideShapeWithItsMiddleAt(middle);
            var points = definition.path.segments;
            points[1].roll = roll;
            points[2].roll = endRoll;
            for (int i = 0; i < points.Length; i++)
            {
                points[i].position   *= scale;
                points[i].tangentIn  *= scale;
                points[i].tangentOut *= scale;
            }
            for (int i = 0; i < definition.shape.controlPoints.Length; i++)
                definition.shape.controlPoints[i].position *= scale;
            Assert.That(ChiselRevolvedShapeBrushTests.Brushes(definition), Is.Not.Empty);
        }

        // A rolled step keeps the shape's outline at both its ends, up to the line it turns round: where the outline crosses
        // that line, at each end in its own place, is in one of its brushes. With one place for both a piece of the side is missing
        [Test]
        public void ARolledShapesSteps_KeepTheOutlineUpToTheirTurn([ValueSource(nameof(kRolledShapes))] string shape)
        {
            const float kOn = CSGConstants.kFatPlaneWidthEpsilon, kNear = 2e-3f; // thinner parts are left out
            var definition = ARolledShape(shape);
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            var report   = new System.Text.StringBuilder();
            int crossings = 0, missing = 0;
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var steps = StepBrushes(in settings, definition);
                for (int s = 0; s < steps.Length; s++)
                {
                    for (int end = 0; end < 2; end++)
                    {
                        var matrix = settings.pathMatrices[s + end];
                        var other  = Ring(settings.pathMatrices[s + 1 - end]);
                        for (int p = 0; p < settings.polygonVerticesSegments.Length; p++)
                        {
                            var first = p == 0 ? 0 : settings.polygonVerticesSegments[p - 1];
                            var last  = settings.polygonVerticesSegments[p];
                            for (int i = first; i < last; i++)
                            {
                                if (settings.polygonVerticesList[i].cut)
                                    continue;
                                var a = math.transform(matrix, new float3(settings.polygonVerticesList[i].position, 0));
                                var b = math.transform(matrix, new float3(settings.polygonVerticesList[i + 1 < last ? i + 1 : first].position, 0));
                                var fromA = math.dot(other.xyz, a) + other.w;
                                var fromB = math.dot(other.xyz, b) + other.w;
                                if (fromA * fromB >= 0)
                                    continue;
                                var crossing = math.lerp(a, b, fromA / (fromA - fromB));
                                // a corner next to the line is on it
                                if (math.distance(crossing, a) < kNear || math.distance(crossing, b) < kNear)
                                    continue;
                                crossings++;
                                var nearest = float.MaxValue;
                                foreach (var brush in steps[s])
                                {
                                    var outside = float.MinValue;
                                    foreach (var plane in brush.planes)
                                        outside = math.max(outside, math.dot(plane.xyz, crossing) + plane.w);
                                    nearest = math.min(nearest, outside);
                                }
                                if (nearest > kOn && missing++ < 10)
                                    report.Append($"\n  step {s} end {end}: at {crossing}, {nearest} out of the nearest brush");
                            }
                        }
                    }
                }
            }
            finally
            {
                settings.Dispose();
            }
            if (shape != kRolledShapes[0])
                Assert.That(crossings, Is.GreaterThan(0), "sides that cross the line a step turns round");
            Assert.That(missing, Is.Zero, $"places out of the step, of {crossings}:{report}");
        }

        // Each brush of a step is between the planes the step starts and ends in, to the rounding of its corners: a corner
        // of the shape the step turns round that goes past the other end's plane by less than the step's parts are cut at
        // (StepParts) is cut off there. Else the brush's faces there would be off that plane, and off the faces the next
        // step has in it, and the CSG would leave slivers between them inside the shape
        [Test]
        public void AStepsBrushes_AreBetweenItsEnds()
        {
            const float kOnPlane = 3e-5f;
            var definition = AWideShapeAlongACurve();
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var matrices = settings.pathMatrices;
                var checkedBrushes = 0;
                var stepBrushes = StepBrushes(in settings, definition);
                for (int s = 0; s + 1 < matrices.Length; s++)
                {
                    var brushes = stepBrushes[s];
                    foreach (var (ring, plane) in new[] { (s, Ring(matrices[s])), (s + 1, Ring(matrices[s + 1])) })
                    {
                        for (int b = 0; b < brushes.Count; b++)
                        {
                            float nearest = float.MaxValue, furthest = float.MinValue;
                            foreach (var vertex in brushes[b].vertices)
                            {
                                var distance = math.dot(plane.xyz, vertex) + plane.w;
                                nearest  = math.min(nearest, distance);
                                furthest = math.max(furthest, distance);
                            }
                            Assert.That(nearest >= -kOnPlane || furthest <= kOnPlane, Is.True,
                                        $"step {s}'s brush {b} goes past ring {ring} ({nearest} to {furthest})");
                            checkedBrushes++;
                        }
                    }
                }
                Assert.That(checkedBrushes, Is.GreaterThan(0), "brushes");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // A bar wider than its bend: the part past the bend's middle sweeps backwards, folding over itself. Nothing is built
        // where no part of the bar goes: just past that middle, on the side the path goes on to
        [Test]
        public void ABarFoldingOverItsBend_IsOnlyWhereItSweeps()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-4, -0.5f), new CurveControlPoint2D(4, -0.5f), new CurveControlPoint2D(4, 0.5f), new CurveControlPoint2D(-4, 0.5f) });
            definition.path = QuarterCircle();  // round (2, 0, 0), radius 2: the bar reaches past it
            definition.path.curveSegments = 8;
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(definition);
            Assert.That(brushes, Is.Not.Empty);
            for (float x = 2.25f; x <= 4; x += 0.25f)
            {
                // the bar past (2, 0, 0) turns round it backwards, away from +y
                var probe = new float3(x, 0.05f, 0);
                for (int b = 0; b < brushes.Count; b++)
                {
                    var inside = true;
                    foreach (var plane in brushes[b].planes)
                        inside &= math.dot(plane.xyz, probe) + plane.w < -kEpsilon;
                    Assert.That(inside, Is.False, $"brush {b} has {probe} in it, where the bar never goes");
                }
            }
        }

        // The middle point of the wide shape where it was drawn, and dragged about until the shape folds over its bend
        static readonly Vector3[] kWideShapeMiddles =
        {
            new Vector3(2.875f, 7.75f, 1.75f),
            new Vector3(-0.75f, 10f, 0f), new Vector3(-0.75f, 11f, 2f), new Vector3(1.75f, 5f, -4f), new Vector3(4.25f, 11f, 0f),
            new Vector3(5.5f, 9f, 2f),    new Vector3(5.5f, 11f, 0f),   new Vector3(6.75f, 6f, 0f)
        };

        // A shape folding over itself on its bend: each step is brushes that each stay on one side of the step's first
        // ring and on one side of its last. Every point of the shape goes from one ring to the next on its own side of
        // them, so a brush across a ring covers the side of it nothing goes to, and the fold has steps in it
        [Test]
        public void AWideShapeFoldedOverItsBend_KeepsEachBrushToOneSideOfItsRings([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            AssertEachBrushKeepsToOneSideOfItsRings(AWideShapeWithItsMiddleAt(middle));
        }

        static readonly string[] kFoldingShapes = { "a bar round a quarter circle", "a square round a U-turn" };

        [Test]
        public void AShapeFoldedOverItsBend_KeepsEachBrushToOneSideOfItsRings([ValueSource(nameof(kFoldingShapes))] string shape, [Values(2, 8)] int curveSteps)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path.curveSegments = curveSteps;
            if (shape == kFoldingShapes[0])
            {
                definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-4, -0.5f), new CurveControlPoint2D(4, -0.5f), new CurveControlPoint2D(4, 0.5f), new CurveControlPoint2D(-4, 0.5f) });
                definition.path  = QuarterCircle();
            }
            else
            {
                definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-1.5f, -1.5f), new CurveControlPoint2D(1.5f, -1.5f), new CurveControlPoint2D(1.5f, 1.5f), new CurveControlPoint2D(-1.5f, 1.5f) });
                definition.path  = UTurn();
            }
            AssertEachBrushKeepsToOneSideOfItsRings(definition);
        }

        static void AssertEachBrushKeepsToOneSideOfItsRings(ChiselExtrudedShapeDefinition definition)
        {
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var vertices = settings.polygonVerticesList;
                var segments = settings.polygonVerticesSegments;
                var matrices = settings.pathMatrices;
                float2 low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < vertices.Length; i++) { low = math.min(low, vertices[i].position); high = math.max(high, vertices[i].position); }
                var size      = math.cmax(high - low);
                // a corner this near a ring is on it (as the step's turn has it)
                var tolerance = 2 * CSGConstants.kFatPlaneWidthEpsilon;
                var inset     = size / 10;
                var spacing   = size / 24;

                var folds = 0;
                var stepBrushes = StepBrushes(in settings, definition);
                for (int s = 0; s + 1 < matrices.Length; s++)
                {
                    var brushes = stepBrushes[s];
                    var ring0 = Ring(matrices[s]);
                    var ring1 = Ring(matrices[s + 1]);
                    for (int b = 0; b < brushes.Count; b++)
                    {
                        foreach (var (ring, plane) in new[] { (s, ring0), (s + 1, ring1) })
                        {
                            float nearest = float.MaxValue, furthest = float.MinValue;
                            foreach (var vertex in brushes[b].vertices)
                            {
                                var distance = math.dot(plane.xyz, vertex) + plane.w;
                                nearest  = math.min(nearest, distance);
                                furthest = math.max(furthest, distance);
                            }
                            Assert.That(nearest >= -tolerance || furthest <= tolerance, Is.True,
                                        $"step {s}'s brush {b} is on both sides of ring {ring} ({nearest} to {furthest})");
                        }
                    }

                    // the shape's points going forward from the step's first ring and back
                    bool forward = false, back = false;
                    for (int i = 0; i < vertices.Length; i++)
                    {
                        var along = math.dot(ring0.xyz, math.transform(matrices[s + 1], new float3(vertices[i].position, 0))) + ring0.w;
                        forward |= along >  tolerance;
                        back    |= along < -tolerance;
                    }
                    if (forward && back)
                        folds++;

                    // and nothing is left out: every point of the shape, away from its sides, goes from one ring to the
                    // next inside the brushes
                    for (float x = low.x; x <= high.x; x += spacing)
                    for (float y = low.y; y <= high.y; y += spacing)
                    {
                        var point = new float2(x, y);
                        if (!InsideShape(in vertices, in segments, point, inset))
                            continue;
                        var from = math.transform(matrices[s],     new float3(point, 0));
                        var to   = math.transform(matrices[s + 1], new float3(point, 0));
                        for (float t = 0.25f; t < 1; t += 0.25f)
                        {
                            var probe = math.lerp(from, to, t);
                            Assert.That(brushes.Exists(brush => Contains(brush.planes, probe, tolerance)), Is.True,
                                        $"{point} on its way along step {s} ({probe}) is in no brush");
                        }
                    }
                }
                Assert.That(folds, Is.GreaterThan(0), "it folds");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // A shape folding over itself on its bend: its brushes are only where the shape goes from one step's ring to the
        // next, as the shape at the matrices in between (a hull across what it folds round would stand out of it as a
        // step in the fold). Measured at the middle of every two corners of a brush
        [Test]
        public void AWideShapeFoldedOverItsBend_IsOnlyWhereTheShapeGoes([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            AssertOnlyWhereTheShapeGoes(AWideShapeWithItsMiddleAt(middle));
        }

        static void AssertOnlyWhereTheShapeGoes(ChiselExtrudedShapeDefinition definition)
        {
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var vertices = settings.polygonVerticesList;
                var segments = settings.polygonVerticesSegments;
                var matrices = settings.pathMatrices;
                float2 low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < vertices.Length; i++) { low = math.min(low, vertices[i].position); high = math.max(high, vertices[i].position); }
                var tolerance = math.cmax(high - low) / 200;

                var report = new System.Text.StringBuilder();
                var stepBrushes = StepBrushes(in settings, definition);
                for (int s = 0; s + 1 < matrices.Length; s++)
                    AppendOffTheShape(report, s, stepBrushes[s], matrices[s], matrices[s + 1], in vertices, in segments, settings.MaxSidePieces, tolerance);
                Assert.That(report.Length, Is.Zero, report.ToString());
            }
            finally
            {
                settings.Dispose();
            }
        }

        // Where the brushes of the step from matrix0 to matrix1 go further from the shape than they may (TwistAndSag),
        // measured at the middle of every two corners of a brush
        static void AppendOffTheShape(System.Text.StringBuilder report, int step, List<(float3[] vertices, float4[] planes)> brushes, float4x4 matrix0, float4x4 matrix1,
                                      in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, int maxSidePieces, float tolerance)
        {
            float worst = 0; var at = float3.zero; var worstBrush = -1;
            var sweep = Sweep(matrix0, matrix1);
            for (int b = 0; b < brushes.Count; b++)
            {
                var corners = brushes[b].vertices;
                for (int i = 0; i < corners.Length; i++)
                for (int j = i + 1; j < corners.Length; j++)
                {
                    var probe   = (corners[i] + corners[j]) * 0.5f;
                    var outside = OutsideTheSweep(probe, sweep, in vertices, in segments, worst);
                    if (outside > worst) { worst = outside; at = probe; worstBrush = b; }
                }
            }
            TwistAndSag(matrix0, matrix1, in vertices, in segments, maxSidePieces, out var twist, out var sag);
            if (worst > twist + sag + tolerance)
                report.Append($"\nstep {step}: brush {worstBrush} has {at}, {worst} from where the shape goes (twist {twist}, sag {sag})");
        }

        // How far a step's brushes may be off the shape at the matrices in between (Between): a side whose corners at one
        // step aren't in one plane is cut across its width (SidePieceCount), each piece two triangles, as far off it as
        // the piece is twisted; and straight from one ring to the next, as far as the curve sags from it
        static void TwistAndSag(float4x4 matrix0, float4x4 matrix1, in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, int maxSidePieces, out float twist, out float sag)
        {
            twist = 0; sag = 0;
            Between(matrix0, matrix1, 0.5f, out var halfX, out var halfY, out var halfOrigin);
            for (int p = 0; p < segments.Length; p++)
            {
                var start = p == 0 ? 0 : segments[p - 1];
                for (int i = start; i < segments[p]; i++)
                {
                    var a = vertices[i].position;
                    var c = vertices[i + 1 < segments[p] ? i + 1 : start].position;
                    var chord = (math.transform(matrix0, new float3(a, 0)) + math.transform(matrix1, new float3(a, 0))) * 0.5f;
                    sag = math.max(sag, math.distance(chord, halfOrigin + halfX * a.x + halfY * a.y));
                    if (vertices[i].cut)
                        continue;
                    var quad = math.transform(matrix0, new float3(a, 0)) + math.transform(matrix1, new float3(c, 0)) -
                               math.transform(matrix0, new float3(c, 0)) - math.transform(matrix1, new float3(a, 0));
                    twist = math.max(twist, math.length(quad) / (4 * BrushMeshFactory.SidePieceCount(a, c, matrix0, matrix1, maxSidePieces)));
                }
            }
        }

        // A shape folding over itself on its bend: everywhere the shape goes between one step's ring and the next is no
        // further from a brush than its brushes may be off it (TwistAndSag); none leave a notch in the fold. Measured on a
        // grid over the shape at a quarter, half and three quarters of each step; how far a point is out of a brush is
        // taken as the furthest it is in front of one of its planes, no more than its distance to it
        [Test]
        public void AWideShapeFoldedOverItsBend_FillsWhereTheShapeGoes([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            var definition = AWideShapeWithItsMiddleAt(middle);
            var brushes    = ChiselRevolvedShapeBrushTests.Brushes(definition);
            var settings   = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var vertices = settings.polygonVerticesList;
                var segments = settings.polygonVerticesSegments;
                var matrices = settings.pathMatrices;
                float2 low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < vertices.Length; i++) { low = math.min(low, vertices[i].position); high = math.max(high, vertices[i].position); }
                var tolerance = math.cmax(high - low) / 200;

                var report = new System.Text.StringBuilder();
                var probes = 0;
                for (int s = 0; s + 1 < matrices.Length; s++)
                    probes += AppendHoles(report, s, brushes, matrices[s], matrices[s + 1], in vertices, in segments, settings.MaxSidePieces, low, high, tolerance);
                Assert.That(probes, Is.GreaterThan(0), "measured");
                Assert.That(report.Length, Is.Zero, report.ToString());
            }
            finally
            {
                settings.Dispose();
            }
        }

        // A shape folding over itself on its bend: its brushes leave no gap inside it. Where a face of a brush has no other
        // brush against it (a point of it in none, nor out of one by more than CSG takes as touching), it is of the
        // shape's surface: what is in front of it, up to the next brush, isn't where the shape goes (the middle of it is
        // out of the shape). Measured at each face's middle and next to each of its corners
        [Test]
        public void AWideShapeFoldedOverItsBend_LeavesNoGapInside([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            const float kTouching = CSGConstants.kFatPlaneWidthEpsilon;
            var definition = AWideShapeWithItsMiddleAt(middle);
            var brushes    = ChiselRevolvedShapeBrushTests.Brushes(definition);
            var settings   = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var vertices = settings.polygonVerticesList;
                var segments = settings.polygonVerticesSegments;
                var matrices = settings.pathMatrices;
                float2 low = float.MaxValue, high = float.MinValue;
                for (int i = 0; i < vertices.Length; i++) { low = math.min(low, vertices[i].position); high = math.max(high, vertices[i].position); }
                var tolerance = math.cmax(high - low) / 200;

                // each step: where the shape goes, how far its brushes may be off it, and the box it is all in
                var steps = new List<((float3 x, float3 y, float3 origin)[] sweep, float allowed, float3 low, float3 high)>();
                for (int s = 0; s + 1 < matrices.Length; s++)
                {
                    var sweep = Sweep(matrices[s], matrices[s + 1]);
                    TwistAndSag(matrices[s], matrices[s + 1], in vertices, in segments, settings.MaxSidePieces, out var twist, out var sag);
                    float3 boxLow = float.MaxValue, boxHigh = float.MinValue;
                    foreach (var (x, y, origin) in sweep)
                        for (int i = 0; i < vertices.Length; i++)
                        {
                            var point = origin + x * vertices[i].position.x + y * vertices[i].position.y;
                            boxLow = math.min(boxLow, point); boxHigh = math.max(boxHigh, point);
                        }
                    steps.Add((sweep, twist + sag + tolerance, boxLow, boxHigh));
                }
                // how far a point is out of where the shape goes, and how far brushes may be off it at the nearest step
                float OutsideTheShape(float3 point, out float allowed)
                {
                    var outside = float.MaxValue;
                    allowed = 0;
                    foreach (var step in steps)
                    {
                        if (math.any(point < step.low - outside) || math.any(point > step.high + outside))
                            continue;
                        var off = OutsideTheSweep(point, step.sweep, in vertices, in segments, 0);
                        if (off < outside) { outside = off; allowed = step.allowed; }
                    }
                    return outside;
                }

                var bounds = new (float3 low, float3 high)[brushes.Count];
                for (int b = 0; b < brushes.Count; b++)
                {
                    bounds[b] = (float.MaxValue, float.MinValue);
                    foreach (var corner in brushes[b].vertices)
                        bounds[b] = (math.min(bounds[b].low, corner), math.max(bounds[b].high, corner));
                }
                bool Against(int except, float3 point)
                {
                    for (int b = 0; b < brushes.Count; b++)
                    {
                        if (b == except || math.any(point < bounds[b].low - kTouching) || math.any(point > bounds[b].high + kTouching))
                            continue;
                        if (Contains(brushes[b].planes, point, kTouching))
                            return true;
                    }
                    return false;
                }
                // how far in front of a point (along normal) the nearest other brush is, if any
                float InFront(int except, float3 point, float3 normal)
                {
                    var nearest = float.MaxValue;
                    for (int b = 0; b < brushes.Count; b++)
                    {
                        if (b == except)
                            continue;
                        float enter = 0, leave = float.MaxValue;
                        foreach (var plane in brushes[b].planes)
                        {
                            var toward = math.dot(plane.xyz, normal);
                            var from    = math.dot(plane.xyz, point) + plane.w;
                            if (math.abs(toward) < 1e-9f)
                            {
                                if (from > 0) { enter = float.MaxValue; break; }
                                continue;
                            }
                            var at = -from / toward;
                            if (toward < 0) enter = math.max(enter, at);
                            else             leave = math.min(leave, at);
                        }
                        if (enter <= leave && enter < nearest)
                            nearest = enter;
                    }
                    return nearest;
                }

                var report = new System.Text.StringBuilder();
                int faces = 0, gaps = 0;
                var corners = new List<float3>();
                for (int b = 0; b < brushes.Count; b++)
                {
                    foreach (var plane in brushes[b].planes)
                    {
                        corners.Clear();
                        foreach (var corner in brushes[b].vertices)
                            if (math.abs(math.dot(plane.xyz, corner) + plane.w) <= kEpsilon)
                                corners.Add(corner);
                        if (corners.Count < 3)
                            continue;
                        faces++;
                        var center = float3.zero;
                        foreach (var corner in corners)
                            center += corner;
                        center /= corners.Count;
                        var points = new List<float3> { center };
                        foreach (var corner in corners)
                            points.Add(math.lerp(corner, center, 0.1f));
                        var normal = math.normalize(plane.xyz);
                        foreach (var point in points)
                        {
                            if (Against(b, point))
                                continue;
                            var gap = InFront(b, point, normal);
                            if (!(gap < float.MaxValue))
                                continue;
                            var between = point + normal * gap * 0.5f;
                            var outside = OutsideTheShape(between, out var allowed);
                            if (outside > 0)
                                continue;
                            gaps++;
                            if (gaps <= 10)
                                report.Append($"\n  brush {b} at {point}: the next brush is {gap} in front, the shape is between (allowed {allowed})");
                            break;
                        }
                    }
                }
                Assert.That(faces, Is.GreaterThan(0), "faces measured");
                Assert.That(gaps, Is.Zero, $"faces with a gap in front of them, of {faces}:{report}");
            }
            finally
            {
                settings.Dispose();
            }
        }

        // A shape folding over itself on its bend: where a face of one of its brushes is against a face of another of the
        // same step, or of the next on the ring between them, it is on it, not just within the width CSG takes as touching
        // (CSGConstants.kFatPlaneWidthEpsilon) of it: there CSG can't tell which is in front, and leaves slivers between
        // them. Measured at each face's middle and next to each of its corners. The other faces of different steps have
        // nothing in common: where the shape folds over itself they cross, at any angle
        [Test]
        public void AWideShapeFoldedOverItsBend_HasBrushesThatAreOnEachOtherWhereTheyMeet([ValueSource(nameof(kWideShapeMiddles))] Vector3 middle)
        {
            AssertBrushesAreOnEachOtherWhereTheyMeet(AWideShapeWithItsMiddleAt(middle));
        }

        static void AssertBrushesAreOnEachOtherWhereTheyMeet(ChiselExtrudedShapeDefinition definition)
        {
            const float kTouching = CSGConstants.kFatPlaneWidthEpsilon;
            const float kOn       = 2e-5f;
            var kParallel         = math.cos(math.radians(10));
            Assert.That(definition.Validate(), Is.True);
            var brushes  = new List<(float3[] vertices, float4[] planes)>();
            var stepOf   = new List<int>();
            var rings    = new List<float4>();
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                foreach (var matrix in settings.pathMatrices)
                    rings.Add(Ring(matrix));
                var stepBrushes = StepBrushes(in settings, definition);
                for (int s = 0; s + 1 < rings.Count; s++)
                {
                    brushes.AddRange(stepBrushes[s]);
                    while (stepOf.Count < brushes.Count)
                        stepOf.Add(s);
                }
            }
            finally
            {
                settings.Dispose();
            }

            // whether the corners a brush has in a plane are all within the width of touching a ring
            static bool IsOnRing(float3[] vertices, float4 plane, float4 ring)
            {
                foreach (var corner in vertices)
                    if (math.abs(math.dot(plane.xyz, corner) + plane.w) <= kEpsilon && math.abs(math.dot(ring.xyz, corner) + ring.w) > kTouching)
                        return false;
                return true;
            }

            var report  = new System.Text.StringBuilder();
            int faces = 0, apart = 0, against = 0;
            var corners = new List<float3>();
            for (int b = 0; b < brushes.Count; b++)
            {
                foreach (var plane in brushes[b].planes)
                {
                    corners.Clear();
                    foreach (var corner in brushes[b].vertices)
                        if (math.abs(math.dot(plane.xyz, corner) + plane.w) <= kEpsilon)
                            corners.Add(corner);
                    if (corners.Count < 3)
                        continue;
                    faces++;
                    var center = float3.zero;
                    foreach (var corner in corners)
                        center += corner;
                    center /= corners.Count;
                    var points = new List<float3> { center };
                    foreach (var corner in corners)
                        points.Add(math.lerp(corner, center, 0.1f));
                    var found = false;
                    for (int other = 0; other < brushes.Count && !found; other++)
                    {
                        var stepsApart = math.abs(stepOf[other] - stepOf[b]);
                        if (other == b || stepsApart > 1)
                            continue;
                        var between = rings[math.max(stepOf[other], stepOf[b])];
                        if (stepsApart == 1 && !IsOnRing(brushes[b].vertices, plane, between))
                            continue;
                        foreach (var point in points)
                        {
                            // how far out of the other brush the point is, and the plane of it that is furthest
                            var outside = float.MinValue; var furthest = float4.zero;
                            foreach (var otherPlane in brushes[other].planes)
                            {
                                var distance = math.dot(otherPlane.xyz, point) + otherPlane.w;
                                if (distance > outside) { outside = distance; furthest = otherPlane; }
                            }
                            if (math.abs(outside) > kTouching || math.abs(math.dot(furthest.xyz, plane.xyz)) < kParallel ||
                                (stepsApart == 1 && !IsOnRing(brushes[other].vertices, furthest, between)))
                                continue;
                            // the two ends of the step, next to the line it turns round, where they cross
                            var start = rings[stepOf[b]];
                            var end   = rings[stepOf[b] + 1];
                            if (stepsApart == 0 && ((IsOnRing(brushes[b].vertices, plane, start) && IsOnRing(brushes[other].vertices, furthest, end)) ||
                                                    (IsOnRing(brushes[b].vertices, plane, end)   && IsOnRing(brushes[other].vertices, furthest, start))))
                                continue;
                            against++;
                            if (math.abs(outside) <= kOn)
                                continue;
                            apart++;
                            if (apart <= 10)
                                report.Append($"\n  brush {b} at {point}: {outside} out of brush {other}, its face at {math.degrees(math.acos(math.min(1, math.abs(math.dot(furthest.xyz, plane.xyz)))))} degrees");
                            found = true;
                            break;
                        }
                    }
                }
            }
            Assert.That(against, Is.GreaterThan(faces), $"places measured where two of the {faces} faces meet");
            Assert.That(apart, Is.Zero, $"faces nearly on another brush's, of {faces}:{report}");
        }

        // Where the shape at a quarter, half and three quarters of the step from matrix0 to matrix1 is further out of every
        // brush than the brushes may be off it (TwistAndSag), on a grid over the shape (low to high); how far a point is out
        // of a brush is taken as the furthest it is in front of one of its planes, no more than its distance to it. Gives the
        // number of points measured
        static int AppendHoles(System.Text.StringBuilder report, int step, List<(float3[] vertices, float4[] planes)> brushes, float4x4 matrix0, float4x4 matrix1,
                               in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, int maxSidePieces, float2 low, float2 high, float tolerance)
        {
            const int kGrid = 24;
            var probes = 0;
            TwistAndSag(matrix0, matrix1, in vertices, in segments, maxSidePieces, out var twist, out var sag);
            var allowed = twist + sag + tolerance;
            var bounds  = new (float3 low, float3 high)[brushes.Count];
            for (int b = 0; b < brushes.Count; b++)
            {
                bounds[b] = (float.MaxValue, float.MinValue);
                foreach (var corner in brushes[b].vertices)
                    bounds[b] = (math.min(bounds[b].low, corner), math.max(bounds[b].high, corner));
            }
            static float Outside(float4[] planes, float3 point)
            {
                var outside = float.MinValue;
                foreach (var plane in planes)
                    outside = math.max(outside, math.dot(plane.xyz, point) + plane.w);
                return outside;
            }
            for (int k = 1; k < 4; k++)
            {
                Between(matrix0, matrix1, k / 4f, out var x, out var y, out var origin);
                for (int gx = 0; gx <= kGrid; gx++)
                for (int gy = 0; gy <= kGrid; gy++)
                {
                    var q = math.lerp(low, high, new float2(gx, gy) / kGrid);
                    if (!InsideShape(in vertices, in segments, q, 0))
                        continue;
                    probes++;
                    var point = origin + x * q.x + y * q.y;
                    // a brush near enough to hold it is looked for among those whose bounds do; only if none is are
                    // they all measured, for how far out it is
                    var held = false;
                    for (int b = 0; b < brushes.Count && !held; b++)
                        held = math.all(point >= bounds[b].low - allowed & point <= bounds[b].high + allowed) && Outside(brushes[b].planes, point) <= allowed;
                    if (held)
                        continue;
                    var nearest = float.MaxValue;
                    foreach (var (_, planes) in brushes)
                        nearest = math.min(nearest, Outside(planes, point));
                    if (nearest > allowed)
                        report.Append($"\nstep {step} at {k / 4f}: {q} of the shape ({point}) is {nearest} out of every brush (twist {twist}, sag {sag})");
                }
            }
            return probes;
        }

        // the shape's axes and origin at kSweepSamples + 1 matrices evenly from matrix0 to matrix1 (Between)
        const int kSweepSamples = 64;
        static (float3 x, float3 y, float3 origin)[] Sweep(float4x4 matrix0, float4x4 matrix1)
        {
            var sweep = new (float3 x, float3 y, float3 origin)[kSweepSamples + 1];
            for (int k = 0; k <= kSweepSamples; k++)
                Between(matrix0, matrix1, k / (float)kSweepSamples, out sweep[k].x, out sweep[k].y, out sweep[k].origin);
            return sweep;
        }

        // How far a point is from the shape at any of the matrices of a sweep: how far out of the plane of the nearest, plus
        // how far out of the shape it is in that plane. Once it is no further than atMost, how much less isn't measured
        static float OutsideTheSweep(float3 point, (float3 x, float3 y, float3 origin)[] sweep, in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, float atMost)
        {
            var best = float.MaxValue;
            foreach (var (x, y, origin) in sweep)
            {
                if (best <= atMost)
                    break;
                var d = point - origin;
                double xx = math.dot(x, x), xy = math.dot(x, y), yy = math.dot(y, y), xd = math.dot(x, d), yd = math.dot(y, d);
                var determinant = xx * yy - xy * xy;
                if (determinant <= 1e-12)
                    continue;
                var q = new float2((float)((yy * xd - xy * yd) / determinant), (float)((xx * yd - xy * xd) / determinant));
                var off = math.length(x * q.x + y * q.y - d);
                best = math.min(best, off + OutsideTheShape(q, in vertices, in segments));
            }
            return best;
        }

        // The shape's axes and origin a fraction t of the way from matrix0 to matrix1: its rotation turned part of the way
        // (a blend of two rotations is none), its position and scale blended
        static void Between(float4x4 matrix0, float4x4 matrix1, float t, out float3 x, out float3 y, out float3 origin)
        {
            static quaternion Rotation(float4x4 m) => new quaternion(new float3x3(math.normalize(m.c0.xyz), math.normalize(m.c1.xyz),
                                                                                   math.normalize(math.cross(m.c0.xyz, m.c1.xyz))));
            var rotation = math.slerp(Rotation(matrix0), Rotation(matrix1), t);
            x      = math.rotate(rotation, new float3(1, 0, 0)) * math.lerp(math.length(matrix0.c0.xyz), math.length(matrix1.c0.xyz), t);
            y      = math.rotate(rotation, new float3(0, 1, 0)) * math.lerp(math.length(matrix0.c1.xyz), math.length(matrix1.c1.xyz), t);
            origin = math.lerp(matrix0.c3.xyz, matrix1.c3.xyz, t);
        }

        // how far a point is outside the shape's pieces (none inside one)
        static float OutsideTheShape(float2 point, in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments)
        {
            var nearest = float.MaxValue;
            for (int p = 0; p < segments.Length; p++)
            {
                var start = p == 0 ? 0 : segments[p - 1];
                var end   = segments[p];
                var winding = 0f;
                for (int i = start; i < end; i++) { var a = vertices[i].position; var b = vertices[i + 1 < end ? i + 1 : start].position; winding += a.x * b.y - b.x * a.y; }
                var outside = 0f;
                for (int i = start; i < end; i++)
                {
                    var a = vertices[i].position;
                    var b = vertices[i + 1 < end ? i + 1 : start].position;
                    var edge = math.normalize(b - a);
                    var outward = winding > 0 ? new float2(edge.y, -edge.x) : new float2(-edge.y, edge.x);
                    outside = math.max(outside, math.dot(point - a, outward));
                }
                nearest = math.min(nearest, outside);
            }
            return nearest;
        }

        // the plane of the shape at a matrix of its path, facing the way the path goes
        static float4 Ring(float4x4 matrix)
        {
            var normal = math.normalize(math.cross(matrix.c0.xyz, matrix.c1.xyz));
            if (math.dot(normal, matrix.c2.xyz) < 0)
                normal = -normal;
            return new float4(normal, -math.dot(normal, matrix.c3.xyz));
        }

        static bool Contains(float4[] planes, float3 point, float tolerance)
        {
            foreach (var plane in planes)
                if (math.dot(plane.xyz, point) + plane.w > tolerance)
                    return false;
            return true;
        }

        // whether a point of the shape is in one of its pieces, further than inset from its sides (not from the cuts
        // between its pieces)
        static bool InsideShape(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, float2 point, float inset)
        {
            for (int p = 0; p < segments.Length; p++)
            {
                var start = p == 0 ? 0 : segments[p - 1];
                var end   = segments[p];
                var winding = 0f;
                for (int i = start; i < end; i++) { var a = vertices[i].position; var b = vertices[i + 1 < end ? i + 1 : start].position; winding += a.x * b.y - b.x * a.y; }
                var inside = true;
                for (int i = start; i < end && inside; i++)
                {
                    var a = vertices[i].position;
                    var b = vertices[i + 1 < end ? i + 1 : start].position;
                    var edge = math.normalize(b - a);
                    var into = winding > 0 ? new float2(-edge.y, edge.x) : new float2(edge.y, -edge.x);
                    inside = math.dot(point - a, into) > (vertices[i].cut ? 0 : inset);
                }
                if (inside)
                    return true;
            }
            return false;
        }

        // a square along a path in one plane, rolled further at each point: its sides are twisted
        static ChiselExtrudedShapeDefinition ASquareRolledAlongAFlatPath()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1) });
            definition.path = new ChiselPath(new[]
            {
                P(new Vector3( 0, 0,  0), ChiselPathTangentMode.Broken, Vector3.zero,           new Vector3(2, 0, 2)),
                P(new Vector3( 5, 0,  4), ChiselPathTangentMode.Broken, new Vector3(-2, 0, 0),  new Vector3(2, 0, 1)),
                P(new Vector3(10, 0,  6), ChiselPathTangentMode.Broken, new Vector3(-1, 0, -2), new Vector3(1, 0, 2)),
                P(new Vector3(14, 0,  8), ChiselPathTangentMode.Broken, new Vector3(-2, 0, 0),  new Vector3(2, 0, 0)),
                P(new Vector3(18, 0, 11), ChiselPathTangentMode.Broken, new Vector3(-2, 0, -1), new Vector3(2, 0, 1)),
                P(new Vector3(23, 0, 12), ChiselPathTangentMode.Broken, new Vector3(-2, 0, -1), new Vector3(2, 0, 1)),
                P(new Vector3(27, 0, 15), ChiselPathTangentMode.Broken, new Vector3(-1, 0, -2), new Vector3(1, 0, 2)),
                P(new Vector3(31, 0, 18), ChiselPathTangentMode.Broken, new Vector3(-2, 0, 0),  Vector3.zero),
            });
            var rolls = new[] { 0f, 40, 90, 150, 200, 260, 300, 360 };
            for (int i = 0; i < rolls.Length; i++)
                definition.path.segments[i].roll = rolls[i];
            // not a multiple of the steps that share a middle (TwistedPath.kMostSteps): those of a segment don't end at its end
            definition.path.curveSegments = 6;
            return definition;
        }

        // A shape's path matrices, the first step of each segment of its path (and the step count), and the brushes of each step
        static (List<float4x4> matrices, int[] segmentStarts, List<(float3[] vertices, float4[] planes)>[] steps) SegmentsAndBrushes(ChiselExtrudedShapeDefinition definition)
        {
            Assert.That(definition.Validate(), Is.True);
            var settings = definition.GetBranchGenerator();
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var matrices = new List<float4x4>(settings.pathMatrices.Length);
                for (int i = 0; i < settings.pathMatrices.Length; i++)
                    matrices.Add(settings.pathMatrices[i]);
                ref var path = ref settings.pathBlob.Value;
                var starts = new int[path.SegmentCount + 1];
                for (int g = 0; g < path.SegmentCount; g++)
                    starts[g + 1] = starts[g] + path.StepCount(g);
                Assert.That(starts[^1], Is.EqualTo(matrices.Count - 1), "steps of the segments");
                return (matrices, starts, StepBrushes(in settings, definition));
            }
            finally
            {
                settings.Dispose();
            }
        }

        static void AssertSameBrushes(List<(float3[] vertices, float4[] planes)> before, List<(float3[] vertices, float4[] planes)> after, int step)
        {
            Assert.That(after.Count, Is.EqualTo(before.Count), $"brushes of step {step}");
            for (int b = 0; b < before.Count; b++)
            {
                Assert.That(after[b].vertices, Is.EqualTo(before[b].vertices), $"corners of brush {b} of step {step}");
                Assert.That(after[b].planes, Is.EqualTo(before[b].planes), $"planes of brush {b} of step {step}");
            }
        }

        // The matrices a twisted path's segment g is built from: its own, those of the steps next to it, which tell whether
        // the shape at its ends is cut (TwistedPath.IsCut), and those of the segment before it, whose last middle meets its
        // first one in the shape at its start (TwistedPath.AddRing)
        static int2 BuiltFrom(int[] segmentStarts, int g, int matrixCount)
        {
            return new int2(math.max(0, segmentStarts[math.max(0, g - 1)] - 1), math.min(matrixCount - 1, segmentStarts[g + 1] + 1));
        }

        static bool SameBits(float4x4 a, float4x4 b)
        {
            return math.all(math.asuint(a.c0) == math.asuint(b.c0)) && math.all(math.asuint(a.c1) == math.asuint(b.c1)) &&
                   math.all(math.asuint(a.c2) == math.asuint(b.c2)) && math.all(math.asuint(a.c3) == math.asuint(b.c3));
        }

        // Moving a point of a twisted path keeps the brushes of each segment whose matrices it is built from (BuiltFrom) are
        // the same: a step shares its middle (TwistedPath) only with steps of its own segment, so a change doesn't move the
        // middles of the steps further along
        [Test]
        public void ATwistedPathsPointMoved_KeepsTheBrushesOfTheSegmentsItDoesntChange()
        {
            const int kMoved = 3, kUnchanged = 6;
            var definition = ASquareRolledAlongAFlatPath();
            definition.path.curveSegments = 8;
            var (matricesBefore, starts, before) = SegmentsAndBrushes(definition);
            definition.path.segments[kMoved].position += new Vector3(0.5f, 0, 0);
            var (matricesAfter, startsAfter, after) = SegmentsAndBrushes(definition);
            Assert.That(startsAfter, Is.EqualTo(starts), "steps of each segment");
            var unchangedChecked = false;
            for (int g = 0; g + 1 < starts.Length; g++)
            {
                int first = starts[g], end = starts[g + 1];
                var from = BuiltFrom(starts, g, matricesBefore.Count);
                var same = true;
                for (int m = from.x; m <= from.y && same; m++)
                    same = SameBits(matricesBefore[m], matricesAfter[m]);
                if (!same)
                    continue;
                for (int s = first; s < end; s++)
                    AssertSameBrushes(before[s], after[s], s);
                unchangedChecked |= g == kUnchanged && end > first;
            }
            Assert.That(unchangedChecked, Is.True, $"segment {kUnchanged} compared");
        }

        // A twisted path's segment is built from the matrices of BuiltFrom alone: with the shape moved sideways at those
        // before them and after them, the segment keeps its brushes, though a step near one of its ends could share its middle
        // with steps there (segment 3), and the steps before it could share theirs differently (segment 6)
        [TestCase(3)]
        [TestCase(6)]
        public void ATwistedPathMovedBeforeAndAfterASegment_KeepsItsBrushes(int kSegment)
        {
            var definition = ASquareRolledAlongAFlatPath();
            Assert.That(definition.Validate(), Is.True);
            var settings   = definition.GetBranchGenerator();
            var moved      = default(UnsafeList<float4x4>);
            var cuts       = default(UnsafeList<BrushMeshFactory.SideCuts>);
            var movedCuts  = default(UnsafeList<BrushMeshFactory.SideCuts>);
            try
            {
                settings.PrepareAndCountRequiredBrushMeshes();
                var starts = new int[settings.pathSegmentStarts.Length + 1];
                for (int g = 0; g < settings.pathSegmentStarts.Length; g++)
                    starts[g] = settings.pathSegmentStarts[g];
                starts[^1] = settings.pathMatrices.Length - 1;
                int first = starts[kSegment], end = starts[kSegment + 1];
                var from = BuiltFrom(starts, kSegment, settings.pathMatrices.Length);
                moved = new UnsafeList<float4x4>(settings.pathMatrices.Length, Allocator.Temp);
                for (int r = 0; r < settings.pathMatrices.Length; r++)
                {
                    // before them the further from them the more, so other steps turn the shape's pieces round a line; the
                    // middles of the shape move with it
                    var matrix = settings.pathMatrices[r];
                    if (r < from.x)
                        matrix = math.mul(matrix, float4x4.Translate(new float3(0.06f * (from.x - r), 0, 0)));
                    else if (r > from.y)
                        matrix = math.mul(matrix, float4x4.Translate(new float3(0.05f, 0.05f, 0)));
                    moved.Add(matrix);
                }
                cuts       = BrushMeshFactory.CutSides(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in settings.pathMatrices, settings.MaxSidePieces, Allocator.Temp);
                movedCuts  = BrushMeshFactory.CutSides(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in moved, settings.MaxSidePieces, Allocator.Temp);
                for (int i = 0; i < cuts.Length; i++)
                    Assert.That(movedCuts[i].pieces, Is.EqualTo(cuts[i].pieces), $"pieces side {i} is cut into");

                var before = StepBrushes(in settings, definition, in settings.pathMatrices);
                var after  = StepBrushes(in settings, definition, in moved);
                for (int s = first; s < end; s++)
                    AssertSameBrushes(before[s], after[s], s);
            }
            finally
            {
                if (moved.IsCreated) moved.Dispose();
                if (cuts.IsCreated) cuts.Dispose();
                if (movedCuts.IsCreated) movedCuts.Dispose();
                settings.Dispose();
            }
        }

        // the brushes each step of a path has, in the order they are built
        struct CountEachStep : BrushMeshFactory.IStepPiece
        {
            public NativeList<int2> counts;

            public bool Piece(in UnsafeList<SegmentVertex> vertices, Range range, in UnsafeList<BrushMeshFactory.CornerSource> sources, float4x4 matrix0, float4x4 matrix1, int step)
            {
                counts.Add(new int2(step, 1));
                return true;
            }
        }

        // The brushes of each step of a shape's path, from a matrix to the next
        static List<(float3[] vertices, float4[] planes)>[] StepBrushes(in ChiselExtrudedShape settings, ChiselExtrudedShapeDefinition definition)
        {
            return StepBrushes(in settings, definition, in settings.pathMatrices);
        }

        // the same along other matrices
        static List<(float3[] vertices, float4[] planes)>[] StepBrushes(in ChiselExtrudedShape settings, ChiselExtrudedShapeDefinition definition, in UnsafeList<float4x4> matrices)
        {
            var steps = new List<(float3[] vertices, float4[] planes)>[matrices.Length - 1];
            for (int s = 0; s < steps.Length; s++)
                steps[s] = new List<(float3[] vertices, float4[] planes)>();
            var each = new CountEachStep { counts = new NativeList<int2>(Allocator.Temp) };
            try
            {
                var cuts = BrushMeshFactory.CutSides(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in matrices, settings.MaxSidePieces, Allocator.Temp);
                if (BrushMeshFactory.TwistsShape(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in matrices, in cuts))
                {
                    var path = BrushMeshFactory.TwistedPath.Create(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in matrices, in settings.pathSegmentStarts, in cuts, Allocator.Temp);
                    for (int s = 0; s < steps.Length; s++)
                        each.counts.Add(new int2(s, path.Split(s)));
                    path.Dispose();
                } else
                    BrushMeshFactory.ForEachStepPiece(ref each, in settings.polygonVerticesList, in settings.polygonVerticesSegments, in matrices);
                cuts.Dispose();
                var brushes = BuildEachBrush(in settings.polygonVerticesList, in settings.polygonVerticesSegments, in matrices, in settings.pathSegmentStarts, settings.MaxSidePieces,
                                             in settings.curveBlob, definition.RequiredSurfaceCount);
                var next = 0;
                foreach (var count in each.counts)
                    for (int i = 0; i < count.y; i++, next++)
                        if (brushes[next].vertices != null)
                            steps[count.x].Add(brushes[next]);
                Assert.That(next, Is.EqualTo(brushes.Count), "brushes of steps");
            }
            finally
            {
                each.counts.Dispose();
            }
            return steps;
        }

        static List<(float3[] vertices, float4[] planes)> BuildBrushes(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices,
                                                                        int maxSidePieces, in BlobAssetReference<ChiselCurve2DBlob> curve, int surfaceCount)
        {
            return BuildEachBrush(in vertices, in segments, in matrices, default, maxSidePieces, in curve, surfaceCount).Where(b => b.vertices != null).ToList();
        }

        // The brushes of a shape's pieces along matrices (the path's segments starting at segmentStarts), as many as
        // CountExtrudedBrushes says, without vertices where none is built
        static List<(float3[] vertices, float4[] planes)> BuildEachBrush(in UnsafeList<SegmentVertex> vertices, in UnsafeList<int> segments, in UnsafeList<float4x4> matrices,
                                                                          in UnsafeList<int> segmentStarts, int maxSidePieces, in BlobAssetReference<ChiselCurve2DBlob> curve, int surfaceCount)
        {
            var surfaces = BrushMeshManager.BuildInternalSurfaceArrayBlob(surfaceCount, Allocator.TempJob);
            var brushes  = new List<(float3[] vertices, float4[] planes)>();
            try
            {
                var count  = BrushMeshFactory.CountExtrudedBrushes(in vertices, in segments, in matrices, in segmentStarts, maxSidePieces);
                var meshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(count, Allocator.Temp);
                try
                {
                    meshes.Resize(count, NativeArrayOptions.ClearMemory);
                    Assert.That(BrushMeshFactory.GenerateExtrudedShape(meshes, in vertices, in segments, in matrices, default, in segmentStarts, maxSidePieces, true, in curve, in surfaces, Allocator.Temp),
                                Is.True, "built");
                    foreach (var mesh in meshes)
                    {
                        if (!mesh.IsCreated)
                        {
                            brushes.Add(default);
                            continue;
                        }
                        var corners = new float3[mesh.Value.localVertices.Length];
                        for (int k = 0; k < corners.Length; k++) corners[k] = mesh.Value.localVertices[k];
                        var planes = new float4[mesh.Value.localPlanes.Length];
                        for (int k = 0; k < planes.Length; k++) planes[k] = mesh.Value.localPlanes[k];
                        brushes.Add((corners, planes));
                        mesh.Dispose();
                    }
                }
                finally
                {
                    meshes.Dispose();
                }
            }
            finally
            {
                surfaces.Dispose();
            }
            return brushes;
        }

        // A straight path whose end is tilted far by the point after it, a miterd end: it is built, and right side out
        [Test]
        public void AStraightPathWithAFarTiltedEnd_IsBuilt([Values(30, 60, 75)] float degrees)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 2, 0)) });
            definition.path.afterEnd = Quaternion.AngleAxis(2 * degrees, Vector3.right) * Vector3.up;
            var brushes = ChiselRevolvedShapeBrushTests.Brushes(definition);
            Assert.That(brushes, Is.Not.Empty);
            foreach (var (vertices, planes) in brushes)
            {
                var center = float3.zero;
                foreach (var vertex in vertices)
                    center += vertex;
                center /= vertices.Length;
                foreach (var plane in planes)
                    Assert.That(math.dot(plane.xyz, center) + plane.w, Is.LessThan(0), "right side out");
            }
        }

        // a rectangle 10 wide and 2 high, the shape's one piece
        static void WideRectangle(out UnsafeList<SegmentVertex> vertices, out UnsafeList<int> segments)
        {
            vertices = new UnsafeList<SegmentVertex>(4, Allocator.Temp)
            {
                new SegmentVertex { position = new float2(-5, -1), segmentIndex = 0 },
                new SegmentVertex { position = new float2( 5, -1), segmentIndex = 1 },
                new SegmentVertex { position = new float2( 5,  1), segmentIndex = 2 },
                new SegmentVertex { position = new float2(-5,  1), segmentIndex = 3 }
            };
            segments = new UnsafeList<int>(1, Allocator.Temp) { 4 };
        }

        // the end of a step along z, length long, that rolls the shape round z by degrees
        static float4x4 Rolled(float degrees, float length) => float4x4.TRS(new float3(0, 0, length), quaternion.RotateZ(math.radians(degrees)), 1);

        // A piece of a side, from a to b, along the step from matrix0 to matrix1: how far its corner at b's end is out of
        // the plane of its other three, how wide it is, and the least any point of it travels
        static void PieceFold(float2 a, float2 b, float4x4 matrix0, float4x4 matrix1, out float twist, out float width, out float length)
        {
            var a0 = math.transform(matrix0, new float3(a, 0)); var b0 = math.transform(matrix0, new float3(b, 0));
            var a1 = math.transform(matrix1, new float3(a, 0)); var b1 = math.transform(matrix1, new float3(b, 0));
            twist  = math.abs(math.dot(math.normalize(math.cross(b0 - a0, a1 - a0)), b1 - a0));
            width  = (math.distance(a0, b0) + math.distance(a1, b1)) / 2;
            length = float.MaxValue;
            for (int i = 0; i <= 64; i++)
                length = math.min(length, math.length(math.lerp(a1 - a0, b1 - b0, i / 64f)));
        }

        // A side whose corners at one end of a step are in the plane of those at the other is one piece: carried straight
        // along, or turned round an axis in its own plane (as a revolved shape's are)
        [Test]
        public void ASideThatDoesNotTwist_IsOnePiece()
        {
            const int kMost = ChiselExtrudedShape.kMaxTwistedSidePieces;
            Assert.That(BrushMeshFactory.SidePieceCount(new float2(-5, -1), new float2(5, -1), float4x4.identity, Rolled(0, 1), kMost), Is.EqualTo(1));
            Assert.That(BrushMeshFactory.SidePieceCount(new float2(-5, -1), new float2(5, -1), float4x4.identity, float4x4.RotateX(math.radians(10)), kMost), Is.EqualTo(1));
        }

        // A side rolled round the way the path goes is twisted. Cut across its width, each piece folds across its diagonal
        // by its twist over how far it travels; it is cut until that is no more than kSideFold for every piece, or until
        // they are no wider than they travel (then the fold the other way, which only more steps of the path take down,
        // is the larger), in as few pieces as that takes, up to the most it may be cut into
        [Test]
        public void ATwistedSide_IsCutUntilEachPieceFoldsLittle([Values(1f, 5f, 20f)] float degrees, [Values(0.25f, 1f, 4f)] float length)
        {
            const int kMost = ChiselExtrudedShape.kMaxTwistedSidePieces;
            var a = new float2(-5, -1);
            var b = new float2( 5, -1);
            var matrix1 = Rolled(degrees, length);
            var pieces  = BrushMeshFactory.SidePieceCount(a, b, float4x4.identity, matrix1, kMost);
            Assert.That(pieces, Is.InRange(2, kMost));

            bool Enough(int count)
            {
                for (int j = 0; j < count; j++)
                {
                    PieceFold(math.lerp(a, b, j / (float)count), math.lerp(a, b, (j + 1) / (float)count), float4x4.identity, matrix1,
                              out var twist, out var width, out var travel);
                    if (twist / travel > BrushMeshFactory.kSideFold * 1.001f && width > travel * 1.001f)
                        return false;
                }
                return true;
            }
            if (pieces < kMost)
                Assert.That(Enough(pieces), Is.True, $"{pieces} pieces are enough");
            Assert.That(Enough(pieces - 1), Is.False, $"{pieces - 1} pieces aren't");
        }

        // A side is cut into no more pieces than it may be, however twisted; one piece when it may not be cut
        [Test]
        public void ATwistedSide_IsCutIntoNoMoreThanItMayBe([Values(1, 2, 4)] int most)
        {
            var pieces = BrushMeshFactory.SidePieceCount(new float2(-5, -1), new float2(5, -1), float4x4.identity, Rolled(20, 0.25f), most);
            Assert.That(pieces, Is.EqualTo(most));
        }

        // The most pieces a twisted side is cut into is kept within its range: none set (saved before it could be) is
        // the default, as is a new shape's
        [Test]
        public void TwistedSidePieces_StayWithinTheirRange([Values(-5, 0, 1, 7, 16, 100)] int set)
        {
            var settings = ChiselExtrudedShape.DefaultSettings;
            Assert.That(settings.twistedSidePieces, Is.EqualTo(ChiselExtrudedShape.kDefaultTwistedSidePieces));
            settings.twistedSidePieces = set;
            var expected = set == 0 ? ChiselExtrudedShape.kDefaultTwistedSidePieces
                                    : math.clamp(set, ChiselExtrudedShape.kMinTwistedSidePieces, ChiselExtrudedShape.kMaxTwistedSidePieces);
            Assert.That(settings.MaxSidePieces, Is.EqualTo(expected), "before it is validated");
            Assert.That(settings.Validate(), Is.True);
            Assert.That(settings.twistedSidePieces, Is.EqualTo(expected));
            settings.facetedCurves = true;
            Assert.That(settings.MaxSidePieces, Is.EqualTo(1), "faceted");
        }

        // A wide shape rolled round the way it goes along one step: its sides are cut across their width, so its brushes
        // are no further off its twisted sides than a piece of them is twisted (TwistAndSag), and leave no hole
        [Test]
        public void AShapeRolledAlongAStep_StaysCloseToItsTwistedSides([Values(5f, 20f)] float degrees)
        {
            const float kTolerance = 0.01f;
            WideRectangle(out var vertices, out var segments);
            var matrices = new UnsafeList<float4x4>(2, Allocator.Temp) { float4x4.identity, Rolled(degrees, 1) };
            try
            {
                const int kMost = ChiselExtrudedShape.kMaxTwistedSidePieces;
                var brushes = BuildBrushes(in vertices, in segments, in matrices, kMost, default, 6);
                var report  = new System.Text.StringBuilder();
                AppendOffTheShape(report, 0, brushes, matrices[0], matrices[1], in vertices, in segments, kMost, kTolerance);
                var probes = AppendHoles(report, 0, brushes, matrices[0], matrices[1], in vertices, in segments, kMost, new float2(-5, -1), new float2(5, 1), kTolerance);
                Assert.That(probes, Is.GreaterThan(0), "measured");
                Assert.That(report.Length, Is.Zero, report.ToString());
            }
            finally
            {
                vertices.Dispose();
                segments.Dispose();
                matrices.Dispose();
            }
        }

        // A cut between two pieces twisted by less than the width a plane is given is flat: each has it as one face, in exactly the plane the other has it in, facing
        // the other way. Two triangles along the diagonal each finds convex would be along opposite diagonals, with a wedge
        // between them
        [Test]
        public void AFlatCutBetweenTwistedPieces_IsOneFaceInTheSamePlaneOnBoth()
        {
            // two pieces of a shape, either side of the cut from (0, -0.5) to (0, 0.5), rolled round it a little: its
            // sides 10 long are twisted far more than it
            var vertices = new UnsafeList<SegmentVertex>(8, Allocator.Temp)
            {
                new SegmentVertex { position = new float2(-10, -0.5f), segmentIndex = 0 },
                new SegmentVertex { position = new float2(  0, -0.5f), segmentIndex = 0, cut = true },
                new SegmentVertex { position = new float2(  0,  0.5f), segmentIndex = 1 },
                new SegmentVertex { position = new float2(-10,  0.5f), segmentIndex = 2 },
                new SegmentVertex { position = new float2(  0, -0.5f), segmentIndex = 0 },
                new SegmentVertex { position = new float2( 10, -0.5f), segmentIndex = 3 },
                new SegmentVertex { position = new float2( 10,  0.5f), segmentIndex = 1 },
                new SegmentVertex { position = new float2(  0,  0.5f), segmentIndex = 1, cut = true },
            };
            var matrix0  = float4x4.identity;
            var matrix1  = Rolled(0.05f, 1);
            var ranges   = new[] { new Range { start = 0, end = 4 }, new Range { start = 4, end = 8 } };
            var cutCorners = new[] { new float3(0, -0.5f, 0), new float3(0, 0.5f, 0), math.transform(matrix1, new float3(0, -0.5f, 0)), math.transform(matrix1, new float3(0, 0.5f, 0)) };
            var planes   = new float4[2];
            try
            {
                var cutTwist = BrushMeshFactory.SideTwist(new float2(0, -0.5f), new float2(0, 0.5f), matrix0, matrix1);
                Assert.That(cutTwist, Is.InRange(1e-4f, CSGConstants.kFatPlaneWidthEpsilon * 0.9f), "the cut is twisted, by less than a plane's width");
                foreach (var range in ranges)
                {
                    for (int i = range.start; i < range.end; i++)
                    {
                        var a = vertices[i].position;
                        var b = vertices[i + 1 < range.end ? i + 1 : range.start].position;
                        if (math.abs(a.x - b.x) > 1)
                            Assert.That(BrushMeshFactory.SideTwist(a, b, matrix0, matrix1), Is.GreaterThan(CSGConstants.kFatPlaneWidthEpsilon), $"the side {a} to {b} is twisted");
                    }
                }

                var surfaces = BrushMeshManager.BuildInternalSurfaceArrayBlob(6, Allocator.TempJob);
                var hull     = default(BrushMeshFactory.ConvexPiece);
                try
                {
                    for (int p = 0; p < 2; p++)
                    {
                        const int count = 1;
                        var meshes = new NativeList<BlobAssetReference<BrushMeshBlob>>(count, Allocator.Temp);
                        try
                        {
                            meshes.Resize(count, NativeArrayOptions.ClearMemory);
                            var index     = 0;
                            var noMappings = default(BrushMeshFactory.SideMappings);
                            Assert.That(BrushMeshFactory.GenerateExtrudedStep(meshes, ref index, ref hull, in vertices, ranges[p], matrix0, matrix1,
                                                                              default, 0, default, in surfaces, ref noMappings, Allocator.Temp), Is.True, $"piece {p} built");
                            Assert.That(index, Is.EqualTo(count), $"piece {p}'s brushes built");
                            var onCut = 0;
                            foreach (var mesh in meshes)
                            {
                                Assert.That(mesh.IsCreated, Is.True, $"piece {p} has every brush it counts");
                                ref var blob = ref mesh.Value;
                                for (int f = 0; f < blob.polygons.Length; f++)
                                {
                                    var polygon = blob.polygons[f];
                                    var all     = true;
                                    for (int e = 0; e < polygon.edgeCount && all; e++)
                                    {
                                        var corner = blob.localVertices[blob.halfEdges[polygon.firstEdge + e].vertexIndex];
                                        all = cutCorners.Any(c => math.distance(c, corner) < kEpsilon);
                                    }
                                    if (!all) continue;
                                    onCut++;
                                    Assert.That(polygon.edgeCount, Is.EqualTo(4), $"piece {p}'s face on the cut has all its corners");
                                    planes[p] = blob.localPlanes[f];
                                }
                            }
                            Assert.That(onCut, Is.EqualTo(1), $"piece {p}'s faces on the cut");
                        }
                        finally
                        {
                            foreach (var mesh in meshes)
                                if (mesh.IsCreated) mesh.Dispose();
                            meshes.Dispose();
                        }
                    }
                }
                finally
                {
                    hull.Dispose();
                    surfaces.Dispose();
                }
                Assert.That(planes[1], Is.EqualTo(-planes[0]), "the same plane, facing the other way");
            }
            finally
            {
                vertices.Dispose();
            }
        }

        // A step that doesn't twist the shape's sides is one brush; so is one that does when they aren't cut (faceted)
        [Test]
        public void AStepThatIsNotCut_IsOneBrush([Values] bool twisted)
        {
            WideRectangle(out var vertices, out var segments);
            var matrices = new UnsafeList<float4x4>(2, Allocator.Temp) { float4x4.identity, Rolled(twisted ? 20 : 0, 1) };
            try
            {
                var most = twisted ? 1 : ChiselExtrudedShape.kMaxTwistedSidePieces;
                Assert.That(BrushMeshFactory.CountExtrudedBrushes(in vertices, in segments, in matrices, default, most), Is.EqualTo(1));
                Assert.That(BuildBrushes(in vertices, in segments, in matrices, most, default, 6).Count, Is.EqualTo(1));
            }
            finally
            {
                vertices.Dispose();
                segments.Dispose();
                matrices.Dispose();
            }
        }
    }
}
