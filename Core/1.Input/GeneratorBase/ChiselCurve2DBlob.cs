using Unity.Collections;
using Unity.Mathematics;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Entities;

namespace Chisel.Core
{
    public struct SegmentVertex
    {
        public float2   position;
        public int      segmentIndex;
        // the edge from this corner is a cut between two convex pieces, inside the outline: no side of the shape
        public bool     cut;
    }

    public partial struct ChiselCurve2DBlob
    {
        public struct Point
        {
            public float2 position;
            public float2 tangent1;
            public float2 tangent2;
            public ControlPointConstraint constraint1;
            public ControlPointConstraint constraint2;
            public bool smoothSide;
            public float radius;
            // the points before and after it round its outline
            public int previous, next;
        }

        public bool closed;
        // every outline's points, one outline after the other, and for each outline where its points end
        public BlobArray<Point> controlPoints;
        public BlobArray<int> outlineEnds;
        // what the shape fills, by its outlines (ShapeProgram)
        public BlobArray<ShapeInstruction> program;
        // for each outline the lines it has mirror images across. Those are made of its vertices, with its sides
        public BlobArray<ShapeSymmetry> symmetries;

        // Of the outlines each with its mirror images after it: the outline that the index-th is, or is a mirror image of,
        // and which of its copies it is
        public int OutlineOfCopy(int index, out int copy)
        {
            var outline = 0;
            for (int copies; index >= (copies = ShapeSymmetries.CopyCount(symmetries[outline])); outline++)
                index -= copies;
            copy = index;
            return outline;
        }

        /// <summary>The program, with each outline's step once for each of its copies, by their index among the outlines
        /// each with its mirror images after it: the mirror images of an outline do what it does, right after it</summary>
        public void AddCopiesProgram(NativeList<ShapeInstruction> copiesProgram)
        {
            using var firstCopy = new NativeList<int>(outlineEnds.Length, Allocator.Temp);
            for (int o = 0, copies = 0; o < outlineEnds.Length; copies += ShapeSymmetries.CopyCount(symmetries[o]), o++)
                firstCopy.Add(copies);
            for (int i = 0; i < program.Length; i++)
            {
                var instruction = program[i];
                if (instruction.step != ShapeStep.Outline)
                {
                    copiesProgram.Add(instruction);
                    continue;
                }
                var outline = instruction.outline;
                for (int copy = 0; copy < ShapeSymmetries.CopyCount(symmetries[outline]); copy++)
                    copiesProgram.Add(new ShapeInstruction { step = ShapeStep.Outline, operation = instruction.operation, outline = firstCopy[outline] + copy });
            }
        }

        // the mirror images of an outline, its vertices from start to the last, after it; where each ends is added to ends
        void AddMirrorImages(int outline, int start, NativeList<int> ends, ref UnsafeList<SegmentVertex> vertices)
        {
            var symmetry = symmetries[outline];
            var copies   = ShapeSymmetries.CopyCount(symmetry);
            var end      = vertices.Length;
            for (int copy = 1; copy < copies; copy++)
            {
                for (int v = start; v < end; v++)
                {
                    var vertex = vertices[v];
                    vertex.position = ShapeSymmetries.Mirrored(vertex.position, symmetry, copy);
                    vertices.Add(vertex);
                }
                ends.Add(vertices.Length);
            }
        }

        static Point Convert(CurveControlPoint2D srcPoint, int previous, int next)
        {
            return new Point
            {
                position = srcPoint.position,
                tangent1 = srcPoint.tangent1,
                tangent2 = srcPoint.tangent2,
                constraint1 = srcPoint.constraint1,
                constraint2 = srcPoint.constraint2,
                smoothSide  = srcPoint.smoothSide,
                radius      = srcPoint.radius,
                previous    = previous,
                next        = next
            };
        }

        static float2 PointOnBezier(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            return (1 - t) * (1 - t) * (1 - t) * p0 + 3 * t * (1 - t) * (1 - t) * p1 + 3 * t * t * (1 - t) * p2 + t * t * t * p3;
        }

        // which way the curve goes at t, not normalized
        static float2 DirectionOnBezier(float2 p0, float2 p1, float2 p2, float2 p3, float t)
        {
            return ((1 - t) * (1 - t) * (p1 - p0)) + (2 * t * (1 - t) * (p2 - p1)) + (t * t * (p3 - p2));
        }

