using System.Collections.Generic;
using Chisel.Components;
using Chisel.Components.Tests;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;

namespace Chisel.Editors.Tests
{
    // A hotspot edit to one surface of a group goes to every surface of the group (ChiselHotspotGroupEdit.Spread)
    [TestFixture]
    public class ChiselHotspotGroupEditTests
    {
        const string kFolder = "Assets/__ChiselHotspotGroupEditTests";

        readonly List<GameObject> roots = new();
        ChiselHotspotLayout layout;
        Material material;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            layout = ScriptableObject.CreateInstance<ChiselHotspotLayout>();
            layout.size = new Vector2Int(2048, 2048);
            layout.pixelsPerUnit = 256;
            layout.tiles = new List<HotspotTile>
            {
                new() { id = 1, name = "A1", points = new[] { new Vector2Int(0, 0), new Vector2Int(512, 0), new Vector2Int(512, 512), new Vector2Int(0, 512) } },
                new() { id = 2, name = "B1", points = new[] { new Vector2Int(1024, 0), new Vector2Int(2048, 0), new Vector2Int(2048, 512), new Vector2Int(1024, 512) } },
            };
            if (!AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(material, kFolder + "/hotspot.mat");
            material.AddMetadataOfType<ChiselSurfaceMetadata>().hotspotLayout = layout;
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var root in roots)
                if (root) Object.DestroyImmediate(root);
            roots.Clear();
            Update();
            AssetDatabase.DeleteAsset(kFolder);
            if (layout)
                Object.DestroyImmediate(layout);
        }

        static void Update()
        {
            for (int i = 0; i < 3; i++)
            {
                ChiselNodeHierarchyManager.Update();
                ChiselModelManager.Instance.UpdateModels();
            }
        }

        ChiselModelComponent Model()
        {
            var root = new GameObject("hotspot group edit test");
            roots.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        ChiselBoxComponent Box(ChiselModelComponent model, float3 min, float3 max)
        {
            var go = new GameObject("box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            if (math.any(min > box.Max)) { box.Max = max; box.Min = min; }
            else                         { box.Min = min; box.Max = max; }
            Update();
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(material);
            box.OnValidate();
            Update();
            return box;
        }

        // The face of a generator's brush toward -z
        static SurfaceReference FrontOf(ChiselGeneratorComponent generator)
        {
            var brush = (CSGTreeBrush)generator.TopTreeNode;
            var blob = BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh);
            ref var mesh = ref blob.Value;
            var best = -1; var bestZ = float.PositiveInfinity;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                var z = 0f;
                for (int e = 0; e < mesh.polygons[p].edgeCount; e++)
                    z += mesh.localVertices[mesh.halfEdges[mesh.polygons[p].firstEdge + e].vertexIndex].z;
                z /= mesh.polygons[p].edgeCount;
                if (z < bestZ) { bestZ = z; best = p; }
            }
            return new SurfaceReference(generator, mesh.polygons[best].descriptionIndex, brush, best);
        }

        static void SetSeed(SurfaceReference surface, uint seed)
        {
            var details = surface.SurfaceDetails;
            details.hotspot.seed = seed;
            surface.SurfaceDetails = details;
        }

        // Two boxes side by side, their fronts one group; a third one apart
        (SurfaceReference left, SurfaceReference right, SurfaceReference apart) Fronts()
        {
            var model = Model();
            var left  = Box(model, new float3(-2, 0, -0.125f), new float3(0, 2, 0.125f));
            var right = Box(model, new float3(0, 0, -0.125f), new float3(2, 2, 0.125f));
            var apart = Box(model, new float3(10, 0, -0.125f), new float3(12, 2, 0.125f));
            Update();
            return (FrontOf(left), FrontOf(right), FrontOf(apart));
        }

        static int DrawnTileOf(SurfaceReference surface, out Material material)
        {
            Assert.That(ChiselHotspotGroupEdit.TryGetDrawnTile(surface, out var drawn), Is.True, "no tile is known");
            material = drawn.material;
            return drawn.id;
        }

        // The tile a surface is drawn with: the one it keeps, or else the one matching chose; a square front takes A1 by
        // itself, but the two that are mapped together are twice as wide as high, and are drawn with B1
        [Test]
        public void TheDrawnTile_IsTheOneOfItsGroup_AndThePinnedOne()
        {
            var (left, right, apart) = Fronts();
            Assert.That(DrawnTileOf(apart, out var material), Is.EqualTo(1), "by itself");
            Assert.That(material, Is.EqualTo(this.material));
            Assert.That(DrawnTileOf(left, out _), Is.EqualTo(2), "in a group");
            Assert.That(DrawnTileOf(right, out _), Is.EqualTo(2), "in a group");

            var details = apart.SurfaceDetails;
            details.hotspot.pinnedTile = 2;
            apart.SurfaceDetails = details;
            Update();
            Assert.That(DrawnTileOf(apart, out _), Is.EqualTo(2), "pinned");
        }

