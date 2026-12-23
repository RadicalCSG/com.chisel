using System;
using System.Collections.Generic;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // The outlines of all generators look the same, while they're edited and while they're placed: whole where nothing is
    // in front, dashed and darker where something is
    [TestFixture]
    public class ChiselOutlineStyleTests
    {
        static IEnumerable<TestCaseData> Definitions()
        {
            static TestCaseData Case(string name, Func<IChiselNodeGenerator> create) { return new TestCaseData(create).SetName($"{nameof(Edited_ItsOutlineIsDrawnAsEveryOutline)}({name})"); }
            static T Create<T>(Action<T> change = null) where T : IChiselNodeGenerator, new()
            {
                var definition = new T();
                definition.Reset();
                change?.Invoke(definition);
                return definition;
            }
            yield return Case("Capsule",               () => Create<ChiselCapsuleDefinition>());
            yield return Case("Elliptical capsule",    () => Create<ChiselCapsuleDefinition>(d => { d.settings.isElliptical = true; d.settings.diameterX = 3; }));
            yield return Case("Cylinder",              () => Create<ChiselCylinderDefinition>());
            yield return Case("Extruded shape",        () => Create<ChiselExtrudedShapeDefinition>());
            yield return Case("Hemisphere",            () => Create<ChiselHemisphereDefinition>());
            yield return Case("Linear stairs",         () => Create<ChiselLinearStairsDefinition>());
            yield return Case("Pathed stairs",         () => Create<ChiselPathedStairsDefinition>());
            yield return Case("Revolved shape",        () => Create<ChiselRevolvedShapeDefinition>());
            yield return Case("Sphere",                () => Create<ChiselSphereDefinition>());
            yield return Case("Spiral stairs",         () => Create<ChiselSpiralStairsDefinition>());
            yield return Case("Stadium",               () => Create<ChiselStadiumDefinition>());
            yield return Case("Torus",                 () => Create<ChiselTorusDefinition>());
        }

        // a line along the axis something turns around, which isn't a line of its outline
        static bool IsAxis(FakeChiselHandles.Stroke stroke)
        {
            return stroke.mode == LineMode.NoZTest && Vector3.Cross(stroke.to - stroke.from, Vector3.up).sqrMagnitude < 1e-8f;
        }

        // the sides of the spiral stairs' cylinders, inside the whole circles that are dragged, are dashed all round
        static bool IsFacet(FakeChiselHandles.Stroke stroke)
        {
            return stroke.dashSize == 2 && Mathf.Abs(stroke.to.y - stroke.from.y) < 1e-4f;
        }

        [TestCaseSource(nameof(Definitions))]
        public void Edited_ItsOutlineIsDrawnAsEveryOutline(Func<IChiselNodeGenerator> create)
        {
            var definition = create();
            var handles    = new FakeChiselHandles();
            definition.OnEdit(handles);
            definition.OnEdit(handles);

            var others = handles.StrokesNotOfAnOutline();
            others.RemoveAll(IsAxis);
            if (definition is ChiselSpiralStairsDefinition)
                others.RemoveAll(IsFacet);
            Assert.That(others, Is.Empty);
            Assert.That(handles.outlines, Is.Not.Empty, "an outline");
            Assert.That(handles.color, Is.EqualTo(Color.white), "the color it was given");
        }

        // the lines between the segments are fainter than the edges, and there's nothing else they differ in
        [Test]
        public void Edited_ItsOutlineHasItsColorOrIsFainter([ValueSource(nameof(RoundTypes))] Type type)
        {
            var definition = (IChiselNodeGenerator)Activator.CreateInstance(type);
            definition.Reset();
            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);
            var segment = ChiselHandleColors.Segment(Color.white);
            foreach (var stroke in handles.strokes)
            {
                if (stroke.mode == LineMode.ZTest)
                    Assert.That(stroke.color == Color.white || stroke.color == segment || stroke.color == ChiselHandleColors.Behind(Color.white), Is.True, stroke.ToString());
            }
            Assert.That(handles.strokes.Exists(stroke => stroke.color == segment), Is.True, "lines between its segments");
        }

        static readonly Type[] RoundTypes = { typeof(ChiselCapsuleDefinition), typeof(ChiselHemisphereDefinition), typeof(ChiselSphereDefinition),
                                              typeof(ChiselStadiumDefinition), typeof(ChiselTorusDefinition), typeof(ChiselRevolvedShapeDefinition) };

        [TestCase(typeof(ChiselCapsulePlacementTool))]
        [TestCase(typeof(ChiselSpherePlacementTool))]
        [TestCase(typeof(ChiselHemispherePlacementTool))]
        [TestCase(typeof(ChiselTorusPlacementTool))]
        [TestCase(typeof(ChiselStadiumPlacementTool))]
        [TestCase(typeof(ChiselLinearStairsPlacementTool))]
        [TestCase(typeof(ChiselSpiralStairsPlacementTool))]
        public void Placed_ItsOutlineIsDrawnAsEveryOutline(Type type)
        {
            var tool = ScriptableObject.CreateInstance(type);
            try
            {
                foreach (var height in new[] { 0.0f, 3.0f })
                {
                    var bounds   = new Bounds(new Vector3(2, height * 0.5f, -1), new Vector3(2, height, 4));
                    var renderer = new FakeChiselHandles();
                    PlacementPaint.PaintAny(tool, renderer, bounds);
                    var others = renderer.StrokesNotOfAnOutline();
                    if (type == typeof(ChiselSpiralStairsPlacementTool))
                        others.RemoveAll(IsFacet);
                    Assert.That(others, Is.Empty, $"{height} high");
                    Assert.That(renderer.color, Is.EqualTo(Color.white), "the color it was given");
                }
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tool);
            }
        }

        // its curved side and rounded corner as they are built, not straight across them, and a hole's sides likewise
        [Test]
        public void AnExtrudedShapesOutline_IsWhereItsSidesAre([Values] bool withHole)
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(new[]
            {
                new CurveControlPoint2D(0, 0),
                new CurveControlPoint2D(4, 0) { constraint1 = ControlPointConstraint.Rounded, constraint2 = ControlPointConstraint.Rounded, radius = 1 },
                new CurveControlPoint2D(4, 4) { constraint2 = ControlPointConstraint.Broken, tangent2 = new Vector2(0, 2) },
                new CurveControlPoint2D(0, 4) { constraint1 = ControlPointConstraint.Broken, tangent1 = new Vector2(0, 2) }
            });
            if (withHole)
                definition.shape = definition.shape.WithOutline(new[] { new CurveControlPoint2D(1, 1), new CurveControlPoint2D(2, 1), new CurveControlPoint2D(1, 2) }, ShapeOperation.Subtractive);
            definition.Validate();

            using var built = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends  = new NativeList<int>(Allocator.Temp);
            using (var blob = ChiselCurve2DBlob.Convert(definition.shape, Allocator.Temp))
                blob.Value.AddPathVertices(definition.settings.curveSegments, built, ends);
            Assume.That(built.Length, Is.GreaterThan(8));
            int IndexOf(Vector3 point)
            {
                for (int i = 0; i < built.Length; i++)
                {
                    if (math.distance(built[i].position, new float2(point.x, point.y)) < 1e-4f)
                        return i;
                }
                return -1;
            }

            int After(int index) => index + 1 == ends[0] ? 0 : index + 1 == built.Length ? ends[0] : index + 1;

            var handles = new FakeChiselHandles();
            definition.OnEdit(handles);
            // the path goes straight, so each line is in the plane of the shape, or along the path
            var sides   = new HashSet<int>();
            var lengthways = 0;
            using var pathBlob = ChiselPathBlob.Convert(definition.path, Allocator.Temp);
            var matrices = pathBlob.Value.GetUnsafeMatrices(Allocator.Temp);
            var inverse  = math.inverse(matrices[0]);
            matrices.Dispose();
            foreach (var (from, to) in handles.outlines)
            {
                int a = IndexOf(math.transform(inverse, from)), b = IndexOf(math.transform(inverse, to));
                Assert.That(a, Is.GreaterThanOrEqualTo(0), $"{from} isn't on its outline");
                Assert.That(b, Is.GreaterThanOrEqualTo(0), $"{to} isn't on its outline");
                if (a == b)
                    lengthways++;
                else
                {
                    Assert.That(After(a), Is.EqualTo(b), $"{from} - {to} goes across its outline");
                    sides.Add(a);
                }
            }
            Assert.That(sides, Has.Count.EqualTo(built.Length), "all the way round");
            // three points, where the rounded one's arc meets its sides, and the points of the hole
            Assert.That(lengthways, Is.EqualTo(withHole ? 8 : 5));
        }
    }
}