        // The outlines, one after the other, with each curved side and rounded corner cut into curveSegments parts (a
        // rounded corner into an even number of them), with each its mirror images after it when they are asked for; where
        // each ends is added to vertexEnds
        public void AddPathVertices(int shapeCurveSegments, NativeList<SegmentVertex> shapeVertices, NativeList<int> vertexEnds, bool withMirrorImages = true)
        {
            var vertices = new UnsafeList<SegmentVertex>(controlPoints.Length * 4, Allocator.Temp);
            AddOutlines(shapeCurveSegments, 0, withMirrorImages, vertexEnds, ref vertices);
            for (int i = 0; i < vertices.Length; i++)
                shapeVertices.Add(vertices[i]);
            vertices.Dispose();
        }

        // Where the sides of each outline meet: its points, and a rounded one's where its arc meets its sides; after them
        // those of its mirror images. Where each ends in them is added to cornerEnds
        public void AddCornerPoints(NativeList<float2> cornerPoints, NativeList<int> cornerEnds)
        {
            using var corners = new NativeArray<Corner>(controlPoints.Length, Allocator.Temp);
            GetCorners(corners);
            for (int o = 0, i = 0; o < outlineEnds.Length; o++)
            {
                var start = cornerPoints.Length;
                for (; i < outlineEnds[o]; i++)
                {
                    if (corners[i].rounded)
                    {
                        cornerPoints.Add(corners[i].start);
                        cornerPoints.Add(corners[i].end);
                    } else
                        cornerPoints.Add(controlPoints[i].position);
                }
                cornerEnds.Add(cornerPoints.Length);
                var end    = cornerPoints.Length;
                var copies = ShapeSymmetries.CopyCount(symmetries[o]);
                for (int copy = 1; copy < copies; copy++)
                {
                    for (int c = start; c < end; c++)
                        cornerPoints.Add(ShapeSymmetries.Mirrored(cornerPoints[c], symmetries[o], copy));
                    cornerEnds.Add(cornerPoints.Length);
                }
            }
        }

        const int kTurnSamples = 64;

        // The path with each curved side and rounded corner cut into as many parts as it needs for none to turn more than
        // maxTurn (radians), each turning as much as the others
        public UnsafeList<SegmentVertex> GetPathVerticesByTurn(float maxTurn, Allocator allocator)
        {
            var shapeVertices = new UnsafeList<SegmentVertex>(controlPoints.Length * 4, allocator);
            using var vertexEnds = new NativeList<int>(outlineEnds.Length, Allocator.Temp);
            AddOutlines(0, maxTurn, withMirrorImages: false, vertexEnds, ref shapeVertices);
            return shapeVertices;
        }

        // The outlines cut into curveSegments per curved span, each split where it crosses itself, and what they make
        // together decomposed into convex pieces (ConvexDecomposition, ShapeRegion), counter-clockwise, which overlap where
        // additive outlines do: their corners in polygonVerticesArray, each piece's end in polygonVerticesSegments. False
        // when no piece has area, or a loop can't be decomposed.
        public bool ConvexPartition(int curveSegments, out UnsafeList<SegmentVertex> polygonVerticesArray, out UnsafeList<int> polygonVerticesSegments,
                                    Allocator allocator = Allocator.Persistent) // Indirect
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            AddPathVertices(curveSegments, shapeVertices, shapeEnds);

            // an outline that crosses itself is split where it crosses, into loops that don't, each filled on its own
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            using var loop         = new NativeList<SegmentVertex>(Allocator.Temp);

            polygonVerticesArray    = new UnsafeList<SegmentVertex>(shapeVertices.Length * 2, allocator);
            polygonVerticesSegments = new UnsafeList<int>(shapeVertices.Length, allocator);
            if (shapeEnds.Length > 1)
            {
                // each loop is a part of the outline it is of: that goes round what its loops do
                using var loopOutlines  = new NativeList<int>(Allocator.Temp);
                using var copiesProgram = new NativeList<ShapeInstruction>(program.Length + shapeEnds.Length, Allocator.Temp);
                AddCopiesProgram(copiesProgram);
                for (int o = 0, start = 0; o < shapeEnds.Length; start = shapeEnds[o], o++)
                {
                    loop.Clear();
                    for (int n = start; n < shapeEnds[o]; n++)
                        loop.Add(shapeVertices[n]);
                    SplitAtCrossings(loop, loopVertices, loopEnds);
                    while (loopOutlines.Length < loopEnds.Length)
                        loopOutlines.Add(o);
                }
                if (!ShapeRegion.Decompose(loopVertices, loopEnds, loopOutlines, copiesProgram.AsArray(), shapeEnds.Length, ref polygonVerticesArray, ref polygonVerticesSegments))
                    polygonVerticesSegments.Clear();
                loopEnds.Clear();
            } else
                SplitAtCrossings(shapeVertices, loopVertices, loopEnds);