        // A preview draws the tile from before the update that chooses another: it is drawn again after an update that did
        [Test]
        public void ThePreviewOfATile_IsDrawnAgain_OnlyWhenAnUpdateChangedTheTile()
        {
            var (left, _, apart) = Fronts();
            ChiselHotspotGroupEdit.TryGetDrawnTile(apart, out var drawn);
            HotspotTilePreviews.Drawn(apart, drawn);
            Assert.That(HotspotTilePreviews.IsCurrent(apart), Is.True);

            left.node.SetDirty();
            Update();
            Assert.That(HotspotTilePreviews.IsCurrent(apart), Is.True, "another brush was rebuilt");

            var details = apart.SurfaceDetails;
            details.hotspot.pinnedTile = 2;
            apart.SurfaceDetails = details;
            Update();
            Assert.That(HotspotTilePreviews.IsCurrent(apart), Is.False, "it has another tile");
        }

        // A surface hotspots don't cut has no triangles of its own for its collider: what is drawn is counted
        [Test]
        public void UncutTriangles_CountTheSurfacesThatAreNotCut()
        {
            Box(Model(), new float3(0, 0, 0), new float3(2, 2, 2));
            var camera = new GameObject("hotspot group edit test camera");
            roots.Add(camera);
            try
            {
                var summary = ChiselHotspotDiagnosticsView.Capture(camera.AddComponent<Camera>(), HotspotDiagnosticMode.Density);
                Assert.That(summary.surfaces, Is.EqualTo(6));
                Assert.That(summary.uncutTriangles, Is.EqualTo(12), "two for each side of the box");
            }
            finally { ChiselHotspotDiagnosticsView.ClearCaptures(); }
        }

        // The meshes of a view are made when a Scene view first draws it, and let go of when none does anymore
        [Test]
        public void TheDiagnosticsMeshes_AreKept_OnlyWhileASceneViewShowsThem()
        {
            Box(Model(), new float3(0, 0, 0), new float3(2, 2, 2));
            var sceneView = TestSceneView.Open();
            try
            {
                ChiselDrawModes.HandleDrawMode(sceneView);
                Paint(sceneView);
                Assert.That(ChiselHotspotDiagnosticsView.MeshCountOf(HotspotDiagnosticMode.Density), Is.Zero);

                sceneView.cameraMode = new SceneView.CameraMode { drawMode = DrawCameraMode.UserDefined, name = "Hotspot Density", section = "Chisel" };
                Paint(sceneView);
                Assert.That(ChiselHotspotDiagnosticsView.MeshCountOf(HotspotDiagnosticMode.Density), Is.GreaterThan(0));
                Assert.That(ChiselHotspotDiagnosticsView.SummaryOf(HotspotDiagnosticMode.Density).surfaces, Is.EqualTo(6));

                sceneView.cameraMode = SceneView.GetBuiltinCameraMode(DrawCameraMode.Textured);
                Paint(sceneView);
                Assert.That(ChiselHotspotDiagnosticsView.MeshCountOf(HotspotDiagnosticMode.Density), Is.Zero);
            }
            finally { TestSceneView.Close(sceneView); }

            static void Paint(SceneView view)
            {
                view.SendEvent(new Event { type = EventType.Layout });
                view.SendEvent(new Event { type = EventType.Repaint });
            }
        }

