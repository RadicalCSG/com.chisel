using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The lines a generator draws of the shape its settings describe, also when nothing can be built from them
    [TestFixture]
    public class ChiselDescribedOutlineTests
    {
        static readonly Type[] kDefinitions =
        {
            typeof(ChiselBoxDefinition), typeof(ChiselBrushDefinition), typeof(ChiselCapsuleDefinition), typeof(ChiselCylinderDefinition),
            typeof(ChiselExtrudedShapeDefinition), typeof(ChiselHemisphereDefinition), typeof(ChiselLinearStairsDefinition),
            typeof(ChiselPathedStairsDefinition), typeof(ChiselRevolvedShapeDefinition), typeof(ChiselSphereDefinition),
            typeof(ChiselSpiralStairsDefinition), typeof(ChiselStadiumDefinition), typeof(ChiselTorusDefinition)
        };

        static T Create<T>() where T : IChiselNodeGenerator, new()
        {
            var definition = new T();
            definition.Reset();
            definition.Validate();
            return definition;
        }

        static List<Vector3> Lines(IChiselNodeGenerator definition)
        {
            var lines = new ChiselOutlineLines();
            lines.Add(definition);
            Assert.That(lines.points.Count % 2, Is.Zero, "two points a line");
            foreach (var point in lines.points)
                Assert.That(float.IsFinite(point.x) && float.IsFinite(point.y) && float.IsFinite(point.z), Is.True, "a line without a place");
            return lines.points;
        }

        static Bounds BoundsOf(List<Vector3> points)
        {
            Assert.That(points, Is.Not.Empty, "nothing is drawn");
            var bounds = new Bounds(points[0], Vector3.zero);
            foreach (var point in points)
                bounds.Encapsulate(point);
            return bounds;
        }

        static void AssertFills(List<Vector3> points, Vector3 min, Vector3 max, float tolerance = 0.001f)
        {
            var bounds = BoundsOf(points);
            Assert.That(Vector3.Distance(bounds.min, min), Is.LessThan(tolerance), $"from {bounds.min}, not {min}");
            Assert.That(Vector3.Distance(bounds.max, max), Is.LessThan(tolerance), $"to {bounds.max}, not {max}");
        }

        // every generator there is, so a new one is added here
        [Test]
        public void EveryGenerator_IsTested()
        {
            foreach (var type in typeof(IChiselNodeGenerator).Assembly.GetTypes())
            {
                if (!type.IsAbstract && typeof(IChiselNodeGenerator).IsAssignableFrom(type))
                    Assert.That(kDefinitions, Has.Member(type));
            }
        }

        [Test]
        public void ItHasTheSizeOfTheShape([ValueSource(nameof(kDefinitions))] Type type)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            definition.Validate();
            var size = BoundsOf(Lines(definition)).size;
            Assert.That(Mathf.Min(size.x, size.y, size.z), Is.GreaterThan(0.05f), "flat");
            Assert.That(Mathf.Max(size.x, size.y, size.z), Is.LessThan(50.0f), "more than the shape");
        }

        [Test]
        public void DrawingIt_LeavesTheRendererAsItWas([ValueSource(nameof(kDefinitions))] Type type)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            var before  = definition.GetInputHash();
            var handles = new FakeChiselHandles { color = Color.yellow };
            definition.DrawOutline(handles);
            Assert.That(handles.color, Is.EqualTo(Color.yellow));
            Assert.That(handles.matrix, Is.EqualTo(Matrix4x4.identity));
            Assert.That(definition.GetInputHash(), Is.EqualTo(before), "its settings changed");
        }

        [Test]
        public void ABox_IsItsTwelveEdges()
        {
            var box = Create<ChiselBoxDefinition>();
            box.settings.bounds = new MinMaxAABB { Min = new Vector3(1, 2, 3), Max = new Vector3(2, 4, 6) };
            var lines = Lines(box);
            Assert.That(lines, Has.Count.EqualTo(24));
            AssertFills(lines, new Vector3(1, 2, 3), new Vector3(2, 4, 6));
            for (int i = 0; i < lines.Count; i += 2)
            {
                var along = lines[i + 1] - lines[i];
                Assert.That((along.x != 0 ? 1 : 0) + (along.y != 0 ? 1 : 0) + (along.z != 0 ? 1 : 0), Is.EqualTo(1), "not along an edge");
            }
        }

        [Test]
        public void AFlatExtrudedShape_IsItsLines()
        {
            var flat = Create<ChiselExtrudedShapeDefinition>();
            flat.shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(1, 0), new CurveControlPoint2D(3, 0));
            var bounds = BoundsOf(Lines(flat));
            Assert.That(bounds.size.x, Is.EqualTo(3).Within(0.001f), "along its points");
            Assert.That(Mathf.Min(bounds.size.y, bounds.size.z), Is.EqualTo(0).Within(0.001f), "it is flat");
            Assert.That(Mathf.Max(bounds.size.y, bounds.size.z), Is.GreaterThan(0.1f), "along its path");
        }

        static CurveControlPoint2D[] Square(float left, float right) => new CurveControlPoint2D[] { new(left, left), new(right, left), new(right, right), new(left, right) };

        static List<Vector3> LinesWith(IChiselNodeGenerator definition, Curve2D shape)
        {
            switch (definition)
            {
                case ChiselExtrudedShapeDefinition extruded: extruded.shape = shape; break;
                case ChiselRevolvedShapeDefinition revolved: revolved.shape = shape; break;
                case ChiselPathedStairsDefinition  stairs:   stairs.shape   = shape; break;
            }
            return Lines(definition);
        }

        // each outline has its own lines, none go from one to the other
        [TestCase(typeof(ChiselExtrudedShapeDefinition))]
        [TestCase(typeof(ChiselRevolvedShapeDefinition))]
        public void AHole_HasItsOwnLines(Type type)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            var expected = LinesWith(definition, new Curve2D(Square(1, 5)));
            expected.AddRange(LinesWith(definition, new Curve2D(Square(2, 4))));
            var lines = LinesWith(definition, new Curve2D(Square(1, 5)).WithOutline(Square(2, 4), ShapeOperation.Subtractive));
            Assert.That(lines, Is.EquivalentTo(expected));
        }

        // they are built along that one only
        [Test]
        public void PathedStairs_AreTheLinesAlongTheFirstOutline()
        {
            var stairs   = Create<ChiselPathedStairsDefinition>();
            var expected = LinesWith(stairs, new Curve2D(Square(1, 5)));
            Assert.That(LinesWith(stairs, new Curve2D(Square(1, 5)).WithOutline(Square(2, 4), ShapeOperation.Subtractive)), Is.EqualTo(expected));
        }

        [Test]
        public void AnExtrudedShapeThatCrossesItself_IsItsLines()
        {
            var crossed = Create<ChiselExtrudedShapeDefinition>();
            crossed.shape = new Curve2D(new CurveControlPoint2D(0, 0), new CurveControlPoint2D(2, 2), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(0, 2));
            Assert.That(BoundsOf(Lines(crossed)).size.x, Is.EqualTo(2).Within(0.001f));
        }

        [Test]
        public void AFlatRevolvedShape_IsItsLines()
        {
            var flat = Create<ChiselRevolvedShapeDefinition>();
            flat.shape = new Curve2D(new CurveControlPoint2D(1, 0), new CurveControlPoint2D(2, 0), new CurveControlPoint2D(3, 0));
            flat.settings.totalAngle      = 360;
            flat.settings.revolveSegments = 8;
            var bounds = BoundsOf(Lines(flat));
            Assert.That(bounds.size.y, Is.EqualTo(0).Within(0.001f), "it is flat");
            Assert.That(bounds.size.x, Is.EqualTo(6).Within(0.5f), "all the way round");
        }

        [Test]
        public void PathedStairsWithoutALength_AreTheirLines()
        {
            var stairs = Create<ChiselPathedStairsDefinition>();
            stairs.shape = new Curve2D(new CurveControlPoint2D(1, 1), new CurveControlPoint2D(1, 1)) { closed = false };
            Assert.That(BoundsOf(Lines(stairs)).size.y, Is.EqualTo(stairs.settings.stairs.AbsHeight).Within(0.001f));
        }

        // a flat brush, as its planes or points can leave it
        [Test]
        public void AFlatBrush_IsItsEdges_EachOnce()
        {
            var brush = Create<ChiselBrushDefinition>();
            brush.Validate();
            Assert.That(Lines(brush), Has.Count.EqualTo(24), "a cube's twelve edges");
            AssertFills(Lines(brush), Vector3.zero, Vector3.one);
            for (int i = 0; i < brush.brushOutline.vertices.Length; i++)
                brush.brushOutline.vertices[i].y = 0;
            AssertFills(Lines(brush), Vector3.zero, new Vector3(1, 0, 1));
        }

        [Test]
        public void ABrushThatRefersToWhatItDoesNotHave_DrawsTheRest()
        {
            var brush = Create<ChiselBrushDefinition>();
            brush.brushOutline.halfEdges[0].vertexIndex   = 100;
            brush.brushOutline.halfEdges[1].twinIndex     = -5;
            brush.brushOutline.polygons[2].edgeCount      = 1000;
            brush.brushOutline.vertices[3]                = new Vector3(float.NaN, 0, 0);
            Assert.That(Lines(brush), Is.Not.Empty);
        }

        [Test]
        public void SettingsThatDescribeNothing_DrawNothing()
        {
            var extruded = Create<ChiselExtrudedShapeDefinition>();
            var revolved = Create<ChiselRevolvedShapeDefinition>();
            var stairs   = Create<ChiselPathedStairsDefinition>();
            var brush    = Create<ChiselBrushDefinition>();
            foreach (var nothing in new[] { null, new Curve2D(new CurveControlPoint2D[0]), new Curve2D(new CurveControlPoint2D(0, 0)) })
            {
                extruded.shape = revolved.shape = stairs.shape = nothing;
                Assert.That(Lines(extruded), Is.Empty, "extruded shape");
                Assert.That(Lines(revolved), Is.Empty, "revolved shape");
                Assert.That(Lines(stairs),   Is.Empty, "pathed stairs");
            }
            brush.brushOutline = null;
            Assert.That(Lines(brush), Is.Empty, "brush");
            extruded = Create<ChiselExtrudedShapeDefinition>();
            extruded.path = null;
            Assert.That(Lines(extruded), Is.Empty, "extruded shape without a path");
        }
    }
}
