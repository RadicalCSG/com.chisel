using System.Collections.Generic;
using Chisel.Core;
using NUnit.Framework;
using Unity.Mathematics;
using UnityEditor;
using UnityEngine;
using UnityEngine.Rendering;

namespace Chisel.Components.Tests
{
    // A transparent decal that cuts its surface and keeps the part it covers (ChiselDecalSettings.cutsSurface): the surface
    // looks as it did without the decal, whatever its texture, normals and paint come from, and the decal lies exactly on it
    [TestFixture]
    public class ChiselDecalCutSurfaceTests
    {
        const string kFolder = "Assets/ChiselDecalCutSurfaceTests";

        readonly List<Object> created = new();
        Material decalMaterial;

        [SetUp]
        public void SetUp()
        {
            LoadedModels.AssertNone();
            decalMaterial = new Material(ChiselProjectSettings.DefaultWallMaterial) { name = "CutSurfaceDecal", renderQueue = (int)RenderQueue.Transparent };
            created.Add(decalMaterial);
        }

        [TearDown]
        public void TearDown()
        {
            foreach (var item in created)
            {
                if (item)
                    Object.DestroyImmediate(item);
            }
            created.Clear();
            Update();
            if (AssetDatabase.IsValidFolder(kFolder))
                AssetDatabase.DeleteAsset(kFolder);
            ChiselDecalComponentTests.DeleteSheets();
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
            var root = new GameObject("cut surface test");
            created.Add(root);
            return root.AddComponent<ChiselModelComponent>();
        }

        static T Add<T>(ChiselModelComponent model) where T : ChiselNodeComponent
        {
            var go = new GameObject(typeof(T).Name);
            go.transform.SetParent(model.transform, false);
            return go.AddComponent<T>();
        }

        static ChiselBoxComponent Box(ChiselModelComponent model, float3 min, float3 max)
        {
            var box = Add<ChiselBoxComponent>(model);
            if (math.any(min > box.Max)) { box.Max = max; box.Min = min; }
            else                         { box.Min = min; box.Max = max; }
            Update();
            return box;
        }

        ChiselDecalComponent Decal(ChiselModelComponent model, Vector3 position, Quaternion rotation, Vector3 size)
        {
            var go = new GameObject("decal");
            go.transform.SetParent(model.transform, false);
            go.transform.SetLocalPositionAndRotation(position, rotation);
            var decal = go.AddComponent<ChiselDecalComponent>();
            decal.Material    = decalMaterial;
            decal.Size        = size;
            decal.CutsSurface = true;
            Update();
            return decal;
        }

        static Quaternion Down(float degrees) => Quaternion.LookRotation(Vector3.down, Vector3.forward) * Quaternion.Euler(0, 0, degrees);

        struct Corner
        {
            public Vector3 position, normal;
            public Vector4 tangent;
            public Vector2 uv;
            public Vector4 color;
        }

