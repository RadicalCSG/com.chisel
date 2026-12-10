using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // The normals Chisel draws with: flat, smoothed by the model's smoothing angle, or by the surfaces' smoothing groups
    [TestFixture]
    public class ChiselNormalSmoothingTests
    {
        const float kEpsilon = 1e-4f;

        readonly List<GameObject> roots = new();

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
            {
                if (root)
                    Object.DestroyImmediate(root);
            }
            roots.Clear();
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

        ChiselModelComponent Model(float smoothingAngle = 0)
        {
            var root = new GameObject("smoothing test");
            roots.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            if (smoothingAngle > 0)
                Smooth(model, smoothingAngle);
            return model;
        }

        static void Smooth(ChiselModelComponent model, float angle)
        {
            model.renderSettings.normalSmoothing      = angle > 0;
            model.renderSettings.normalSmoothingAngle = angle;
            model.SyncModelSettingsStore();
            Update();
        }

        static T Add<T>(ChiselModelComponent model, string name) where T : ChiselNodeComponent
        {
            var go = new GameObject(name);
            go.transform.SetParent(model.transform, false);
            return go.AddComponent<T>();
        }

        // Smoothed by its surfaces' smoothing groups, as a new cylinder is; unsmoothed leaves the smoothing to the model's
        // angle
        static ChiselCylinderComponent Cylinder(ChiselModelComponent model, int sides = 16, Smoothing? smoothing = null)
        {
            var cylinder = Add<ChiselCylinderComponent>(model, "cylinder");
            cylinder.Sides = sides;
            if (smoothing.HasValue)
                cylinder.Smoothing = smoothing.Value;
            cylinder.Diameter = 2;
            cylinder.Height = 2;
            Update();
            return cylinder;
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, float3 min, float3 max)
        {
            var box = Add<ChiselBoxComponent>(model, "box");
            if (math.any(min > box.Max)) { box.Max = max; box.Min = min; }
            else                         { box.Min = min; box.Max = max; }
            Update();
            return box;
        }

        struct Vertex
        {
            public float3 position, normal;
            public float4 tangent;
        }

        // Every drawn vertex of the model, in the model's space
        static List<Vertex> Vertices(ChiselModelComponent model)
        {
            var vertices = new List<Vertex>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || renderable.sharedMesh == null)
                    continue;
                var mesh = renderable.sharedMesh;
                var positions = mesh.vertices; var normals = mesh.normals; var tangents = mesh.tangents;
                for (int i = 0; i < positions.Length; i++)
                    vertices.Add(new Vertex { position = positions[i], normal = normals[i], tangent = i < tangents.Length ? (float4)tangents[i] : float4.zero });
            }
            Assert.That(vertices, Is.Not.Empty, "the model draws nothing");
            return vertices;
        }

        static bool Same(float3 a, float3 b) => math.all(math.abs(a - b) < kEpsilon);

        // The cylinder's sides: what isn't facing up or down
        static bool OnTheSides(Vertex vertex) => math.abs(vertex.normal.y) < 1 - kEpsilon;

        // Where the sides meet: the vertices of the sides at one place, and whether they share their normal
        static int SeamsOnTheSides(List<Vertex> vertices)
        {
            var seams = 0;
            for (int i = 0; i < vertices.Count; i++)
            {
                if (!OnTheSides(vertices[i]))
                    continue;
                for (int j = i + 1; j < vertices.Count; j++)
                {
                    if (OnTheSides(vertices[j]) && Same(vertices[i].position, vertices[j].position) && !Same(vertices[i].normal, vertices[j].normal))
                        seams++;
                }
            }
            return seams;
        }

        [Test]
        public void WithoutSmoothing_EveryNormalIsItsFaces()
        {
            var model = Model();
            Box(model, new float3(-1, 0, -1), new float3(1, 2, 1));
            foreach (var vertex in Vertices(model))
                Assert.That(math.cmax(math.abs(vertex.normal)), Is.EqualTo(1).Within(kEpsilon), $"a box's normal along an axis: {vertex.normal}");
        }

        // 16 sides turn 22.5 degrees from one to the next; the caps are at 90 degrees from them
        [Test]
        public void ASmoothedCylinder_HasNoSeamsBetweenItsSides_AndHardEdgesAtItsCaps()
        {
            var model = Model(30);
            Cylinder(model, smoothing: Smoothing.Unsmoothed);
            var vertices = Vertices(model);
            Assert.That(SeamsOnTheSides(vertices), Is.Zero, "the sides meet with different normals");
            foreach (var vertex in vertices)
            {
                if (OnTheSides(vertex))
                {
                    // round: straight out from the axis
                    var outwards = math.normalize(new float3(vertex.position.x, 0, vertex.position.z));
                    Assert.That(math.dot(vertex.normal, outwards), Is.EqualTo(1).Within(1e-3f), $"a side's normal at {vertex.position}: {vertex.normal}");
                } else
                    Assert.That(math.abs(vertex.normal.y), Is.EqualTo(1).Within(kEpsilon), $"a cap's normal at {vertex.position}: {vertex.normal}");
            }
        }

        [Test]
        public void TheSmoothingAngle_KeepsSharperEdgesHard()
        {
            var model = Model(20);
            Cylinder(model, smoothing: Smoothing.Unsmoothed);
            Assert.That(SeamsOnTheSides(Vertices(model)), Is.GreaterThan(0), "22.5 degrees is sharper than 20, so the sides keep their edges");
        }

        [Test]
        public void TheSmoothingAngle_SmoothsSofterEdges()
        {
            var model = Model(25);
            Cylinder(model, smoothing: Smoothing.Unsmoothed);
            Assert.That(SeamsOnTheSides(Vertices(model)), Is.Zero, "22.5 degrees is softer than 25, so the sides are smoothed");
        }

        // The places where a vertex is drawn with different normals, and the first one
        static int Seams(List<Vertex> vertices, out string first)
        {
            var seams = 0; first = "";
            for (int i = 0; i < vertices.Count; i++)
            {
                for (int j = i + 1; j < vertices.Count; j++)
                {
                    if (!Same(vertices[i].position, vertices[j].position) || Same(vertices[i].normal, vertices[j].normal))
                        continue;
                    if (seams++ == 0)
                        first = $"at {vertices[i].position}: {vertices[i].normal} and {vertices[j].normal}";
                }
            }
            return seams;
        }

        static void AssertNoSeams(List<Vertex> vertices)
        {
            Assert.That(Seams(vertices, out var first), Is.Zero, $"seams, the first {first}");
        }

        // as it is new, or smoothed or not
        static T Shape<T>(ChiselModelComponent model, Smoothing? smoothing = null) where T : ChiselNodeComponent
        {
            var shape = Add<T>(model, typeof(T).Name);
            Update();
            if (smoothing.HasValue)
            {
                switch (shape)
                {
                    case ChiselSphereComponent sphere:   sphere.Smoothing = smoothing.Value; break;
                    case ChiselCapsuleComponent capsule: capsule.Smoothing = smoothing.Value; break;
                    case ChiselTorusComponent torus:     torus.Smoothing = smoothing.Value; break;
                }
                Update();
            }
            return shape;
        }

        // A new sphere, capsule and torus start smoothed by their surfaces' smoothing groups, as a cylinder does: smooth
        // without the model's smoothing, the torus across all of its brushes
        [Test] public void ASphere_StartsSmoothed()  { var model = Model(); Shape<ChiselSphereComponent>(model);  AssertNoSeams(Vertices(model)); }
        [Test] public void ACapsule_StartsSmoothed() { var model = Model(); Shape<ChiselCapsuleComponent>(model); AssertNoSeams(Vertices(model)); }
        [Test] public void ATorus_StartsSmoothed()   { var model = Model(); Shape<ChiselTorusComponent>(model);   AssertNoSeams(Vertices(model)); }

        // A torus with a surface for each face, smoothed one way and not the other, has seams only the other way: where its
        // pieces meet round the ring the normals differ along the ring, where its sides meet round the tube across it
        [TestCase(true,  8)]
        [TestCase(true,  7)]
        [TestCase(false, 8)]
        [TestCase(false, 7)]
        public void ATorusSmoothedOneWay_HasSeamsOnlyTheOtherWay(bool roundTheTube, int pieces)
        {
            var model = Model();
            var torus = Shape<ChiselTorusComponent>(model);
            Assert.That(torus.definition.settings.InnerDiameter, Is.Zero, "it has no hole, so its pieces meet on its axis");
            torus.HorizontalSegments = pieces;
            torus.MaterialLayout     = TorusMaterialLayout.PerFace;
            Update();
            Assert.That(torus.Smoothing, Is.EqualTo(Smoothing.Smoothed), "its new surfaces start smoothed");
            AssertNoSeams(Vertices(model));

            torus.RoundTheRingSmoothing = roundTheTube ? Smoothing.Unsmoothed : Smoothing.Smoothed;
            torus.RoundTheTubeSmoothing = roundTheTube ? Smoothing.Smoothed   : Smoothing.Unsmoothed;
            Update();
            Assert.That(torus.RoundTheRingSmoothing, Is.EqualTo(roundTheTube ? Smoothing.Unsmoothed : Smoothing.Smoothed));
            Assert.That(torus.RoundTheTubeSmoothing, Is.EqualTo(roundTheTube ? Smoothing.Smoothed   : Smoothing.Unsmoothed));
            Assert.That(torus.Smoothing,             Is.EqualTo(Smoothing.Mixed));

            var vertices = Vertices(model);
            var seams    = 0;
            for (int i = 0; i < vertices.Count; i++)
            {
                for (int j = i + 1; j < vertices.Count; j++)
                {
                    if (!Same(vertices[i].position, vertices[j].position) || Same(vertices[i].normal, vertices[j].normal))
                        continue;
                    seams++;
                    // on its axis, where the pieces meet when it has no hole, round the ring has no direction
                    if (math.length(vertices[i].position.xz) < kEpsilon)
                        continue;
                    var aroundTheRing = math.normalize(math.cross(new float3(0, 1, 0), vertices[i].position));
                    var along         = math.abs(math.dot(math.normalize(vertices[i].normal - vertices[j].normal), aroundTheRing));
                    if (roundTheTube) Assert.That(along, Is.EqualTo(1).Within(1e-3f), $"a seam across the ring at {vertices[i].position}");
                    else              Assert.That(along, Is.EqualTo(0).Within(1e-3f), $"a seam across the tube at {vertices[i].position}");
                }
            }
            Assert.That(seams, Is.GreaterThan(0), "the faces aren't smoothed the other way");

            // without a hole, all its pieces meet on its axis: unsmoothed round the ring, each piece is smoothed there with
            // itself only, so at each place on the axis each has a normal of its own
            if (roundTheTube)
            {
                var onTheAxis = vertices.FindAll(vertex => math.length(vertex.position.xz) < kEpsilon);
                Assert.That(onTheAxis, Is.Not.Empty, "its pieces meet on its axis");
                foreach (var place in onTheAxis)
                {
                    var normals = new List<float3>();
                    foreach (var vertex in onTheAxis)
                    {
                        if (Same(vertex.position, place.position) && !normals.Exists(normal => Same(normal, vertex.normal)))
                            normals.Add(vertex.normal);
                    }
                    Assert.That(normals.Count, Is.EqualTo(pieces), $"a normal for each piece at {place.position}");
                }
            }
        }

        // A hand-set smoothing group makes a direction mixed; setting it again smooths all of it
        [Test]
        public void ATorusWithASmoothingGroupSetByHand_IsMixed_UntilSetAgain()
        {
            var model = Model();
            var torus = Shape<ChiselTorusComponent>(model);
            Assert.That(torus.RoundTheRingSmoothing, Is.EqualTo(Smoothing.Smoothed));
            torus.SurfaceDefinition.surfaces[3].surfaceDetails.smoothingGroup = 1 << 7;
            Assert.That(torus.RoundTheRingSmoothing, Is.EqualTo(Smoothing.Mixed));
            torus.RoundTheRingSmoothing = Smoothing.Smoothed;
            Assert.That(torus.RoundTheRingSmoothing, Is.EqualTo(Smoothing.Smoothed));
            Assert.Throws<System.ArgumentException>(() => torus.RoundTheRingSmoothing = Smoothing.Mixed);
        }

        // The spiral stairs' round parts start smoothed, each by a smoothing group of its own; unsmoothed, a part's
        // surface has none
        [Test]
        public void ASpiralStairsRoundParts_StartSmoothed_EachByItsOwnSmoothingGroup()
        {
            var model  = Model();
            var stairs = Shape<ChiselSpiralStairsComponent>(model);
            Assert.That(stairs.UndersideSmoothing, Is.EqualTo(Smoothing.Smoothed));
            Assert.That(stairs.ColumnSmoothing,    Is.EqualTo(Smoothing.Smoothed));
            Assert.That(stairs.GuardRailSmoothing, Is.EqualTo(Smoothing.Smoothed));
            var surfaces  = stairs.SurfaceDefinition.surfaces;
            var underside = (uint)surfaces[(int)StairsSurface.Underside].surfaceDetails.smoothingGroup;
            var column    = (uint)surfaces[(int)StairsSurface.Column].surfaceDetails.smoothingGroup;
            var wall      = (uint)surfaces[(int)StairsSurface.Wall].surfaceDetails.smoothingGroup;
            Assert.That(underside & column, Is.Zero); Assert.That(underside & wall, Is.Zero); Assert.That(column & wall, Is.Zero);

            stairs.ColumnSmoothing = Smoothing.Unsmoothed;
            Assert.That(stairs.ColumnSmoothing, Is.EqualTo(Smoothing.Unsmoothed));
            Assert.That((uint)surfaces[(int)StairsSurface.Column].surfaceDetails.smoothingGroup, Is.Zero);
            Assert.That(stairs.UndersideSmoothing, Is.EqualTo(Smoothing.Smoothed), "the other parts keep theirs");
        }

        [Test]
        public void TheShapesWithoutASmoothingGroup_KeepTheirEdges()
        {
            var sphere = Model(); Shape<ChiselSphereComponent>(sphere, Smoothing.Unsmoothed);
            Assert.That(Seams(Vertices(sphere), out _), Is.GreaterThan(0), "the sphere");
            var capsule = Model(); Shape<ChiselCapsuleComponent>(capsule, Smoothing.Unsmoothed);
            Assert.That(Seams(Vertices(capsule), out _), Is.GreaterThan(0), "the capsule");
            var torus = Model(); Shape<ChiselTorusComponent>(torus, Smoothing.Unsmoothed);
            Assert.That(Seams(Vertices(torus), out _), Is.GreaterThan(0), "the torus");
        }

        // A capsule's flat ends aren't in its group: they stay flat, the rest is smooth
        [Test]
        public void ACapsulesFlatEnds_StayHard()
        {
            var model = Model();
            var capsule = Shape<ChiselCapsuleComponent>(model);
            capsule.TopSegments = 0;
            capsule.BottomSegments = 0;
            Update();
            var vertices = Vertices(model);
            var ends = vertices.FindAll(vertex => math.abs(vertex.normal.y) > 1 - kEpsilon);
            Assert.That(ends, Is.Not.Empty, "the flat ends");
            AssertNoSeams(vertices.FindAll(vertex => math.abs(vertex.normal.y) <= 1 - kEpsilon));
        }

        // Shapes without hard edges, smoothed by the model's angle (their faces turn less than it from one to the next):
        // no seams anywhere, a torus's brushes included
        [Test]
        public void ASmoothedSphere_HasNoSeams()
        {
            var model = Model(60);
            Shape<ChiselSphereComponent>(model, Smoothing.Unsmoothed);
            var vertices = Vertices(model);
            AssertNoSeams(vertices);
            var centre = float3.zero;
            foreach (var vertex in vertices)
                centre += vertex.position;
            centre /= vertices.Count;
            foreach (var vertex in vertices)
                Assert.That(math.dot(vertex.normal, math.normalize(vertex.position - centre)), Is.GreaterThan(0.97f),
                            $"round: the normal at {vertex.position} is {vertex.normal}");
        }

        [Test]
        public void ASmoothedCapsule_HasNoSeams()
        {
            var model = Model(60);
            Shape<ChiselCapsuleComponent>(model, Smoothing.Unsmoothed);
            AssertNoSeams(Vertices(model));
        }

        [Test]
        public void ASmoothedTorus_HasNoSeams()
        {
            var model = Model(60);
            Shape<ChiselTorusComponent>(model, Smoothing.Unsmoothed);
            AssertNoSeams(Vertices(model));
        }

        // The tangents of normal mapped materials are square to the smoothed normals
        [Test]
        public void TheTangents_FollowTheSmoothedNormals()
        {
            var model = Model(30);
            Cylinder(model, smoothing: Smoothing.Unsmoothed);
            foreach (var vertex in Vertices(model))
                Assert.That(math.dot(vertex.tangent.xyz, vertex.normal), Is.EqualTo(0).Within(1e-3f), $"the tangent at {vertex.position}: {vertex.tangent} for {vertex.normal}");
        }

        // A cylinder's surfaces are in a smoothing group (1), which its sides share
        [Test]
        public void ACylindersSmoothingGroup_SmoothsItsSides_WithoutTheModelsSmoothing()
        {
            var model = Model();
            var cylinder = Cylinder(model);
            Assert.That(cylinder.Smoothing, Is.EqualTo(Smoothing.Smoothed));
            var vertices = Vertices(model);
            Assert.That(SeamsOnTheSides(vertices), Is.Zero, "the sides of one smoothing group meet with different normals");
            // the caps aren't in the group
            foreach (var vertex in vertices)
            {
                if (!OnTheSides(vertex))
                    Assert.That(math.abs(vertex.normal.y), Is.EqualTo(1).Within(kEpsilon), $"a cap's normal at {vertex.position}: {vertex.normal}");
            }
        }

        // Without a smoothing group, the sides keep their own normals
        [Test]
        public void ACylinderWithoutASmoothingGroup_KeepsItsEdges()
        {
            var model = Model();
            Cylinder(model, smoothing: Smoothing.Unsmoothed);
            Assert.That(SeamsOnTheSides(Vertices(model)), Is.GreaterThan(0));
        }

        // A smoothing group is the brush's own: another brush's surfaces in a group of the same number don't join it
        [Test]
        public void ASmoothingGroup_DoesntReachAnotherBrush()
        {
            var model = Model();
            Cylinder(model);
            var alone = Vertices(model).FindAll(OnTheSides);
            // a narrowing cylinder on top, its sides in group 1 as well and leaning in (their normals up), standing on the
            // first one's top edge
            var above = Cylinder(model);
            above.Type = CylinderShapeType.ConicalFrustum;
            above.TopDiameterX = 1;
            above.TopDiameterZ = 1;
            above.transform.localPosition = new Vector3(0, 2, 0);
            ChiselNodeHierarchyManager.UpdateTreeNodeTransformation(above);
            Update();
            // the first cylinder's sides are as they were by themselves, where the other one stands on them too
            var together = Vertices(model);
            Assert.That(alone.Exists(vertex => vertex.position.y > 2 - kEpsilon), Is.True, "no side vertices where the cylinders meet");
            foreach (var vertex in alone)
                Assert.That(together.Exists(other => Same(other.position, vertex.position) && Same(other.normal, vertex.normal)), Is.True,
                            $"the first cylinder's side at {vertex.position} no longer has its normal {vertex.normal}");
        }

        // Smoothing groups are bits, as in 3ds Max: at a corner, a face is smoothed with the faces it shares a bit with, and
        // not with the faces those share a bit with in turn. A box's top (bit 1), right (bits 1 and 2) and front and back
        // (bit 2): at the corner where top, right and front or back meet, the top leans to the right, the right to both,
        // and the third to the right
        [Test]
        public void SmoothingGroups_AreBits_AFaceIsSmoothedWithTheFacesItSharesABitWith()
        {
            var model = Model();
            var box = Box(model, new float3(-1), new float3(1));
            var surfaces = box.SurfaceDefinition.surfaces;
            surfaces[(int)BrushMeshFactory.BoxSides.Top].surfaceDetails.smoothingGroup   = 1;
            surfaces[(int)BrushMeshFactory.BoxSides.Right].surfaceDetails.smoothingGroup = 1 | 2;
            surfaces[(int)BrushMeshFactory.BoxSides.Back].surfaceDetails.smoothingGroup  = 2;
            surfaces[(int)BrushMeshFactory.BoxSides.Front].surfaceDetails.smoothingGroup = 2;
            box.OnValidate();
            Update();

            var corner = Vertices(model).FindAll(vertex => Same(vertex.position, new float3(1)));
            var x = new float3(1, 0, 0); var y = new float3(0, 1, 0); var z = new float3(0, 0, 1);
            var expected = new[] { math.normalize(y + x), math.normalize(x + y + z), math.normalize(z + x) };
            Assert.That(corner.Count, Is.EqualTo(3), "a vertex for each face at the corner");
            foreach (var normal in expected)
                Assert.That(corner.Exists(vertex => Same(vertex.normal, normal)), Is.True,
                            $"{normal} at the corner, which has {string.Join(", ", corner.ConvertAll(vertex => vertex.normal.ToString()))}");
        }

        // Only surfaces that meet a vertex smooth it, not every surface whose plane happens to go through it
        [Test]
        public void ASurfaceFarAway_DoesntBendANormal()
        {
            var model = Model(70);
            Box(model, new float3(-0.5f, -0.5f, -0.5f), new float3(0.5f, 0.5f, 0.5f));
            // another box, turned 30 degrees and 10 units away, whose right side's plane goes through the first one's corner
            var turned = Box(model, new float3(-0.5f, -0.5f, -0.5f), new float3(0.5f, 0.5f, 0.5f));
            var rotation = Quaternion.Euler(0, 0, 30);
            var normal   = (float3)(rotation * Vector3.right);
            var corner   = new float3(0.5f, 0.5f, 0.5f);
            turned.transform.localRotation = rotation;
            turned.transform.localPosition = (Vector3)(corner - normal * 0.5f + new float3(0, 0, 10));
            ChiselNodeHierarchyManager.UpdateTreeNodeTransformation(turned);
            Update();
            foreach (var vertex in Vertices(model))
            {
                if (vertex.position.z > 2)
                    continue;
                Assert.That(math.cmax(math.abs(vertex.normal)), Is.EqualTo(1).Within(kEpsilon), $"the first box's normal at {vertex.position}: {vertex.normal}");
            }
        }

        // Rebuilding one brush gives the normals rebuilding all of them does
        [Test]
        public void AnIncrementalRebuild_GivesTheNormalsOfAFullOne()
        {
            var model = Model(30);
            Cylinder(model);
            var box = Box(model, new float3(0.5f, -1, -0.25f), new float3(2, 3, 0.25f));
            box.Max = new float3(2.5f, 3, 0.25f);
            Update();
            var incremental = Vertices(model);
            ChiselNodeHierarchyManager.Rebuild();
            Update();
            var full = Vertices(model);
            Assert.That(full.Count, Is.EqualTo(incremental.Count), "the same vertices");
            foreach (var vertex in full)
            {
                var found = incremental.Exists(other => Same(other.position, vertex.position) && Same(other.normal, vertex.normal));
                Assert.That(found, Is.True, $"after a full rebuild, the normal at {vertex.position} is {vertex.normal}, which the incremental rebuild didn't give");
            }
        }
    }
}
