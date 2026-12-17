using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Components.Tests;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEditor.EditorTools;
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
        const string kFolder = "Assets/__ChiselExtrudeToolTests";

        GameObject root;
        ChiselModelComponent model;
        Material faceMaterial;
        bool savedMatchSurface;
        Object[] savedSelection;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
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
            ChiselExtrudeTool.ForceOperation = null;
            if (root)
                Object.DestroyImmediate(root);
            if (faceMaterial)
                Object.DestroyImmediate(faceMaterial);
            ChiselEditorSettings.MatchSurface = savedMatchSurface;
            Selection.objects = savedSelection;
            AssetDatabase.DeleteAsset(kFolder);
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
            var tool = ScriptableObject.CreateInstance<ChiselExtrudeTool>();
            try
            {
                Assert.That(ChiselToolsContextTests.ToolsOfTheContext(), Does.Contain(typeof(ChiselExtrudeTool)));
                Assert.That(tool.toolbarIcon.image, Is.Not.Null);
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
        }

        // The face under the mouse is shown in Chisel's outline colors, never see-through, even when the color set is
        [Test]
        public void TheFace_IsHighlightedInChiselsOutlineColors_Opaque()
        {
            using var preferences = new TestPreferences();
            ChiselColors.PreSelectedOutline.Value = new Color(0.2f, 0.4f, 0.6f, 0.3f);
            ChiselColors.SelectedOutline.Value    = new Color(0.7f, 0.5f, 0.1f, 0.5f);
            Assert.That(ChiselExtrudeTool.HighlightColor(dragging: false), Is.EqualTo(new Color(0.2f, 0.4f, 0.6f, 1)));
            Assert.That(ChiselExtrudeTool.HighlightColor(dragging: true),  Is.EqualTo(new Color(0.7f, 0.5f, 0.1f, 1)));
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

        // the active material is remembered by its asset, so it has to be one
        static Material MaterialAsset(string name)
        {
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(material, kFolder + "/" + name + ".mat");
            return material;
        }

        static Vector2 ScaleOf(ChiselSurface surface)
        {
            surface.surfaceDetails.UV0.Decompose(out _, out _, out var scale);
            return scale;
        }

        // the box's surfaces with a uv scale of 3 by 4
        static void ScaleUVs(ChiselBoxComponent box)
        {
            foreach (var surface in box.SurfaceDefinition.surfaces)
            {
                var uv0 = surface.surfaceDetails.UV0;
                uv0.Decompose(out var translation, out var rotation, out _);
                surface.surfaceDetails.UV0 = UVMatrix.TRS(translation, uv0.PlaneNormal, rotation, new Vector2(3, 4));
            }
        }

        ChiselExtrudedShapeComponent ExtrudeTheTop(ChiselBoxComponent box)
        {
            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(0.5f);
            ChiselExtrudeTool.FinishDrag();
            Update();
            return Extruded().Single();
        }

        // Match Surface on: the extruded sides take the material and UV scale of the face they come from
        [Test]
        public void MatchSurfaceOn_TheExtrudedBrushTakesTheFacesMaterialAndUVScale()
        {
            var box = Box();
            ScaleUVs(box);
            var extruded = ExtrudeTheTop(box);
            foreach (var surface in extruded.SurfaceDefinition.surfaces)
            {
                Assert.That(surface.RenderMaterial, Is.EqualTo(faceMaterial));
                Assert.That(Vector2.Distance(ScaleOf(surface), new Vector2(3, 4)), Is.LessThan(1e-4f), $"its uv scale {ScaleOf(surface)}");
            }
        }

        // Match Surface off: the active material and the default UV scale, what the overlay shows
        [Test]
        public void MatchSurfaceOff_TheExtrudedBrushGetsTheActiveMaterialAndTheDefaultUVScale()
        {
            using var preferences = new TestPreferences();
            var defaultUVScale = ChiselEditorSettings.DefaultUVScale;
            var active = MaterialAsset("Active");
            try
            {
                ChiselEditorSettings.MatchSurface   = false;
                ChiselEditorSettings.DefaultUVScale = 2;
                ChiselSurfaceBrowserPrefs.ActiveMaterial = active;
                var box = Box();
                ScaleUVs(box);
                Assert.That(ChiselExtrudeOverlay.ShownMaterial, Is.EqualTo(active), "the overlay shows the active material");

                var extruded = ExtrudeTheTop(box);
                foreach (var surface in extruded.SurfaceDefinition.surfaces)
                {
                    Assert.That(surface.RenderMaterial, Is.EqualTo(active));
                    Assert.That(Vector2.Distance(ScaleOf(surface), new Vector2(2, 2)), Is.LessThan(1e-4f), $"its uv scale {ScaleOf(surface)}");
                }
            }
            finally
            {
                ChiselEditorSettings.DefaultUVScale = defaultUVScale;
            }
        }

        // Without an active material the overlay shows the default wall material, the one an extruded brush keeps
        [Test]
        public void WithoutAnActiveMaterial_TheOverlayShowsTheMaterialTheBrushKeeps()
        {
            using var preferences = new TestPreferences();
            ChiselEditorSettings.MatchSurface = false;
            ChiselSurfaceBrowserPrefs.ActiveMaterial = null;
            var extruded = ExtrudeTheTop(Box());
            Assert.That(ChiselExtrudeOverlay.ShownMaterial, Is.EqualTo(ChiselProjectSettings.DefaultWallMaterial));
            foreach (var surface in extruded.SurfaceDefinition.surfaces)
                Assert.That(surface.RenderMaterial, Is.EqualTo(ChiselExtrudeOverlay.ShownMaterial));
        }

        // A material picked in the overlay becomes the active one
        [Test]
        public void AMaterialPickedInTheOverlay_IsTheActiveOne()
        {
            using var preferences = new TestPreferences();
            var picked = MaterialAsset("Picked");
            ChiselExtrudeOverlay.Pick(picked);
            Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(picked));
        }

        // The overlay is shown while the Extrude tool is in use, and only then
        [Test]
        public void TheOverlay_IsShownWithTheTool()
        {
            var overlay = new ChiselExtrudeOverlay();
            var context = ToolManager.activeContextType;
            var tool    = ToolManager.activeToolType;
            try
            {
                ToolManager.SetActiveContext<GameObjectToolContext>();
                ToolManager.SetActiveTool<ChiselMovePivotTool>();
                Assert.That(overlay.visible, Is.False, "another tool");
                ToolManager.SetActiveTool<ChiselExtrudeTool>();
                Assert.That(overlay.visible, Is.True, "the Extrude tool");
            }
            finally
            {
                ToolManager.SetActiveContext(context);
                ToolManager.SetActiveTool(tool);
            }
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

        // With an operation chosen, the brush has it out of the face and into it; back on automatic it adds or cuts again
        [Test]
        public void AChosenOperation_IsUsedWhicheverWayTheFaceIsDragged([Values] CSGOperationType operation)
        {
            var box = Box();
            ChiselExtrudeTool.ForceOperation = operation;
            ChiselExtrudeTool.BeginDrag(new List<ChiselExtrudeTool.Face> { FaceFacing(box, Vector3.up) });
            ChiselExtrudeTool.DragTo(0.25f);
            Assert.That(Extruded().Single().Operation, Is.EqualTo(operation), "out of the face");
            ChiselExtrudeTool.DragTo(-0.25f);
            Assert.That(Extruded().Single().Operation, Is.EqualTo(operation), "into it");
            ChiselExtrudeTool.ForceOperation = null;
            ChiselExtrudeTool.DragTo(-0.5f);
            Assert.That(Extruded().Single().Operation, Is.EqualTo(CSGOperationType.Subtractive), "automatic");
            ChiselExtrudeTool.FinishDrag();
        }

        // The tool starts on automatic each time it is picked, as drawing a shape does
        [Test]
        public void PickingTheTool_StartsOnAutomatic()
        {
            var tool = ScriptableObject.CreateInstance<ChiselExtrudeTool>();
            try
            {
                ChiselExtrudeTool.ForceOperation = CSGOperationType.Additive;
                tool.OnActivated();
                Assert.That(ChiselExtrudeTool.ForceOperation, Is.Null);
            }
            finally
            {
                Object.DestroyImmediate(tool);
            }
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
