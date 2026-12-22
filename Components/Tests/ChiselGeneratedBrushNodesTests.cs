using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Components.Tests
{
    [TestFixture]
    public sealed class ChiselGeneratedBrushNodesTests
    {
        readonly List<Object> created = new();
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp() { remembered = SceneLeftClean.Remember(); }

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i]) Object.DestroyImmediate(created[i]);
            }
            created.Clear();
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
            SceneLeftClean.Restore(remembered);
        }

        static void UpdateModels()
        {
            ChiselNodeHierarchyManager.Update();
            ChiselModelManager.Instance.UpdateModels();
        }

        static ChiselPathPoint Point(Vector3 position, Vector3 tangentIn, Vector3 tangentOut, float roll)
        {
            return new ChiselPathPoint(position) { tangentMode = ChiselPathTangentMode.Broken, tangentIn = tangentIn, tangentOut = tangentOut, roll = roll };
        }

        // a square along a path in one plane, rolled further at each point: its sides are twisted
        ChiselExtrudedShapeComponent ASquareRolledAlongAFlatPath()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var extruded = new GameObject("Extruded").AddComponent<ChiselExtrudedShapeComponent>();
            extruded.transform.SetParent(model.transform, false);
            var definition = extruded.definition;
            definition.shape = new Curve2D(new[] { new CurveControlPoint2D(-1, -1), new CurveControlPoint2D(1, -1), new CurveControlPoint2D(1, 1), new CurveControlPoint2D(-1, 1) });
            definition.path  = new ChiselPath(new[]
            {
                Point(new Vector3( 0, 0,  0), Vector3.zero,           new Vector3(2, 0, 2),  0),
                Point(new Vector3( 5, 0,  4), new Vector3(-2, 0, 0),  new Vector3(2, 0, 1),  40),
                Point(new Vector3(10, 0,  6), new Vector3(-1, 0, -2), new Vector3(1, 0, 2),  90),
                Point(new Vector3(14, 0,  8), new Vector3(-2, 0, 0),  new Vector3(2, 0, 0),  150),
                Point(new Vector3(18, 0, 11), new Vector3(-2, 0, -1), new Vector3(2, 0, 1),  200),
                Point(new Vector3(23, 0, 12), new Vector3(-2, 0, -1), new Vector3(2, 0, 1),  260),
                Point(new Vector3(27, 0, 15), new Vector3(-1, 0, -2), new Vector3(1, 0, 2),  300),
                Point(new Vector3(31, 0, 18), new Vector3(-2, 0, 0),  Vector3.zero,          360),
            });
            definition.path.curveSegments = 8;
            extruded.OnValidate();
            UpdateModels();
            return extruded;
        }

        T InAModel<T>() where T : ChiselGeneratorComponent
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var generator = new GameObject("Generator").AddComponent<T>();
            generator.transform.SetParent(model.transform, false);
            return generator;
        }

        // A step of the path scaled to nothing at both its ends has no volume: it gets no brush, as one without a mesh is
        // logged as an error (which fails the test) each time it is built
        [TestCase("1 0 0 1",   0,  2)]
        [TestCase("1 0 0 0 1", 0,  2)]
        [TestCase("0 0 1",     0,  1)]
        [TestCase("1 0 0",     0,  1)]
        [TestCase("0 0",       0,  0)]
        [TestCase("1 0 0 1",   30, -1)]
        public void AStepOfAPathWithoutVolume_GetsNoBrush(string scales, float roll, int expected)
        {
            var extruded = InAModel<ChiselExtrudedShapeComponent>();
            var points   = System.Array.ConvertAll(scales.Split(' '), float.Parse);
            extruded.definition.path = new ChiselPath(System.Array.ConvertAll(points, scale => new ChiselPathPoint(Vector3.zero, scale)));
            for (int i = 0; i < points.Length; i++)
            {
                extruded.definition.path.segments[i].position = new Vector3(0, 2 * i, 0);
                extruded.definition.path.segments[i].roll     = roll * i;
            }
            extruded.OnValidate();
            UpdateModels();

            var brushes = BrushesOf(extruded);
            if (expected >= 0)
                Assert.That(brushes.Count, Is.EqualTo(expected), "brushes");
            else
                Assert.That(brushes, Is.Not.Empty);
            foreach (var (_, mesh) in brushes)
                Assert.That(mesh, Is.Not.Zero, "a brush without a mesh");
        }

        // the same for a shape too small to have volume wherever it is turned to
        [Test]
        public void ARevolvedShapeWithoutVolume_GetsNoBrushes()
        {
            const float kSize = 1e-4f;
            var revolved = InAModel<ChiselRevolvedShapeComponent>();
            revolved.definition.shape = new Curve2D(new[] { new CurveControlPoint2D(0, 0), new CurveControlPoint2D(kSize, 0), new CurveControlPoint2D(kSize, kSize), new CurveControlPoint2D(0, kSize) });
            revolved.OnValidate();
            UpdateModels();
            Assert.That(BrushesOf(revolved), Is.Empty);
        }

        // the generator's brushes in the order they are its children, and the mesh of each
        static List<(CSGTreeBrush brush, int mesh)> BrushesOf(ChiselGeneratorComponent generator)
        {
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(generator, brushes);
            var result = new List<(CSGTreeBrush, int)>(brushes.Count);
            foreach (var brush in brushes)
                result.Add((brush, CompactHierarchyManager.GetBrushMeshID(brush.NodeID)));
            return result;
        }

        static Dictionary<int, int> CountsOf(List<(CSGTreeBrush brush, int mesh)> brushes)
        {
            var counts = new Dictionary<int, int>();
            foreach (var (_, mesh) in brushes)
                counts[mesh] = counts.TryGetValue(mesh, out var n) ? n + 1 : 1;
            return counts;
        }

        // A generator built again keeps each brush whose mesh is the same on the node it was on, its brushes staying in
        // build order: brushes it adds, or doesn't have anymore, are put in or taken out where they are in that order, so
        // the brushes after them aren't given other meshes and built again. A point of a twisted path moved changes the
        // brushes around it, and how many there are; some at the end of the path stay the same.
        [Test]
        public void AGeneratorBuiltAgain_KeepsItsUnchangedBrushesOnTheirNodes()
        {
            var extruded = ASquareRolledAlongAFlatPath();
            var before   = BrushesOf(extruded);
            extruded.definition.path.segments[3].position += new Vector3(0.5f, 0, 0);
            extruded.OnValidate();
            UpdateModels();
            var after = BrushesOf(extruded);
            Assume.That(after.Count, Is.Not.EqualTo(before.Count), "brushes added or taken out");

            var countsBefore = CountsOf(before);
            var countsAfter  = CountsOf(after);
            var nodeOf       = new Dictionary<int, CSGTreeBrush>();
            foreach (var (brush, mesh) in before)
                nodeOf[mesh] = brush;
            var firstChanged = 0;
            while (firstChanged < after.Count && firstChanged < before.Count && after[firstChanged].mesh == before[firstChanged].mesh)
                firstChanged++;
            var unchangedAfterAChange = 0;
            for (int i = 0; i < after.Count; i++)
            {
                var (brush, mesh) = after[i];
                if (countsBefore.TryGetValue(mesh, out var n) && n == 1 && countsAfter[mesh] == 1)
                {
                    Assert.That(brush, Is.EqualTo(nodeOf[mesh]), $"brush {i}, with the same mesh as before");
                    if (i > firstChanged)
                        unchangedAfterAChange++;
                }
            }
            Assume.That(unchangedAfterAChange, Is.GreaterThan(0), "brushes with the same mesh as before after one that changed");

            // in build order: as the generator has them built afresh
            extruded.enabled = false;
            UpdateModels();
            extruded.enabled = true;
            UpdateModels();
            var built = BrushesOf(extruded);
            Assume.That(built[0].brush, Is.Not.EqualTo(after[0].brush), "built afresh");
            Assert.That(after.Count, Is.EqualTo(built.Count), "brushes");
            for (int i = 0; i < built.Count; i++)
                Assert.That(after[i].mesh, Is.EqualTo(built[i].mesh), $"mesh of brush {i}");
        }

        // A brush generated again with the same geometry but other uvs (the sides of the path after a moved point, their
        // v measured along the path) stays on its node, so only its surfaces are made again, not its CSG
        [Test]
        public void AGeneratorBuiltAgain_KeepsBrushesWithOnlyOtherUVsOnTheirNodes()
        {
            var extruded = ASquareRolledAlongAFlatPath();
            var before   = BrushesOf(extruded);
            // while the meshes are registered
            var geometryBefore = new List<int>(before.Count);
            foreach (var (_, mesh) in before) geometryBefore.Add(BrushMeshManager.GeometryHashOf(mesh));
            extruded.definition.path.segments[3].position += new Vector3(0.5f, 0, 0);
            extruded.OnValidate();
            UpdateModels();
            var after   = BrushesOf(extruded);
            var rebuilt = CompactHierarchyManager.TreeUpdate.s_LastExactCSGStats[(int)ExactCSGStat.InputBrushes];

            var geometryAfter = new List<int>(after.Count);
            foreach (var (_, mesh) in after) geometryAfter.Add(BrushMeshManager.GeometryHashOf(mesh));
            var countsBefore = new Dictionary<int, int>();
            var countsAfter  = new Dictionary<int, int>();
            var nodeOf       = new Dictionary<int, (CSGTreeBrush brush, int mesh)>();
            for (int i = 0; i < before.Count; i++)
            {
                countsBefore[geometryBefore[i]] = countsBefore.TryGetValue(geometryBefore[i], out var n) ? n + 1 : 1;
                nodeOf[geometryBefore[i]] = before[i];
            }
            foreach (var geometry in geometryAfter)
                countsAfter[geometry] = countsAfter.TryGetValue(geometry, out var n) ? n + 1 : 1;

            var onlyOtherUVs = 0;
            for (int i = 0; i < after.Count; i++)
            {
                var geometry = geometryAfter[i];
                if (geometry == 0 || !countsBefore.TryGetValue(geometry, out var n) || n != 1 || countsAfter[geometry] != 1)
                    continue;
                var was = nodeOf[geometry];
                if (was.mesh == after[i].mesh)
                    continue;
                Assert.That(after[i].brush, Is.EqualTo(was.brush), $"brush {i}, with the same geometry as before and other uvs");
                onlyOtherUVs++;
            }
            Assume.That(onlyOtherUVs, Is.GreaterThan(0), "brushes with the same geometry as before and other uvs");
            Assert.That(rebuilt, Is.LessThanOrEqualTo(after.Count - onlyOtherUVs), "brushes whose CSG was done again");
        }
    }
}
