using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;
using Random = Unity.Mathematics.Random;

namespace Chisel.Core.Tests
{
    // Several outlines put together as their program says, as Chisel's brushes and composites are, and what that makes in
    // convex pieces: every place filled is in a piece, every place outside in none, a place in one piece of each additive
    // outline round it that isn't cut there, and each side that shows is drawn with the segment of the outline it runs
    // along.
    [TestFixture]
    public class ShapeRegionTests
    {
        sealed class Outline
        {
            public float2[]       points;
            public ShapeOperation operation;
            public int            outline = -1;   // of the program, when it isn't one of the outlines after each other
        }

        static Outline Add(params float[] xy) => new() { points = Points(xy), operation = ShapeOperation.Additive };
        static Outline Cut(params float[] xy) => new() { points = Points(xy), operation = ShapeOperation.Subtractive };
        static Outline Keep(params float[] xy) => new() { points = Points(xy), operation = ShapeOperation.Intersecting };

        static float2[] Points(float[] xy)
        {
            var points = new float2[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new float2(xy[i * 2], xy[i * 2 + 1]);
            return points;
        }

        static float[] Square(float x, float y, float half) => new[] { x - half, y - half, x + half, y - half, x + half, y + half, x - half, y + half };

        static float[] Reversed(float[] xy)
        {
            var reversed = new float[xy.Length];
            for (int i = 0; i < xy.Length; i += 2)
            {
                reversed[i]     = xy[xy.Length - 2 - i];
                reversed[i + 1] = xy[xy.Length - 1 - i];
            }
            return reversed;
        }

        // the outlines after each other, each doing what it does
        static List<ShapeInstruction> InOrder(IReadOnlyList<Outline> outlines)
        {
            var program = new List<ShapeInstruction>(outlines.Count);
            for (int o = 0; o < outlines.Count; o++)
                program.Add(new ShapeInstruction { step = ShapeStep.Outline, operation = outlines[o].operation, outline = o });
            return program;
        }

        static ShapeInstruction Begin(ShapeOperation operation) => new() { step = ShapeStep.Begin, operation = operation };
        static ShapeInstruction End(ShapeOperation operation)   => new() { step = ShapeStep.End,   operation = operation };
        static ShapeInstruction Step(int outline, ShapeOperation operation) => new() { step = ShapeStep.Outline, operation = operation, outline = outline };

        // The pieces of the outlines after each other, with segments numbered on from one outline to the next
        static List<SegmentVertex[]> Pieces(params Outline[] outlines) => Pieces(InOrder(outlines), outlines);

        // The pieces of loops that are parts of the program's outlines
        static List<SegmentVertex[]> Pieces(List<ShapeInstruction> program, params Outline[] outlines)
        {
            using var vertices     = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends         = new NativeList<int>(Allocator.Temp);
            using var loopOutlines = new NativeList<int>(Allocator.Temp);
            using var steps        = new NativeArray<ShapeInstruction>(program.ToArray(), Allocator.Temp);
            var outlineCount = 0;
            foreach (var instruction in program)
                outlineCount = math.max(outlineCount, instruction.outline + 1);
            for (int o = 0; o < outlines.Length; o++)
            {
                foreach (var point in outlines[o].points)
                    vertices.Add(new SegmentVertex { position = point, segmentIndex = vertices.Length });
                ends.Add(vertices.Length);
                loopOutlines.Add(outlines[o].outline >= 0 ? outlines[o].outline : o);
                outlineCount = math.max(outlineCount, loopOutlines[o] + 1);
            }
            var pieceVertices = new UnsafeList<SegmentVertex>(16, Allocator.Temp);
            var pieceEnds     = new UnsafeList<int>(4, Allocator.Temp);
            try
            {
                Assert.That(ShapeRegion.Decompose(vertices, ends, loopOutlines, steps, outlineCount, ref pieceVertices, ref pieceEnds), Is.True, "not decomposed");
                var pieces = new List<SegmentVertex[]>();
                for (int p = 0, start = 0; p < pieceEnds.Length; start = pieceEnds[p], p++)
                {
                    var piece = new SegmentVertex[pieceEnds[p] - start];
                    for (int v = 0; v < piece.Length; v++)
                        piece[v] = pieceVertices[start + v];
                    pieces.Add(piece);
                }
                AssertConvex(pieces);
                return pieces;
            }
            finally
            {
                pieceVertices.Dispose();
                pieceEnds.Dispose();
            }
        }

        static void AssertConvex(List<SegmentVertex[]> pieces)
        {
            foreach (var piece in pieces)
            {
                Assert.That(piece.Length, Is.GreaterThanOrEqualTo(3));
                for (int v = 0; v < piece.Length; v++)
                {
                    var turn = ExactFloat2.Orientation(piece[v].position, piece[(v + 1) % piece.Length].position, piece[(v + 2) % piece.Length].position);
                    Assert.That(turn, Is.GreaterThanOrEqualTo(0), "a piece turns right");
                }
                Assert.That(Area(piece), Is.GreaterThan(0), "a piece without area");
            }
        }

        static double Area(SegmentVertex[] piece)
        {
            var sum = 0.0;
            for (int v = 0; v < piece.Length; v++)
            {
                double2 a = piece[v].position, b = piece[(v + 1) % piece.Length].position;
                sum += a.x * b.y - b.x * a.y;
            }
            return sum * 0.5;
        }

        static double Area(List<SegmentVertex[]> pieces)
        {
            var sum = 0.0;
            foreach (var piece in pieces)
                sum += Area(piece);
            return sum;
        }

        // the length of the sides that show, by segment
        static Dictionary<int, double> Shown(List<SegmentVertex[]> pieces)
        {
            var shown = new Dictionary<int, double>();
            foreach (var piece in pieces)
            {
                for (int v = 0; v < piece.Length; v++)
                {
                    if (piece[v].cut)
                        continue;
                    shown.TryGetValue(piece[v].segmentIndex, out var length);
                    shown[piece[v].segmentIndex] = length + math.distance((double2)piece[v].position, piece[(v + 1) % piece.Length].position);
                }
            }
            return shown;
        }

        static int Winding(float2[] points, double2 at)
        {
            var winding = 0;
            for (int i = 0; i < points.Length; i++)
            {
                double2 a = points[i], b = points[(i + 1) % points.Length];
                if (a.y <= at.y == b.y <= at.y)
                    continue;
                var cross = (b.x - a.x) * (at.y - a.y) - (b.y - a.y) * (at.x - a.x);
                if (b.y > a.y && cross > 0) winding++;
                if (b.y < a.y && cross < 0) winding--;
            }
            return winding;
        }

        // how many additive outlines go round a place since the last one that cuts there
        static int FilledBy(List<Outline> outlines, double2 at)
        {
            var count = 0;
            foreach (var outline in outlines)
            {
                if (Winding(outline.points, at) != 0)
                    count = outline.operation == ShapeOperation.Additive ? count + 1 : 0;
            }
            return count;
        }

        // an outline that crosses itself as the loops it is split into
        static void AddLoops(Outline outline, List<Outline> loops, int index = -1)
        {
            using var vertices     = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            foreach (var point in outline.points)
                vertices.Add(new SegmentVertex { position = point });
            ChiselCurve2DBlob.SplitAtCrossings(vertices, loopVertices, loopEnds);
            for (int l = 0, start = 0; l < loopEnds.Length; start = loopEnds[l], l++)
            {
                var points = new float2[loopEnds[l] - start];
                for (int v = 0; v < points.Length; v++)
                    points[v] = loopVertices[start + v].position;
                loops.Add(new Outline { points = points, operation = outline.operation, outline = index });
            }
        }

        static int PiecesAt(List<SegmentVertex[]> pieces, double2 at)
        {
            var count = 0;
            foreach (var piece in pieces)
            {
                var inside = true;
                for (int v = 0; v < piece.Length && inside; v++)
                {
                    double2 a = piece[v].position, b = piece[(v + 1) % piece.Length].position;
                    inside = (b.x - a.x) * (at.y - a.y) - (b.y - a.y) * (at.x - a.x) > 0;
                }
                if (inside)
                    count++;
            }
            return count;
        }

        [Test]
        public void AHole_IsLeftOut_AndItsSidesShowItsSegments([Values] bool holeClockwise)
        {
            var hole   = Square(0, 0, 1);
            var pieces = Pieces(Add(Square(0, 0, 3)), Cut(holeClockwise ? Reversed(hole) : hole));

            Assert.That(Area(pieces), Is.EqualTo(32).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(0.1, 0.2)), Is.Zero, "in the hole");
            var shown = Shown(pieces);
            for (int s = 0; s < 4; s++)
                Assert.That(shown[s], Is.EqualTo(6).Within(1e-9), $"outer side {s}");
            for (int s = 4; s < 8; s++)
                Assert.That(shown[s], Is.EqualTo(2).Within(1e-9), $"hole side {s}");
            Assert.That(pieces.Count, Is.LessThanOrEqualTo(6), "pieces that could be one");
        }

