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
            if (root)
                Object.DestroyImmediate(root);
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
                Assert.That(ChiselPolygonDecalEditor.TakesMaterial(surfaceMaterial), Is.True, "a surface's material");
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

                // tests get no selection change events, so it is told as Unity would
                var selectionChanged = typeof(Selection).GetField(nameof(Selection.selectionChanged), BindingFlags.Static | BindingFlags.Public | BindingFlags.NonPublic);
                Assume.That(selectionChanged, Is.Not.Null, "Selection.selectionChanged is no longer a field-like event");
                (selectionChanged.GetValue(null) as System.Action)?.Invoke();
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
    }
}
