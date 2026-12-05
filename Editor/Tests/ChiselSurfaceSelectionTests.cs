using System.Collections.Generic;
using Chisel.Components;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A selected brush or generator stands for all its surfaces only while a surface tool is in use
    [TestFixture]
    public sealed class ChiselSurfaceSelectionTests
    {
        readonly List<GameObject> created = new();
        Object[] savedSelection;
        HashSet<SurfaceReference> savedSurfaces;

        [SetUp]
        public void SetUp()
        {
            savedSelection = Selection.objects;
            savedSurfaces  = new HashSet<SurfaceReference>(ChiselSurfaceSelectionManager.Selection);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference>());
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in created)
                if (go) Object.DestroyImmediate(go);
            created.Clear();
            Selection.objects = savedSelection;
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, savedSurfaces);
        }

        ChiselBoxComponent[] Boxes(int count)
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var boxes = new ChiselBoxComponent[count];
            for (int i = 0; i < count; i++)
            {
                boxes[i] = new GameObject("Box" + i).AddComponent<ChiselBoxComponent>();
                boxes[i].transform.SetParent(model.transform, false);
                boxes[i].transform.localPosition = new Vector3(i * 4, 0, 0);
            }
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            return boxes;
        }

        static HashSet<SurfaceReference> AllSurfacesOf(ChiselNodeComponent node)
        {
            var all = new List<SurfaceReference>();
            Assert.That(ChiselSurfaceSelectionManager.GetAllSurfaceReferences(node, all), Is.True);
            return new HashSet<SurfaceReference>(all);
        }

        static GameObject[] GameObjectsOf(ChiselBoxComponent[] boxes)
        {
            var gameObjects = new GameObject[boxes.Length];
            for (int i = 0; i < boxes.Length; i++)
                gameObjects[i] = boxes[i].gameObject;
            return gameObjects;
        }

        [Test]
        public void OutsideTheSurfaceTools_ASelectedObject_SelectsNoSurfaces_AndStaysSelected()
        {
            var boxes = Boxes(2);
            Selection.objects = GameObjectsOf(boxes);
            ChiselSurfaceSelectionManager.FollowSelectedObjects(wholeObjects: false);
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.Empty);
            Assert.That(Selection.gameObjects, Is.EquivalentTo(GameObjectsOf(boxes)), "both still selected");
        }

        [Test]
        public void InASurfaceTool_ASelectedObject_SelectsAllItsSurfaces()
        {
            var boxes = Boxes(2);
            Selection.objects = GameObjectsOf(boxes);
            ChiselSurfaceSelectionManager.FollowSelectedObjects(wholeObjects: true);
            var expected = AllSurfacesOf(boxes[0]);
            expected.UnionWith(AllSurfacesOf(boxes[1]));
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(expected));
            Assert.That(Selection.gameObjects, Is.EquivalentTo(GameObjectsOf(boxes)));
        }

        // Every generator type Chisel has
        static IEnumerable<System.Type> Generators()
        {
            foreach (var type in TypeCache.GetTypesDerivedFrom<ChiselGeneratorComponent>())
            {
                if (!type.IsAbstract && !type.ContainsGenericParameters && type.Assembly == typeof(ChiselGeneratorComponent).Assembly)
                    yield return type;
            }
        }

        // Made as the create tool makes it (its own undo group, then selected) one Undo takes a generator away again: the
        // surface selection following the selected objects isn't an undo step of its own, in a surface tool (where it
        // selects the new generator's surfaces) or out of one (where it lets go of the surface picked before)
        [Test]
        public void OneUndo_TakesAwayAGeneratorJustMade([ValueSource(nameof(Generators))] System.Type type, [Values] bool inASurfaceTool)
        {
            var boxes = Boxes(1);
            Selection.objects = GameObjectsOf(boxes);
            var picked = AllSurfacesOf(boxes[0]);
            var one = default(SurfaceReference);
            foreach (var surface in picked) { one = surface; break; }
            ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference> { one });
            Undo.IncrementCurrentGroup();

            var generator = ChiselComponentFactory.Create(type, null, boxes[0].transform.parent, Matrix4x4.Translate(new Vector3(0, 0, 10)));
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            Selection.activeGameObject = generator.gameObject;
            Undo.IncrementCurrentGroup();
            // what Unity's selectionChanged does, after the tool is done
            ChiselSurfaceSelectionManager.FollowSelectedObjects(inASurfaceTool);
            Assert.That(ChiselSurfaceSelectionManager.Selection.Count > 0, Is.EqualTo(inASurfaceTool), "the surfaces followed the selection");

            Undo.PerformUndo();
            Assert.That(generator == null, Is.True, "one Undo takes the generator away");
        }

        // Out of a surface tool, the surfaces selected with their objects are let go; surfaces picked on their own stay
        [Test]
        public void LeavingASurfaceTool_KeepsOnlyTheSurfacesPickedOnTheirOwn()
        {
            var boxes = Boxes(2);
            Selection.objects = GameObjectsOf(boxes);
            ChiselSurfaceSelectionManager.FollowSelectedObjects(wholeObjects: true);
            var picked = new HashSet<SurfaceReference>(AllSurfacesOf(boxes[1]));
            var one = default(SurfaceReference);
            foreach (var surface in picked) { one = surface; break; }
            ChiselSurfaceSelectionManager.Deselect(picked);
            ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference> { one });

            ChiselSurfaceSelectionManager.DeselectWholeObjects();
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(new[] { one }));
        }
    }
}
