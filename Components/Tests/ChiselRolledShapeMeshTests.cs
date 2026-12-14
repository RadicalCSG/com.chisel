using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A shape rolled along its path as it's drawn, in the mesh its model makes: one closed surface, without slivers
    [TestFixture]
    public class ChiselRolledShapeMeshTests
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

        // the second's path bends so sharply that all of it folds back over itself
        static readonly string[] kShapes    = { "a box", "a wide shape", "a wide shape that bends inside it", "free draw" };
        static readonly string[] kNotFolded = { kShapes[0], kShapes[2], kShapes[3] };

        static CurveControlPoint2D[] Points(params float[] xy)
        {
            var points = new CurveControlPoint2D[xy.Length / 2];
            for (int i = 0; i < points.Length; i++)
                points[i] = new CurveControlPoint2D(xy[i * 2], xy[i * 2 + 1]);
            return points;
        }

        static ChiselPathPoint Point(Vector3 position, Vector3 tangentIn = default, Vector3 tangentOut = default, float roll = 0)
        {
            var curved = tangentIn != Vector3.zero || tangentOut != Vector3.zero;
            return new ChiselPathPoint(position) { tangentMode = curved ? ChiselPathTangentMode.Broken : ChiselPathTangentMode.Linear, tangentIn = tangentIn, tangentOut = tangentOut, roll = roll };
        }

        // a quarter of a circle
        static ChiselPath QuarterCircle(float roll)
        {
            const float kHandle = 2 * 0.5523f;
            return new ChiselPath(new[] { Point(Vector3.zero, tangentOut: new Vector3(0, kHandle, 0)), Point(new Vector3(2, 2, 0), tangentIn: new Vector3(-kHandle, 0, 0), roll: roll) });
        }

        static void SetShape(ChiselExtrudedShapeDefinition definition, string shape)
        {
            switch (shape)
            {
                case "a box":
                    definition.shape = new Curve2D(Points(-1, -1, 1, -1, 1, 1, -1, 1));
                    definition.path  = QuarterCircle(90);
                    break;
                case "a wide shape":
                    definition.shape = new Curve2D(Points(5.125f, 1.25f, -1.625f, -5.75f, -5.125f, 1.25f, -0.125f, 5.75f, 2.125f, 3.25f));
                    definition.path  = QuarterCircle(40);
                    break;
                case "a wide shape that bends inside it":
                    definition.shape = new Curve2D(Points(5.125f, 1.25f, -1.625f, -5.75f, -5.125f, 1.25f, -0.125f, 5.75f, 2.125f, 3.25f));
                    definition.path  = new ChiselPath(new[]
                    {
                        Point(Vector3.zero),
                        Point(new Vector3(2.875f, 7.75f, 1.75f), new Vector3(-0.3125f, -2f, -0.0833333358f), new Vector3(0.3125f, 2f, 0.0833333358f), 20),
                        Point(new Vector3(1.875f, 12f, 0.5f)),
                    });
                    break;
                case "free draw":
                    definition.shape = new Curve2D(Points(5.125f, 1.25f, -1.625f, -5.75f, -5.125f, 1.25f, -0.125f, 5.75f, 3.375f, 4.75f));
                    definition.path  = new ChiselPath(new[]
                    {
                        Point(Vector3.zero),
                        Point(new Vector3(2.875f, 7.75f, 1.75f), new Vector3(1.25f, -2f, -1f), new Vector3(-1.25f, 2f, 1f), 30),
                        Point(new Vector3(1.9728f, 12.554f, 0.6955f)),
                    });
                    break;
            }
        }

        [Test]
        public void ItsMesh_IsClosed([ValueSource(nameof(kShapes))] string shape)
        {
            var found = Look(shape, out var report);
            Assert.That((found.open, found.folded), Is.EqualTo((0, 0)), $"open edges and folded triangles{report}");
        }

        [Test]
        public void ItsMesh_HasNoSlivers([ValueSource(nameof(kNotFolded))] string shape)
        {
            var found = Look(shape, out var report);
            Assert.That((found.touching, found.narrow), Is.EqualTo((0, 0)), $"edges of more than two triangles and narrow triangles{report}");
        }

        // How many edges of the shape's mesh don't have as many triangles one way round as the other, have more than two,
        // or have two that lie on each other, and how many triangles are narrow
        (int open, int touching, int folded, int narrow) Look(string shape, out string where)
        {
            const float kSliver = 1e-4f;    // how narrow a triangle may be
            var model = new GameObject("model").AddComponent<ChiselModelComponent>();
            roots.Add(model.gameObject);
            var extruded = new GameObject("extruded").AddComponent<ChiselExtrudedShapeComponent>();
            extruded.transform.SetParent(model.transform, false);
            SetShape(extruded.definition, shape);
            extruded.OnValidate();
            Update();

            var corners   = new Dictionary<Vector3, int>();
            var positions = new List<double3>();
            var triangles = new List<int3>();
            int Corner(Vector3 position)
            {
                if (!corners.TryGetValue(position, out var corner))
                {
                    corners[position] = corner = positions.Count;
                    positions.Add((float3)position);
                }
                return corner;
            }
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || !renderable.HasGeometry || (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var vertices = renderable.sharedMesh.vertices;
                var indices  = renderable.sharedMesh.triangles;
                for (int t = 0; t < indices.Length; t += 3)
                    triangles.Add(new int3(Corner(vertices[indices[t]]), Corner(vertices[indices[t + 1]]), Corner(vertices[indices[t + 2]])));
            }
            Assert.That(triangles, Is.Not.Empty, "drawn");

            var report  = new System.Text.StringBuilder();
            var normals = new double3[triangles.Count];
            var edges   = new Dictionary<(int, int), List<(int triangle, bool forward)>>();
            var narrow  = 0;
            for (int t = 0; t < triangles.Count; t++)
            {
                var triangle = triangles[t];
                var longest  = 0.0;
                for (int e = 0; e < 3; e++)
                {
                    int from = triangle[e], to = triangle[(e + 1) % 3];
                    longest = math.max(longest, math.distance(positions[from], positions[to]));
                    var edge = (math.min(from, to), math.max(from, to));
                    if (!edges.TryGetValue(edge, out var of))
                        edges[edge] = of = new List<(int, bool)>();
                    of.Add((t, from < to));
                }
                var cross = math.cross(positions[triangle.y] - positions[triangle.x], positions[triangle.z] - positions[triangle.x]);
                normals[t] = math.normalizesafe(cross);
                if (math.length(cross) / math.max(longest, 1e-12) < kSliver && narrow++ < 5)
                    report.Append($"\n  narrow: {positions[triangle.x]} {positions[triangle.y]} {positions[triangle.z]}");
            }
            int open = 0, touching = 0, folded = 0;
            foreach (var (edge, of) in edges)
            {
                var forward = 0;
                foreach (var use in of)
                    forward += use.forward ? 1 : -1;
                if (forward != 0 && open++ < 5)
                    report.Append($"\n  open: {positions[edge.Item1]} to {positions[edge.Item2]}, {of.Count} triangles");
                if (of.Count > 2 && touching++ < 5)
                    report.Append($"\n  touching: {positions[edge.Item1]} to {positions[edge.Item2]}, {of.Count} triangles");
                if (of.Count == 2 && math.dot(normals[of[0].triangle], normals[of[1].triangle]) < -0.99999 && folded++ < 5)
                    report.Append($"\n  folded: {positions[edge.Item1]} to {positions[edge.Item2]}");
            }
            where = $", of {triangles.Count} triangles:{report}";
            return (open, touching, folded, narrow);
        }
    }
}
