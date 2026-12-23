using UnityEngine;

namespace Chisel.Core
{
    // Outlines that are often needed, to add to a shape: each fits a square from -1 to 1, counter-clockwise
    public static class ShapeLibrary
    {
        public readonly struct Entry
        {
            public readonly string name;
            readonly System.Func<CurveControlPoint2D[]> make;

            public Entry(string name, System.Func<CurveControlPoint2D[]> make) { this.name = name; this.make = make; }

            /// <summary>A new outline of its points</summary>
            public CurveControlPoint2D[] Points() => make();
        }

        public static readonly Entry[] Entries =
        {
            new("Square",   Square),
            new("Circle",   Circle),
            new("Triangle", () => Regular(3)),
            new("Hexagon",  () => Regular(6)),
            new("Octagon",  () => Regular(8)),
            new("L Shape",  () => Corners(-1, -1, 1, -1, 1, 0, 0, 0, 0, 1, -1, 1)),
            new("Cross",    () => Corners(-1 / 3f, -1, 1 / 3f, -1, 1 / 3f, -1 / 3f, 1, -1 / 3f, 1, 1 / 3f, 1 / 3f, 1 / 3f,
                                          1 / 3f, 1, -1 / 3f, 1, -1 / 3f, 1 / 3f, -1, 1 / 3f, -1, -1 / 3f, -1 / 3f, -1 / 3f)),
            new("Star",     () => Star(5, 0.4f)),
        };

        static CurveControlPoint2D[] Corners(params float[] xy)
        {
            var points = new CurveControlPoint2D[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CurveControlPoint2D(xy[i * 2], xy[i * 2 + 1]);
            return points;
        }

        public static CurveControlPoint2D[] Square() => Corners(-1, -1, 1, -1, 1, 1, -1, 1);

        /// <summary>A square with its corners rounded until their arcs meet</summary>
        public static CurveControlPoint2D[] Circle()
        {
            var points = Square();
            for (int p = 0; p < points.Length; p++)
            {
                points[p].constraint1 = points[p].constraint2 = ControlPointConstraint.Rounded;
                points[p].radius      = 1;
            }
            return points;
        }

        // corners round the middle, the first straight up
        static CurveControlPoint2D[] Regular(int corners) => Star(corners, 1);

        // points round the middle, the first straight up, with corners between them inner as far out; 1 for none
        static CurveControlPoint2D[] Star(int points, float inner)
        {
            var count  = inner == 1 ? points : points * 2;
            var result = new CurveControlPoint2D[count];
            for (int i = 0; i < count; i++)
            {
                var angle  = Mathf.PI * 0.5f + i * Mathf.PI * 2 / count;
                var radius = inner == 1 || i % 2 == 0 ? 1 : inner;
                result[i] = new CurveControlPoint2D(Mathf.Cos(angle) * radius, Mathf.Sin(angle) * radius);
            }
            return result;
        }
    }
}
