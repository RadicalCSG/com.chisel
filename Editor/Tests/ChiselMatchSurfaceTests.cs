using System.Collections.Generic;
using System.Linq;
using Chisel.Components;
using Chisel.Core;
using NUnit.Framework;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // Match Surface: a brush drawn on a Chisel surface takes that surface's material and UV scale; with it off, or drawn
    // anywhere else, it gets the active material and the default UV scale
    [TestFixture]
#if UNITY_6000_7_OR_NEWER
    [Unity.Scripting.LifecycleManagement.NoAutoStaticsCleanup]
#endif
    public sealed class ChiselMatchSurfaceTests
    {
        const string kFolder = "Assets/__ChiselMatchSurfaceTests";

        readonly List<GameObject> objects = new();
        TestPreferences preferences;
        bool  savedMatchSurface;
        float savedDefaultUVScale;
        Material active, floorMaterial;

        [SetUp]
        public void SetUp()
        {
            preferences = new TestPreferences();
            savedMatchSurface   = ChiselEditorSettings.MatchSurface;
            savedDefaultUVScale = ChiselEditorSettings.DefaultUVScale;
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            active = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(active, kFolder + "/Active.mat");
            floorMaterial = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(floorMaterial, kFolder + "/Floor.mat");
            ChiselSurfaceBrowserPrefs.ActiveMaterial = active;
            ChiselEditorSettings.DefaultUVScale      = 2;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var go in objects)
                if (go) Object.DestroyImmediate(go);
            objects.Clear();
            AssetDatabase.DeleteAsset(kFolder);
            preferences?.Dispose();
            ChiselEditorSettings.MatchSurface   = savedMatchSurface;
            ChiselEditorSettings.DefaultUVScale = savedDefaultUVScale;
        }

        ChiselBoxComponent Box(string name, Transform parent = null)
        {
            var box = new GameObject(name).AddComponent<ChiselBoxComponent>();
            if (parent)
                box.transform.SetParent(parent, false);
            else
                objects.Add(box.gameObject);
            box.OnValidate();
            return box;
        }

        static Vector2 ScaleOf(ChiselSurface surface)
        {
            surface.surfaceDetails.UV0.Decompose(out _, out _, out var scale);
            return scale;
        }

        // a surface with the floor's material and a uv scale of 3 by 4
        ChiselSurface FloorSurface()
        {
            var floor   = Box("floor");
            var surface = floor.SurfaceDefinition.surfaces[0];
            surface.SetMaterial(floorMaterial);
            var uv0 = surface.surfaceDetails.UV0;
            uv0.Decompose(out var translation, out var rotation, out _);
            surface.surfaceDetails.UV0 = UVMatrix.TRS(translation, uv0.PlaneNormal, rotation, new Vector2(3, 4));
            return surface;
        }

        static void AssertEverySurface(ChiselGeneratorComponent generator, Material material, Vector2 scale)
        {
            foreach (var surface in generator.SurfaceDefinition.surfaces)
            {
                Assert.That(surface.RenderMaterial, Is.EqualTo(material), "its material");
                Assert.That(Vector2.Distance(ScaleOf(surface), scale), Is.LessThan(1e-4f), $"its uv scale {ScaleOf(surface)}");
            }
        }

        [Test]
        public void DrawnOnASurface_ABrushTakesItsMaterialAndUVScale()
        {
            ChiselEditorSettings.MatchSurface = true;
            var beneath = FloorSurface();
            var box     = Box("box");

            ChiselMatchSurface.ApplyTo(box, beneath);

            AssertEverySurface(box, floorMaterial, new Vector2(3, 4));
        }

        [Test]
        public void MatchSurfaceOff_ABrushGetsTheActiveMaterialAndTheDefaultUVScale()
        {
            ChiselEditorSettings.MatchSurface = false;
            var beneath = FloorSurface();
            var box     = Box("box");

            ChiselMatchSurface.ApplyTo(box, beneath);

            AssertEverySurface(box, active, new Vector2(2, 2));
        }

        // on the grid or a plain mesh there is no Chisel surface beneath it
        [Test]
        public void NotDrawnOnASurface_ABrushGetsTheActiveMaterialAndTheDefaultUVScale()
        {
            ChiselEditorSettings.MatchSurface = true;
            var box = Box("box");

            ChiselMatchSurface.ApplyTo(box, null);

            AssertEverySurface(box, active, new Vector2(2, 2));
        }

        // a polygon decal drawn with Match Surface on looks like its surface, to be extruded from it
        [Test]
        public void MatchSurfaceOn_ADecalTakesItsSurfacesMaterial()
        {
            ChiselEditorSettings.MatchSurface = true;
            Assert.That(ChiselMatchSurface.DecalMaterial(floorMaterial), Is.EqualTo(floorMaterial));
        }

        [Test]
        public void MatchSurfaceOff_ADecalGetsTheActiveMaterial()
        {
            ChiselEditorSettings.MatchSurface = false;
            Assert.That(ChiselMatchSurface.DecalMaterial(floorMaterial), Is.EqualTo(active));
        }

        // off unless turned on: a drawn decal gets the active material, and a brush doesn't take a surface's
        [Test]
        public void MatchSurface_IsOffByDefault()
        {
            const string kKey = "MatchSurface";
            var stored = EditorPrefs.HasKey(kKey) ? EditorPrefs.GetBool(kKey) : (bool?)null;
            try
            {
                EditorPrefs.DeleteKey(kKey);
                ChiselEditorSettings.Load();
                Assert.That(ChiselEditorSettings.MatchSurface, Is.False);
            }
            finally
            {
                if (stored.HasValue)
                    EditorPrefs.SetBool(kKey, stored.Value);
                ChiselEditorSettings.Load();
            }
        }

        // a material picked in the polygon decal overlay is what a drawn decal gets: the active one, with Match Surface off
        [Test]
        public void AMaterialPickedForDrawing_IsTheActiveOne_AndMatchSurfaceTurnsOff()
        {
            ChiselEditorSettings.DefaultUVScale = savedDefaultUVScale;   // the pick saves the settings
            ChiselEditorSettings.MatchSurface   = true;
            try
            {
                ChiselPolygonDecalOverlay.PickForDrawing(floorMaterial);
                Assert.That(ChiselSurfaceBrowserPrefs.ActiveMaterial, Is.EqualTo(floorMaterial));
                Assert.That(ChiselEditorSettings.MatchSurface, Is.False);
                Assert.That(ChiselMatchSurface.DecalMaterial(active), Is.EqualTo(floorMaterial), "drawn on another surface");
            }
            finally
            {
                ChiselEditorSettings.MatchSurface = savedMatchSurface;
                ChiselEditorSettings.Save();
            }
        }

        [Test]
        public void WithoutAnActiveMaterial_ADecalTakesItsSurfacesMaterial()
        {
            ChiselEditorSettings.MatchSurface = false;
            ChiselSurfaceBrowserPrefs.ActiveMaterial = null;
            Assert.That(ChiselMatchSurface.DecalMaterial(floorMaterial), Is.EqualTo(floorMaterial));
        }

        // the polygon decal overlay always shows a material: the surface's under the mouse, else what a new brush gets
        [Test]
        public void TheDecalOverlay_ShowsTheSurfacesMaterial_OrElseTheOneForNewBrushes()
        {
            ChiselEditorSettings.MatchSurface = true;
            Assert.That(ChiselPolygonDecalOverlay.ShownMaterial(floorMaterial), Is.EqualTo(floorMaterial), "over a surface");
            Assert.That(ChiselPolygonDecalOverlay.ShownMaterial(null), Is.EqualTo(active), "over none");
            ChiselSurfaceBrowserPrefs.ActiveMaterial = null;
            Assert.That(ChiselPolygonDecalOverlay.ShownMaterial(null), Is.EqualTo(ChiselProjectSettings.DefaultWallMaterial), "without an active one");
        }

        // what a new brush gets when it doesn't match a surface: the active material, the default wall material when
        // there is none
        [Test]
        public void ANewBrushesMaterial_IsTheActiveOne_OrTheDefaultWallMaterial()
        {
            Assert.That(ChiselActiveMaterial.ForNewBrushes, Is.EqualTo(active));
            ChiselSurfaceBrowserPrefs.ActiveMaterial = null;
            Assert.That(ChiselActiveMaterial.ForNewBrushes, Is.EqualTo(ChiselProjectSettings.DefaultWallMaterial));
        }

        // where drawing starts on a Chisel brush, the surface of that brush there is known
        [Test]
        public void WhereABrushIsHit_ItsSurfaceIsKnown()
        {
            var root  = new GameObject("match surface test");
            objects.Add(root);
            var model = root.AddComponent<ChiselModelComponent>();
            var floor = Box("floor", root.transform);
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
            var brush = (CSGTreeBrush)floor.TopTreeNode;
            Assert.That(brush.Valid, Is.True, "the floor's brush");
            var polygons = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value.polygons.Length;
            Assert.That(polygons, Is.GreaterThan(1));

            for (int p = 0; p < polygons; p++)
            {
                var hit = new ChiselIntersection
                {
                    model             = model,
                    treeNode          = floor,
                    brushIntersection = new CSGTreeBrushIntersection { brush = brush, surfaceIndex = p }
                };

                var intersection = new PlaneIntersection(hit);

                var expected = floor.SurfaceDefinition.surfaces[ChiselTrimDecals.SurfaceOf(brush, p)];
                Assert.That(intersection.surface, Is.SameAs(expected), $"polygon {p}");
            }
        }

        // the create tool gives the box it makes the surface's material and UV scale
        [Test]
        public void ABoxDrawnOnASurface_TakesItsMaterialAndUVScale()
        {
            ChiselEditorSettings.MatchSurface = true;
            var beneath = FloorSurface();
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselBoundsPlacementToolInstance<ChiselBoxPlacementTool, ChiselBoxDefinition, ChiselBoxComponent>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, "the box's create tool");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = new GameObject("match surface model").AddComponent<ChiselModelComponent>();
            objects.Add(model.gameObject);
            try
            {
                var box = tool.Create(Matrix4x4.identity, new Bounds(new Vector3(0, 0.5f, 0), Vector3.one), 1, model, PlacementFlags.None, beneath);

                AssertEverySurface(box, floorMaterial, new Vector2(3, 4));
            }
            finally
            {
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }

        // a drawn shape has its material and UV scale when it is made, not first when its height is next dragged
        [Test]
        public void AShapeDrawnOnASurface_HasItsMaterialAndUVScaleFromTheStart([Values] bool matchSurface)
        {
            ChiselEditorSettings.MatchSurface = matchSurface;
            AssertFromTheStart<ChiselExtrudedShapePlacementTool, ChiselExtrudedShapeDefinition, ChiselExtrudedShapeComponent>(matchSurface);
            AssertFromTheStart<ChiselPathedStairsPlacementTool, ChiselPathedStairsDefinition, ChiselPathedStairsComponent>(matchSurface);
        }

        void AssertFromTheStart<Tool, Definition, Component>(bool matchSurface)
            where Tool       : ChiselShapePlacementTool<Definition>
            where Definition : IChiselNodeGenerator, new()
            where Component  : ChiselNodeGeneratorComponent<Definition>
        {
            var beneath = FloorSurface();
            var tool = ChiselGeneratorManager.s_GeneratorModes.OfType<ChiselShapePlacementToolInstance<Tool, Definition, Component>>().FirstOrDefault();
            Assert.That(tool, Is.Not.Null, $"the create tool of {typeof(Component).Name}");
            var activeModel = ChiselModelManager.Instance.ActiveModel;
            var model       = new GameObject("match surface model").AddComponent<ChiselModelComponent>();
            objects.Add(model.gameObject);
            Undo.IncrementCurrentGroup();
            try
            {
                var shape = new Curve2D(new[]
                {
                    new CurveControlPoint2D(new Vector2(0, 0)), new CurveControlPoint2D(new Vector2(0, 2)),
                    new CurveControlPoint2D(new Vector2(2, 2)), new CurveControlPoint2D(new Vector2(2, 0))
                });

                var generator = tool.Create(Matrix4x4.identity, shape, 1, model, beneath);

                Assert.That(generator.SurfaceDefinition?.surfaces, Is.Not.Null.And.Not.Empty, $"surfaces of {typeof(Component).Name}");
                AssertEverySurface(generator, matchSurface ? floorMaterial : active, matchSurface ? new Vector2(3, 4) : new Vector2(2, 2));
            }
            finally
            {
                // takes the shape back out of the undo history too, or a later redo makes it again
                tool.StopDrawing();
                if (activeModel)
                    ChiselModelManager.Instance.ActiveModel = activeModel;
            }
        }
    }
}