            for (int l = 0; l < loopEnds.Length; l++)
            {
                var start = l == 0 ? 0 : loopEnds[l - 1];
                loop.Clear();
                for (int n = start; n < loopEnds[l]; n++)
                    loop.Add(loopVertices[n]);
                if (loop.Length < 3)
                    continue;
                if (!ConvexDecomposition.Decompose(loop, ref polygonVerticesArray, ref polygonVerticesSegments))
                {
                    polygonVerticesSegments.Clear();
                    break;
                }
            }
            ConvexDecomposition.MergeSlivers(ref polygonVerticesArray, ref polygonVerticesSegments);
            if (polygonVerticesSegments.Length == 0)
            {
                polygonVerticesArray.Dispose();
                polygonVerticesSegments.Dispose();
                polygonVerticesArray = default;
                polygonVerticesSegments = default;
                return false;
            }
            return true;
        }

        /// <summary>The last outline that goes round a place, -1 when none does, with its curved spans cut into curveSegments.
        /// An outline that crosses itself goes round what the loops it is split into do, as it is built. copy is which of
        /// its copies does: 0 itself, else a mirror image</summary>
        public int OutlineAt(float2 position, int curveSegments, out int copy)
        {
            copy = 0;
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            AddPathVertices(curveSegments, shapeVertices, shapeEnds);
            using var outline      = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            for (int o = shapeEnds.Length - 1; o >= 0; o--)
            {
                outline.Clear();
                loopVertices.Clear();
                loopEnds.Clear();
                for (int v = o == 0 ? 0 : shapeEnds[o - 1]; v < shapeEnds[o]; v++)
                    outline.Add(shapeVertices[v]);
                SplitAtCrossings(outline, loopVertices, loopEnds);
                if (LoopsGoRound(loopVertices, loopEnds, position))
                    return OutlineOfCopy(o, out copy);
            }
            return -1;
        }

