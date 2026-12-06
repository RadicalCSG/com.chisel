using System.Collections.Generic;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // The surface, UV and paint tools leave a locked generator (ChiselEditability) as it is
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    // its statics are tables, filled once and never changed
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselLockedToolsTests
    {
        readonly List<GameObject> made = new();

        [TearDown]
        public void TearDown()
        {
            foreach (var go in made)
            {
                if (go)
                    Object.DestroyImmediate(go);
            }
            made.Clear();
        }

        ChiselBoxComponent Box(bool locked)
        {
            var go = new GameObject(locked ? "Locked" : "Editable");
            made.Add(go);
            var box = go.AddComponent<ChiselBoxComponent>();
            if (locked)
                go.hideFlags = HideFlags.NotEditable;
            return box;
        }

        static SurfaceReference SurfaceOf(ChiselGeneratorComponent generator, int index) => new(generator, index, default, index);

        [Test]
        public void ADraggedMaterial_GoesOnlyOnSurfacesThatArentLocked()
        {
            var locked   = SurfaceOf(Box(true), 0);
            var editable = SurfaceOf(Box(false), 0);
            var surfaces = new List<SurfaceReference> { locked, editable };

            Assert.That(ChiselDragAndDropMaterial.Targets(surfaces, locked, true, false, null), Is.EquivalentTo(new[] { editable }));
            Assert.That(ChiselDragAndDropMaterial.Targets(surfaces, locked, false, false, null), Is.Empty);
        }

        static void UpdateHierarchy()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        // The top of a box in a model, as the UV tools get it from the surface selection
        SurfaceReference TopOfBoxInAModel(bool locked)
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.AddComponent<ChiselModelComponent>();
            var box = Box(locked);
            box.transform.SetParent(model.transform, false);
            UpdateHierarchy();
            var brush = (CSGTreeBrush)box.TopTreeNode;
            ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (mesh.localPlanes[p].y > 0.99f)
                    return new SurfaceReference(box, mesh.polygons[p].descriptionIndex, brush, p);
            }
            Assert.Fail("the box has no top");
            return null;
        }

        // Whether a UV tool, dragged over the surface the drag started on, changes its texture coordinates
        bool UVToolChanges(bool locked, System.Action tool)
        {
            var surface  = TopOfBoxInAModel(locked);
            var before   = surface.UV0;
            var nodes    = ChiselUVToolCommon.s_SelectedNodes;
            var surfaces = ChiselUVToolCommon.s_SelectedSurfaceReferences;
            var matrices = ChiselUVToolCommon.s_SelectedUVMatrices;
            var hotspots = ChiselUVToolCommon.s_SelectedHotspots;
            try
            {
                ChiselUVToolCommon.s_SelectedNodes             = new ChiselNodeComponent[] { surface.node };
                ChiselUVToolCommon.s_SelectedSurfaceReferences = new[] { surface };
                ChiselUVToolCommon.s_SelectedUVMatrices        = new[] { before };
                ChiselUVToolCommon.s_SelectedHotspots          = new[] { surface.SurfaceDetails.hotspot };
                tool();
            }
            finally
            {
                ChiselUVToolCommon.s_SelectedNodes             = nodes;
                ChiselUVToolCommon.s_SelectedSurfaceReferences = surfaces;
                ChiselUVToolCommon.s_SelectedUVMatrices        = matrices;
                ChiselUVToolCommon.s_SelectedHotspots          = hotspots;
            }
            return !surface.UV0.Equals(before);
        }

        static readonly System.Action[] kUVTools =
        {
            () => ChiselUVMoveTool.TranslateSurfacesInWorldSpace(new Vector3(0.5f, 0, 0.25f)),
            () => ChiselUVRotateTool.RotateSurfacesInWorldSpace(Vector3.zero, Vector3.up, 30),
            () => ChiselUVScaleTool.ScaleSurfacesInWorldSpace(Vector3.zero, Vector3.up, 2),
        };

        // The UV move, rotate and scale tools
        [Test]
        public void TheUVTools_DontChangeALockedSurface([Values(0, 1, 2)] int tool)
        {
            Assume.That(UVToolChanges(false, kUVTools[tool]), Is.True, "the tool changes a surface that isn't locked");
            Assert.That(UVToolChanges(true, kUVTools[tool]), Is.False);
        }

        [Test]
        public void ALockedGenerator_IsNotPaintable()
        {
            var mode = ChiselPaintTool.s_ModeName;
            try
            {
                ChiselPaintTool.s_ModeName = ChiselPaintBrush.kDisplacementName;
                Assume.That(ChiselPaintTool.Paintable(new ChiselPaintTool.Hit { valid = true, generator = Box(false) }), Is.True);
                Assert.That(ChiselPaintTool.Paintable(new ChiselPaintTool.Hit { valid = true, generator = Box(true) }), Is.False);
            }
            finally
            {
                ChiselPaintTool.s_ModeName = mode;
            }
        }

        [Test]
        public void ALockedGenerator_KeepsItsPaint_WhenItsPaintSpacingChanges()
        {
            var model = new GameObject("Model");
            made.Add(model);
            model.AddComponent<ChiselModelComponent>();
            var box = Box(false);
            box.transform.SetParent(model.transform, false);
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            var paint = ChiselPaintBrush.PaintFor(box, 0, ChiselPaintMode.Color("Color"));
            Assume.That(paint, Is.Not.Null);
            box.SurfaceDefinition.surfaces[0].paintSpacing = paint.spacing * 2;
            box.gameObject.hideFlags = HideFlags.NotEditable;

            SurfaceDetailsPropertyDrawer.Respace(new List<SurfaceReference> { SurfaceOf(box, 0) }, "Paint Spacing");

            Assert.That(box.GetSurfacePaint(0, ChiselPaintAttribute.Color), Is.SameAs(paint));
        }

        // Lock texture to object toggled on a locked surface: its texture isn't carried over to the other space
        [Test]
        public void ALockedSurface_KeepsItsTexture_WhenTextureLockIsToggled()
        {
            var surface  = SurfaceOf(Box(true), 0);
            var surfaces = new[] { surface };
            var wasWorld = ChiselTextureLockEdit.WorldSpaceOf(surfaces);
            var details  = surface.SurfaceDetails;
            details.detailFlags ^= SurfaceDetailFlags.TextureIsInWorldSpace;
            surface.SurfaceDetails = details;
            var before = surface.UV0;

            Assert.That(ChiselTextureLockEdit.KeepLook(surfaces, wasWorld, "Lock Texture"), Is.False);
            Assert.That(surface.UV0, Is.EqualTo(before));
        }
    }
}