        // Connected surfaces are measured against the tile they are drawn with, not the one each would take by itself: B1,
        // here of 512 pixels a unit, lies over the 4 units of the two fronts with its 1024 pixels
        [Test]
        public void TheDiagnostics_MeasureAGroupAgainstItsTile()
        {
            var tile = layout.tiles[1];
            tile.pixelsPerUnit = 512;
            layout.tiles[1] = tile;
            var model = Model();
            var boxes = new[] { Box(model, new float3(-2, 0, -0.125f), new float3(0, 2, 0.125f)), Box(model, new float3(0, 0, -0.125f), new float3(2, 2, 0.125f)) };
            foreach (var box in boxes)
            {
                var front = FrontOf(box).descriptionIndex;
                for (int s = 0; s < box.SurfaceDefinition.surfaces.Length; s++)
                {
                    if (s != front)
                        box.SurfaceDefinition.surfaces[s].SetMaterial(ChiselProjectSettings.DefaultWallMaterial);
                }
                box.OnValidate();
            }
            Update();
            Assume.That(DrawnTileOf(FrontOf(boxes[0]), out _), Is.EqualTo(2));

            var camera = new GameObject("camera", typeof(Camera));
            roots.Add(camera);
            try
            {
                var summary = ChiselHotspotDiagnosticsView.Capture(camera.GetComponent<Camera>(), HotspotDiagnosticMode.Density);
                Assert.That(summary.grouped, Is.EqualTo(2));
                Assert.That(summary.leastDensity, Is.EqualTo(0.5).Within(1e-3));
                Assert.That(summary.mostDensity,  Is.EqualTo(0.5).Within(1e-3));
            }
            finally
            {
                ChiselHotspotDiagnosticsView.ClearCaptures();
            }
        }

        // A tile of another sheet comes with that sheet's layout and material
        [Test]
        public void TheDrawnTile_OfAnotherSheet_HasThatSheetsLayout()
        {
            var sheetLayout = ScriptableObject.CreateInstance<ChiselHotspotLayout>();
            try
            {
                sheetLayout.size = new Vector2Int(1024, 1024);
                sheetLayout.tiles = new List<HotspotTile> { new() { id = 7, name = "S", points = new[] { new Vector2Int(0, 0), new Vector2Int(512, 0), new Vector2Int(512, 512), new Vector2Int(0, 512) } } };
                var sheet = new Material(ChiselProjectSettings.DefaultWallMaterial);
                AssetDatabase.CreateAsset(sheet, kFolder + "/sheet.mat");
                sheet.AddMetadataOfType<ChiselSurfaceMetadata>().hotspotLayout = sheetLayout;
                material.GetMetadataOfType<ChiselSurfaceMetadata>().hotspotSheets = new List<Material> { sheet };

                var front = FrontOf(Box(Model(), new float3(0, 0, 0), new float3(2, 2, 0.25f)));
                var details = front.SurfaceDetails;
                details.hotspot.pinnedTile  = 7;
                details.hotspot.pinnedSheet = 1;
                front.SurfaceDetails = details;
                Update();
                Assert.That(ChiselHotspotGroupEdit.TryGetDrawnTile(front, out var drawn), Is.True);
                Assert.That((drawn.id, drawn.layout, drawn.material), Is.EqualTo((7, sheetLayout, sheet)));
            }
            finally
            {
                foreach (var root in roots)
                    if (root) Object.DestroyImmediate(root);
                Update();
                Object.DestroyImmediate(sheetLayout);
            }
        }

        [Test]
        public void ASurfaceWithoutAHotspotMaterial_HasNoDrawnTile()
        {
            material.GetMetadataOfType<ChiselSurfaceMetadata>().hotspotLayout = null;
            Assert.That(ChiselHotspotGroupEdit.TryGetDrawnTile(FrontOf(Box(Model(), new float3(0, 0, 0), new float3(2, 2, 1))), out _), Is.False);
            Assert.That(ChiselHotspotGroupEdit.TryGetDrawnTile(null, out _), Is.False);
        }

        // Where a tile is in its texture: pixels down from the top left, uvs up from the bottom left
        [Test]
        public void ATilesUVs_AreItsPartOfTheTexture()
        {
            Assert.That(HotspotTileChoice.UVsOf(layout, 2), Is.EqualTo(new Rect(0.5f, 0.75f, 0.5f, 0.25f)));
            Assert.That(HotspotTileChoice.UVsOf(layout, 99), Is.EqualTo(Rect.zero), "no such tile");
        }

        // Fitting scales an ordinary texture: it is offered as long as one of the surfaces has one
        [Test]
        public void Fit_IsOnlyOffered_WithAnOrdinarySurface()
        {
            var model = Model();
            var hotspot  = FrontOf(Box(model, new float3(0, 0, 0), new float3(2, 2, 1)));
            var ordinary = FrontOf(Box(model, new float3(5, 0, 0), new float3(7, 2, 1)));
            ordinary.Surface.SetMaterial(ChiselProjectSettings.DefaultWallMaterial);
            Assert.That(ChiselUVToolCommon.OffersFit(new List<SurfaceReference> { hotspot }), Is.False);
            Assert.That(ChiselUVToolCommon.OffersFit(new List<SurfaceReference> { hotspot, ordinary }), Is.True);
            Assert.That(ChiselUVToolCommon.OffersFit(new List<SurfaceReference> { ordinary }), Is.True);
        }