        // Every drawn triangle, three corners each: the surfaces', or the decals'
        static List<Corner> Drawn(ChiselModelComponent model, bool decals)
        {
            var corners = new List<Corner>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || renderable.sharedMesh == null || (renderable.query & SurfaceDestinationFlags.Renderable) == 0 ||
                    (renderable.surfaceParameter == ChiselDecalMeshes.kTransparentDecals) != decals)
                    continue;
                var mesh = renderable.sharedMesh;
                var positions = mesh.vertices; var normals = mesh.normals; var tangents = mesh.tangents; var uvs = mesh.uv; var colors = mesh.colors;
                foreach (var v in mesh.triangles)
                    corners.Add(new Corner { position = positions[v], normal = normals[v], tangent = tangents[v], uv = uvs[v], color = colors.Length > 0 ? colors[v] : Vector4.zero });
            }
            return corners;
        }

        static void AssertDecalsOnTheSurfaces(ChiselModelComponent model)
        {
            var surfaces = Drawn(model, decals: false);
            var below    = new HashSet<(Vector3, Vector3, Vector3)>();
            for (int i = 0; i < surfaces.Count; i += 3)
                below.Add((surfaces[i].position, surfaces[i + 1].position, surfaces[i + 2].position));
            var decals = Drawn(model, decals: true);
            Assert.That(decals.Count, Is.GreaterThan(0), "a decal is drawn");
            for (int i = 0; i < decals.Count; i += 3)
                Assert.That(below.Contains((decals[i].position, decals[i + 1].position, decals[i + 2].position)), Is.True, $"nothing below the decal's triangle at {decals[i].position}");
        }

        // The edges drawn by one triangle only
        static int OpenEdges(ChiselModelComponent model)
        {
            var corners = Drawn(model, decals: false);
            var edges   = new HashSet<(Vector3, Vector3)>();
            for (int i = 0; i < corners.Count; i++)
                edges.Add((corners[i].position, corners[i % 3 == 2 ? i - 2 : i + 1].position));
            var open = 0;
            foreach (var (from, to) in edges)
            {
                if (!edges.Contains((to, from)))
                    open++;
            }
            return open;
        }

        // What is drawn at points spread over the surfaces' triangles, found again in other triangles of the same surfaces
        static bool TryFind(List<Corner> corners, Vector3 point, Vector3 facing, out Corner found)
        {
            found = default;
            for (int i = 0; i < corners.Count; i += 3)
            {
                Vector3 a = corners[i].position, b = corners[i + 1].position, c = corners[i + 2].position;
                var cross = Vector3.Cross(b - a, c - a);
                var area  = cross.magnitude;
                if (area < 1e-7f || Vector3.Dot(cross / area, facing) < 0.99f || Mathf.Abs(Vector3.Dot(cross / area, point - a)) > 1e-3f)
                    continue;
                var u = Vector3.Dot(Vector3.Cross(b - point, c - point), cross) / (area * area);
                var v = Vector3.Dot(Vector3.Cross(c - point, a - point), cross) / (area * area);
                var w = 1 - u - v;
                if (u < -1e-4f || v < -1e-4f || w < -1e-4f)
                    continue;
                found = new Corner
                {
                    position = point,
                    normal   = corners[i].normal * u + corners[i + 1].normal * v + corners[i + 2].normal * w,
                    uv       = corners[i].uv     * u + corners[i + 1].uv     * v + corners[i + 2].uv     * w,
                    color    = corners[i].color  * u + corners[i + 1].color  * v + corners[i + 2].color  * w,
                };
                return true;
            }
            return false;
        }

        static void AssertSameLook(List<Corner> before, List<Corner> after)
        {
            var random  = new Unity.Mathematics.Random(7);
            var checks  = 0;
            for (int i = 0; i < after.Count; i += 3)
            {
                Vector3 a = after[i].position, b = after[i + 1].position, c = after[i + 2].position;
                var cross = Vector3.Cross(b - a, c - a);
                if (cross.magnitude < 1e-5f)
                    continue;
                for (int n = 0; n < 4; n++)
                {
                    var r = random.NextFloat2();
                    if (r.x + r.y > 1)
                        r = 1 - r;
                    var point = a + (b - a) * (0.02f + r.x * 0.94f) + (c - a) * (0.02f + r.y * 0.94f);
                    if (!TryFind(after, point, cross.normalized, out var now) || !TryFind(before, point, cross.normalized, out var was))
                        continue;
                    checks++;
                    // a point on a tile's seam can be in the triangle on either side of it
                    Assert.That(Vector2.Distance(now.uv, was.uv), Is.LessThan(2e-3f), $"its texture at {point}");
                    Assert.That(Vector3.Distance(now.normal.normalized, was.normal.normalized), Is.LessThan(0.02f), $"its normal at {point}");
                    Assert.That(Vector4.Distance(now.color, was.color), Is.LessThan(0.02f), $"its paint at {point}");
                }
            }
            Assert.That(checks, Is.GreaterThan(50));
        }

        // Tiles with a border, or repeating, chosen by the surface's size: the part under the decal is mapped with the rest
        [Test]
        public void AHotspotMappedSurface_IsMappedAsWithoutIt([Values(0, 32)] int border, [Values(0f, 30f)] float degrees)
        {
            var layout = ScriptableObject.CreateInstance<ChiselHotspotLayout>();
            created.Add(layout);
            layout.size = new Vector2Int(2048, 2048);
            layout.pixelsPerUnit = 256;
            layout.tiles = new List<HotspotTile>
            {
                new() { id = 1, name = "wide",   border = border, points = new[] { new Vector2Int(1024, 0), new Vector2Int(2048, 0), new Vector2Int(2048, 512), new Vector2Int(1024, 512) } },
                new() { id = 2, name = "square", border = border, points = new[] { new Vector2Int(0, 0), new Vector2Int(512, 0), new Vector2Int(512, 512), new Vector2Int(0, 512) } },
                new() { id = 3, name = "small",  border = border, points = new[] { new Vector2Int(0, 1024), new Vector2Int(128, 1024), new Vector2Int(128, 1152), new Vector2Int(0, 1152) } }
            };
            AssetDatabase.CreateFolder("Assets", kFolder.Substring("Assets/".Length));
            var material = new Material(ChiselProjectSettings.DefaultWallMaterial);
            AssetDatabase.CreateAsset(material, kFolder + "/hotspot.mat");
            material.AddMetadataOfType<ChiselSurfaceMetadata>().hotspotLayout = layout;

            var model = Model();
            var box = Box(model, new float3(0, -1, 0), new float3(4, 0, 2));
            foreach (var surface in box.SurfaceDefinition.surfaces)
                surface.SetMaterial(material);
            box.OnValidate();
            Update();
            var before = Drawn(model, decals: false);
            Assert.That(OpenEdges(model), Is.Zero, "closed without it");

            Decal(model, new Vector3(1.3f, 0, 0.9f), Down(degrees), new Vector3(1, 0.7f, 0.5f));
            AssertDecalsOnTheSurfaces(model);
            AssertSameLook(before, Drawn(model, decals: false));
            Assert.That(OpenEdges(model), Is.Zero, "closed with it");
        }

        [Test]
        public void ASmoothedSurface_KeepsItsNormals_AndTheDecalHasThem([Values(false, true)] bool byAngle)
        {
            var model = Model();
            var cylinder = Add<ChiselCylinderComponent>(model);
            cylinder.Sides = 16;
            if (byAngle)
            {
                cylinder.Smoothing = default;
                model.renderSettings.normalSmoothing      = true;
                model.renderSettings.normalSmoothingAngle = 60;
                model.SyncModelSettingsStore();
            }
            cylinder.Diameter = 2;
            cylinder.Height   = 2;
            Update();
            var before = Drawn(model, decals: false);

            Decal(model, new Vector3(0, 1, -0.8f), Quaternion.Euler(0, 0, 20), new Vector3(1.1f, 0.9f, 1.2f));
            AssertDecalsOnTheSurfaces(model);
            var after = Drawn(model, decals: false);
            AssertSameLook(before, after);
            Assert.That(OpenEdges(model), Is.Zero);
            foreach (var corner in Drawn(model, decals: true))
            {
                var radial = new Vector3(corner.position.x, 0, corner.position.z).normalized;
                Assert.That(Vector3.Distance(corner.normal, radial), Is.LessThan(0.2f), "its normals are the round side's");
                Assert.That(((Vector3)corner.tangent).magnitude, Is.EqualTo(1).Within(1e-3f));
            }
        }

        [Test]
        public void APaintedSurface_KeepsItsPaint_AlsoWhenItChanges()
        {
            var material = new Material(Shader.Find("Universal Render Pipeline/Lit")) { name = "CutSurfacePaint" };
            created.Add(material);
            var profile = new ChiselPaintProfile { shader = material.shader };
            profile.modes.Add(ChiselPaintMode.Color("Color"));
            ChiselPaintProfiles.Register(profile);
            try
            {
                var model = Model();
                var box = Box(model, float3.zero, new float3(1));
                foreach (var surface in box.SurfaceDefinition.surfaces)
                    surface.SetMaterial(material);
                box.OnValidate();
                Update();
                var brush = (CSGTreeBrush)box.TopTreeNode;
                var top = -1;
                ref var mesh = ref BrushMeshManager.GetBrushMeshBlob(brush.BrushMesh).Value;
                for (int s = 0; s < mesh.polygons.Length; s++)
                {
                    if (mesh.localPlanes[s].y > 0.99f)
                        top = mesh.polygons[s].descriptionIndex;
                }
                void Paint(float red)
                {
                    var paint = ChiselSurfacePaint.Create(top, ChiselPaintAttribute.Color, ChiselPaintComponents.XYZW, Vector4.one,
                                                          new Vector3(0, 1, 0), Vector3.right * 0.25f, Vector3.forward * 0.25f, new Vector2Int(5, 5));
                    for (int y = 0; y < 5; y++)
                    {
                        for (int x = 0; x < 5; x++)
                            paint[x, y] = new Vector4(red, x * 0.25f, y * 0.25f, 1);
                    }
                    box.SetSurfacePaint(paint);
                    Update();
                }
                Paint(0.25f);
                var before = Drawn(model, decals: false);
                var decal  = Decal(model, new Vector3(0.5f, 1, 0.5f), Down(20), new Vector3(0.6f, 0.5f, 0.5f));
                AssertDecalsOnTheSurfaces(model);
                AssertSameLook(before, Drawn(model, decals: false));

                Paint(0.75f);
                AssertDecalsOnTheSurfaces(model);
                var changed = Drawn(model, decals: false);
                decal.gameObject.SetActive(false);
                Update();
                AssertSameLook(Drawn(model, decals: false), changed);
            }
            finally
            {
                ChiselPaintProfiles.Unregister(profile);
            }
        }

        // the decal and what it covers go round an edge and over another brush, and moving either leaves no cracks
        [Test]
        public void OverBrushesAndEdges_NothingIsOpen_WhereverItIsMoved()
        {
            var model = Model();
            Box(model, new float3(0, -1, 0), new float3(2, 0, 2));
            var second = Box(model, new float3(1.5f, -1, 0.3f), new float3(3, 0.4f, 1.6f));
            var decal  = Decal(model, new Vector3(1.4f, 0, 1), Down(17), new Vector3(1.9f, 2.4f, 2.5f));
            foreach (var position in new[] { new Vector3(1.4f, 0, 1), new Vector3(1.73f, 0.1f, 0.6f), new Vector3(0.1f, -0.2f, 1.9f) })
            {
                decal.transform.localPosition = position;
                Update();
                AssertDecalsOnTheSurfaces(model);
                Assert.That(OpenEdges(model), Is.Zero, $"with the decal at {position}");
            }
            second.transform.localPosition = new Vector3(-0.35f, 0.15f, 0.2f);
            Update();
            AssertDecalsOnTheSurfaces(model);
            Assert.That(OpenEdges(model), Is.Zero, "with the brush moved");
        }

        // the same meshes whether the decals got there by edits or were there from the start
        [Test]
        public void AfterEdits_ItIsDrawnAsWhenBuiltAtOnce()
        {
            var model = Model();
            Box(model, new float3(0, -1, 0), new float3(2, 0, 2));
            var lower = Decal(model, new Vector3(0.4f, 0, 0.6f), Down(0), new Vector3(1, 1, 0.5f));
            var upper = Decal(model, new Vector3(1.3f, 0, 1), Down(45), new Vector3(1, 1, 0.5f));
            lower.transform.localPosition = new Vector3(0.9f, 0, 0.8f);
            Update();
            upper.Size = new Vector3(0.8f, 1.1f, 0.5f);
            Update();
            var surfaces = Drawn(model, decals: false).Count;
            var decals   = Drawn(model, decals: true);
            ChiselModelManager.Instance.Rebuild(model);
            Update();
            Assert.That(Drawn(model, decals: false).Count, Is.EqualTo(surfaces));
            var rebuilt = Drawn(model, decals: true);
            Assert.That(rebuilt.Count, Is.EqualTo(decals.Count));
            for (int i = 0; i < decals.Count; i++)
            {
                Assert.That(rebuilt[i].position, Is.EqualTo(decals[i].position));
                Assert.That(rebuilt[i].uv, Is.EqualTo(decals[i].uv));
            }
        }

        static double AreaFacingUp(List<Corner> corners)
        {
            var area = 0.0;
            for (int i = 0; i < corners.Count; i += 3)
            {
                var cross = Vector3.Cross(corners[i + 1].position - corners[i].position, corners[i + 2].position - corners[i].position);
                if (cross.normalized.y > 0.99f)
                    area += cross.magnitude * 0.5;
            }
            return area;
        }

        // drawn among the surfaces its order with them is nobody's to say, so it takes their place: there is nothing at its depth
        [Test]
        public void OfAnOpaqueMaterial_ItReplacesTheSurface_UntilTheMaterialChanges()
        {
            var model = Model();
            Box(model, new float3(0, -1, 0), new float3(2, 0, 2));
            decalMaterial.renderQueue = (int)RenderQueue.Geometry;
            Decal(model, new Vector3(1, 0, 1), Down(0), new Vector3(1, 1, 0.5f));
            Assert.That(Drawn(model, decals: true), Is.Empty);
            Assert.That(AreaFacingUp(Drawn(model, decals: false)), Is.EqualTo(4).Within(1e-3), "the floor and the decal, each drawn once");

            decalMaterial.renderQueue = (int)RenderQueue.Transparent;
            ChiselDecalManager.RefreshMaterials();
            Update();
            AssertDecalsOnTheSurfaces(model);
            Assert.That(AreaFacingUp(Drawn(model, decals: false)), Is.EqualTo(4).Within(1e-3));
            Assert.That(AreaFacingUp(Drawn(model, decals: true)), Is.EqualTo(1).Within(1e-3));
        }

        // Over a floor and the wall beside it: what the decal shows, and where, is the same cut or not
        [TestCase(ChiselDecalProjection.Orthographic, false, 1)]
        [TestCase(ChiselDecalProjection.Orthographic, true,  6)]
        [TestCase(ChiselDecalProjection.Omni,         false, 1)]
        [TestCase(ChiselDecalProjection.Omni,         true,  1)]
        public void ItsImage_IsWhereItIsWithoutTheCut(ChiselDecalProjection projection, bool hotspotTile, int pieces)
        {
            var model = Model();
            Box(model, new float3(0, -1, 0), new float3(2, 0, 2));
            Box(model, new float3(0, 0, 1.4f), new float3(2, 2, 2));
            var decal = Decal(model, new Vector3(1, 0.1f, 1.2f), Down(20) * Quaternion.Euler(-35, 0, 0), new Vector3(1, 0.8f, 1.5f));
            if (hotspotTile)
            {
                decal.Material  = ChiselDecalComponentTests.SheetMaterial(decalMaterial);
                decal.Material.GetMetadataOfType<ChiselSurfaceMetadata>().replaceSurface = false;
                // an asset's queue follows from its surface type
                decal.Material.SetFloat("_Surface", 1);
                decal.Material.SetOverrideTag("RenderType", "Transparent");
                decal.Material.renderQueue = (int)RenderQueue.Transparent;
                decal.ImageTile = 1;
            }
            var settings = decal.Settings;
            settings.projection  = projection;
            settings.uvScale     = new float2(-2.5f, 1.5f);
            settings.uvOffset    = new float2(0.5f, 0);
            settings.imageTurns  = 1;
            settings.cutsSurface = false;
            decal.Settings = settings;
            Update();
            Assert.That(model.Node.GetDecalCount(), Is.EqualTo(pieces));
            var lifted = Drawn(model, decals: true);
            decal.CutsSurface = true;
            Update();
            AssertDecalsOnTheSurfaces(model);
            var cut = Drawn(model, decals: true);
            Assert.That(Area(cut), Is.EqualTo(Area(lifted)).Within(1e-3));
            for (int i = 0; i < cut.Count; i += 3)
            {
                var middle = (cut[i].position + cut[i + 1].position + cut[i + 2].position) / 3;
                var uv     = (cut[i].uv + cut[i + 1].uv + cut[i + 2].uv) / 3;
                // slivers have no middle to speak of
                if (Vector3.Cross(cut[i + 1].position - cut[i].position, cut[i + 2].position - cut[i].position).magnitude < 1e-5f)
                    continue;
                Assert.That(TryFindUV(lifted, middle, cut[i].normal, out var expected), Is.True, $"not drawn at {middle} without the cut");
                Assert.That(Vector2.Distance(uv, expected), Is.LessThan(2e-3f), $"at {middle}: {uv}, not {expected}");
            }
        }

        static double Area(List<Corner> corners)
        {
            double area = 0;
            for (int i = 0; i < corners.Count; i += 3)
                area += Vector3.Cross(corners[i + 1].position - corners[i].position, corners[i + 2].position - corners[i].position).magnitude * 0.5;
            return area;
        }

        // The texture coordinates at a point of the triangle above or below it
        static bool TryFindUV(List<Corner> corners, Vector3 point, Vector3 normal, out Vector2 uv)
        {
            const float kOutside = -1e-3f;
            for (int i = 0; i < corners.Count; i += 3)
            {
                var a = corners[i].position; var b = corners[i + 1].position; var c = corners[i + 2].position;
                var cross = Vector3.Cross(b - a, c - a);
                if (Vector3.Dot(corners[i].normal, normal) < 0.99f || Mathf.Abs(Vector3.Dot(point - a, normal)) > 0.01f || cross.sqrMagnitude < 1e-12f)
                    continue;
                var atB = Vector3.Dot(Vector3.Cross(point - a, c - a), cross) / cross.sqrMagnitude;
                var atC = Vector3.Dot(Vector3.Cross(b - a, point - a), cross) / cross.sqrMagnitude;
                if (atB < kOutside || atC < kOutside || atB + atC > 1 - kOutside)
                    continue;
                uv = corners[i].uv + (corners[i + 1].uv - corners[i].uv) * atB + (corners[i + 2].uv - corners[i].uv) * atC;
                return true;
            }
            uv = default;
            return false;
        }

        [Test]
        public void AFadingOne_IsARendererOfItsOwn_OnTheSurface()
        {
            var model = Model();
            Box(model, new float3(0, -1, 0), new float3(2, 0, 2));
            var decal = Decal(model, new Vector3(0.9f, 0, 0.9f), Down(30), new Vector3(1, 1, 0.5f));
            var settings = decal.Settings;
            settings.fadeDistance = new float2(5, 10);
            decal.Settings = settings;
            Update();
            AssertDecalsOnTheSurfaces(model);
            Assert.That(System.Array.Exists(model.generated.renderables, r => r != null && r.container.GetComponent<LODGroup>() != null), Is.True);
        }

        // Drawn from a low angle and far away, where a depth a hair off shows: every pixel the decal is drawn on with no
        // depth test is drawn with it
        [Test]
        public void ItIsNeverHiddenByItsSurface([Values(2f, 60f, 400f)] float distance, [Values(3f, 35f)] float elevation)
        {
            if (SystemInfo.graphicsDeviceType == GraphicsDeviceType.Null)
                Assert.Ignore("nothing can be drawn without a graphics device");
            var model = Model();
            Box(model, new float3(-40, -1, -40), new float3(40, 0, 40));
            Decal(model, new Vector3(0.3f, 0, -0.2f), Down(33), new Vector3(distance * 0.5f, distance * 0.4f, 0.5f));

            // a large model is drawn in chunks
            var surfaces = new List<Mesh>();
            var decals   = new List<Mesh>();
            foreach (var renderable in model.generated.renderables)
            {
                if (renderable == null || !renderable.Valid || renderable.sharedMesh == null || (renderable.query & SurfaceDestinationFlags.Renderable) == 0)
                    continue;
                (renderable.surfaceParameter == ChiselDecalMeshes.kTransparentDecals ? decals : surfaces).Add(renderable.sharedMesh);
            }
            var tested  = PixelsDrawn(surfaces, decals, distance, elevation);
            var covered = PixelsDrawn(new List<Mesh>(), decals, distance, elevation);
            Assert.That(covered, Is.GreaterThan(100), "the decal is in view");
            Assert.That(tested, Is.EqualTo(covered));
        }

        // How many pixels the decal is drawn on, over the surface's depth
        int PixelsDrawn(List<Mesh> surfaces, List<Mesh> decals, float distance, float elevation)
        {
            const int kSize = 256;
            var material = new Material(Shader.Find("Hidden/Internal-Colored"));
            created.Add(material);
            material.SetInt("_ZTest", (int)CompareFunction.LessEqual);
            material.SetInt("_ZWrite", 1);
            material.SetInt("_Cull", (int)CullMode.Off);
            material.SetInt("_SrcBlend", (int)BlendMode.One);
            material.SetInt("_DstBlend", (int)BlendMode.Zero);
            var target = new RenderTexture(kSize, kSize, 32, RenderTextureFormat.ARGB32, RenderTextureReadWrite.Linear);
            var pixels = new Texture2D(kSize, kSize, TextureFormat.RGBA32, false, true);
            created.Add(target);
            created.Add(pixels);

            var rotation = Quaternion.Euler(elevation, 37, 0);
            var view     = Matrix4x4.Scale(new Vector3(1, 1, -1)) * Matrix4x4.TRS(rotation * Vector3.back * distance, rotation, Vector3.one).inverse;
            var commands = new CommandBuffer();
            commands.SetRenderTarget(target);
            commands.ClearRenderTarget(true, true, Color.clear);
            commands.SetViewProjectionMatrices(view, Matrix4x4.Perspective(50, 1, 0.1f, 1000));
            var black = new MaterialPropertyBlock();
            black.SetColor("_Color", Color.black);
            var red = new MaterialPropertyBlock();
            red.SetColor("_Color", Color.red);
            foreach (var surface in surfaces)
            {
                for (int s = 0; s < surface.subMeshCount; s++)
                    commands.DrawMesh(surface, Matrix4x4.identity, material, s, 0, black);
            }
            foreach (var decal in decals)
            {
                for (int s = 0; s < decal.subMeshCount; s++)
                    commands.DrawMesh(decal, Matrix4x4.identity, material, s, 0, red);
            }
            Graphics.ExecuteCommandBuffer(commands);
            commands.Release();

            var active = RenderTexture.active;
            RenderTexture.active = target;
            pixels.ReadPixels(new Rect(0, 0, kSize, kSize), 0, 0);
            RenderTexture.active = active;
            var count = 0;
            foreach (var pixel in pixels.GetPixels32())
            {
                if (pixel.r > 100)
                    count++;
            }
            return count;
        }
    }
}
