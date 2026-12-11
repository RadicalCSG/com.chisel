using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A generator's settings can be set from a script through its component's properties: each is kept, and one that
    // changes the shape builds it again
    [TestFixture]
    public class ChiselGeneratorPropertiesTests
    {
        readonly List<GameObject> roots = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
                if (root) Object.DestroyImmediate(root);
            roots.Clear();
            Update();
            SceneLeftClean.Restore(remembered);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        T Generator<T>() where T : ChiselGeneratorComponent
        {
            var model = new GameObject("model").AddComponent<ChiselModelComponent>();
            roots.Add(model.gameObject);
            var generator = new GameObject(typeof(T).Name).AddComponent<T>();
            generator.transform.SetParent(model.transform, false);
            Update();
            return generator;
        }

        // the brushes it's built from, as their vertices
        static string Built(ChiselGeneratorComponent generator)
        {
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(generator, brushes);
            var text = new System.Text.StringBuilder();
            foreach (var brush in brushes)
            {
                if (!brush.BrushMesh.Valid)
                    continue;
                ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
                for (int v = 0; v < mesh.localVertices.Length; v++)
                    text.Append(mesh.localVertices[v]).Append(' ');
                text.Append('|');
            }
            return text.ToString();
        }

        void AssertProperty<T>(string name, object value, bool changesShape) where T : ChiselGeneratorComponent
        {
            var generator = Generator<T>();
            var property  = typeof(T).GetProperty(name);
            Assert.That(property, Is.Not.Null, $"{typeof(T).Name}.{name}");
            Assert.That(property.GetValue(generator), Is.Not.EqualTo(value), "a value it doesn't have yet");
            var before = Built(generator);

            property.SetValue(generator, value);
            Update();

            // a float may come back from being validated off by its rounding
            if (value is float number)
                Assert.That((float)property.GetValue(generator), Is.EqualTo(number).Within(1e-5f), "kept");
            else
                Assert.That(property.GetValue(generator), Is.EqualTo(value), "kept");
            if (changesShape)
                Assert.That(Built(generator), Is.Not.EqualTo(before), "built again");
        }

        [TestCase("Width",        2.5f, true)]
        [TestCase("Height",       2.5f, true)]
        [TestCase("Length",       3.5f, true)]
        [TestCase("FrontLength",  0.4f, true)]
        [TestCase("BackLength",   0.4f, true)]
        [TestCase("FrontSides",   6,    true)]
        [TestCase("BackSides",    6,    true)]
        public void Stadium(string name, object value, bool changesShape) { AssertProperty<ChiselStadiumComponent>(name, value, changesShape); }

        [TestCase("OuterDiameter",      2.5f,  true)]
        [TestCase("InnerDiameter",      0.5f,  true)]
        [TestCase("TubeWidth",          0.25f, true)]
        [TestCase("TubeHeight",         0.25f, true)]
        [TestCase("StraightLengthX",    1.5f,  true)]
        [TestCase("StraightLengthZ",    1.5f,  true)]
        [TestCase("OffsetY",            0.5f,  true)]
        [TestCase("TubeRotation",       30f,   true)]
        [TestCase("Start",              0.25f, true)]
        [TestCase("End",                0.5f,  true)]
        [TestCase("HorizontalSegments", 12,    true)]
        [TestCase("VerticalSegments",   12,    true)]
        [TestCase("FitCircle",          false, true)]
        // its surfaces, not its shape
        [TestCase("MaterialLayout",     TorusMaterialLayout.PerTubeSide, false)]
        // turned elliptical it starts as deep as it is wide
        [TestCase("IsElliptical",       true,  false)]
        public void Torus(string name, object value, bool changesShape) { AssertProperty<ChiselTorusComponent>(name, value, changesShape); }

        // the last ones are how the texture lies on it, or only show on a cube sphere
        [TestCase("Shape",              SphereShape.CubeSphere, true)]
        [TestCase("CubeSegments",       6,                      false)]
        [TestCase("FitTexture",         false,                  false)]
        [TestCase("RepeatsAcross",      3,                      false)]
        [TestCase("RepeatsUp",          3,                      false)]
        public void Sphere(string name, object value, bool changesShape) { AssertProperty<ChiselSphereComponent>(name, value, changesShape); }

        [TestCase("Shape",              SphereShape.CubeSphere, true)]
        [TestCase("CubeSegments",       6,                      false)]
        [TestCase("TextureLayout",      DomeLayout.FromAbove,   false)]
        [TestCase("FitTexture",         false,                  false)]
        [TestCase("RepeatsAcross",      3,                      false)]
        [TestCase("RepeatsUp",          3,                      false)]
        public void Hemisphere(string name, object value, bool changesShape) { AssertProperty<ChiselHemisphereComponent>(name, value, changesShape); }

        // the surfaces of its built brushes' tube faces, after where it starts and ends, by its material layout, as it is
        // switched from one to another
        [Test]
        public void TorusMaterialLayout_IsTheSurfacesOfItsBuiltBrushes()
        {
            var torus = Generator<ChiselTorusComponent>();
            torus.HorizontalSegments = 8;
            torus.VerticalSegments   = 6;
            torus.MaterialLayout     = TorusMaterialLayout.PerTubeSide;
            Update();
            var tube = TubeSurfaces(torus);
            Assert.That(tube.Count, Is.EqualTo(8), "a brush for each piece");
            foreach (var surfaces in tube)
                Assert.That(surfaces, Is.EqualTo(new[] { 2, 3, 4, 5, 6, 7 }), "each side of the tube its own");

            torus.MaterialLayout = TorusMaterialLayout.PerPiece;
            Update();
            tube = TubeSurfaces(torus);
            for (int b = 0; b < tube.Count; b++)
                Assert.That(tube[b], Is.EqualTo(new[] { 2 + b, 2 + b, 2 + b, 2 + b, 2 + b, 2 + b }), $"piece {b} its own");

            torus.MaterialLayout = TorusMaterialLayout.PerFace;
            Update();
            tube = TubeSurfaces(torus);
            for (int b = 0; b < tube.Count; b++)
                for (int t = 0; t < 6; t++)
                    Assert.That(tube[b][t], Is.EqualTo(2 + b * 6 + t), $"piece {b}, side {t} its own");

            torus.MaterialLayout = TorusMaterialLayout.OneMaterial;
            Update();
            foreach (var surfaces in TubeSurfaces(torus))
                Assert.That(surfaces, Is.EqualTo(new[] { 2, 2, 2, 2, 2, 2 }), "one for all of the tube");
        }

        // by brush, the surfaces of its faces round the tube in order
        static List<int[]> TubeSurfaces(ChiselGeneratorComponent generator)
        {
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(generator, brushes);
            var result = new List<int[]>();
            foreach (var brush in brushes)
            {
                Assert.That(brush.BrushMesh.Valid, Is.True);
                ref var polygons = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value.polygons;
                var surfaces = new int[polygons.Length - 2];
                for (int p = 2; p < polygons.Length; p++)
                    surfaces[p - 2] = polygons[p].descriptionIndex;
                result.Add(surfaces);
            }
            return result;
        }

        // an elliptical torus's depth is its own; a round one's is its width
        [Test]
        public void TorusOuterDiameterZ_IsKeptWhenElliptical()
        {
            var torus = Generator<ChiselTorusComponent>();
            torus.OuterDiameterZ = 2.5f;
            Update();
            Assert.That(torus.OuterDiameterZ, Is.EqualTo(torus.OuterDiameter), "round");

            torus.IsElliptical = true;
            Update();
            var before = Built(torus);
            torus.OuterDiameterZ = 2.5f;
            Update();
            Assert.That(torus.OuterDiameterZ, Is.EqualTo(2.5f), "kept");
            Assert.That(Built(torus), Is.Not.EqualTo(before), "built again");

            before = Built(torus);
            torus.TubeWidthZ = 0.75f;
            Update();
            Assert.That(torus.TubeWidthZ, Is.EqualTo(0.75f), "the tube's kept");
            Assert.That(Built(torus), Is.Not.EqualTo(before), "built again");
        }

        [TestCase("CurveSegments",   4,    false)]
        [TestCase("RevolveSegments", 12,   true)]
        [TestCase("StartAngle",      30f,  true)]
        [TestCase("TotalAngle",      180f, true)]
        public void RevolvedShape(string name, object value, bool changesShape) { AssertProperty<ChiselRevolvedShapeComponent>(name, value, changesShape); }

        // only a smooth underside is made of pieces
        [TestCase("SmoothSubdivisions", 5, false)]
        public void SpiralStairs(string name, object value, bool changesShape) { AssertProperty<ChiselSpiralStairsComponent>(name, value, changesShape); }

        // its guard rails' front offset and how far back they go at the top only show with guard rails
        [TestCase("SideFrontOffset", 0.1f,                     false)]
        [TestCase("TopSide",         StairsTopSideType.Length, false)]
        [TestCase("TopSideLength",   0.5f,                     false)]
        public void LinearStairs(string name, object value, bool changesShape) { AssertProperty<ChiselLinearStairsComponent>(name, value, changesShape); }

        // the settings that change the shape on their own; the others only show with guard rails or an open path
        [TestCase("Height",              2.5f,                         true)]
        [TestCase("Depth",               2.5f,                         true)]
        [TestCase("StepHeight",          0.3f,                         true)]
        [TestCase("StepDepth",           0.3f,                         true)]
        [TestCase("TreadHeight",         0.05f,                        true)]
        [TestCase("NosingDepth",         0.05f,                        true)]
        [TestCase("NosingWidth",         0.05f,                        false)]
        [TestCase("RiserType",           StairsRiserType.FillDown,     true)]
        [TestCase("RiserDepth",          0.1f,                         true)]
        // the base takes up what whole steps leave of the height: 0.4 leaves three of 0.2
        [TestCase("PlateauHeight",       0.4f,                         true)]
        [TestCase("StartSide",           StairsSideType.DownAndUp,     false)]
        [TestCase("EndSide",             StairsSideType.DownAndUp,     false)]
        [TestCase("CornerSide",          StairsSideType.DownAndUp,     true)]
        [TestCase("SideWidth",           0.25f,                        false)]
        [TestCase("SideHeight",          0.75f,                        false)]
        [TestCase("SideDepth",           0.25f,                        false)]
        [TestCase("SideFrontOffset",     0.1f,                         false)]
        [TestCase("TopSide",             StairsTopSideType.Length,     false)]
        [TestCase("TopSideLength",       0.5f,                         false)]
        [TestCase("CornerTopSide",       StairsTopSideType.Length,     false)]
        [TestCase("CornerTopSideLength", 0.5f,                         false)]
        public void PathedStairs(string name, object value, bool changesShape) { AssertProperty<ChiselPathedStairsComponent>(name, value, changesShape); }
    }
}
