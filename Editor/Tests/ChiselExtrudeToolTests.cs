using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The Extrude tool: a face dragged out of its brush (or into it) becomes a new brush, in one undo step
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public class ChiselExtrudeToolTests
    {
        GameObject root;
        ChiselModelComponent model;
        Material faceMaterial;
        bool savedMatchSurface;
        Object[] savedSelection;

        [SetUp]
        public void SetUp()
        {
            if (Object.FindObjectsByType<ChiselModelComponent>(FindObjectsInactive.Include).Length > 0)
                Assert.Ignore("A Chisel model is loaded; run these in a scene without one");
            savedMatchSurface = ChiselEditorSettings.MatchSurface;
            savedSelection    = Selection.objects;
            ChiselEditorSettings.MatchSurface = true;
            root  = new GameObject("extrude tool test");
            model = root.AddComponent<ChiselModelComponent>();
            faceMaterial = new Material(Shader.Find("Standard")) { name = "Face" };
        }

        [TearDown]
        public void TearDown()
        {
            ChiselExtrudeTool.CancelDrag();
            if (root)
                Object.DestroyImmediate(root);
            if (faceMaterial)
                Object.DestroyImmediate(faceMaterial);
            ChiselEditorSettings.MatchSurface = savedMatchSurface;
            Selection.objects = savedSelection;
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

        // a box from 0 to 1 on every axis, its surfaces in the face material
        ChiselBoxComponent Box()
        {
            var box = new GameObject("Box").AddComponent<ChiselBoxComponent>();
            box.transform.SetParent(root.transform, false);
            box.OnValidate();
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(faceMaterial);
            Update();
            return box;
        }

        // the face of the box's brush facing the given way
        static ChiselExtrudeTool.Face FaceFacing(ChiselBoxComponent box, Vector3 normal)
        {
            var brush = box.OwnBrush;
            var blob  = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            Assume.That(blob.IsCreated, Is.True);
            var outline = new List<Vector3>();
            for (int p = 0; p < blob.Value.polygons.Length; p++)
            {
                if (ChiselSurfaceShapes.PolygonOutline(box, brush, p, outline, out var plane) && Vector3.Dot(plane.normal, normal) > 0.999f)
                    return ChiselExtrudeTool.FaceOf(new SurfaceReference(box, blob.Value.polygons[p].descriptionIndex, brush, p));
            }
            Assume.That(false, "no face facing " + normal);
            return default;
        }

        List<ChiselExtrudedShapeComponent> Extruded() => root.GetComponentsInChildren<ChiselExtrudedShapeComponent>().ToList();

        [Test]
        public void ExtrudeTool_IsInTheSceneViewsTools_WithAnIcon()
        {
            var context = ScriptableObject.CreateInstance<ChiselToolsContext>();
            var tool    = ScriptableObject.CreateInstance<ChiselExtrudeTool>();
            try
            {
                Assert.That(context.GetAdditionalToolTypes().ToList(), Does.Contain(typeof(ChiselExtrudeTool)));
                Assert.That(tool.toolbarIcon.image, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(context);
                Object.DestroyImmediate(tool);
            }
        }

        // The face under the mouse is shown in Chisel's outline colors, never see-through, even when the color set is
        [Test]
        public void TheFace_IsHighlightedInChiselsOutlineColors_Opaque()
        {
            var hoveredSet  = ChiselColors.PreSelectedOutline.IsSet;
            var selectedSet = ChiselColors.SelectedOutline.IsSet;
            var hovered     = ChiselColors.PreSelectedOutline.Value;
            var selected    = ChiselColors.SelectedOutline.Value;
            try
            {
                ChiselColors.PreSelectedOutline.Value = new Color(0.2f, 0.4f, 0.6f, 0.3f);
                ChiselColors.SelectedOutline.Value    = new Color(0.7f, 0.5f, 0.1f, 0.5f);
                Assert.That(ChiselExtrudeTool.HighlightColor(dragging: false), Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 1)));
                Assert.That(ChiselExtrudeTool.HighlightColor(dragging: true),  Is.EqualTo(new Color(0.7f, 0.5f, 0.1f, 1)));
            }
            finally
            {
                if (hoveredSet)  ChiselColors.PreSelectedOutline.Value = hovered;  else ChiselColors.PreSelectedOutline.Reset();
                if (selectedSet) ChiselColors.SelectedOutline.Value    = selected; else ChiselColors.SelectedOutline.Reset();
            }
        }

        // Dragged out, then on: one brush, the face's material, selected; one undo step takes it away
        [Test]
        public void ADraggedFace_BecomesABrushWithItsMaterial_InOneUndoStep()
        {
            var box = Box();
            Undo.IncrementCurrentGroup();
            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(0.25f);
            ChiselExtrudeTool.DragTo(0.5f);
            ChiselExtrudeTool.FinishDrag();
            Update();

            var extruded = Extruded();
            Assert.That(extruded.Count, Is.EqualTo(1));
            Assert.That(extruded[0].Operation, Is.EqualTo(CSGOperationType.Additive));
            Assert.That(extruded[0].definition.path.segments[1].position.y, Is.EqualTo(0.5f).Within(1e-5f));
            foreach (var surface in extruded[0].SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(faceMaterial));
            Assert.That(Selection.activeGameObject, Is.EqualTo(extruded[0].gameObject));

            Undo.PerformUndo();
            Assert.That(Extruded(), Is.Empty, "one undo step takes it away");
            Assert.That(box != null, Is.True, "the box stays");
        }

        // Let go on the surface, or cancelled: nothing is made
        [Test]
        public void LetGoOnTheSurface_OrCancelled_MakesNothing()
        {
            var box = Box();
            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(0.5f);
            ChiselExtrudeTool.DragTo(0);
            ChiselExtrudeTool.FinishDrag();
            Assert.That(Extruded(), Is.Empty, "let go on the surface");

            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(0.5f);
            ChiselExtrudeTool.CancelDrag();
            Assert.That(Extruded(), Is.Empty, "cancelled");
        }

        // Pushed in it cuts; dragged back out through the surface it adds again
        [Test]
        public void PushedIn_Cuts_AndDraggedBackOut_Adds()
        {
            var box = Box();
            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(-0.25f);
            Assert.That(Extruded().Single().Operation, Is.EqualTo(CSGOperationType.Subtractive));
            ChiselExtrudeTool.DragTo(0.25f);
            Assert.That(Extruded().Single().Operation, Is.EqualTo(CSGOperationType.Additive));
            ChiselExtrudeTool.FinishDrag();
        }

        // The face dragged is one of several faces selected on their own: they are all extruded, one brush each. With
        // the box selected as a whole (all its faces), only the face dragged is
        [Test]
        public void SelectedFaces_AreExtrudedTogether_ButNotAWholeSelectedBrush()
        {
            var box   = Box();
            var top   = FaceFacing(box, Vector3.up);
            var right = FaceFacing(box, Vector3.right);
            var some  = new HashSet<SurfaceReference> { top.Reference, right.Reference };
            Assert.That(ChiselExtrudeTool.FacesToExtrude(top, some).Count, Is.EqualTo(2));

            var all = new List<SurfaceReference>();
            Assume.That(ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, all), Is.True);
            Assert.That(ChiselExtrudeTool.FacesToExtrude(top, new HashSet<SurfaceReference>(all)).Count, Is.EqualTo(1));
            Assert.That(ChiselExtrudeTool.FacesToExtrude(top, new HashSet<SurfaceReference> { right.Reference }).Count, Is.EqualTo(1),
                        "the face dragged isn't among those selected");
        }
    }
}
