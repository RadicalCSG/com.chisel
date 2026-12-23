using System;
using System.Collections.Generic;
using System.Linq;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Core.Tests
{
    // While a generator is placed it looks as it does while it's edited, with the sizes that are being drawn and nothing
    // to drag. Something round has a diameter and a height, not the lengths of a box
    [TestFixture]
    public class ChiselPlacementLookTests
    {
        const float kEpsilon = 1e-3f;

        static readonly Type[] kRoundTools = { typeof(ChiselCylinderPlacementTool), typeof(ChiselCapsulePlacementTool), typeof(ChiselSpherePlacementTool),
                                               typeof(ChiselHemispherePlacementTool), typeof(ChiselTorusPlacementTool), typeof(ChiselSpiralStairsPlacementTool),
                                               typeof(ChiselRevolvedShapePlacementTool) };
        static readonly Type[] kTools = kRoundTools.Concat(new[] { typeof(ChiselStadiumPlacementTool), typeof(ChiselLinearStairsPlacementTool) }).ToArray();

        // seen from a camera above and in front, whose measurements are placed by what it sees
        static void Seen(Action draw)
        {
            var cameraObject = new GameObject("Camera") { hideFlags = HideFlags.HideAndDontSave };
            var previous     = Camera.current;
            try
            {
                var camera = cameraObject.AddComponent<Camera>();
                camera.transform.position = new Vector3(3, 9, -14);
                camera.transform.LookAt(Vector3.zero);
                Camera.SetupCurrent(camera);
                draw();
            }
            finally
            {
                Camera.SetupCurrent(previous);
                UnityEngine.Object.DestroyImmediate(cameraObject);
            }
        }

        static FakeChiselHandles Edited(IChiselNodeGenerator definition, (string name, float value)? typed = null)
        {
            var handles = new FakeChiselHandles { measurementToType = typed };
            Seen(() => definition.OnEdit(handles));
            return handles;
        }

        // what the tool draws, and the generator it makes in the same box
        static (FakeChiselHandles drawn, IChiselNodeGenerator made) Placed(Type type, Bounds bounds, Action<ScriptableObject> change = null)
        {
            var tool = ScriptableObject.CreateInstance(type);
            try
            {
                change?.Invoke(tool);
                var drawn = new FakeChiselHandles();
                Seen(() => PlacementPaint.PaintAny(tool, drawn, bounds));

                var place     = type.GetMethod("Place");
                var arguments = new object[] { Activator.CreateInstance(place.GetParameters()[0].ParameterType.GetElementType()), bounds };
                place.Invoke(tool, arguments);
                var made = (IChiselNodeGenerator)arguments[0];
                made.Validate();
                return (drawn, made);
            }
            finally
            {
                UnityEngine.Object.DestroyImmediate(tool);
            }
        }

        static Bounds Box(float width, float height, float depth) => new(new Vector3(0, height * 0.5f, 0), new Vector3(width, height, depth));

        static string[] Sizes(FakeChiselHandles handles) => handles.measurements.Select(measured => measured.name).OrderBy(name => name).ToArray();

        static void AssertSizes(FakeChiselHandles handles, params string[] names)
        {
            Assert.That(Sizes(handles), Is.EqualTo(names));
            Assert.That(handles.renderedMeasurements, Is.Empty, "nothing else measured");
            Assert.That(handles.boxMeasurements, Is.Zero, "not the lengths of a box");
        }

        static void AssertBoxSizes(FakeChiselHandles handles)
        {
            Assert.That(handles.measurements, Is.Empty);
            Assert.That(handles.boxMeasurements, Is.EqualTo(1), "the lengths of its box");
        }

        [Test]
        public void PlacedRound_ItHasADiameterAndAHeight([ValueSource(nameof(kRoundTools))] Type type)
        {
            var diameter = type == typeof(ChiselTorusPlacementTool) || type == typeof(ChiselSpiralStairsPlacementTool) ? "Outer Diameter" : "Diameter";
            AssertSizes(Placed(type, Box(4, 3, 4)).drawn, type == typeof(ChiselTorusPlacementTool) || type == typeof(ChiselSpiralStairsPlacementTool) ? new[] { "Height", diameter } : new[] { diameter, "Height" });
            AssertSizes(Placed(type, Box(4, 0, 4)).drawn, diameter);
        }

        [Test]
        public void PlacedAsHighAsItIsWide_ASphereHasADiameter()
        {
            AssertSizes(Placed(typeof(ChiselSpherePlacementTool), Box(4, 4, 4)).drawn, "Diameter");
        }

        [Test]
        public void PlacedElliptical_ItHasTheLengthsOfItsBox([Values(typeof(ChiselCylinderPlacementTool), typeof(ChiselCapsulePlacementTool), typeof(ChiselSpherePlacementTool),
                                                                     typeof(ChiselHemispherePlacementTool), typeof(ChiselTorusPlacementTool), typeof(ChiselStadiumPlacementTool))] Type type,
                                                             [Values(0, 3)] float height)
        {
            AssertBoxSizes(Placed(type, Box(4, height, 6)).drawn);
        }

        // the sizes while it's placed stay where they were when it's edited, but for those that can't be drawn
        [Test]
        public void ItsSizesAreWhereTheyAreEdited([ValueSource(nameof(kRoundTools))] Type type)
        {
            var (drawn, made) = Placed(type, AroundItsOrigin(type, Box(4, 3, 4)), RoundCapsule);
            var edited = Edited(made);
            foreach (var measured in drawn.measurements)
            {
                var same = edited.measurements.Find(other => other.name == measured.name);
                // spiral stairs have their height at the corner of their cylinder that is nearest the horizon
                var within = type == typeof(ChiselSpiralStairsPlacementTool) && measured.name == "Height" ? 0.4f : kEpsilon;
                Assert.That(Vector3.Distance(same.from,   measured.from),   Is.LessThan(within), $"{measured.name} from");
                Assert.That(Vector3.Distance(same.to,     measured.to),     Is.LessThan(within), $"{measured.name} to");
                Assert.That(Vector3.Distance(same.offset, measured.offset), Is.LessThan(within), $"{measured.name}'s side");
            }
        }

        // a torus is made around its middle, the others up from their base
        static Bounds AroundItsOrigin(Type type, Bounds bounds)
        {
            if (type == typeof(ChiselTorusPlacementTool))
                bounds.center = Vector3.zero;
            return bounds;
        }

        static void RoundCapsule(ScriptableObject tool)
        {
            if (tool is ChiselCapsulePlacementTool capsule)
                capsule.placement |= PlacementFlags.SameLengthXZ;
        }

        static bool Has(List<(Vector3 from, Vector3 to)> lines, (Vector3 from, Vector3 to) line)
        {
            return lines.Exists(other => (Vector3.Distance(other.from, line.from) < kEpsilon && Vector3.Distance(other.to, line.to)   < kEpsilon) ||
                                         (Vector3.Distance(other.from, line.to)   < kEpsilon && Vector3.Distance(other.to, line.from) < kEpsilon));
        }

        [Test]
        public void ItsOutlineIsTheOneItHasWhileEdited([ValueSource(nameof(kTools))] Type type, [Values(4, 6)] float depth)
        {
            if (depth != 4 && (type == typeof(ChiselSpiralStairsPlacementTool) || type == typeof(ChiselRevolvedShapePlacementTool)))
                Assert.Ignore("always round");
            var (drawn, made) = Placed(type, AroundItsOrigin(type, Box(4, 3, depth)));
            var edited = Edited(made);
            Assert.That(edited.outlines, Is.Not.Empty);
            foreach (var line in edited.outlines)
            {
                if (Vector3.Distance(line.from, line.to) > kEpsilon)
                    Assert.That(Has(drawn.outlines, line), Is.True, $"{line.from} - {line.to}");
            }
        }

        // drawn downwards, what is shown is still the generator that is made of it, as it is when edited
        [Test]
        public void DrawnDown_ItsOutlineIsTheOneItHasWhileEdited([ValueSource(nameof(kTools))] Type type)
        {
            var (drawn, made) = Placed(type, AroundItsOrigin(type, Box(4, -3, 4)));
            var edited = Edited(made);
            Assert.That(edited.outlines, Is.Not.Empty);
            foreach (var line in edited.outlines)
            {
                if (Vector3.Distance(line.from, line.to) > kEpsilon)
                    Assert.That(Has(drawn.outlines, line), Is.True, $"{line.from} - {line.to}");
            }
        }

        [Test]
        public void SomethingRoundIsNotDrawnInASquare([ValueSource(nameof(kRoundTools))] Type type, [Values(0, 3)] float height)
        {
            var bounds = Box(4, height, 4);
            var drawn  = Placed(type, bounds).drawn;
            for (int side = -1; side <= 1; side += 2)
            {
                var alongX = (new Vector3(-2, 0, side * 2), new Vector3(2, 0, side * 2));
                var alongZ = (new Vector3(side * 2, 0, -2), new Vector3(side * 2, 0, 2));
                Assert.That(Has(drawn.outlines, alongX) || Has(drawn.outlines, alongZ), Is.False, "a side of its base");
            }
        }

        // the circles it is dragged by when it's edited, and the lines on its horizon
        [Test]
        public void ACylinderIsDrawnSmooth([Values(4, 6)] float depth)
        {
            var drawn = Placed(typeof(ChiselCylinderPlacementTool), Box(4, 3, depth)).drawn;
            foreach (var y in new[] { 0, 3 })
            {
                var smooth = drawn.strokes.FindAll(stroke => stroke.mode == LineMode.ZTest && stroke.color == Color.white &&
                                                             Mathf.Abs(stroke.from.y - y) < kEpsilon && Mathf.Abs(stroke.to.y - y) < kEpsilon);
                Assert.That(smooth.Count, Is.GreaterThan(32), $"a smooth end at {y}");
                foreach (var stroke in smooth)
                    Assert.That(new Vector2(stroke.from.x / 2, stroke.from.z / (depth * 0.5f)).magnitude, Is.EqualTo(1).Within(kEpsilon), "as wide and deep as drawn");
            }
            Assert.That(drawn.strokes.Count(stroke => stroke.mode == LineMode.ZTest && stroke.color == Color.white && Mathf.Abs(stroke.from.y - stroke.to.y) > 1), Is.EqualTo(2), "on its horizon");
        }

        [Test]
        public void ACylindersBaseIsDrawnSmooth()
        {
            var drawn = Placed(typeof(ChiselCylinderPlacementTool), Box(4, 0, 6)).drawn;
            Assert.That(drawn.outlines.Count, Is.GreaterThan(32), "one smooth ellipse");
            foreach (var (from, _) in drawn.outlines)
                Assert.That(new Vector3(from.x / 2, from.y, from.z / 3).magnitude, Is.EqualTo(1).Within(kEpsilon), "as wide and deep as drawn");
        }

        [Test]
        public void ACone_IsDrawnAsACone()
        {
            var drawn = Placed(typeof(ChiselCylinderPlacementTool), Box(4, 3, 4), tool => ((ChiselCylinderPlacementTool)tool).options.settings.type = CylinderShapeType.Cone).drawn;
            foreach (var (from, to) in drawn.outlines)
                foreach (var point in new[] { from, to })
                    if (point.y > 3 - kEpsilon)
                        Assert.That(new Vector2(point.x, point.z).magnitude, Is.LessThan(kEpsilon), "only its tip is at the top");
        }

        [Test]
        public void ThereIsNothingToDrag([ValueSource(nameof(kTools))] Type type, [Values(0, 3)] float height)
        {
            var drawn = Placed(type, Box(4, height, 4)).drawn;
            Assert.That(drawn.edgeLines, Is.Empty);
            Assert.That(drawn.rings, Is.Empty);
            Assert.That(drawn.labelButtons, Is.Empty);
            Assert.That(drawn.shapeHandleCount, Is.Zero);
            Assert.That(drawn.renderedHandles, Is.Empty);
        }

        [Test]
        public void Edited_ASphereHasTheSizesItIsPlacedWith()
        {
            static IChiselNodeGenerator Sphere(Vector3 size) => Placed(typeof(ChiselSpherePlacementTool), Box(size.x, size.y, size.z)).made;
            AssertSizes(Edited(Sphere(new Vector3(4, 4, 4))), "Diameter");
            AssertSizes(Edited(Sphere(new Vector3(4, 3, 4))), "Diameter", "Height");
            AssertBoxSizes(Edited(Sphere(new Vector3(4, 4, 3))));
        }

        [Test]
        public void Edited_AHemisphereHasTheSizesItIsPlacedWith()
        {
            static IChiselNodeGenerator Hemisphere(Vector3 size) => Placed(typeof(ChiselHemispherePlacementTool), Box(size.x, size.y, size.z)).made;
            AssertSizes(Edited(Hemisphere(new Vector3(4, 4, 4))), "Diameter", "Height");
            AssertBoxSizes(Edited(Hemisphere(new Vector3(4, 4, 3))));
        }

        [Test]
        public void ADiameterTyped_KeepsASphereRound()
        {
            var sphere = (ChiselSphereDefinition)Placed(typeof(ChiselSpherePlacementTool), Box(4, 4, 4)).made;
            Edited(sphere, ("Diameter", 5));
            Assert.That((Vector3)sphere.settings.diameterXYZ, Is.EqualTo(new Vector3(5, 5, 5)));
        }

        [Test]
        public void ASizeTyped_ChangesThatSizeAlone([Values] bool hemisphere)
        {
            Vector3 Typed(string name, float value)
            {
                var made = Placed(hemisphere ? typeof(ChiselHemispherePlacementTool) : typeof(ChiselSpherePlacementTool), Box(4, 3, 4)).made;
                Edited(made, (name, value));
                return made is ChiselHemisphereDefinition dome ? dome.settings.diameterXYZ : ((ChiselSphereDefinition)made).settings.diameterXYZ;
            }
            Assert.That(Typed("Diameter", 5), Is.EqualTo(new Vector3(5, 3, 5)));
            Assert.That(Typed("Height",   5), Is.EqualTo(new Vector3(4, 5, 4)));
        }

        // drawn down, its height stays negative
        [Test]
        public void AHeightTyped_KeepsTheWayItGoes()
        {
            var dome = (ChiselHemisphereDefinition)Placed(typeof(ChiselHemispherePlacementTool), Box(4, 3, 4)).made;
            dome.settings.diameterXYZ.y = -3;
            Edited(dome, ("Height", 5));
            Assert.That(dome.settings.diameterXYZ.y, Is.EqualTo(-5));
        }

        static ChiselRevolvedShapeDefinition Vase()
        {
            var definition = new ChiselRevolvedShapeDefinition();
            definition.Reset();
            // around the axis from 1 to 3 out, from 2 to 6 high
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(1, 2), new CurveControlPoint2D(3, 2), new CurveControlPoint2D(3, 6), new CurveControlPoint2D(1, 6) }) { closed = true };
            definition.shape.controlPoints[1].tangent1 = new Vector2(0.5f, 0.25f);
            return definition;
        }

        [Test]
        public void Edited_ARevolvedShapeHasADiameterAndAHeight()
        {
            AssertSizes(Edited(Vase()), "Diameter", "Height");
        }

        [Test]
        public void ASizeTyped_ScalesARevolvedShapeThatWay()
        {
            var wider = Vase();
            var before = wider.shape;
            Edited(wider, ("Diameter", 12));
            Assert.That(wider.shape.controlPoints.Select(point => point.position), Is.EqualTo(new[] { new Vector2(2, 2), new Vector2(6, 2), new Vector2(6, 6), new Vector2(2, 6) }));
            Assert.That(wider.shape.controlPoints[1].tangent1, Is.EqualTo(new Vector2(1, 0.25f)));
            Assert.That(before.controlPoints[1].position, Is.EqualTo(new Vector2(3, 2)), "a new shape: the one it had isn't changed");

            var higher = Vase();
            Edited(higher, ("Height", 8));
            Assert.That(higher.shape.controlPoints.Select(point => point.position), Is.EqualTo(new[] { new Vector2(1, 2), new Vector2(3, 2), new Vector2(3, 10), new Vector2(1, 10) }), "its bottom stays");
            Assert.That(higher.shape.controlPoints[1].tangent1, Is.EqualTo(new Vector2(0.5f, 0.5f)));
        }

        static CurveControlPoint2D[] Points(params Vector2[] positions) => positions.Select(position => new CurveControlPoint2D(position)).ToArray();

        static CurveControlPoint2D[] Rectangle(float left, float bottom, float right, float top)
        {
            return Points(new(left, bottom), new(right, bottom), new(right, top), new(left, top));
        }

        // a vase with another outline, from its middle to its outside 1 to 3 wide, 2 to 6 high
        static ChiselRevolvedShapeDefinition VaseWith(ShapeOperation operation, CurveControlPoint2D[] outline)
        {
            var definition = new ChiselRevolvedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(Rectangle(1, 2, 3, 6)).WithOutline(outline, operation);
            definition.Validate();
            return definition;
        }

        static bool HasLevel(List<(Vector3 from, Vector3 to)> lines, float height)
        {
            return lines.Exists(line => Mathf.Abs(line.from.y - height) < kEpsilon && Mathf.Abs(line.to.y - height) < kEpsilon);
        }

        // seen from above, what faces up is drawn: the top of the vase and of an outline added to it, but of a hole its bottom
        [Test]
        public void AHoleInARevolvedShape_FacesIntoIt([Values] ShapeOperation operation, [Values] bool otherWayRound)
        {
            var outline = Rectangle(1.5f, 3, 2.5f, 5);
            if (otherWayRound)
                Array.Reverse(outline);
            var drawn = Edited(VaseWith(operation, outline));
            var isHole = operation == ShapeOperation.Subtractive;
            Assert.That(HasLevel(drawn.flatLines, 6), Is.True,    "the vase's top");
            Assert.That(HasLevel(drawn.flatLines, 2), Is.False,   "the vase's bottom");
            Assert.That(HasLevel(drawn.flatLines, 3), Is.EqualTo(isHole),  "the outline's bottom");
            Assert.That(HasLevel(drawn.flatLines, 5), Is.EqualTo(!isHole), "the outline's top");
        }

        // what goes round at a point halfway a straight side is no edge, also where its outline starts
        [Test]
        public void AHoleThatStartsHalfwayASide_HasNoEdgeThere()
        {
            var drawn = Edited(VaseWith(ShapeOperation.Subtractive, Points(new(2.5f, 4), new(2.5f, 5), new(1.5f, 5), new(1.5f, 3), new(2.5f, 3))));
            Assert.That(HasLevel(drawn.outlines, 5), Is.True,  "its corners");
            Assert.That(HasLevel(drawn.outlines, 4), Is.False, "halfway its side");
        }

        // the sizes are of what is left, whatever the outline cut out of it reaches over
        [Test]
        public void ASizeTyped_IsThatOfWhatIsLeftOfARevolvedShape()
        {
            var vase = VaseWith(ShapeOperation.Subtractive, Rectangle(2, 1, 5, 8));
            Edited(vase, ("Diameter", 8));
            Assert.That(vase.shape.controlPoints.Select(point => point.position),
                        Is.EqualTo(Rectangle(2, 2, 6, 6).Concat(Rectangle(4, 1, 10, 8)).Select(point => point.position)));
            Assert.That(vase.shape.OutlineCount, Is.EqualTo(2));
        }

        // the shape is changed by the handles, which know whether it may be
        [Test]
        public void ASizeTyped_IsRefusedWhenItsShapeMayNotChange()
        {
            var vase    = Vase();
            var before  = vase.shape;
            var handles = new FakeChiselHandles { measurementToType = ("Diameter", 12), shapeLocked = true };
            Seen(() => vase.OnEdit(handles));
            Assert.That(vase.shape, Is.SameAs(before));
        }

        [Test]
        public void NothingLeftOfARevolvedShape_HasNoSizes()
        {
            var vase = VaseWith(ShapeOperation.Subtractive, Rectangle(0, 1, 5, 8));
            AssertSizes(Edited(vase, ("Diameter", 8)));
            Assert.That(vase.shape.controlPoints[0].position, Is.EqualTo(new Vector2(1, 2)));
        }

        [Test]
        public void AnExtrudedShapesHole_IsNotJoinedToItsOutside()
        {
            var definition = new ChiselExtrudedShapeDefinition();
            definition.Reset();
            definition.shape = new Curve2D(Rectangle(-2, -2, 2, 2)).WithOutline(Rectangle(-1, -1, 1, 1), ShapeOperation.Subtractive);
            definition.Validate();
            static float Out(Vector3 point) => Mathf.Max(Mathf.Abs(point.x), Mathf.Abs(point.y));
            var across = Edited(definition).outlines;
            Assert.That(across.Exists(line => Mathf.Abs(Out(line.from) - 1) < kEpsilon), Is.True, "the hole is drawn");
            Assert.That(across.FindAll(line => Mathf.Abs(Out(line.from) - Out(line.to)) > kEpsilon), Is.Empty);
        }
    }
}