        [Test]
        public void AnEditToOneSurfaceOfAGroup_GoesToTheOthers_NotToASurfaceApart()
        {
            var (left, right, apart) = Fronts();
            var apartSeed = apart.SurfaceDetails.hotspot.seed;
            SetSeed(left, 1234);
            Assert.That(ChiselHotspotGroupEdit.Spread(new[] { left }), Is.True, "something changed");
            Assert.That(right.SurfaceDetails.hotspot.seed, Is.EqualTo(1234u), "the other surface of the group");
            Assert.That(apart.SurfaceDetails.hotspot.seed, Is.EqualTo(apartSeed), "the surface apart");
        }

        // A generator's surface is spread over several faces, each in a group of its own: an edit to the surface, through
        // any of them, goes to the groups of all of them
        [Test]
        public void AnEditToASurfaceOfSeveralFaces_GoesToTheGroupsOfAllOfThem()
        {
            var model  = Model();
            var go     = new GameObject("stairs");
            go.transform.SetParent(model.transform, false);
            var stairs = go.AddComponent<ChiselLinearStairsComponent>();
            Update();
            stairs.SurfaceDefinition.surfaces[(int)StairsSurface.RiserFront].SetMaterial(material);
            stairs.OnValidate();
            // beside the lowest riser
            Box(model, new float3(0.5f, -0.5f, 0.25f), new float3(1.5f, -0.32f, 0.5f));
            var box    = model.GetComponentInChildren<ChiselBoxComponent>();
            var risers = new List<SurfaceReference>(ChiselSurfaceBrowserWindow.SurfacesOfPart(new[] { stairs }, (int)StairsSurface.RiserFront));
            Assert.That(risers.Count, Is.GreaterThan(1), "the risers are several faces");

            var faces = new List<SurfaceReference>();
            Assert.That(ChiselSurfaceSelectionManager.GetAllSurfaceReferences(box, faces), Is.True);
            var front  = faces.Find(face => face.WorldPlane.HasValue && face.WorldPlane.Value.normal.z > 0.9f);
            var lowest = risers.Find(face => face.WorldPlane.HasValue && face.WorldPlane.Value.distance < -0.49f);
            Assert.That(front,  Is.Not.Null, "the box's face");
            Assert.That(lowest, Is.Not.Null, "the riser beside it");
            ChiselHotspotLinks.Connect(lowest, front);
            Update();

            var seed = 100u;
            foreach (var riser in risers)
            {
                SetSeed(riser, ++seed);
                ChiselHotspotGroupEdit.Spread(new[] { riser });
                Assert.That(front.SurfaceDetails.hotspot.seed, Is.EqualTo(seed), $"edited through face {risers.IndexOf(riser)}");
            }
        }

        // A locked surface of the group (ChiselEditability) keeps its own settings, with or without an undo step
        [Test]
        public void ALockedSurfaceOfAGroup_KeepsItsSettings()
        {
            var (left, right, _) = Fronts();
            var seed = right.SurfaceDetails.hotspot.seed;
            right.node.gameObject.hideFlags = HideFlags.NotEditable;

            SetSeed(left, 1234);
            ChiselHotspotGroupEdit.Spread(new[] { left });
            SetSeed(left, 5678);
            ChiselHotspotGroupEdit.Spread(new[] { left }, "Edit Hotspot");

            Assert.That(right.SurfaceDetails.hotspot.seed, Is.EqualTo(seed));
        }

        [Test]
        public void SpreadingWhatTheGroupHasAlready_ChangesNothing()
        {
            var (left, right, _) = Fronts();
            SetSeed(left, 1234);
            ChiselHotspotGroupEdit.Spread(new[] { left });
            Assert.That(ChiselHotspotGroupEdit.Spread(new[] { left }), Is.False);
            Assert.That(ChiselHotspotGroupEdit.Spread(new[] { right }), Is.False, "from the other one either");
        }

        [Test]
        public void ASpreadEdit_IsUndone()
        {
            var (left, right, _) = Fronts();
            var rightSeed = right.SurfaceDetails.hotspot.seed;
            SetSeed(left, 1234);
            Undo.IncrementCurrentGroup();
            Assert.That(ChiselHotspotGroupEdit.Spread(new[] { left }, "Spread Hotspot"), Is.True);
            Assert.That(right.SurfaceDetails.hotspot.seed, Is.EqualTo(1234u));
            Undo.PerformUndo();
            Assert.That(right.SurfaceDetails.hotspot.seed, Is.EqualTo(rightSeed), "the other surface has its own seed back");
        }
    }
}
