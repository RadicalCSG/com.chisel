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
    // What the UV Move mode shows of a hotspot mapped texture: how far it moved, to whole texels when snapping
    [TestFixture]
    public sealed class ChiselUVHotspotMovementTests
    {
        const string kFolder = "Assets/__ChiselUVHotspotMovementTests";

        readonly List<GameObject> roots = new();
        ChiselHotspotLayout layout;
        Material material;
        SnapSettings snapSettings, toolSnapOverrides;
        HotspotSurface[] selectedHotspots;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            snapSettings      = Snapping.SnapSettings;
            toolSnapOverrides = ChiselUVToolCommon.s_ToolSnapOverrides;
            selectedHotspots  = ChiselUVToolCommon.s_SelectedHotspots;
            // one tile of 2 by 2 units that repeats both ways
            layout = ScriptableObject.CreateInstance<ChiselHotspotLayout>();
            layout.size = new Vector2Int(2048, 2048);
            layout.pixelsPerUnit = 256;
            layout.tiles = new List<HotspotTile>
            {
                new() { id = 1, name = "A1", flags = HotspotTileFlags.RepeatU | HotspotTileFlags.RepeatV | HotspotTileFlags.PartialRepeats,
                        points = new[] { new Vector2Int(0, 0), new Vector2Int(512, 0), new Vector2Int(512, 512), new Vector2Int(0, 512) } },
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
            Snapping.SnapSettings = snapSettings;
            ChiselUVToolCommon.s_ToolSnapOverrides = toolSnapOverrides;
            ChiselUVToolCommon.s_SelectedHotspots  = selectedHotspots;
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

        // The front (toward -z) of a 5 by 5 unit box with the hotspot material, in a turned model
        SurfaceReference HotspotFront()
        {
            var root = new GameObject("uv hotspot movement test");
            roots.Add(root);
            root.transform.rotation = Quaternion.Euler(0, 30, 0);
            var model = root.AddComponent<ChiselModelComponent>();
            var go = new GameObject("box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            box.Max = new float3(5, 5, 1);
            box.Min = float3.zero;
            Update();
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(material);
            box.OnValidate();
            Update();

            var brush = (CSGTreeBrush)box.TopTreeNode;
            ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (mesh.localPlanes[p].z < -0.99f)
                    return new SurfaceReference(box, mesh.polygons[p].descriptionIndex, brush, p);
            }
            Assert.Fail("the box has no front");
            return null;
        }

        // The texture's offset after it's moved (wrapped round), starting at startOffset
        static float2 OffsetAfter(SurfaceReference surface, float2 startOffset, Vector3 movement)
        {
            var details = surface.SurfaceDetails;
            details.hotspot.offset = startOffset;
            surface.SurfaceDetails = details;
            ChiselUVToolCommon.s_SelectedHotspots = new[] { details.hotspot };
            ChiselUVToolCommon.MoveHotspot(surface, 0, movement);
            return surface.SurfaceDetails.hotspot.offset;
        }

        // moved less than half a texel, a little over one, and over several repeats; slanted over the surface
        [TestCase(0.0007f, 0.0003f)]
        [TestCase(0.0050f, -0.0020f)]
        [TestCase(3.1000f, 1.7000f)]
        public void AHotspotTexturesShownMovement_IsHowFarItMoved_WhenSnapping(float x, float y)
        {
            var surface = HotspotFront();
            var plane   = surface.WorldPlane.Value;
            var right   = Vector3.Cross(Vector3.up, plane.normal).normalized;
            var movement = right * x + Vector3.up * y;
            // off the texel grid at the start, so even no movement would snap it
            var start   = new float2(0.30001f, 0.60002f);

            Snapping.SnapSettings = SnapSettings.UVGeometryGrid;
            ChiselUVToolCommon.s_ToolSnapOverrides = SnapSettings.All;
            var snapped = OffsetAfter(surface, start, movement);
            Assert.That(ChiselUVToolCommon.TryGetMovement(surface, start, plane.normal, movement, out var alongU, out var alongV), Is.True,
                        "the surface's texture repeats");

            // moving the texture by what's shown, without snapping, puts it where the snapped movement did
            ChiselUVToolCommon.s_ToolSnapOverrides = SnapSettings.None;
            var shown = OffsetAfter(surface, start, alongU + alongV);
            var difference = (Vector2)(shown - snapped);
            difference -= new Vector2(Mathf.Round(difference.x), Mathf.Round(difference.y));
            Assert.That(difference.magnitude, Is.LessThan(1e-4f), $"snapped {snapped}, shown {shown}");
        }
    }
}
