using System.Collections.Generic;
using System.Reflection;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselPolygonDecalToolTests
    {
        GameObject root;

        [SetUp]
        public void SetUp()
        {
            root = new GameObject("polygon decal test");
            root.AddComponent<ChiselModelComponent>();
        }

        [TearDown]
        public void TearDown()
        {
            ChiselDecalSlide.Cancel();
            if (root)
                Object.DestroyImmediate(root);
        }

        // The Edit Generator tool shows its corners, edges and extrude arrow, and its move gizmo as the Chisel Global
        // toggle says; other tools, the Move tool too, show nothing of it
        [TestCase(true,  true,  true,  true)]
        [TestCase(true,  false, true,  false)]
        [TestCase(false, true,  false, false)]
        [TestCase(false, false, false, false)]
        public void APolygonDecalsHandles_AreShownWhileEditing(bool editing, bool showMoveGizmo, bool shape, bool moveGizmo)
        {
            var shown = ChiselPolygonDecalEditor.HandlesFor(editing, showMoveGizmo);
            Assert.That((shown & ChiselPolygonDecalEditor.ShownHandles.Shape) != 0, Is.EqualTo(shape));
            Assert.That((shown & ChiselPolygonDecalEditor.ShownHandles.MoveGizmo) != 0, Is.EqualTo(moveGizmo));
        }

        // Shift-clicking an edge adds a corner where it was clicked, on the edge
        [TestCase(0.25f, 0.1f,  0.25f, 0f)]
        [TestCase(-1f,   0f,    0f,    0f)]
        [TestCase(2f,    -1f,   1f,    0f)]
        public void ShiftClickingAnEdge_AddsACornerOnIt(float x, float y, float expectedX, float expectedY)
        {
            var corners = new List<Vector2> { new(0, 0), new(1, 0), new(1, 1) };
            ChiselPolygonDecalEditor.AddCorner(corners, 0, new Vector2(x, y));
            Assert.That(corners.Count, Is.EqualTo(4));
            Assert.That(corners[1], Is.EqualTo(new Vector2(expectedX, expectedY)));
            Assert.That(corners[2], Is.EqualTo(new Vector2(1, 0)));
        }

        // Slid onto another brush's side, a polygon decal lies on that side, facing into it, with the same shape, and
        // takes that surface as its own
        [Test]
        public void SlidOntoAnotherSurface_APolygonDecalTakesIt_KeepingItsShape()
        {
            var floor = Floor();
            var wall  = Floor();
            wall.transform.localPosition = new Vector3(3, 0, 0);
            var decal = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            Assume.That(decal, Is.Not.Null);
            UpdateModels();
            var brushes = new List<CSGTreeBrush>();
            ChiselGeneratorParts.BrushesOf(wall, brushes);
            Assume.That(brushes.Count, Is.EqualTo(1));
            var before = new List<Vector2>(decal.Polygon);

            Assert.That(ChiselDecalSlide.Begin(decal, floor), Is.True);
            ChiselDecalSlide.To(new ChiselIntersection
            {
                treeNode               = wall,
                worldPlane             = new Plane(Vector3.right, new Vector3(3.5f, 0, 0)),
                worldPlaneIntersection = new Vector3(3.5f, 0, 0),
                brushIntersection      = { brush = brushes[0], surfaceIndex = 2 }
            });
            ChiselDecalSlide.End();

            Assert.That(decal.transform.parent, Is.EqualTo(wall.transform));
            Assert.That(Vector3.Distance(decal.transform.position, new Vector3(3.5f, 0, 0)), Is.LessThan(1e-5f));
            Assert.That(Vector3.Dot(decal.transform.forward, Vector3.left), Is.GreaterThan(0.99999f), "facing into the side");
            var side = ChiselGeneratorParts.TargetOfPolygon(wall, brushes[0], 2);
            Assert.That(decal.TryGetSurface(out var surface), Is.True);
            Assert.That(surface.brush, Is.EqualTo(wall), "the brush it is on");
            Assert.That((surface.surfaceIndex, surface.polygon), Is.EqualTo((side.surfaceIndex, side.polygon)), "the side it is on");
            Assert.That(decal.Polygon.Count, Is.EqualTo(before.Count));
            for (int i = 0; i < before.Count; i++)
                Assert.That(Vector2.Distance(decal.Polygon[i], before[i]), Is.LessThan(1e-4f), "the same shape");
        }

        // A ray grabs a polygon decal through its shape, not through the corners of the square round it
        [Test]
        public void APolygonDecal_IsUnderARayThroughItsShape()
        {
            var floor = Floor();
            var triangle = new List<Vector3> { new(-0.25f, 0, -0.25f), new(0.25f, 0, -0.25f), new(0.25f, 0, 0.25f) };
            var decal = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, triangle);
            Assume.That(decal, Is.Not.Null);

            Assert.That(ChiselDecalSlide.IsUnder(decal, new Ray(new Vector3(0.15f, 5, -0.1f), Vector3.down)), Is.True, "inside");
            Assert.That(ChiselDecalSlide.IsUnder(decal, new Ray(new Vector3(-0.15f, 5, 0.1f), Vector3.down)), Is.False, "the other half of its square");
            Assert.That(ChiselDecalSlide.IsUnder(decal, new Ray(new Vector3(0.15f, -5, -0.1f), Vector3.down)), Is.False, "pointing away from it");
        }

        static void UpdateModels()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // Nothing is drawn on a locked generator, and a locked shape isn't made into a brush (ChiselEditability)
        [Test]
        public void NoShapeIsDrawnOnALockedGenerator_AndALockedShapeIsNotExtruded()
        {
            var floor = Floor();
            var decal = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            Assume.That(decal, Is.Not.Null);
            decal.gameObject.hideFlags = HideFlags.NotEditable;

            Assert.That(ChiselPolygonDecalEditor.ExtrudeIntoBrush(decal, 0.5f), Is.Null);
            Assert.That(DecalOf(floor), Is.SameAs(decal), "the shape stays");
            Assert.That(root.GetComponentsInChildren<ChiselExtrudedShapeComponent>(true), Is.Empty);

            Object.DestroyImmediate(decal.gameObject);
            floor.gameObject.hideFlags = HideFlags.NotEditable;
            Assert.That(ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare), Is.Null);
            Assert.That(DecalOf(floor), Is.Null);
        }

        // a polygon decal is a region of its surface: it is edited as one, and takes a surface's material, not a decal's
        [Test]
        public void APolygonDecal_HasItsOwnEditor_TakingSurfaceMaterials()
        {
            var floor   = Floor();
            var polygon = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            Assume.That(polygon, Is.Not.Null);
            var editor = Editor.CreateEditor(polygon);
            try
            {
                Assert.That(editor, Is.InstanceOf<ChiselPolygonDecalEditor>());
            }
            finally
            {
                Object.DestroyImmediate(editor);
            }

            var surfaceMaterial = new Material(Shader.Find("Standard"));
            try
            {
                Assert.That(ChiselPolygonDecalEditor.AcceptsMaterial(surfaceMaterial), Is.True, "a surface's material");
            }
            finally
            {
                Object.DestroyImmediate(surfaceMaterial);
            }
        }

        // Backspace takes back the last placed corner, never the point following the mouse
        [Test]
        public void Backspace_RemovesTheLastPlacedCorner()
        {
            var points = new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up, new Vector3(5, 5, 0) };
            var placed = 3;
            Assert.That(PointDrawing.PlacedCorners(points), Is.EqualTo(3));
            Assert.That(PointDrawing.RemoveLastCorner(points, ref placed), Is.True);
            Assert.That(points, Is.EqualTo(new[] { Vector3.zero, Vector3.right, new Vector3(5, 5, 0) }));
            Assert.That(placed, Is.EqualTo(2));
            var onlyMouse = new List<Vector3> { Vector3.zero };
            var none      = 0;
            Assert.That(PointDrawing.RemoveLastCorner(onlyMouse, ref none), Is.False);
            Assert.That(PointDrawing.PlacedCorners(new List<Vector3>()), Is.EqualTo(0));
        }

        // after Backspace the mouse moving on moves the point following it: where the mouse was isn't kept as a corner
        [Test]
        public void Backspace_ThenTheMouseMoving_KeepsNoCornerWhereTheMouseWas()
        {
            var points = new List<Vector3> { Vector3.zero, Vector3.right, Vector3.up, new Vector3(5, 5, 0) };
            var placed = 3;
            PointDrawing.RemoveLastCorner(points, ref placed);

            PointDrawing.FollowMouse(points, placed, new Vector3(7, 7, 0));

            Assert.That(points, Is.EqualTo(new[] { Vector3.zero, Vector3.right, new Vector3(7, 7, 0) }));
        }

        static ChiselPolygonDecalComponent DecalOf(ChiselBoxComponent box) => box.GetComponentInChildren<ChiselPolygonDecalComponent>(true);

        ChiselBoxComponent Floor()
        {
            var floor = new GameObject("floor");
            floor.transform.SetParent(root.transform, false);
            floor.transform.localPosition = new Vector3(0, -0.5f, 0);
            return floor.AddComponent<ChiselBoxComponent>();
        }

        static readonly List<Vector3> kSquare = new()
        {
            new Vector3(-0.25f, 0, -0.25f), new Vector3(0.25f, 0, -0.25f), new Vector3(0.25f, 0, 0.25f), new Vector3(-0.25f, 0, 0.25f)
        };

        // Every shape can be chosen in the decal inspector; Polygon is a projection only a polygon decal is given
        [Test]
        public void Inspector_OffersEveryShape_AndNoPolygonProjection()
        {
            Assert.That(ChiselDecalEditor.kShapeOptions.Length, Is.EqualTo(System.Enum.GetValues(typeof(ChiselDecalShape)).Length));
            Assert.That(ChiselDecalEditor.kProjectionOptions.Length, Is.EqualTo((int)Chisel.Core.ChiselDecalProjection.Polygon));
        }

        // The target is saved with the scene: what the serialized object holds, not only the field
        [Test]
        public void DrawnShape_KeepsItsBrushAsTarget()
        {
            var floor = Floor();
            var decal = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            using var serialized = new SerializedObject(decal);
            var brush = serialized.FindProperty("targets").GetArrayElementAtIndex(0).FindPropertyRelative("brush");
            Assert.That(brush.objectReferenceValue, Is.EqualTo(floor));
        }

        const string kFolder     = "Assets/__ChiselPolygonDecalTests";
        const string kPrefabPath = kFolder + "/polygon decal.prefab";

        // Written to a file and read back, as saving the scene does: the target is a reference within what is saved
        [Test]
        public void DrawnShape_KeepsItsTarget_WhenSaved()
        {
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            try
            {
                var floor = Floor();
                ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
                PrefabUtility.SaveAsPrefabAsset(root, kPrefabPath, out var saved);
                Assert.That(saved, Is.True);

                var loaded = AssetDatabase.LoadAssetAtPath<GameObject>(kPrefabPath);
                var decal  = loaded.GetComponentInChildren<ChiselPolygonDecalComponent>(true);
                Assert.That(decal, Is.Not.Null);
                Assert.That(decal.Targets[0].brush, Is.Not.Null, "the target's brush is kept");
                Assert.That(decal.Targets[0].brush, Is.EqualTo(decal.transform.parent.GetComponent<ChiselNodeComponent>()));
            }
            finally
            {
                AssetDatabase.DeleteAsset(kFolder);
            }
        }

        // Extruding replaces the shape with a brush, and one undo brings the shape back
        [Test]
        public void ExtrudedShape_IsOneUndo()
        {
            var floor = Floor();
            var decal = ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            Undo.IncrementCurrentGroup();
            var selection = Selection.objects;
            try
            {
                var extruded = ChiselPolygonDecalEditor.ExtrudeIntoBrush(decal, 0.5f);
                Undo.IncrementCurrentGroup();
                Assert.That(extruded, Is.Not.Null);
                Assert.That(DecalOf(floor), Is.Null, "the shape is the brush now");

                Undo.PerformUndo();
                Assert.That(DecalOf(floor), Is.Not.Null, "undo brings the shape back");
                Assert.That(root.GetComponentInChildren<ChiselExtrudedShapeComponent>(true), Is.Null, "and takes the brush away");
            }
            finally
            {
                Selection.objects = selection;
            }
        }

        [Test]
        public void DrawnShape_IsUndoneAndRedone()
        {
            var floor = Floor();
            Undo.IncrementCurrentGroup();
            ChiselPolygonDecalTool.Create(floor, 0, null, Vector3.up, kSquare);
            Undo.IncrementCurrentGroup();
            Assert.That(DecalOf(floor), Is.Not.Null);

            Undo.PerformUndo();
            Assert.That(DecalOf(floor), Is.Null, "undo takes the shape away");

            Undo.PerformRedo();
            var decal = DecalOf(floor);
            Assert.That(decal, Is.Not.Null, "redo brings it back");
            Assert.That(decal.Targets[0].brush, Is.EqualTo(floor), "with its target");
            Assert.That(decal.Polygon.Count, Is.EqualTo(kSquare.Count), "and its outline");
        }

        // A drawn shape is selected, so it can be seen even with the material of the surface under it, and edited as a
        // placed generator is: with the Edit Generator tool, once Unity tells of the selection change
        [Test]
        public void DrawnShape_IsSelected_ToBeEdited()
        {
            var floor     = Floor();
            var selection = Selection.objects;
            var context   = ToolManager.activeContextType;
            var tool      = ToolManager.activeToolType;
            try
            {
                Selection.activeObject = null;
                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
                var decal = ChiselPolygonDecalTool.Draw(floor, 0, null, Vector3.up, kSquare);
                Assume.That(decal, Is.Not.Null);
                Assert.That(Selection.activeGameObject, Is.SameAs(decal.gameObject));

                TellOfTheSelectionChange();
                Assert.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselEditGeneratorTool)));
            }
            finally
            {
                Selection.objects = selection;
                if (ToolManager.activeContextType != context)
                    ToolManager.SetActiveContext(context);
                if (ToolManager.activeToolType != tool && tool != null)
                    ToolManager.SetActiveTool(tool);
            }
        }

        // tests get no selection change events, so it is told as Unity would
        static void TellOfTheSelectionChange()
        {
            var selectionChanged = typeof(Selection).GetField(nameof(Selection.selectionChanged), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
            Assume.That(selectionChanged, Is.Not.Null, "Selection.selectionChanged is no longer a field-like event");
            (selectionChanged.GetValue(null) as System.Action)?.Invoke();
        }

        // when something else, or nothing, is selected before Unity tells of it, the tool in use stays, also at later changes
        [Test]
        public void DrawnShape_NoLongerSelected_LeavesTheToolInUse()
        {
            var floor     = Floor();
            var selection = Selection.objects;
            using var activeTool = new TestActiveTool();
            try
            {
                ToolManager.SetActiveTool<ChiselPolygonDecalTool>();
                var decal = ChiselPolygonDecalTool.Draw(floor, 0, null, Vector3.up, kSquare);
                Assume.That(decal, Is.Not.Null);

                Selection.activeObject = null;
                TellOfTheSelectionChange();
                Assert.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselPolygonDecalTool)), "nothing selected");
                Selection.activeGameObject = decal.gameObject;
                TellOfTheSelectionChange();
                Assert.That(ToolManager.activeToolType, Is.EqualTo(typeof(ChiselPolygonDecalTool)), "selected again later");
            }
            finally
            {
                Selection.objects = selection;
            }
        }
    }
}
