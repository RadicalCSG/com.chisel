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
