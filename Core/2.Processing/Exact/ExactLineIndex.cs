using System;
using System.Runtime.CompilerServices;
using Unity.Collections;
using Unity.Collections.LowLevel.Unsafe;
using Unity.Mathematics;

namespace Chisel.Core
{
    // The lines of a face (ExactFaceBuilder.lines) by where they lie, so the line an edge lies on is found without comparing
    // the edge with every line. A line is kept under a cell of its unit normal and offset in the face's projection, as
    // doubles; an edge is looked for in every cell its own doubles can round into, either way round, and a line found
    // there is confirmed exactly (Match). The lines are apart, so at most one matches: the one comparing with each finds.
    struct ExactLineIndex : IDisposable
    {
        // A cell is 2^-32 of a value wide; a value is off by less than 2^-40 of itself (the conversions to double, a
        // square root and two divisions), so it lies in its own cell or the next one
        const int    kDropBits = 20;
        const double kError    = 1.0 / (1L << 40);

        UnsafeParallelMultiHashMap<ulong, int> cells;

        public static ExactLineIndex Create()
        {
            return new ExactLineIndex { cells = new UnsafeParallelMultiHashMap<ulong, int>(64, Allocator.Temp) };
        }

        public void Clear() { cells.Clear(); }

        public void Dispose()
        {
            if (cells.IsCreated)
                cells.Dispose();
        }

        // Whether an edge on `plane` (its plane number planeId) lies on line: 1 the same way, -1 the other way, 0 not
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        public static int Match(in ExactPlane face, in ExactLine line, in ExactPlane plane, int planeId)
        {
            return line.planeId == planeId ? ExactPredicates.SamePlane(line.plane, plane)
                                           : ExactPredicates.SameLine(face, line.plane, plane);
        }

        public void Add(in ExactPlane face, in ExactPlane plane, int line)
        {
            Approximate(face, plane, out var value);
            cells.Add(Key(Cell(value.x), Cell(value.y), Cell(value.z)), line);
        }

        // The line the edge lies on and how (Match), -1 when none
        public int Find(in ExactPlane face, ref ExactList<ExactLine> lines, in ExactPlane plane, int planeId, out int orientation)
        {
            Approximate(face, plane, out var value);
            for (int side = 0; side < 2; side++)
            {
                var v = side == 0 ? value : -value;
                long x0 = Cell(v.x * (v.x < 0 ? 1 + kError : 1 - kError)), x1 = Cell(v.x * (v.x < 0 ? 1 - kError : 1 + kError));
                long y0 = Cell(v.y * (v.y < 0 ? 1 + kError : 1 - kError)), y1 = Cell(v.y * (v.y < 0 ? 1 - kError : 1 + kError));
                long z0 = Cell(v.z * (v.z < 0 ? 1 + kError : 1 - kError)), z1 = Cell(v.z * (v.z < 0 ? 1 - kError : 1 + kError));
                for (long x = x0; x <= x1; x++)
                for (long y = y0; y <= y1; y++)
                for (long z = z0; z <= z1; z++)
                {
                    if (!cells.TryGetFirstValue(Key(x, y, z), out var line, out var it))
                        continue;
                    do
                    {
                        orientation = Match(face, lines[line], plane, planeId);
                        if (orientation != 0)
                            return line;
                    } while (cells.TryGetNextValue(out line, ref it));
                }
            }
            orientation = 0;
            return -1;
        }

        // The line where plane meets the face, in the face's projection: u nu + v nv + offset = 0 with (nu, nv) a unit
        // vector. A plane parallel to the face meets it nowhere: all three are 0, and such planes share one cell.
        static void Approximate(in ExactPlane face, in ExactPlane plane, out double3 value)
        {
            int k = face.DominantAxis();
            long fk = k == 0 ? face.a : (k == 1 ? face.b : face.c);
            long pk = k == 0 ? plane.a : (k == 1 ? plane.b : plane.c);
            long fu = k == 0 ? face.b : face.a,  pu = k == 0 ? plane.b : plane.a;
            long fv = k == 2 ? face.b : face.c,  pv = k == 2 ? plane.b : plane.c;
            double cu = Int128.DifferenceOfProducts(pu, fk, pk, fu).ToDouble();
            double cv = Int128.DifferenceOfProducts(pv, fk, pk, fv).ToDouble();
            double cw = Int192.Sub(Int192.Mul(plane.w, fk), Int192.Mul(face.w, pk)).ToDouble();
            double length = math.sqrt(cu * cu + cv * cv);
            value = length > 0 ? new double3(cu / length, cv / length, cw / length) : default;
        }

        // A value's cell: its bits as an integer in the order of the values, the lowest kDropBits dropped
        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static long Cell(double value)
        {
            long bits = math.aslong(value + 0.0);
            if (bits < 0)
                bits = long.MinValue - bits;
            return bits >> kDropBits;
        }

        [MethodImpl(MethodImplOptions.AggressiveInlining)]
        static ulong Key(long x, long y, long z)
        {
            ulong h = (ulong)x * 0x9E3779B97F4A7C15ul;
            h = (h ^ (h >> 29) ^ (ulong)y) * 0xBF58476D1CE4E5B9ul;
            h = (h ^ (h >> 32) ^ (ulong)z) * 0x94D049BB133111EBul;
            return h ^ (h >> 31);
        }
    }
}
