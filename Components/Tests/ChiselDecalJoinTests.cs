using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A transparent decal is lifted off every surface it is drawn on: where two of them turn away from each other, its
    // pieces go on until they meet
    [TestFixture]
    public class ChiselDecalJoinTests
    {
        const float  kOffset    = 0.01f;
        const double kTolerance = 1e-4;

        readonly List<Object> created = new();
        Material decalMaterial;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            decalMaterial = new Material(Shader.Find("Standard")) { name = "DecalJoinTestMaterial" };
            created.Add(decalMaterial);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
            {
                if (item)
                    Object.DestroyImmediate(item);
            }
            created.Clear();
            Update();
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselModelComponent Model()
        {
            var root = new GameObject("decal join test");
            created.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, float3 min, float3 max, CSGOperationType operation = CSGOperationType.Additive)
        {
            var go = new GameObject("Box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            // Max far out first, so setting Min never has to move it
            box.Max = new float3(1e4f);
            box.Min = min;
            box.Max = max;
            box.Operation = operation;
            return box;
        }

        ChiselDecalComponent Decal(ChiselModelComponent model, Vector3 position, Vector3 direction, Vector3 size, float maxAngle = 180)
        {
            var go = new GameObject("Decal");
            go.transform.SetParent(model.transform, false);
            go.transform.SetPositionAndRotation(position, Quaternion.LookRotation(direction, math.abs(direction.normalized.y) > 0.9f ? Vector3.forward : Vector3.up));
            var decal = go.AddComponent<ChiselDecalComponent>();
            decal.Material      = decalMaterial;
            decal.Transparent   = true;
            decal.SurfaceOffset = kOffset;
            decal.Size          = size;
            var settings = decal.Settings;
            settings.maxAngle = maxAngle;
            decal.Settings = settings;
            Update();
            return decal;
        }

        struct Triangle
        {
            public float3 a, b, c, normal;
            public double area;
        }

        List<Triangle> Triangles(ChiselModelComponent model)
        {
            var found = new List<Triangle>();
            foreach (var r in model.generated.renderables)
            {
                if (r == null || !r.Valid || r.sharedMesh == null || r.sharedMesh.vertexCount == 0 || (r.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var vertices = r.sharedMesh.vertices;
                for (int s = 0; s < r.sharedMesh.subMeshCount; s++)
                {
                    if (r.renderMaterials == null || s >= r.renderMaterials.Length || r.renderMaterials[s] != decalMaterial)
                        continue;
                    var triangles = r.sharedMesh.GetTriangles(s);
                    for (int t = 0; t < triangles.Length; t += 3)
                    {
                        Vector3 a = vertices[triangles[t]], b = vertices[triangles[t + 1]], c = vertices[triangles[t + 2]];
                        var cross = Vector3.Cross(b - a, c - a);
                        found.Add(new Triangle { a = a, b = b, c = c, normal = cross.normalized, area = cross.magnitude * 0.5 });
                    }
                }
            }
            return found;
        }

        static double AreaFacing(List<Triangle> triangles, float3 normal)
        {
            var area = 0.0;
            foreach (var t in triangles)
            {
                if (math.dot(t.normal, normal) > 0.999f)
                    area += t.area;
            }
            return area;
        }

        // The middles of the sides only one triangle has, that don't lie along another surface's. What is on two surfaces
        // is cut at other points along their edge.
        static List<float3> OpenSides(List<Triangle> triangles)
        {
            static int3 Key(float3 p) => (int3)math.round(p * 5000);
            var sides = new Dictionary<(int3, int3), (float3 a, float3 b, float3 normal)>();
            foreach (var t in triangles)
            {
                sides[(Key(t.a), Key(t.b))] = (t.a, t.b, t.normal);
                sides[(Key(t.b), Key(t.c))] = (t.b, t.c, t.normal);
                sides[(Key(t.c), Key(t.a))] = (t.c, t.a, t.normal);
            }
            var alone = new List<(float3 a, float3 b, float3 normal)>();
            foreach (var ((a, b), side) in sides)
            {
                if (!a.Equals(b) && !sides.ContainsKey((b, a)))
                    alone.Add(side);
            }
            var open = new List<float3>();
            foreach (var side in alone)
            {
                var middle = (side.a + side.b) * 0.5f;
                var met    = false;
                foreach (var other in alone)
                {
                    if (math.dot(other.normal, side.normal) > 0.999f)
                        continue;
                    var along = other.b - other.a;
                    var t     = math.saturate(math.dot(middle - other.a, along) / math.lengthsq(along));
                    met |= math.distance(middle, other.a + along * t) < 1e-4f;
                }
                if (!met)
                    open.Add(middle);
            }
            return open;
        }

        static bool HasCorner(List<Triangle> triangles, float3 normal, float3 point)
        {
            foreach (var t in triangles)
            {
                if (math.dot(t.normal, normal) > 0.999f &&
                    (math.distance(t.a, point) < 1e-4f || math.distance(t.b, point) < 1e-4f || math.distance(t.c, point) < 1e-4f))
                    return true;
            }
            return false;
        }

        static void Move(ChiselBoxComponent box, Vector3 position)
        {
            box.transform.localPosition = position;
            ChiselNodeHierarchyManager.NotifyTransformationChanged(new HashSet<ChiselNodeComponent> { box });
            Update();
        }

        static void SetDrawn(ChiselBoxComponent box, bool drawn)
        {
            foreach (var surface in box.surfaceArray.surfaces)
                surface.excluded = !drawn;
            box.OnValidate();
            Update();
        }

        static readonly float3 kRight = new(1, 0, 0), kUp = new(0, 1, 0), kForward = new(0, 0, 1);

        [Test]
        public void OverABoxsCorner_ItsPiecesMeet()
        {
            var model = Model();
            Box(model, new float3(-1), new float3(1));
            Decal(model, Vector3.one, -Vector3.one, new Vector3(0.5f, 0.5f, 2));
            var triangles = Triangles(model);
            foreach (var normal in new[] { kRight, kUp, kForward })
                Assert.That(HasCorner(triangles, normal, new float3(1 + kOffset)), Is.True, $"the piece facing {normal} reaches the corner");
            foreach (var middle in OpenSides(triangles))
                Assert.That(math.csum(math.select(int3.zero, 1, middle > 1 - 1e-3f)), Is.LessThan(2), $"open on an edge of the box, at {middle}");
        }

        // The rim of a hole: the wall is one brush's, the hole's sides are the other's
        [Test]
        public void OverTheRimOfAHole_ItsPiecesMeet()
        {
            var model = Model();
            Box(model, new float3(-2, -2, -1), new float3(2, 2, 0));
            Box(model, new float3(-1, -1, -2), new float3(1, 1, 1), CSGOperationType.Subtractive);
            // on the hole's right side, its corner inside the decal
            Decal(model, new Vector3(1, 1, 0), new Vector3(1, 0.5f, -1), new Vector3(1, 1, 2));
            var triangles = Triangles(model);
            Assert.That(AreaFacing(triangles, kForward), Is.GreaterThan(0.1), "on the wall");
            Assert.That(AreaFacing(triangles, -kRight),  Is.GreaterThan(0.01), "in the hole");
            foreach (var middle in OpenSides(triangles))
            {
                var onRim = math.abs(middle.z) < kOffset * 2 &&
                            ((math.abs(middle.x - 1) < kOffset * 2 && middle.y < 1 - kOffset * 2) || (math.abs(middle.y - 1) < kOffset * 2 && middle.x < 1 - kOffset * 2));
                Assert.That(onRim, Is.False, $"open on the rim, at {middle}");
            }
            Assert.That(HasCorner(triangles, kForward, new float3(1 - kOffset, 1 - kOffset, kOffset)), Is.True, "the wall's piece reaches the hole's corner");
        }

        // The sides of the boxes are in each other, nothing of them is drawn
        [Test]
        public void OverTheSeamOfTwoFloors_ItStaysAsItIs()
        {
            var model = Model();
            Box(model, new float3(-2, -1, -2), new float3(0, 0, 2));
            Box(model, new float3( 0, -1, -2), new float3(2, 0, 2));
            Decal(model, Vector3.zero, Vector3.down, new Vector3(1, 1, 1));
            var triangles = Triangles(model);
            Assert.That(AreaFacing(triangles, kUp), Is.EqualTo(1.0).Within(kTolerance));
            foreach (var t in triangles)
                Assert.That(math.max(math.cmax(math.abs(t.a.xz)), math.max(math.cmax(math.abs(t.b.xz)), math.cmax(math.abs(t.c.xz)))), Is.LessThanOrEqualTo(0.5f + 1e-4f));
            Assert.That(HasCorner(triangles, kUp, new float3(0, kOffset, 0.5f)), Is.True, "the seam's corners are still on the seam");
        }

        [Test]
        public void WhereAWallStandsOnAFloor_ItStaysAsItIs()
        {
            var model = Model();
            Box(model, new float3(-2, -1, -2), new float3(2, 0, 2));
            Box(model, new float3(-2,  0, -2), new float3(2, 2, 0));
            Decal(model, Vector3.zero, new Vector3(0, -1, -1), new Vector3(1, 1, 2));
            var triangles = Triangles(model);
            var each = 0.5 * math.sqrt(2.0);
            Assert.That(AreaFacing(triangles, kUp),      Is.EqualTo(each).Within(kTolerance), "on the floor");
            Assert.That(AreaFacing(triangles, kForward), Is.EqualTo(each).Within(kTolerance), "on the wall");
        }

        // Drawn on the top alone, it ends where the top does
        [Test]
        public void OverAnEdge_OfASideItIsntDrawnOn_ItStaysAsItIs()
        {
            var model = Model();
            Box(model, new float3(-1), new float3(1));
            Decal(model, new Vector3(1, 1, 0), Vector3.down, new Vector3(1, 1, 1), maxAngle: 45);
            var triangles = Triangles(model);
            Assert.That(AreaFacing(triangles, kUp),    Is.EqualTo(0.5).Within(kTolerance));
            Assert.That(AreaFacing(triangles, kRight), Is.EqualTo(0.0).Within(kTolerance));
        }

        // It shines past the edge from the side's end: its border goes through the edge, and the side is outside it
        [Test]
        public void EndingAtAnEdge_ItStaysAsItIs()
        {
            var model = Model();
            Box(model, new float3(-1), new float3(1));
            var across = new Vector3(-1, 1, 0).normalized;
            Decal(model, new Vector3(1, 1, 0) + across * 0.25f, new Vector3(-1, -1, 0), new Vector3(1, 0.5f, 2));
            var triangles = Triangles(model);
            Assert.That(AreaFacing(triangles, kRight), Is.EqualTo(0.0).Within(kTolerance));
            Assert.That(AreaFacing(triangles, kUp),    Is.EqualTo(0.5 * math.sqrt(2.0)).Within(kTolerance));
        }

        // A room in what is solid everywhere else, with a block in it
        [Test]
        public void OverABlocksCorner_InTheSubtractiveWorkflow_ItsPiecesMeet()
        {
            var model = Model();
            model.renderSettings.subtractiveWorkflow = true;
            model.SyncModelSettingsStore();
            Box(model, new float3(-4), new float3(4));
            Box(model, new float3(-1), new float3(1), CSGOperationType.Subtractive);
            Decal(model, Vector3.one, -Vector3.one, new Vector3(0.5f, 0.5f, 2));
            var triangles = Triangles(model);
            foreach (var normal in new[] { kRight, kUp, kForward })
                Assert.That(HasCorner(triangles, normal, new float3(1 + kOffset)), Is.True, $"the piece facing {normal} reaches the corner");
        }

        // The brushes round a brush that isn't changed itself are not all made again
        [Test]
        public void WhenTheBrushBesideItIsMovedAway_OrBack_ItFollows()
        {
            var model = Model();
            Box(model, new float3(-2, -2, -1), new float3(2, 2, 0));
            var hole = Box(model, new float3(-1, -1, -2), new float3(1, 1, 1), CSGOperationType.Subtractive);
            Decal(model, new Vector3(1, 0, 0), new Vector3(1, 0, -1), new Vector3(1, 1, 2));
            var rim = new float3(1 - kOffset, 0.5f, kOffset);
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.True, "beside the hole");
            Move(hole, new Vector3(0, 10, 0));
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.False, "without it");
            Move(hole, Vector3.zero);
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.True, "beside it again");
        }

        // Only the hole's surfaces change, not its shape
        [Test]
        public void WhenTheSurfaceBesideItIsNoLongerDrawn_ItEndsAtTheEdge()
        {
            var model = Model();
            Box(model, new float3(-2, -2, -1), new float3(2, 2, 0));
            var hole = Box(model, new float3(-1, -1, -2), new float3(1, 1, 1), CSGOperationType.Subtractive);
            Decal(model, new Vector3(1, 0, 0), new Vector3(1, 0, -1), new Vector3(1, 1, 2));
            var rim = new float3(1 - kOffset, 0.5f, kOffset);
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.True, "beside the hole");
            SetDrawn(hole, false);
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.False, "beside a hole that isn't drawn");
            Assert.That(HasCorner(Triangles(model), kForward, new float3(1, 0.5f, kOffset)), Is.True, "up to the edge");
            SetDrawn(hole, true);
            Assert.That(HasCorner(Triangles(model), kForward, rim), Is.True, "drawn again");
        }
    }
}
