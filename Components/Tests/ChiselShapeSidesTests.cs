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

        // What the curve handle does: a new shape with a point on the side, the generator told of the edit, then validated
        static void PutAPointOnSide(ChiselGeneratorComponent generator, int side)
        {
            var shaped = (IChiselShapeSides)generator;
            var before = shaped.Shape.controlPoints;
            var middle = Vector2.Lerp(before[side].position, before[(side + 1) % before.Length].position, 0.5f);
            var after  = CurveControlPoint2D.InsertedOnSide(before, side, middle);
            shaped.Shape.controlPoints = after;
            generator.KeepSurfacesOfSides(before, after, shaped.FirstSideSurface);
            generator.OnValidate();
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
    }
}
