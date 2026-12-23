using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    /// <summary>2D shapes for polygon decals, and the edges round them that they are given to a tree as</summary>
    internal static class DecalShapes
    {
        public const int kCurveSegments = 8;

        public static CurveControlPoint2D[] Points(params float2[] corners) => Array.ConvertAll(corners, corner => new CurveControlPoint2D(corner));

        public static Curve2D Shape(params float2[] corners) => new(Points(corners));

        /// <summary>A closed outline round a place, through count points on a circle that are smooth</summary>
        public static CurveControlPoint2D[] Round(float2 center, float radius, int count = 4)
        {
            var points = new CurveControlPoint2D[count];
            // how far tangents reach for a curve that is close to a circle
            var reach = radius * 4.0f / 3.0f * math.tan(math.PI / (2 * count));
            for (int i = 0; i < count; i++)
            {
                math.sincos(i * 2 * math.PI / count, out var sin, out var cos);
                points[i] = new CurveControlPoint2D(center + new float2(cos, sin) * radius)
                {
                    constraint1 = ControlPointConstraint.Mirrored,
                    constraint2 = ControlPointConstraint.Mirrored,
                    // relative to the point, pointing the other way
                    tangent1 = new Vector2(-sin, cos) * reach,
                    tangent2 = new Vector2(sin, -cos) * reach
                };
            }
            return points;
        }

        /// <summary>A shape with curves, holes and outlines that overlap: a round outline and one to three others over it,
        /// round or square, each adding to it or cutting into it</summary>
        public static Curve2D Random(ref Unity.Mathematics.Random random)
        {
            var shape = new Curve2D(Round(new float2(random.NextFloat(-0.3f, 0.3f), random.NextFloat(-0.3f, 0.3f)), random.NextFloat(0.6f, 1.4f), random.NextInt(3, 6)));
            for (int o = random.NextInt(1, 4); o > 0; o--)
            {
                var place     = new float2(random.NextFloat(-1, 1), random.NextFloat(-1, 1));
                var size      = random.NextFloat(0.2f, 0.7f);
                var operation = random.NextBool() ? ShapeOperation.Subtractive : ShapeOperation.Additive;
                shape = shape.WithOutline(random.NextBool() ? Round(place, size)
                                                            : Points(place - size, place + new float2(size, -size), place + size, place + new float2(-size, size)), operation);
            }
            return shape;
        }

        public static float2x2[] Edges(Curve2D shape)
        {
            var edges = new List<float2x2>();
            Assert.That(ChiselDecalOutline.GetEdges(shape, kCurveSegments, edges), Is.True, "the shape fills nothing");
            return edges.ToArray();
        }

        public static float2x2[] Edges(params float2[] corners) => Edges(Shape(corners));

        /// <summary>Gives a tree one polygon decal</summary>
        public static void Set(CSGTree tree, ChiselDecalInstance decal, Curve2D shape)
        {
            var edges = Edges(shape);
            decal.edgeStart = 0;
            decal.edgeCount = edges.Length;
            using var decals = new NativeArray<ChiselDecalInstance>(new[] { decal }, Allocator.Temp);
            using var given  = new NativeArray<float2x2>(edges, Allocator.Temp);
            tree.SetDecals(decals, default, given);
        }
    }
}
