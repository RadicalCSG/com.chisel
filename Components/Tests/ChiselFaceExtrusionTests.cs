using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEngine;

namespace Chisel.Components.Tests
{
    // A face of a brush pulled out of its surface or pushed into it: a new extruded shape of the face's outline, adding or
    // cutting, right after the face's own generator, which is left as it is
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselFaceExtrusionTests
    {
        readonly List<Object> created = new();

        [SetUp]
        public void SetUp()
        {
            if (Object.FindObjectsByType<ChiselModelComponent>(FindObjectsInactive.Include).Length > 0)
                Assert.Ignore("A Chisel model is loaded; run these in a scene without one");
        }

        [TearDown]
        public void TearDown()
        {
            for (int i = created.Count - 1; i >= 0; i--)
            {
                if (created[i])
                    Object.DestroyImmediate(created[i]);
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
            var model = new GameObject("face extrusion test").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            return model;
        }

        // a box from 0 to 1 on every axis
        static ChiselBoxComponent Box(Transform parent)
        {
            var gameObject = new GameObject("Box");
            gameObject.transform.SetParent(parent, false);
            return gameObject.AddComponent<ChiselBoxComponent>();
        }

        struct Face
        {
            public CSGTreeBrush brush;
            public int          polygon;
            public Plane        plane;
            public List<Vector3> outline;
        }

        // The face of the generator's brushes facing the given way, the highest one along it
        static Face FaceFacing(ChiselGeneratorComponent generator, Vector3 normal)
        {
            var brushes = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            var found = new Face { polygon = -1 };
            var best  = float.NegativeInfinity;
            foreach (var brush in brushes)
            {
                var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                Assume.That(blob.IsCreated, Is.True);
                for (int p = 0; p < blob.Value.polygons.Length; p++)
                {
                    var outline = new List<Vector3>();
                    if (!ChiselSurfaceShapes.PolygonOutline(generator, brush, p, outline, out var plane) ||
                        Vector3.Dot(plane.normal, normal) < 0.999f)
                        continue;
                    var along = Vector3.Dot(outline[0], normal);
                    if (along <= best)
                        continue;
                    best  = along;
                    found = new Face { brush = brush, polygon = p, plane = plane, outline = outline };
                }
            }
            Assume.That(found.polygon, Is.GreaterThanOrEqualTo(0), "a face facing " + normal);
            return found;
        }

        // Where the generator's brushes are, in the world
        static Bounds WorldBounds(ChiselGeneratorComponent generator)
        {
            var brushes = new HashSet<CSGTreeBrush>();
            ChiselModelManager.Instance.GetAllTreeBrushes(generator, brushes);
            Assert.That(brushes, Is.Not.Empty, generator.name + " has brushes");
            var model   = generator.hierarchyItem.Model;
            var bounds  = default(Bounds);
            var started = false;
            foreach (var brush in brushes)
            {
                var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
                Assert.That(blob.IsCreated, Is.True);
                var toWorld = math.mul(model ? (float4x4)model.transform.localToWorldMatrix : float4x4.identity, brush.NodeToTreeSpaceMatrix);
                for (int v = 0; v < blob.Value.localVertices.Length; v++)
                {
                    var world = (Vector3)math.transform(toWorld, blob.Value.localVertices[v]);
                    if (!started) { bounds = new Bounds(world, Vector3.zero); started = true; }
                    else bounds.Encapsulate(world);
                }
            }
            return bounds;
        }

        static void AssertBounds(Bounds bounds, Vector3 min, Vector3 max)
        {
            Assert.That(Vector3.Distance(bounds.min, min), Is.LessThan(1e-4f), "min " + bounds.min.ToString("F4"));
            Assert.That(Vector3.Distance(bounds.max, max), Is.LessThan(1e-4f), "max " + bounds.max.ToString("F4"));
        }

        ChiselExtrudedShapeComponent Extrude(ChiselGeneratorComponent generator, Face face, Vector3 direction, float height)
        {
            var extruded = ChiselFaceExtrusion.Extrude(generator, face.brush, face.polygon, direction, height);
            Assert.That(extruded, Is.Not.Null);
            created.Add(extruded.gameObject);
            Update();
            return extruded;
        }

        [Test]
        public void ATopFace_PulledOut_AddsABlockOfItsOutline_OnTopOfIt()
        {
            var model = Model();
            var box   = Box(model.transform);
            Update();

            var extruded = Extrude(box, FaceFacing(box, Vector3.up), Vector3.up, 0.5f);

            Assert.That(extruded.Operation, Is.EqualTo(CSGOperationType.Additive));
            AssertBounds(WorldBounds(extruded), new Vector3(0, 1, 0), new Vector3(1, 1.5f, 1));
            Assert.That(extruded.transform.parent, Is.EqualTo(box.transform.parent));
            Assert.That(extruded.transform.GetSiblingIndex(), Is.EqualTo(box.transform.GetSiblingIndex() + 1), "right after the box");
            AssertBounds(WorldBounds(box), Vector3.zero, Vector3.one);
        }

        [Test]
        public void ATopFace_PushedIn_CutsItsOutline_IntoIt()
        {
            var model = Model();
            var box   = Box(model.transform);
            Update();

            var extruded = Extrude(box, FaceFacing(box, Vector3.up), Vector3.up, -0.25f);

            Assert.That(extruded.Operation, Is.EqualTo(CSGOperationType.Subtractive));
            AssertBounds(WorldBounds(extruded), new Vector3(0, 0.75f, 0), new Vector3(1, 1, 1));
        }

        // Any face, turned whichever way, of a box moved and turned whichever way
        [Test]
        public void ASideFace_OfATurnedBox_IsExtrudedAlongItsNormal()
        {
            var model = Model();
            var box   = Box(model.transform);
            box.transform.localPosition = new Vector3(3, 0, 0);
            box.transform.localRotation = Quaternion.Euler(0, 90, 0);
            Update();
            var boxBounds = WorldBounds(box);
            var face      = FaceFacing(box, Vector3.right);

            var extruded = Extrude(box, face, Vector3.right, 2);

            AssertBounds(WorldBounds(extruded), new Vector3(boxBounds.max.x, boxBounds.min.y, boxBounds.min.z),
                                                new Vector3(boxBounds.max.x + 2, boxBounds.max.y, boxBounds.max.z));
        }

        // A generator of several brushes: the face of the one brush, not the generator's surface on all of them
        [Test]
        public void AFaceOfOneStep_ExtrudesOnlyThatStepsFace()
        {
            var model  = Model();
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            Update();
            var face = FaceFacing(stairs, Vector3.up);
            var faceBounds = new Bounds(face.outline[0], Vector3.zero);
            foreach (var corner in face.outline)
                faceBounds.Encapsulate(corner);

            var extruded = Extrude(stairs, face, Vector3.up, 0.1f);

            AssertBounds(WorldBounds(extruded), faceBounds.min, faceBounds.max + new Vector3(0, 0.1f, 0));
        }

        // Seen from the other side (inside a room cut by a subtractive brush) the face is pulled out along the side it is
        // seen from: toward the camera it fills the room, adding
        [Test]
        public void AFaceSeenFromBehind_PulledTowardsTheView_Adds()
        {
            var model = Model();
            var room  = Box(model.transform);
            room.Operation = CSGOperationType.Subtractive;
            Update();
            var floor = FaceFacing(room, Vector3.down);

            var extruded = Extrude(room, floor, Vector3.up, 0.25f);

            Assert.That(extruded.Operation, Is.EqualTo(CSGOperationType.Additive));
            AssertBounds(WorldBounds(extruded), Vector3.zero, new Vector3(1, 0.25f, 1));
        }

        [Test]
        public void ANearlyFlatExtrusion_MakesNothing()
        {
            var model = Model();
            var box   = Box(model.transform);
            Update();
            var face  = FaceFacing(box, Vector3.up);
            Assert.That(ChiselFaceExtrusion.Extrude(box, face.brush, face.polygon, Vector3.up, 0), Is.Null);
        }
    }
}
