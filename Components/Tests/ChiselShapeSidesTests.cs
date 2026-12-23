using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // An extruded or revolved shape has a side for each side of its 2D shape. A point put on a side splits it in two:
    // both halves have that side's surface (one a copy of it), and every other side keeps its own, paint and all
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselShapeSidesTests
    {
        const int kPoints = 4;

        readonly List<Object> created = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
                if (item) Object.DestroyImmediate(item);
            created.Clear();
        }

        // A square shape, each surface its own material, paint on every surface with its number as its value
        ChiselGeneratorComponent Shaped(System.Type type, out Material[] materials)
        {
            var go = new GameObject("__ChiselShapeSidesTests " + type.Name);
            created.Add(go);
            var generator = (ChiselGeneratorComponent)go.AddComponent(type);
            var shaped    = (IChiselShapeSides)generator;
            shaped.Shape  = new Curve2D(new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1));
            generator.OnValidate();
            var surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(shaped.FirstSideSurface + kPoints), "a surface for each side");
            materials = new Material[surfaces.Length];
            for (int s = 0; s < surfaces.Length; s++)
            {
                materials[s] = new Material(Shader.Find("Hidden/InternalErrorShader")) { name = "surface " + s };
                created.Add(materials[s]);
                surfaces[s].SetMaterial(materials[s]);
                generator.SetSurfacePaint(ChiselSurfacePaint.Create(s, ChiselPaintAttribute.Color, ChiselPaintComponents.X, new Vector4(s, 0, 0, 0),
                                                                    Vector3.zero, Vector3.right, Vector3.forward, new Vector2Int(2, 2)));
            }
            return generator;
        }

        // What the curve handle does: a new shape with a point on the side, the generator validated
        static void PutAPointOnSide(ChiselGeneratorComponent generator, int side)
        {
            var shaped = (IChiselShapeSides)generator;
            var shape  = shaped.Shape;
            var middle = Vector2.Lerp(shape.controlPoints[side].position, shape.controlPoints[shape.NextPoint(side)].position, 0.5f);
            shaped.Shape = shape.WithPointOnSide(side, middle, out _);
        }

        static IEnumerable<TestCaseData> Cases()
        {
            foreach (var type in new[] { typeof(ChiselExtrudedShapeComponent), typeof(ChiselRevolvedShapeComponent) })
                for (int side = 0; side < kPoints; side++)
                    yield return new TestCaseData(type, side).SetName($"{{m}}({type.Name}, side {side})");
        }

        [TestCaseSource(nameof(Cases))]
        public void APointPutOnASide_EverySideKeepsItsSurface(System.Type type, int side)
        {
            var generator = Shaped(type, out var materials);
            var first     = ((IChiselShapeSides)generator).FirstSideSurface;

            PutAPointOnSide(generator, side);

            var surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(first + kPoints + 1), "a surface for each side");
            for (int s = 0; s < first; s++)
                Assert.That(surfaces[s].RenderMaterial, Is.SameAs(materials[s]), $"surface {s}, not a side");

            // the new point goes after the side's first, at (side + 1) % kPoints: the sides from it on moved up by one,
            // and the sides on either side of it are the two halves of the side split
            var at = (side + 1) % kPoints;
            var halves = 0;
            for (int t = 0; t <= kPoints; t++)
            {
                var was = (t == at || t == (at + kPoints) % (kPoints + 1)) ? side : (t < at ? t : t - 1);
                if (was == side)
                    halves++;
                Assert.That(surfaces[first + t].RenderMaterial, Is.SameAs(materials[first + was]), $"side {t}, which was side {was}");
            }
            Assert.That(halves, Is.EqualTo(2), "the split side has two halves");
            var a = surfaces[first + at];
            var b = surfaces[first + (at + kPoints) % (kPoints + 1)];
            Assert.That(a, Is.Not.SameAs(b), "each half its own surface");
        }

        [TestCaseSource(nameof(Cases))]
        public void APointPutOnASide_ThePaintStaysWithItsSide(System.Type type, int side)
        {
            var generator = Shaped(type, out _);
            var first     = ((IChiselShapeSides)generator).FirstSideSurface;

            PutAPointOnSide(generator, side);

            var at     = (side + 1) % kPoints;
            var copied = System.Math.Max(at, (at + kPoints) % (kPoints + 1));
            for (int t = 0; t <= kPoints; t++)
            {
                var was   = (t == at || t == (at + kPoints) % (kPoints + 1)) ? side : (t < at ? t : t - 1);
                var paint = generator.GetSurfacePaint(first + t, ChiselPaintAttribute.Color);
                if (t == copied)
                    Assert.That(paint, Is.Null, $"side {t}, the copied half, has no paint of its own");
                else
                    Assert.That(paint?.defaultValue.x, Is.EqualTo(first + was), $"side {t}'s paint, from side {was}");
            }
        }

        // The handle records the generator before it changes the shape, so one undo takes back the point and the surfaces
        [TestCaseSource(nameof(Cases))]
        public void APointPutOnASide_UndoBringsBackEverySide(System.Type type, int side)
        {
            var generator = Shaped(type, out var materials);
            var first     = ((IChiselShapeSides)generator).FirstSideSurface;

            UnityEditor.Undo.IncrementCurrentGroup();
            UnityEditor.Undo.RecordObject(generator, "Add Point");
            PutAPointOnSide(generator, side);
            UnityEditor.Undo.PerformUndo();
            generator.OnValidate();

            Assert.That(((IChiselShapeSides)generator).Shape.controlPoints.Length, Is.EqualTo(kPoints), "the point is gone");
            var surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(first + kPoints), "a surface for each side");
            for (int s = 0; s < surfaces.Length; s++)
            {
                Assert.That(surfaces[s].RenderMaterial, Is.SameAs(materials[s]), $"surface {s}");
                Assert.That(generator.GetSurfacePaint(s, ChiselPaintAttribute.Color)?.defaultValue.x, Is.EqualTo(s), $"surface {s}'s paint");
            }
        }

        static CurveControlPoint2D[] Hole()
        {
            return new[] { new CurveControlPoint2D(-0.5f, -0.5f), new CurveControlPoint2D(0.5f, -0.5f), new CurveControlPoint2D(0.5f, 0.5f), new CurveControlPoint2D(-0.5f, 0.5f) };
        }

        static System.Type[] Generators() => new[] { typeof(ChiselExtrudedShapeComponent), typeof(ChiselRevolvedShapeComponent) };

        [Test]
        public void AHole_GetsSurfacesOfItsOwn_TheOtherSidesKeepTheirs([ValueSource(nameof(Generators))] System.Type type)
        {
            var generator = Shaped(type, out var materials);
            var shaped    = (IChiselShapeSides)generator;
            shaped.Shape  = shaped.Shape.WithOutline(Hole(), ShapeOperation.Subtractive);

            var surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(shaped.FirstSideSurface + kPoints * 2));
            for (int s = 0; s < materials.Length; s++)
                Assert.That(surfaces[s].RenderMaterial, Is.SameAs(materials[s]), $"surface {s}");
            for (int s = materials.Length; s < surfaces.Length; s++)
                Assert.That(surfaces[s].RenderMaterial, Is.SameAs(ChiselProjectSettings.DefaultWallMaterial), $"surface {s}, a side of the hole");

            // the second half of a side of the hole split has that side's
            var material = new Material(Shader.Find("Hidden/InternalErrorShader"));
            created.Add(material);
            var last = shaped.Shape.controlPoints.Length - 1;
            surfaces[shaped.FirstSideSurface + last].SetMaterial(material);
            shaped.Shape = shaped.Shape.WithPointOnSide(last, new Vector2(-0.5f, 0), out var added);
            surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces[shaped.FirstSideSurface + added].RenderMaterial, Is.SameAs(material));
            Assert.That(surfaces[shaped.FirstSideSurface + last + 1].RenderMaterial, Is.SameAs(material));
            for (int s = 0; s < materials.Length; s++)
                Assert.That(surfaces[s].RenderMaterial, Is.SameAs(materials[s]), $"surface {s}");
        }

        // the sides of a mirror image made an outline look as they did as a part of the outline it was of
        [Test]
        public void SymmetryApplied_TheNewSidesHaveTheSurfacesOfThoseTheyMirror([ValueSource(nameof(Generators))] System.Type type)
        {
            var generator = Shaped(type, out var materials);
            var shaped    = (IChiselShapeSides)generator;
            var first     = shaped.FirstSideSurface;
            shaped.Shape  = shaped.Shape.WithSymmetry(0, ShapeSymmetry.Horizontal);
            Assert.That(generator.SurfaceDefinition.surfaces.Length, Is.EqualTo(first + kPoints), "a mirror image has no surfaces of its own");
            shaped.Shape  = shaped.Shape.WithSymmetryApplied(new[] { 0 });

            var surfaces = generator.SurfaceDefinition.surfaces;
            Assert.That(surfaces.Length, Is.EqualTo(first + kPoints * 2));
            for (int s = 0; s < kPoints; s++)
            {
                Assert.That(surfaces[first + s].RenderMaterial, Is.SameAs(materials[first + s]), $"side {s}");
                Assert.That(surfaces[first + kPoints + s].RenderMaterial, Is.SameAs(materials[first + s]), $"the mirror image of side {s}");
            }
        }

        // changed more than once since the generator was last validated, as a shape it shares is while its scene isn't open
        [Test]
        public void PointsPutOnAndTakenOut_EverySideLeftKeepsItsSurface([ValueSource(nameof(Generators))] System.Type type)
        {
            var generator = Shaped(type, out var materials);
            var shaped    = (IChiselShapeSides)generator;
            var first     = shaped.FirstSideSurface;
            // the points are now: a new one on side 3, then 0, 2, a new one on side 2, and 3
            var shape = shaped.Shape.WithPointOnSide(2, new Vector2(0, 1), out _).WithPointOnSide(4, new Vector2(-1, 0), out _);
            shaped.Shape = shape.WithoutPoints(new[] { 2 });

            var surfaces = generator.SurfaceDefinition.surfaces;
            var expected = new[] { 3, 0, 2, 2, 3 };
            Assert.That(surfaces.Length, Is.EqualTo(first + expected.Length));
            for (int s = 0; s < expected.Length; s++)
                Assert.That(surfaces[first + s].RenderMaterial, Is.SameAs(materials[first + expected[s]]), $"side {s}");
        }

        // a point put where one was taken out is another point
        [Test]
        public void ThePointsOfAShape_EachKeepTheirOwnID()
        {
            var shape = new Curve2D(Hole());
            var ids   = System.Array.ConvertAll(shape.controlPoints, point => point.id);
            Assert.That(ids, Is.Unique.And.None.Zero);
            var after = shape.WithoutPoints(new[] { 3 }).WithPointOnSide(2, new Vector2(-0.5f, 0.5f), out var added);
            Assert.That(System.Array.IndexOf(ids, after.controlPoints[added].id), Is.EqualTo(-1), "a new id");

            // as the inspector adds one: a copy of the last
            System.Array.Resize(ref shape.controlPoints, 5);
            shape.controlPoints[4] = shape.controlPoints[3];
            shape.Validate();
            Assert.That(System.Array.ConvertAll(shape.controlPoints, point => point.id), Is.Unique);
            for (int i = 0; i < 4; i++)
                Assert.That(shape.controlPoints[i].id, Is.EqualTo(ids[i]), "the points that were there keep theirs");
        }
    }
}