        [Test]
        public void SeveralHoles_AreLeftOut()
        {
            var pieces = Pieces(Add(Square(0, 0, 5)), Cut(Square(-2, -2, 1)), Cut(Square(2, -2, 1)), Cut(Square(-2, 2, 1)), Cut(Square(2, 2, 1)));

            Assert.That(Area(pieces), Is.EqualTo(100 - 16).Within(1e-9));
            Assert.That(Shown(pieces).Count, Is.EqualTo(20), "every side of every outline shows");
        }

        [Test]
        public void AnOutlineAddedInAHole_IsFilled()
        {
            var pieces = Pieces(Add(Square(0, 0, 5)), Cut(Square(0, 0, 3)), Add(Square(0, 0, 1)));

            Assert.That(Area(pieces), Is.EqualTo(100 - 36 + 4).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(0.1, 0.2)), Is.EqualTo(1));
            Assert.That(PiecesAt(pieces, new double2(2, 0.2)), Is.Zero);
        }

        [Test]
        public void ACutPastTheEdge_OnlyCuts()
        {
            // a notch: the part of the cut outside adds nothing
            var pieces = Pieces(Add(Square(0, 0, 2)), Cut(Square(2, 0, 1)));

            Assert.That(Area(pieces), Is.EqualTo(16 - 2).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(2.5, 0.1)), Is.Zero);
            var shown = Shown(pieces);
            Assert.That(shown[1], Is.EqualTo(2).Within(1e-9), "what is left of the side it goes through");
            Assert.That(shown.ContainsKey(5), Is.False, "the cut's side outside doesn't show");
        }

        // each with its own corners only: none where their sides cross
        [Test]
        public void AddedOutlinesThatCross_EachHaveTheirOwnPieces()
        {
            var pieces = Pieces(Add(Square(0, 0, 2)), Add(Square(2, 2, 2)));

            Assert.That(pieces.Count, Is.EqualTo(2));
            Assert.That(pieces[0].Length, Is.EqualTo(4));
            Assert.That(pieces[1].Length, Is.EqualTo(4));
            Assert.That(Area(pieces), Is.EqualTo(16 + 16).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(1.1, 1.2)), Is.EqualTo(2), "where both are");
        }

        [Test]
        public void ACutBetweenAddedOutlines_OnlyCutsTheOnesBeforeIt()
        {
            var pieces = Pieces(Add(Square(0, 0, 4)), Cut(Square(0, 0, 2)), Add(Square(1, 0, 2)));

            Assert.That(Area(pieces), Is.EqualTo(64 - 16 + 16).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(-1.5, 0.2)), Is.Zero,         "cut");
            Assert.That(PiecesAt(pieces, new double2(0.5,  0.2)), Is.EqualTo(1),   "filled again");
            Assert.That(PiecesAt(pieces, new double2(2.5,  0.2)), Is.EqualTo(2),   "beside the cut");
        }

        [Test]
        public void OutlinesApart_AreEachFilled()
        {
            var pieces = Pieces(Add(Square(-3, 0, 1)), Add(Square(3, 0, 1)));

            Assert.That(Area(pieces), Is.EqualTo(8).Within(1e-9));
            Assert.That(pieces.Count, Is.EqualTo(2));
        }

        [Test]
        public void AHoleTouchingTheOutline_IsLeftOut()
        {
            // by a corner on a side, by a corner on a corner, and along a side
            Assert.That(Area(Pieces(Add(Square(0, 0, 2)), Cut(-2, 0, 0, -1, 0, 1))), Is.EqualTo(14).Within(1e-9));
            Assert.That(Area(Pieces(Add(Square(0, 0, 2)), Cut(-2, -2, 1, 0, 0, 1))), Is.EqualTo(16 - 2.5).Within(1e-9));
            Assert.That(Area(Pieces(Add(Square(0, 0, 2)), Cut(-2, -1, 0, -1, 0, 1, -2, 1))), Is.EqualTo(12).Within(1e-9));
        }

        [Test]
        public void OutlinesTouchingAlongASide_KeepTheirCorners()
        {
            var pieces = Pieces(Add(0, 0, 2, 0, 2, 2, 0, 2), Add(2, 0, 4, 0, 4, 2, 2, 2));

            Assert.That(Area(pieces), Is.EqualTo(8).Within(1e-9));
            Assert.That(pieces.Count, Is.EqualTo(2));
        }

        [Test]
        public void AShapeCutAwayWhole_HasNoPieces()
        {
            Assert.That(Pieces(Add(Square(0, 0, 1)), Cut(Square(0, 0, 2))), Is.Empty);
            Assert.That(Pieces(Add(Square(0, 0, 1)), Cut(Square(0, 0, 1))), Is.Empty);
        }

        [Test]
        public void ACornerThatIsNotFinite_IsRefused([Values(float.NaN, float.PositiveInfinity)] float value)
        {
            using var vertices     = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends         = new NativeList<int>(Allocator.Temp);
            using var loopOutlines = new NativeList<int>(Allocator.Temp);
            using var program      = new NativeArray<ShapeInstruction>(new[] { Step(0, ShapeOperation.Additive) }, Allocator.Temp);
            foreach (var point in Points(new[] { 0, 0, value, 0, 1, 1 }))
                vertices.Add(new SegmentVertex { position = point });
            ends.Add(vertices.Length);
            loopOutlines.Add(0);
            var pieceVertices = new UnsafeList<SegmentVertex>(16, Allocator.Temp);
            var pieceEnds     = new UnsafeList<int>(4, Allocator.Temp);
            Assert.That(ShapeRegion.Decompose(vertices, ends, loopOutlines, program, 1, ref pieceVertices, ref pieceEnds), Is.False);
            pieceVertices.Dispose();
            pieceEnds.Dispose();
        }

        // Outlines at random, crossing themselves and each other. On a small grid they also touch, overlap along sides and
        // go through each other's corners; off it their crossings are rounded
        [Test]
        public void RandomOutlines_FillWhatTheyMake([Values] bool onGrid, [Values(2, 3, 5)] int outlineCount)
        {
            var random = new Random(0x5EED0001u + (uint)outlineCount * 2 + (onGrid ? 1u : 0u));
            for (int run = 0; run < 150; run++)
            {
                var outlines = new Outline[outlineCount];
                for (int o = 0; o < outlineCount; o++)
                {
                    var points = new float2[random.NextInt(3, 7)];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = onGrid ? (float2)random.NextInt2(0, 7) : random.NextFloat2(0, 7);
                    outlines[o] = new Outline { points = points, operation = o > 0 && random.NextBool() ? ShapeOperation.Subtractive : ShapeOperation.Additive };
                }
                var loops = new List<Outline>();
                foreach (var outline in outlines)
                    AddLoops(outline, loops);
                var pieces = Pieces(loops.ToArray());
                for (int s = 0; s < 60; s++)
                {
                    var at = random.NextDouble2(-0.5, 7.5);
                    if (NearASide(outlines, at))
                        continue;
                    // in more pieces where an outline that goes through one place twice fills both its halves
                    int filledBy = FilledBy(loops, at), piecesAt = PiecesAt(pieces, at);
                    Assert.That(piecesAt > 0, Is.EqualTo(filledBy > 0), $"run {run} at {at}");
                    Assert.That(piecesAt, Is.GreaterThanOrEqualTo(filledBy),  $"run {run} at {at}");
                }
            }
        }

        [Test]
        public void AnIntersectingOutline_KeepsOnlyWhatItGoesRound()
        {
            var pieces = Pieces(Add(Square(0, 0, 2)), Keep(Square(2, 2, 2)));

            Assert.That(Area(pieces), Is.EqualTo(4).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(1, 1.2)),  Is.EqualTo(1), "in both");
            Assert.That(PiecesAt(pieces, new double2(-1, 1.2)), Is.Zero, "outside what it keeps");
        }

        [Test]
        public void AnIntersectingOutlineApart_LeavesNothing()
        {
            Assert.That(Pieces(Add(Square(0, 0, 1)), Keep(Square(5, 0, 1))), Is.Empty);
        }

        // a group cut out: what it makes, an outline with a hole, is cut out, so the hole is left
        [Test]
        public void AGroupCutOut_CutsOutWhatItMakes()
        {
            var program = new List<ShapeInstruction>
            {
                Step(0, ShapeOperation.Additive),
                Begin(ShapeOperation.Subtractive), Step(1, ShapeOperation.Additive), Step(2, ShapeOperation.Subtractive), End(ShapeOperation.Subtractive)
            };
            var pieces = Pieces(program, Add(Square(0, 0, 5)), Add(Square(0, 0, 3)), Cut(Square(0, 0, 1)));

            Assert.That(Area(pieces), Is.EqualTo(100 - (36 - 4)).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(0.1, 0.2)), Is.EqualTo(1), "in the hole of what is cut out");
            Assert.That(PiecesAt(pieces, new double2(2, 0.2)),   Is.Zero,       "cut out");
            Assert.That(PiecesAt(pieces, new double2(4, 0.2)),   Is.EqualTo(1), "beside what is cut out");
        }

        // an intersecting group keeps what its outlines fill together, not each of them
        [Test]
        public void AnIntersectingGroup_KeepsWhatItsOutlinesMake()
        {
            var program = new List<ShapeInstruction>
            {
                Step(0, ShapeOperation.Additive),
                Begin(ShapeOperation.Intersecting), Step(1, ShapeOperation.Additive), Step(2, ShapeOperation.Additive), End(ShapeOperation.Intersecting)
            };
            var pieces = Pieces(program, Add(Square(0, 0, 4)), Add(Square(-3, 0, 2)), Add(Square(3, 0, 2)));

            Assert.That(Area(pieces), Is.EqualTo(2 * 3 * 4).Within(1e-9));
            Assert.That(PiecesAt(pieces, new double2(0.1, 0.2)), Is.Zero, "between them");
        }

        [Test]
        public void AnEmptyGroup_IsNothing([Values] ShapeOperation operation)
        {
            var program = new List<ShapeInstruction> { Step(0, ShapeOperation.Additive), Begin(operation), End(operation) };

            Assert.That(Area(Pieces(program, Add(Square(0, 0, 1)))), Is.EqualTo(operation == ShapeOperation.Intersecting ? 0 : 4).Within(1e-9));
        }

        // Outlines at random in groups at random, each doing anything: a place is filled when the program says it is
        [Test]
        public void RandomGroups_FillWhatTheirProgramSays([Values] bool onGrid, [Values(3, 5)] int outlineCount)
        {
            var random = new Random(0x5EED0101u + (uint)outlineCount * 2 + (onGrid ? 1u : 0u));
            for (int run = 0; run < 150; run++)
            {
                var outlines = new Outline[outlineCount];
                var program  = new List<ShapeInstruction>();
                var open     = new List<ShapeOperation>();
                for (int o = 0; o < outlineCount; o++)
                {
                    while (random.NextInt(3) == 0)
                    {
                        if (open.Count > 0 && random.NextBool())
                        {
                            program.Add(End(open[^1]));
                            open.RemoveAt(open.Count - 1);
                        } else
                        {
                            open.Add((ShapeOperation)random.NextInt(3));
                            program.Add(Begin(open[^1]));
                        }
                    }
                    var points = new float2[random.NextInt(3, 7)];
                    for (int i = 0; i < points.Length; i++)
                        points[i] = onGrid ? (float2)random.NextInt2(0, 7) : random.NextFloat2(0, 7);
                    var operation = o == 0 ? ShapeOperation.Additive : (ShapeOperation)random.NextInt(3);
                    outlines[o] = new Outline { points = points, operation = operation };
                    program.Add(Step(o, operation));
                }
                for (int g = open.Count - 1; g >= 0; g--)
                    program.Add(End(open[g]));
                var loops = new List<Outline>();
                for (int o = 0; o < outlineCount; o++)
                    AddLoops(outlines[o], loops, o);
                var pieces = Pieces(program, loops.ToArray());

                var steps  = new NativeArray<ShapeInstruction>(program.ToArray(), Allocator.Temp);
                var inside = new NativeArray<bool>(outlineCount, Allocator.Temp);
                var stack  = new NativeArray<bool>(program.Count + 1, Allocator.Temp);
                for (int s = 0; s < 60; s++)
                {
                    var at = random.NextDouble2(-0.5, 7.5);
                    if (NearASide(outlines, at))
                        continue;
                    for (int o = 0; o < outlineCount; o++)
                        inside[o] = false;
                    foreach (var loop in loops)
                        inside[loop.outline] |= Winding(loop.points, at) != 0;
                    Assert.That(PiecesAt(pieces, at) > 0, Is.EqualTo(ShapeProgram.Run(steps, inside, stack)), $"run {run} at {at}");
                }
                steps.Dispose();
                inside.Dispose();
                stack.Dispose();
            }
        }

        // too near a side to tell which side of it a place is on, when that was bent by rounding where it is crossed
        static bool NearASide(Outline[] outlines, double2 at)
        {
            foreach (var outline in outlines)
            {
                for (int i = 0; i < outline.points.Length; i++)
                {
                    double2 a = outline.points[i], b = outline.points[(i + 1) % outline.points.Length];
                    var length = math.lengthsq(b - a);
                    var t      = length > 0 ? math.saturate(math.dot(at - a, b - a) / length) : 0;
                    if (math.distance(at, a + (b - a) * t) < 1e-4)
                        return true;
                }
            }
            return false;
        }
    }
}
