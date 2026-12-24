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
    // What is shown of a surface's texture placement: how far the UV Move mode moved a hotspot mapped one, to whole texels
    // when snapping, and which way round the steps beside the rotation field turn it
    [TestFixture]
    public sealed class ChiselUVHotspotMovementTests
    {
        const string kFolder = "Assets/__ChiselUVHotspotMovementTests";

        readonly List<GameObject> roots = new();
        ChiselHotspotLayout layout;
        Material material;
        SnapToggles  toggles;
        SnapSettings toolSnapOverrides;
        HotspotSurface[] selectedHotspots;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            toggles           = new SnapToggles(all: true);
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
            toggles.Dispose();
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

        // The front (toward -z) of a 5 by 5 unit box with the hotspot material, in a turned model; as a room, seen from
        // inside it
        SurfaceReference HotspotFront(bool room = false)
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
            model.RenderSettings.subtractiveWorkflow = room;
            model.OnValidate();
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

        ChiselBoxComponent HotspotBox(ChiselModelComponent model, float3 min, float3 max)
        {
            var go = new GameObject("box");
            go.transform.SetParent(model.transform, false);
            var box = go.AddComponent<ChiselBoxComponent>();
            box.Max = new float3(100);
            box.Min = min;
            box.Max = max;
            Update();
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(material);
            box.OnValidate();
            Update();
            return box;
        }

        ChiselModelComponent Model()
        {
            var root = new GameObject("uv hotspot movement test");
            roots.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        static SurfaceReference SideOf(ChiselBoxComponent box, Vector3 normal)
        {
            var brush = (CSGTreeBrush)box.TopTreeNode;
            ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
            for (int p = 0; p < mesh.polygons.Length; p++)
            {
                if (math.dot(mesh.localPlanes[p].xyz, normal) > 0.99f)
                    return new SurfaceReference(box, mesh.polygons[p].descriptionIndex, brush, p);
            }
            Assert.Fail("no such side");
            return null;
        }

        // Half a unit to the right along a surface, as it is seen, is a quarter of its repeat of 2 units: the texture starts
        // that much earlier in it
        static void AssertMovesAQuarterRepeat(SurfaceReference surface, string message)
        {
            var normal   = surface.WorldPlane.Value.normal;
            var movement = Vector3.Cross(normal, Vector3.up).normalized * 0.5f;
            Assert.That(ChiselUVToolCommon.TryGetMovement(surface, 0, normal, movement, out var alongU, out var alongV), Is.True, message + ": the texture repeats");
            Assert.That(Vector3.Distance(alongU + alongV, movement), Is.LessThan(1e-4f), message + ": the movement shown");
            var offset = OffsetAfter(surface, 0.5f, movement);
            Assert.That(math.distance(offset, new float2(0.25f, 0.5f)), Is.LessThan(1e-4f), $"{message}: offset {offset}");
        }

        // Each of two walls takes the tile once by itself, with nothing to move; connected they take it twice, side by side
        // or round the corner of a box
        [Test]
        public void TheRepeatsOfConnectedSurfaces_MoveWithTheMouse([Values] bool corner)
        {
            Snapping.SnapSettings = SnapSettings.None;
            var model = Model();
            SurfaceReference a, b;
            if (corner)
            {
                var box = HotspotBox(model, 0, 2);
                a = SideOf(box, Vector3.back);
                b = SideOf(box, Vector3.right);
            } else
            {
                a = SideOf(HotspotBox(model, new float3(-2, 0, 0), new float3(0, 2, 0.25f)), Vector3.back);
                b = SideOf(HotspotBox(model, new float3( 0, 0, 0), new float3(2, 2, 0.25f)), Vector3.back);
            }
            Assert.That(ChiselHotspotLinks.Connect(a, b), Is.True);
            Update();
            AssertMovesAQuarterRepeat(a, "the first");
            AssertMovesAQuarterRepeat(b, "the second");
        }

        // The Connect mode draws the links there are: also between surfaces that were moved apart, and of a border alone
        [Test]
        public void TheLinksMadeByHand_AreDrawn()
        {
            var model  = Model();
            var first  = HotspotBox(model, new float3(-2, 0, 0), new float3(0, 2, 0.25f));
            var second = HotspotBox(model, new float3( 0, 0, 0), new float3(2, 2, 0.25f));
            Assert.That(Drawn(), Is.Zero, "with none");

            Assert.That(ChiselHotspotLinks.Connect(SideOf(first, Vector3.back), SideOf(second, Vector3.back)), Is.True);
            Update();
            Assert.That(Drawn(), Is.EqualTo(1), "connected");

            second.transform.localPosition = new Vector3(3, 0, 0);
            Update();
            Assert.That(Drawn(), Is.EqualTo(1), "moved apart");

            ChiselHotspotLinks.SetEdgeBorder(SideOf(first, Vector3.back), 0, ChiselHotspotBorderState.Hidden);
            Update();
            Assert.That(Drawn(), Is.EqualTo(2), "with an edge's border hidden");

            static int Drawn()
            {
                var drawn = 0;
                TestSceneView.Paint(() => { if (Event.current.type == EventType.Repaint) drawn = ChiselHotspotLinksView.Draw(); });
                return drawn;
            }
        }

        // The uvs of what is drawn toward -z, by position
        static Dictionary<int3, Vector2> FrontUVs(ChiselModelComponent model)
        {
            var found = new Dictionary<int3, Vector2>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.HasGeometry || (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                var mesh = renderable.sharedMesh;
                var vertices = mesh.vertices; var normals = mesh.normals; var uvs = mesh.uv;
                for (int v = 0; v < vertices.Length; v++)
                {
                    if (normals[v].z < -0.99f)
                        found[(int3)math.round((float3)vertices[v] * 1000)] = uvs[v];
                }
            }
            return found;
        }

        // A surface, also one connected to another, keeps its texture where it is when it is locked to its object, or let
        // go: the tile twice along, and once up
        [Test]
        public void HotspotSurfaces_KeepTheirLook_WhenTheLockChanges([Values] bool toWorld, [Values] bool connected)
        {
            var model = Model();
            var surfaces = new List<SurfaceReference> { SideOf(HotspotBox(model, new float3(-1.7f, 0.3f, 0), new float3(connected ? 0.3f : 2.3f, 2.3f, 0.25f)), Vector3.back) };
            if (connected)
                surfaces.Add(SideOf(HotspotBox(model, new float3(0.3f, 0.3f, 0), new float3(2.3f, 2.3f, 0.25f)), Vector3.back));
            void SetWorld(bool world)
            {
                foreach (var surface in surfaces)
                {
                    var details = surface.SurfaceDetails;
                    if (world) details.detailFlags |=  SurfaceDetailFlags.TextureIsInWorldSpace;
                    else       details.detailFlags &= ~SurfaceDetailFlags.TextureIsInWorldSpace;
                    details.hotspot.offset = new float2(0.15f, 0.35f);
                    surface.SurfaceDetails = details;
                }
            }
            SetWorld(!toWorld);
            if (connected)
                Assert.That(ChiselHotspotLinks.Connect(surfaces[0], surfaces[1]), Is.True);
            Update();
            var before = FrontUVs(model);
            Assert.That(before, Is.Not.Empty);

            var wasWorld = ChiselTextureLockEdit.WorldSpaceOf(surfaces);
            foreach (var surface in surfaces)
            {
                var details = surface.SurfaceDetails;
                details.detailFlags ^= SurfaceDetailFlags.TextureIsInWorldSpace;
                surface.SurfaceDetails = details;
            }
            Assert.That(ChiselTextureLockEdit.KeepLook(surfaces, wasWorld, "Lock Texture"), Is.True);
            Update();
            var after = FrontUVs(model);
            Assert.That(after.Keys, Is.EquivalentTo(before.Keys), "cut where it was");
            foreach (var (position, uv) in before)
                Assert.That(Vector2.Distance(after[position], uv), Is.LessThan(1e-3f), $"at {position}: {uv} became {after[position]}");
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

        // its density to powers of two when scaling snaps
        [Test]
        public void AHotspotTexture_ScalesToPowersOfTwo_WhenScalingSnaps([Values] bool enabled)
        {
            EditorSnapSettings.snapEnabled      = !enabled;
            EditorSnapSettings.scaleSnapEnabled = enabled;
            var surface = HotspotFront();
            ChiselUVToolCommon.s_SelectedHotspots = new[] { surface.SurfaceDetails.hotspot };
            var start = surface.SurfaceDetails.hotspot.Density;

            ChiselUVToolCommon.ScaleHotspot(surface, 0, 3);

            Assert.That(start, Is.EqualTo(1));
            Assert.That(surface.SurfaceDetails.hotspot.Density, Is.EqualTo(enabled ? 2 : Mathf.Sqrt(3)).Within(1e-4f));
        }

        // The front with a planar mapping or the hotspot material, its texture mirrored
        SurfaceReference Front(bool hotspot, bool room, bool mirror, bool mirrorY)
        {
            var surface = HotspotFront(room);
            if (!hotspot)
            {
                foreach (var other in ((ChiselBoxComponent)surface.node).SurfaceDefinition.surfaces)
                    other.SetMaterial(ChiselProjectSettings.DefaultWallMaterial);
            }
            var details = surface.SurfaceDetails;
            details.hotspot.mirror  = mirror;
            details.hotspot.mirrorY = mirrorY;
            details.UV0 = UVMatrix.TRS(Vector2.zero, details.UV0.PlaneNormal, 0, new float2(mirror ? -1 : 1, mirrorY ? -1 : 1));
            surface.SurfaceDetails = details;
            Update();
            Assert.That(ChiselTextureLock.IsDrawnTurned(surface), Is.EqualTo(room), "seen from inside");
            return surface;
        }

        // Which way the texture's up points on the front of the box, in degrees clockwise from the box's up, as it is drawn
        // and seen; and whether it reads mirrored
        static float DrawnTurn(SurfaceReference surface, bool room, out bool mirrored)
        {
            var model = surface.node.GetComponentInParent<ChiselModelComponent>();
            var up    = Vector3.zero;
            var right = Vector3.zero;
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || renderable.sharedMesh == null || renderable.renderMaterials == null)
                    continue;
                var vertices  = renderable.sharedMesh.vertices;
                var uvs       = renderable.sharedMesh.uv;
                var triangles = renderable.sharedMesh.triangles;
                for (int t = 0; t < triangles.Length; t += 3)
                {
                    var a = vertices[triangles[t]];
                    var ab = vertices[triangles[t + 1]] - a;
                    var ac = vertices[triangles[t + 2]] - a;
                    if (Vector3.Cross(ab, ac).normalized.z * (room ? -1 : 1) > -0.99f)
                        continue;
                    // the directions u and v grow in
                    var b   = uvs[triangles[t + 1]] - uvs[triangles[t]];
                    var c   = uvs[triangles[t + 2]] - uvs[triangles[t]];
                    var det = ab.x * ac.y - ab.y * ac.x;
                    right += new Vector3(b.x * ac.y - c.x * ab.y, c.x * ab.x - b.x * ac.x) / det;
                    up    += new Vector3(b.y * ac.y - c.y * ab.y, c.y * ab.x - b.y * ac.x) / det;
                }
            }
            Assert.That(up.sqrMagnitude, Is.GreaterThan(0), "the front is drawn");
            // looking along +z, the box's right is x; along -z, from inside, -x
            if (room)
            {
                right.x = -right.x;
                up.x    = -up.x;
            }
            mirrored = right.x * up.y - right.y * up.x < 0;
            return -Vector2.SignedAngle(Vector2.up, up);
        }

        static int StepOf(float turn) => System.Array.IndexOf(HotspotTransformGUI.kTurns, turn);

        // as the field beside it does
        static void Step(SurfaceReference surface, bool hotspot, float turn)
        {
            var details = surface.SurfaceDetails;
            if (hotspot)
            {
                var shown = HotspotTransformGUI.ShownRotation(details.hotspot.rotation);
                details.hotspot.rotation = HotspotTransformGUI.StoredRotation(HotspotTransformGUI.Turned(shown, turn));
            } else
            {
                details.UV0.Decompose(out var translation, out var rotation, out var scale);
                var normal = (Vector3)details.UV0.PlaneNormal;
                var turned = ChiselTextureLock.IsDrawnTurned(surface);
                var shown  = UVMatrixPropertyDrawer.ShownRotation(rotation, normal, turned);
                rotation   = UVMatrixPropertyDrawer.StoredRotation(HotspotTransformGUI.Turned(shown, turn), normal, turned);
                details.UV0 = UVMatrix.TRS(translation, normal, rotation, scale);
            }
            surface.SurfaceDetails = details;
        }

        [Test]
        public void APositiveStep_TurnsTheTextureClockwise([Values(15f, -90f)] float turn, [Values] bool hotspot, [Values] bool room, [Values] bool mirror, [Values] bool mirrorY)
        {
            var surface = Front(hotspot, room, mirror, mirrorY);
            var before  = DrawnTurn(surface, room, out var mirrored);
            Assume.That(mirrored, Is.EqualTo(mirror != mirrorY));
            Step(surface, hotspot, turn);
            Update();
            Assert.That(Mathf.DeltaAngle(before, DrawnTurn(surface, room, out _)), Is.EqualTo(turn).Within(0.1f));
        }

        static void ChangeSelected(SurfaceReference surface, System.Action change)
        {
            ChiselSurfaceSelectionManager.Select(new HashSet<SurfaceReference> { surface });
            try     { change(); }
            finally { ChiselSurfaceSelectionManager.DeselectAll(); }
            Update();
        }

        // Dragged clockwise, the texture turns along with the mouse
        [Test]
        public void TheRotateTool_TurnsTheTextureWithTheMouse([Values(30f, -30f)] float dragged, [Values] bool hotspot, [Values] bool room, [Values] bool mirror, [Values] bool mirrorY)
        {
            var surface = Front(hotspot, room, mirror, mirrorY);
            var before  = DrawnTurn(surface, room, out var mirrored);
            Assume.That(mirrored, Is.EqualTo(mirror != mirrorY));

            // the plane dragged over faces the camera
            var plane  = surface.WorldPlane.Value;
            var normal = room ? -plane.normal : plane.normal;
            var center = plane.ClosestPointOnPlane(surface.node.transform.TransformPoint(new Vector3(2, 3, 0)));
            ChangeSelected(surface, () => ChiselUVToolCommon.ChangeSelectedSurfaces(() => ChiselUVRotateTool.RotateSurfacesInWorldSpace(center, normal, -dragged)));
            Assert.That(Mathf.DeltaAngle(before, DrawnTurn(surface, room, out _)), Is.EqualTo(dragged).Within(0.1f));
        }

        [Test]
        public void TheArrowKeys_TurnTheTexture_LeftCounterclockwise([Values(-1, 1)] int key, [Values] bool hotspot, [Values] bool room, [Values] bool mirror, [Values] bool mirrorY)
        {
            var surface = Front(hotspot, room, mirror, mirrorY);
            var before  = DrawnTurn(surface, room, out var mirrored);
            Assume.That(mirrored, Is.EqualTo(mirror != mirrorY));
            ChangeSelected(surface, () => ChiselUVShortcuts.Rotate(new Vector2Int(key, 0)));
            Assert.That(Mathf.DeltaAngle(before, DrawnTurn(surface, room, out _)), Is.EqualTo(key * Snapping.RotateSnappingStep).Within(0.1f));
        }
    }
}
