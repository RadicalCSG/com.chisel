using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Collections;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // What a generator builds from a 2D shape of several outlines is closed, and as big as what they fill together
    [TestFixture]
    public class ChiselShapeBuildTests
    {
        GameObject root;
        (UnityEngine.SceneManagement.Scene scene, bool wasDirty) remembered;

        [SetUp]
        public void SetUp()
        {
            remembered = SceneLeftClean.Remember();
            root = new GameObject("model", typeof(ChiselModelComponent));
        }

        [TearDown]
        public void TearDown()
        {
            if (root) Object.DestroyImmediate(root);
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

        static CurveControlPoint2D[] Points(params float[] xy)
        {
            var points = new CurveControlPoint2D[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CurveControlPoint2D(xy[i * 2], xy[i * 2 + 1]);
            return points;
        }

        ChiselExtrudedShapeComponent Extruded(Curve2D shape)
        {
            var generator = new GameObject("shape").AddComponent<ChiselExtrudedShapeComponent>();
            generator.transform.SetParent(root.transform, false);
            generator.Shape = shape;
            return generator;
        }

        // the volume inside the mesh drawn, and the length along the path, which is upwards
        double Volume(out float height)
        {
            Update();
            var bounds = new Bounds();
            var volume = 0.0;
            var any    = false;
            foreach (var renderable in root.GetComponent<ChiselModelComponent>().generated.renderables)
            {
                if (!IsDrawn(renderable))
                    continue;
                var mesh     = renderable.sharedMesh;
                var vertices = mesh.vertices;
                var indices  = mesh.triangles;
                for (int i = 0; i < indices.Length; i += 3)
                    volume += Vector3.Dot(vertices[indices[i]], Vector3.Cross(vertices[indices[i + 1]], vertices[indices[i + 2]])) / 6.0;
                if (any) bounds.Encapsulate(mesh.bounds);
                else     bounds = mesh.bounds;
                any = true;
            }
            height = Mathf.Min(bounds.size.x, Mathf.Min(bounds.size.y, bounds.size.z));
            return System.Math.Abs(volume);
        }

        static double Area(List<Vector2> points)
        {
            var area = 0.0;
            for (int i = 0; i < points.Count; i++)
            {
                Vector2 a = points[i], b = points[(i + 1) % points.Count];
                area += ((double)a.x * b.y - (double)b.x * a.y) * 0.5;
            }
            return area;
        }

        static List<Vector2> CounterClockwise(CurveControlPoint2D[] outline)
        {
            var points = new List<Vector2>(System.Array.ConvertAll(outline, point => point.position));
            if (Area(points) < 0)
                points.Reverse();
            return points;
        }

        // the area of two convex outlines' overlap, clipping one by the other's sides
        static double Overlap(CurveControlPoint2D[] one, CurveControlPoint2D[] two)
        {
            var clipped = CounterClockwise(one);
            var by      = CounterClockwise(two);
            for (int s = 0; s < by.Count; s++)
            {
                Vector2 a = by[s], along = by[(s + 1) % by.Count] - a;
                var left = new List<Vector2>();
                for (int i = 0; i < clipped.Count; i++)
                {
                    Vector2 p = clipped[i], q = clipped[(i + 1) % clipped.Count];
                    float dp = along.x * (p.y - a.y) - along.y * (p.x - a.x), dq = along.x * (q.y - a.y) - along.y * (q.x - a.x);
                    if (dp >= 0) left.Add(p);
                    if (dp > 0 != dq > 0 && dp != dq && dp != 0 && dq != 0) left.Add(Vector2.Lerp(p, q, dp / (dp - dq)));
                }
                clipped = left;
            }
            return clipped.Count < 3 ? 0 : Area(clipped);
        }

        // two outlines whose sides cross where no float is exactly
        static readonly CurveControlPoint2D[] kBig   = Points(0, 5, 6, 3, 7.5f, -3, 0, -5, -3, 2);
        static CurveControlPoint2D[]          Wedge(float x, float y) => Points(-11, 1, -12, -2, -10, -6, x, y);

        static IEnumerable<TestCaseData> Crossing()
        {
            foreach (var operation in new[] { ShapeOperation.Additive, ShapeOperation.Subtractive })
                for (int x = -2; x <= 4; x += 2)
                    for (int y = -3; y <= 2; y++)
                        yield return new TestCaseData(operation, (float)x, (float)y);
        }

        [TestCaseSource(nameof(Crossing))]
        public void OutlinesThatCross_AreBuilt(ShapeOperation operation, float x, float y)
        {
            var wedge = Wedge(x, y);
            Extruded(new Curve2D(kBig).WithOutline(wedge, operation));
            double big = Area(CounterClockwise(kBig)), both = Overlap(kBig, wedge);
            var filled = operation == ShapeOperation.Additive ? big + Area(CounterClockwise(wedge)) - both : big - both;

            var volume = Volume(out var height);
            Assert.That(height, Is.GreaterThan(0), "nothing is built");
            Assert.That(volume / height, Is.EqualTo(filled).Within(filled * 1e-4));
        }
        // too thin for a brush: the others are still built
        [Test]
        public void AnOutlineWithoutVolume_DoesntTakeTheOthersWithIt()
        {
            Extruded(new Curve2D(Points(0, 5, 4, 5, 4, 8, 0, 8)).WithOutline(Points(0, 0, 4, 0, 2, 1e-7f), ShapeOperation.Additive));
            var volume = Volume(out var height);
            Assert.That(height, Is.GreaterThan(0), "nothing is built");
            Assert.That(volume / height, Is.EqualTo(12).Within(1e-3));
        }

        public enum Along { Straight, Bend, Round }

        // outlines at random, crossing themselves and each other
        [Test]
        public void RandomOutlines_AreBuiltClosed([Values] Along along)
        {
            var random = new Unity.Mathematics.Random(0x5EED0003u);
            for (int run = 0; run < kRuns; run++)
            {
                var shape = new Curve2D(RandomOutline(ref random));
                for (int o = random.NextInt(1, 4); o > 0; o--)
                    shape = shape.WithOutline(RandomOutline(ref random), random.NextInt(3) > 0 ? ShapeOperation.Subtractive : ShapeOperation.Additive);
                var area = FilledArea(shape);
                if (area < 1)
                    continue;

                ChiselGeneratorComponent generator;
                if (along == Along.Round)
                {
                    var revolved = new GameObject("shape").AddComponent<ChiselRevolvedShapeComponent>();
                    revolved.transform.SetParent(root.transform, false);
                    revolved.Shape = shape;
                    generator = revolved;
                } else
                {
                    var extruded = Extruded(shape);
                    if (along == Along.Bend)
                        extruded.Path = new ChiselPath(new[] { new ChiselPathPoint(Vector3.zero), new ChiselPathPoint(new Vector3(0, 4, 0)), new ChiselPathPoint(new Vector3(0, 8, 3)) });
                    generator = extruded;
                }
                var volume = Volume(out var height);
                Assert.That(height, Is.GreaterThan(0), $"run {run}: nothing is built");
                Assert.That(OpenEdges(), Is.Zero, $"run {run}: gaps");
                if (along == Along.Straight)
                    Assert.That(volume / height, Is.EqualTo(area).Within(1.5 + area * 0.03), $"run {run}");
                Object.DestroyImmediate(generator.gameObject);
            }
        }

        // mirror images, which touch or cross the outline they are of where that is on or over the line between them, are
        // built as outlines of their own are
        [Test]
        public void SymmetricOutlines_AreBuiltClosed_AsTheirMirrorImagesMadeOutlinesAre([Values] ShapeSymmetry symmetry, [Values] bool revolved)
        {
            var random = new Unity.Mathematics.Random(0x5EED0004u);
            for (int run = 0; run < kRuns / 2; run++)
            {
                var shape = new Curve2D(RandomOutline(ref random)).WithSymmetry(0, symmetry).WithOutline(RandomOutline(ref random), ShapeOperation.Subtractive, symmetry);
                double Built(Curve2D built)
                {
                    ChiselGeneratorComponent generator;
                    if (revolved)
                    {
                        var component = new GameObject("shape").AddComponent<ChiselRevolvedShapeComponent>();
                        component.transform.SetParent(root.transform, false);
                        component.Shape = built;
                        generator = component;
                    } else
                        generator = Extruded(built);
                    var volume = Volume(out _);
                    Assert.That(OpenEdges(), Is.Zero, $"run {run}: gaps");
                    Object.DestroyImmediate(generator.gameObject);
                    return volume;
                }
                var volume  = Built(shape);
                var applied = symmetry == ShapeSymmetry.None ? shape : shape.WithSymmetryApplied(new[] { 0, 1 });
                Assert.That(volume, Is.EqualTo(Built(applied)).Within(0.1).Percent.Or.EqualTo(0).Within(1e-3), $"run {run}");
            }
        }

        // Half an arch up to the axis and its mirror image are one arch
        [Test]
        public void AHalfAndItsMirrorImage_MakeAWhole()
        {
            var half = Points(0, 0, 3, 0, 3, 4, 0, 5);
            half[2].constraint1 = half[2].constraint2 = ControlPointConstraint.Rounded;
            half[2].radius      = 1;
            half[1].smoothSide  = half[2].smoothSide = true;
            var mirrored = Extruded(new Curve2D(half).WithSymmetry(0, ShapeSymmetry.Horizontal));
            var whole = Volume(out var height);
            Assert.That(OpenEdges(), Is.Zero);
            Object.DestroyImmediate(mirrored.gameObject);
            Extruded(new Curve2D(half));
            Assert.That(whole / height, Is.EqualTo(2 * Volume(out height) / height).Within(1e-3));
        }

        const int kRuns = 20;

        // what a shape of outlines with straight sides between 0 and 16, -8 and 8 fills, counted on a grid
        static double FilledArea(Curve2D shape)
        {
            var loops = new List<(List<Vector2> points, bool additive)>();
            using var outline = new NativeList<SegmentVertex>(Allocator.Temp);
            using var corners = new NativeList<SegmentVertex>(Allocator.Temp);
            using var ends    = new NativeList<int>(Allocator.Temp);
            for (int o = 0; o < shape.OutlineCount; o++)
            {
                outline.Clear();
                corners.Clear();
                ends.Clear();
                for (int p = shape.OutlineStart(o); p < shape.OutlineEnd(o); p++)
                    outline.Add(new SegmentVertex { position = shape.controlPoints[p].position });
                ChiselCurve2DBlob.SplitAtCrossings(outline, corners, ends);
                for (int l = 0, start = 0; l < ends.Length; start = ends[l], l++)
                {
                    var points = new List<Vector2>();
                    for (int c = start; c < ends[l]; c++)
                        points.Add(corners[c].position);
                    loops.Add((points, shape.GetOperation(o) == ShapeOperation.Additive));
                }
            }
            const float kStep = 0.2f;
            var filled = 0;
            for (float x = kStep / 2; x < 16; x += kStep)
            {
                for (float y = kStep / 2 - 8; y < 8; y += kStep)
                {
                    var last = loops.FindLastIndex(loop => GoesRound(loop.points, new Vector2(x, y)));
                    filled += last >= 0 && loops[last].additive ? 1 : 0;
                }
            }
            return filled * kStep * kStep;
        }

        static bool GoesRound(List<Vector2> loop, Vector2 at)
        {
            var winding = 0;
            for (int i = 0, previous = loop.Count - 1; i < loop.Count; previous = i++)
            {
                Vector2 a = loop[previous], b = loop[i];
                if (a.y > at.y != b.y > at.y && at.x < a.x + (b.x - a.x) * ((at.y - a.y) / (b.y - a.y)))
                    winding += b.y > a.y ? 1 : -1;
            }
            return winding != 0;
        }

        static CurveControlPoint2D[] RandomOutline(ref Unity.Mathematics.Random random)
        {
            var points = new CurveControlPoint2D[random.NextInt(3, 7)];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CurveControlPoint2D(random.NextInt(0, 17), random.NextInt(-8, 9));
            return points;
        }

        // how many edges of what is drawn have a triangle on one side of them only
        int OpenEdges()
        {
            var corners = new List<float3>();
            var indices = new List<int>();
            foreach (var renderable in root.GetComponent<ChiselModelComponent>().generated.renderables)
            {
                if (!IsDrawn(renderable))
                    continue;
                var first = corners.Count;
                foreach (var corner in renderable.sharedMesh.vertices)
                    corners.Add(corner);
                foreach (var index in renderable.sharedMesh.triangles)
                    indices.Add(first + index);
            }
            using var cornerArray = new NativeArray<float3>(corners.ToArray(), Allocator.Temp);
            using var indexArray  = new NativeArray<int>(indices.ToArray(), Allocator.Temp);
            return MeshManifoldValidation.Classify(cornerArray, indexArray).boundaryEdgeCount;
        }

        static bool IsDrawn(ChiselRenderObjects renderable) =>
            renderable != null && renderable.Valid && renderable.HasGeometry && (renderable.query & SurfaceDestinationFlags.Renderable) != 0;
    }
}
