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

        const int kTreads = (int)Chisel.Core.StairsSurface.TreadTop;
        const int kRisers = (int)Chisel.Core.StairsSurface.RiserFront;

        // stairs: a surface of theirs (the treads, the risers) is spread over the faces of several brushes
        ChiselLinearStairsComponent Stairs()
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var stairs = new GameObject("Stairs").AddComponent<ChiselLinearStairsComponent>();
            stairs.transform.SetParent(model.transform, false);
            UpdateModels();
            return stairs;
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        static HashSet<SurfaceReference> FacesOf(ChiselGeneratorComponent generator, int surface)
        {
            var faces = ChiselSurfaceBrowserWindow.SurfacesOfPart(new[] { generator }, surface);
            Assert.That(faces.Count, Is.GreaterThan(1), "the surface is on several brushes");
            return faces;
        }

        static T First<T>(IEnumerable<T> items) { foreach (var item in items) return item; return default; }
        static T Last<T>(IEnumerable<T> items) { var last = default(T); foreach (var item in items) last = item; return last; }

        // A generator's surface is what its material, UV and details are kept for, however many brush faces it is spread
        // over: picking one of its faces selects (or deselects) it, so all those faces
        [Test]
        public void PickingAFace_SelectsItsWholeSurface()
        {
            var stairs = Stairs();
            var treads = FacesOf(stairs, kTreads);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(treads) });
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(treads));
            Assert.That(ChiselSurfaceSelectionManager.SelectedSurfaces, Is.EquivalentTo(new[] { new GeneratorSurface(stairs, kTreads) }));
            Assert.That(ChiselSurfaceSelectionManager.IsSelected(Last(treads)), Is.True);

            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Subtractive, new HashSet<SurfaceReference> { Last(treads) });
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.Empty);
        }

        [Test]
        public void HoveringAFace_HoversItsWholeSurface()
        {
            var stairs = Stairs();
            var treads = FacesOf(stairs, kTreads);
            try
            {
                ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, new HashSet<SurfaceReference> { First(treads) });
                Assert.That(ChiselSurfaceSelectionManager.Hovered, Is.EquivalentTo(treads));
            }
            finally
            {
                ChiselSurfaceSelectionManager.SetHovering(SelectionType.Replace, null);
            }
        }

        // The selection keeps the generator's surface, not the brushes it was on when picked: when the generator makes
        // other brushes (more steps), the surface's faces on those are the ones selected
        [Test]
        public void ASelectedSurface_StaysWholeWhenItsGeneratorChanges()
        {
            var stairs = Stairs();
            var treads = FacesOf(stairs, kTreads);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(treads) });

            stairs.definition.settings.stepHeight *= 0.5f;
            stairs.definition.settings.stepDepth  *= 0.5f;
            for (int i = 0; i < 3; i++)
            {
                stairs.UpdateGeneratorNodes();
                UpdateModels();
            }
            var after = FacesOf(stairs, kTreads);
            Assert.That(after.Count, Is.GreaterThan(treads.Count), "more steps");
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(after));
        }

        [Test]
        public void UndoingASelection_SelectsTheWholeSurfacesAgain()
        {
            var stairs = Stairs();
            var treads = FacesOf(stairs, kTreads);
            var risers = FacesOf(stairs, kRisers);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(treads) });
            Undo.IncrementCurrentGroup();
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(risers) });
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(risers));

            Undo.PerformUndo();
            Assert.That(ChiselSurfaceSelectionManager.Selection, Is.EquivalentTo(treads));
        }

        // The Surface Browser counts surfaces, not the faces they are spread over
        [Test]
        public void ASelectedSurface_IsCountedOnce()
        {
            var stairs = Stairs();
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(FacesOf(stairs, kTreads)) });
            Assert.That(ChiselSurfaceBrowserWindow.SelectionText(), Does.StartWith("1 surface on 1 "));
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Additive, new HashSet<SurfaceReference> { First(FacesOf(stairs, kRisers)) });
            Assert.That(ChiselSurfaceBrowserWindow.SelectionText(), Does.StartWith("2 surfaces on 1 "));
        }

        // A UV drag changes each selected surface once, measured on the face dragged for its own surface (the others on
        // one face of theirs)
        [Test]
        public void ADrag_TakesOneFacePerSurface_TheDraggedOneForItsOwn()
        {
            var stairs  = Stairs();
            var treads  = FacesOf(stairs, kTreads);
            var risers  = FacesOf(stairs, kRisers);
            var dragged = Last(treads);
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(treads), First(risers) });

            var faces = ChiselSurfaceSelectionManager.OneFacePerSurface(dragged);
            Assert.That(faces.Count, Is.EqualTo(2));
            Assert.That(faces, Has.Member(dragged));
            Assert.That(risers.Overlaps(faces), Is.True);
        }

        // The keys move a texture by its direction on screen, so on a round surface by the face toward the camera
        [Test]
        public void AKey_TakesTheFaceTowardTheCamera([Values(-1, 1)] int side, [Values] bool orthographic)
        {
            var model = new GameObject("Model").AddComponent<ChiselModelComponent>();
            created.Add(model.gameObject);
            var sphere = new GameObject("Sphere").AddComponent<ChiselSphereComponent>();
            sphere.transform.SetParent(model.transform, false);
            UpdateModels();
            ChiselSurfaceSelectionManager.UpdateSelection(SelectionType.Replace, new HashSet<SurfaceReference> { First(FacesOf(sphere, 1)) });

            var camera = new GameObject("camera").transform;
            created.Add(camera.gameObject);
            camera.SetPositionAndRotation(new Vector3(0, 0.5f, 10 * side), Quaternion.LookRotation(Vector3.back * side));
            var faces = ChiselSurfaceSelectionManager.OneFacePerSurface(null, ChiselUVShortcuts.FacesCamera(camera, orthographic));
            Assert.That(faces.Count, Is.EqualTo(1));
            Assert.That(faces[0].WorldPlane.Value.normal.z * side, Is.GreaterThan(0.9f));
        }
    }
}