        /// <summary>Whether a place is filled once every outline and group is applied, with the curved spans cut into
        /// curveSegments. An outline that crosses itself goes round what the loops it is split into do</summary>
        public bool IsFilledAt(float2 position, int curveSegments)
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            AddPathVertices(curveSegments, shapeVertices, shapeEnds);
            using var copiesProgram = new NativeList<ShapeInstruction>(program.Length + shapeEnds.Length, Allocator.Temp);
            AddCopiesProgram(copiesProgram);
            using var inside       = new NativeList<bool>(shapeEnds.Length, Allocator.Temp);
            using var stack        = new NativeArray<bool>(copiesProgram.Length + 1, Allocator.Temp);
            using var outline      = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            for (int o = 0; o < shapeEnds.Length; o++)
            {
                outline.Clear();
                loopVertices.Clear();
                loopEnds.Clear();
                for (int v = o == 0 ? 0 : shapeEnds[o - 1]; v < shapeEnds[o]; v++)
                    outline.Add(shapeVertices[v]);
                SplitAtCrossings(outline, loopVertices, loopEnds);
                inside.Add(LoopsGoRound(loopVertices, loopEnds, position));
            }
            return ShapeProgram.Run(copiesProgram.AsArray(), inside.AsArray(), stack);
        }

        // Whether one of the loops goes round a place: a ray to the right of it crosses the loop more often one way
        static bool LoopsGoRound(NativeList<SegmentVertex> loopVertices, NativeList<int> loopEnds, float2 position)
        {
            for (int l = 0, start = 0; l < loopEnds.Length; start = loopEnds[l], l++)
            {
                var winding = 0;
                for (int v = start, previous = loopEnds[l] - 1; v < loopEnds[l]; previous = v++)
                {
                    float2 a = loopVertices[previous].position, b = loopVertices[v].position;
                    if ((a.y > position.y) != (b.y > position.y) && position.x < a.x + (b.x - a.x) * ((position.y - a.y) / (b.y - a.y)))
                        winding += b.y > a.y ? 1 : -1;
                }
                if (winding != 0)
                    return true;
            }
            return false;
        }

        /// <summary>Whether the straight line between two corners of an outline, a and b, runs inside it, with its curved
        /// spans cut into curveSegments: it crosses none of the outline's sides, runs through none of its other corners, and
        /// the outline goes round its middle. Decided exactly where it touches the sides</summary>
        public bool LineRunsInside(int outline, float2 a, float2 b, int curveSegments)
        {
            using var shapeVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var shapeEnds     = new NativeList<int>(Allocator.Temp);
            AddPathVertices(curveSegments, shapeVertices, shapeEnds, withMirrorImages: false);
            if (outline < 0 || outline >= shapeEnds.Length)
                return false;
            var start = outline == 0 ? 0 : shapeEnds[outline - 1];
            var end   = shapeEnds[outline];
            using var corners = new NativeList<SegmentVertex>(end - start, Allocator.Temp);
            for (int v = start, previous = end - 1; v < end; previous = v++)
            {
                float2 from = shapeVertices[previous].position, to = shapeVertices[v].position;
                if (Crossing(a, b, from, to, out _))
                    return false;
                // on the line between its ends
                if (math.any(to != a) && math.any(to != b) && ExactFloat2.Orientation(a, b, to) == 0 &&
                    ExactFloat2.DotSign(a, to, a, b) > 0 && ExactFloat2.DotSign(b, to, b, a) > 0)
                    return false;
                corners.Add(shapeVertices[v]);
            }
            using var loopVertices = new NativeList<SegmentVertex>(Allocator.Temp);
            using var loopEnds     = new NativeList<int>(Allocator.Temp);
            SplitAtCrossings(corners, loopVertices, loopEnds);
            return LoopsGoRound(loopVertices, loopEnds, (a + b) * 0.5f);
        }

        // Splits a closed outline where two of its edges cross, over and over, until no loop crosses itself. At a crossing
        // the outline becomes two loops that both start at the crossing point: one runs along the part between the two
        // edges, the other along the rest. Each new corner keeps the side of the edge it starts
        public static void SplitAtCrossings(NativeList<SegmentVertex> vertices, NativeList<SegmentVertex> loopVertices, NativeList<int> loopEnds)
        {
            using var pending = new NativeList<SegmentVertex>(Allocator.Temp);
            using var pendingEnds = new NativeList<int>(Allocator.Temp);
            pending.AddRange(vertices.AsArray());
            pendingEnds.Add(pending.Length);

            using var loop  = new NativeList<SegmentVertex>(Allocator.Temp);
            using var first = new NativeList<SegmentVertex>(Allocator.Temp);
            using var other = new NativeList<SegmentVertex>(Allocator.Temp);
            // every split adds one loop; an outline can't cross itself more often than its edges can pair up
            var maxLoops = math.max(1, vertices.Length * vertices.Length);
            var done = 0;
            while (pendingEnds.Length > 0)
            {
                var start = pendingEnds.Length == 1 ? 0 : pendingEnds[pendingEnds.Length - 2];
                var end   = pendingEnds[pendingEnds.Length - 1];
                loop.Clear();
                for (int n = start; n < end; n++)
                    loop.Add(pending[n]);
                pending.ResizeUninitialized(start);
                pendingEnds.RemoveAt(pendingEnds.Length - 1);

                var count = loop.Length;
                var split = false;
                if (count > 3 && done < maxLoops)
                {
                    for (int i = 0; i < count && !split; i++)
                    {
                        var a0 = loop[i].position;
                        var a1 = loop[(i + 1) % count].position;
                        float2 low = math.min(a0, a1), high = math.max(a0, a1);
                        // edges next to each other share a corner, they don't cross
                        for (int j = i + 2; j < count && !split; j++)
                        {
                            if (i == 0 && j == count - 1)
                                continue;
                            var b0 = loop[j].position;
                            var b1 = loop[(j + 1) % count].position;
                            // apart in x or y: exact, as floats compare exactly
                            if (math.any(math.max(b0, b1) < low) || math.any(math.min(b0, b1) > high))
                                continue;
                            if (!Crossing(a0, a1, b0, b1, out var point))
                                continue;

                            first.Clear();
                            first.Add(new SegmentVertex { position = point, segmentIndex = loop[i].segmentIndex });
                            for (int n = i + 1; n <= j; n++)
                                first.Add(loop[n]);
                            other.Clear();
                            other.Add(new SegmentVertex { position = point, segmentIndex = loop[j].segmentIndex });
                            for (int n = j + 1; n < count; n++)
                                other.Add(loop[n]);
                            for (int n = 0; n <= i; n++)
                                other.Add(loop[n]);

                            pending.AddRange(first.AsArray());
                            pendingEnds.Add(pending.Length);
                            pending.AddRange(other.AsArray());
                            pendingEnds.Add(pending.Length);
                            split = true;
                            done++;
                        }
                    }
                }
                if (split)
                    continue;
                loopVertices.AddRange(loop.AsArray());
                loopEnds.Add(loopVertices.Length);
            }
        }

        // Where two edges cross each other, strictly inside both: each has an end on either side of the other's line,
        // decided exactly (ExactFloat2). The point is worked out in double and rounded to float.
        internal static bool Crossing(float2 a0, float2 a1, float2 b0, float2 b1, out float2 point)
        {
            point = default;
            if (ExactFloat2.Orientation(a0, a1, b0) * ExactFloat2.Orientation(a0, a1, b1) >= 0 ||
                ExactFloat2.Orientation(b0, b1, a0) * ExactFloat2.Orientation(b0, b1, a1) >= 0)
                return false;
            var da = (double2)a1 - a0;
            var db = (double2)b1 - b0;
            var offset = (double2)b0 - a0;
            var t = (offset.x * db.y - offset.y * db.x) / (da.x * db.y - da.y * db.x);
            // edges so nearly parallel that double loses where: somewhere on both, in the middle of the edge
            t = math.isfinite(t) ? math.clamp(t, 0, 1) : 0.5;
            point = (float2)(a0 + da * t);
            return true;
        }

        // firstOutlineOnly: for a shape followed as a line, which its other outlines and mirror images have no part in
        public static BlobAssetReference<ChiselCurve2DBlob> Convert(Curve2D curve, Allocator allocator, bool firstOutlineOnly = false)
        {
            using var builder = new BlobBuilder(Allocator.Temp);
            ref var root = ref builder.ConstructRoot<ChiselCurve2DBlob>();
            root.closed = curve.closed;

            // an outline that doesn't start past the one before it is a part of that one
            using var ends       = new NativeList<int>(curve.OutlineCount, Allocator.Temp);
            using var symmetries = new NativeList<ShapeSymmetry>(curve.OutlineCount, Allocator.Temp);
            var outlineAs = new int[curve.OutlineCount];
            symmetries.Add(curve.GetSymmetry(0));
            for (int o = 1, start = 0; o < curve.OutlineCount; o++)
            {
                var first = curve.OutlineStart(o);
                outlineAs[o] = -1;
                if (!curve.StartsOutline(first, start))
                    continue;
                outlineAs[o] = ends.Length + 1;
                ends.Add(first);
                symmetries.Add(curve.GetSymmetry(o));
                start = first;
            }
            ends.Add(curve.controlPoints.Length);

            var asLine           = firstOutlineOnly || !curve.closed;
            var outlineCount     = asLine ? 1 : ends.Length;
            var program          = new System.Collections.Generic.List<ShapeInstruction>(outlineCount + 1);
            if (asLine)
                program.Add(new ShapeInstruction { step = ShapeStep.Outline, operation = ShapeOperation.Additive });
            else
            {
                curve.GetProgram(program);
                program.RemoveAll(instruction => instruction.step == ShapeStep.Outline && outlineAs[instruction.outline] < 0);
                for (int i = 0; i < program.Count; i++)
                {
                    var instruction = program[i];
                    if (instruction.step == ShapeStep.Outline)
                        instruction.outline = outlineAs[instruction.outline];
                    program[i] = instruction;
                }
            }
            var dstControlPoints = builder.Allocate(ref root.controlPoints, ends[outlineCount - 1]);
            var dstEnds          = builder.Allocate(ref root.outlineEnds, outlineCount);
            var dstProgram       = builder.Allocate(ref root.program, program.Count);
            var dstSymmetries    = builder.Allocate(ref root.symmetries, outlineCount);
            for (int i = 0; i < program.Count; i++)
                dstProgram[i] = program[i];
            for (int o = 0, start = 0; o < outlineCount; start = ends[o], o++)
            {
                var end = ends[o];
                dstEnds[o]       = end;
                dstSymmetries[o] = asLine ? ShapeSymmetry.None : symmetries[o];
                for (int i = start; i < end; i++)
                    dstControlPoints[i] = Convert(curve.controlPoints[i], i == start ? end - 1 : i - 1, i + 1 == end ? start : i + 1);
            }
            return builder.CreateBlobAssetReference<ChiselCurve2DBlob>(allocator);
        }
    }
}
