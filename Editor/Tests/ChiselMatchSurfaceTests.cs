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
        readonly Dictionary<string, string> savedPrefs = new();
        bool  savedMatchSurface;
        float savedDefaultUVScale;
        Material active, floorMaterial;

        [SetUp]
        public void SetUp()
        {
            foreach (var key in ChiselSurfaceBrowserPrefs.StorageKeys)
                savedPrefs[key] = EditorPrefs.GetString(key, null);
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
            foreach (var (key, value) in savedPrefs)
            {
                if (value == null) EditorPrefs.DeleteKey(key);
                else EditorPrefs.SetString(key, value);
            }
            savedPrefs.Clear();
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

            ChiselMatchSurface.GiveTo(box, beneath);

            AssertEverySurface(box, floorMaterial, new Vector2(3, 4));
        }

        [Test]
        public void MatchSurfaceOff_ABrushGetsTheActiveMaterialAndTheDefaultUVScale()
        {
            ChiselEditorSettings.MatchSurface = false;
            var beneath = FloorSurface();
            var box     = Box("box");

            ChiselMatchSurface.GiveTo(box, beneath);

            AssertEverySurface(box, active, new Vector2(2, 2));
        }

        // on the grid or a plain mesh there is no Chisel surface beneath it
        [Test]
        public void NotDrawnOnASurface_ABrushGetsTheActiveMaterialAndTheDefaultUVScale()
        {
            ChiselEditorSettings.MatchSurface = true;
            var box = Box("box");

            ChiselMatchSurface.GiveTo(box, null);

            AssertEverySurface(box, active, new Vector2(2, 2));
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
    }
}
